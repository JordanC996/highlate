using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace Highlate
{
    // The whole program against the fake server, without the mouse: welcome, menu, translations of this
    // computer and of an AI, questions, on and off. Only on a hidden desktop. Results in app.txt.
    static class AppTests
    {
        const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
        const string En = "It's raining cats and dogs, so the match has been called off.";
        static bool bad;
        static StreamWriter o;
        static TrayApp app;

        static void Ok(string what, bool fine) { if (!fine) bad = true; o.WriteLine((fine ? "ok   " : "FAIL ") + what); o.Flush(); }
        static T F<T>(object of, string name) { return (T)of.GetType().GetField(name, Any).GetValue(of); }
        static void Set(object of, string name, object value) { of.GetType().GetField(name, Any).SetValue(of, value); }
        static object Call(object of, string name, params object[] a) { return of.GetType().GetMethod(name, Any).Invoke(of, a); }
        static void Spin(int ms) { Stopwatch c = Stopwatch.StartNew(); while (c.ElapsedMilliseconds < ms) { Application.DoEvents(); Thread.Sleep(4); } }
        static void Until(Func<bool> done) { Stopwatch c = Stopwatch.StartNew(); while (!done() && c.ElapsedMilliseconds < 12000) Spin(10); Spin(60); }
        static Bubble Popup { get { return F<Bubble>(app, "bubble"); } }
        static string Shown { get { return Popup.Visible ? F<string>(Popup, "text") + (F<string>(Popup, "note") == null ? "" : " [" + F<string>(Popup, "note") + "]") : "(nothing)"; } }
        static Setup Window { get { return F<Setup>(app, "setup"); } }
        static ToolStripMenuItem Item(string name) { return F<ToolStripMenuItem>(app, name); }

        static void Start()
        {
            app = new TrayApp(new AutoResetEvent(false), new AutoResetEvent(false));
            Spin(100);
        }

        // As after a selection with the mouse, from the moment the text has been read.
        static void Select(string text)
        {
            Set(app, "gesture", F<int>(app, "gesture") + 1);
            int mine = F<int>(app, "gesture");
            Point at = new Point(400, 300);
            Worker worker = F<Worker>(app, "worker");
            Action<Passage> starting = (Action<Passage>)Call(app, "Starting", at, mine);
            Action<Answer> showing = (Action<Answer>)Call(app, "Showing", at, mine);
            Ai ai = F<bool>(app, "always") ? F<Ai>(app, "ai") : null;
            F<Control>(worker, "window").BeginInvoke(new Action(delegate
            {
                showing((Answer)Call(worker, "Unasked", new Passage { Text = text, Selected = text }, ai, new Func<bool>(delegate { return false; }), starting));
            }));
            Until(delegate { return Popup.Visible && F<object>(Popup, "kind").ToString() == "Translation"; });
        }

        [STAThread]
        static int Main(string[] a)
        {
            o = new StreamWriter(Path.Combine(a[0], "app.txt"), false, Encoding.UTF8);
            StringBuilder desk = new StringBuilder(99);
            int need;
            GetUserObjectInformation(GetThreadDesktop(GetCurrentThreadId()), 2, desk, 198, out need);
            if (desk.ToString() == "Default") { o.WriteLine("not on a hidden desktop"); o.Close(); return 7; }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Program.Data = Path.Combine(Path.GetTempPath(), "highlate-app-tests-" + Process.GetCurrentProcess().Id);
            string started = Autostart.Command;
            try { Run(); }
            catch (Exception e) { Ok(e.ToString(), false); }
            Autostart.Command = started;
            if (Directory.Exists(Program.Data)) Directory.Delete(Program.Data, true);
            o.WriteLine(bad ? "SOMETHING FAILED" : "all ok");
            o.Close();
            return bad ? 1 : 0;
        }

        static void Run()
        {
            FakeServer f = new FakeServer();
            f.Take();
            Settings s = Settings.Current;
            Start();
            Ok("first start: the window, and still off", Window != null && Window.Visible && !F<bool>(app, "on"));
            F<Press>(Window, "done").PerformClick();
            Spin(150);
            Ok("after it: " + Shown, Window == null && F<bool>(app, "on") && s.Welcomed && Shown.StartsWith("Traduzione accesa: seleziona"));
            Ok("menu without an AI: " + Item("every").Text + " / " + Item("better").Text, !Item("every").Enabled && Item("every").Text == "Usa un'AI per ogni selezione");
            Ok("the user's list of excluded programs", File.ReadAllText(Path.Combine(Program.Data, "excluded.txt")).Contains("KeePassXC"));

            Select(En);
            Ok("this computer: " + Shown, Shown.StartsWith("Piove") && Shown.Contains("partita") && f.Log.Count == 0);
            Call(Popup, "SwitchAsking");
            Spin(100);
            Ok("a question without an AI opens the settings: " + F<Label>(Window, "question").Text, Window.Visible && F<Label>(Window, "question").Text.StartsWith("Per fare domande") && !Popup.Visible);
            Window.Close();
            Spin(50);
            Call(app, "AskAi");
            Spin(100);
            Ok("so does Ctrl+Alt+C", Window != null && F<Label>(Window, "question").Text.StartsWith("Per una traduzione migliore"));
            Window.Close();
            Spin(50);

            s.Ai = "openai";
            s.SetSecret("openai", "k");
            s.SetModel("openai", "gpt-6.1-terra");
            s.Save();
            Call(app, "TakeSettings");
            Ok("menu with an AI: " + Item("every").Text + " / " + Item("better").Text, Item("every").Enabled && !Item("every").Checked && Item("better").Text == "Traduci meglio con OpenAI");
            Select(En);
            Ok("still this computer first", f.Log.Count == 0);
            Call(app, "AskAi");
            Until(delegate { return Shown.Contains("catinelle"); });
            Ok("better on request: " + Shown, Shown == "Piove a catinelle." && f.Last.Contains("called off"));

            f.Mode = "talk";
            Call(Popup, "SwitchAsking");
            Spin(120);
            Ok("the ready question", F<Field>(Popup, "field").Words == "Perché si dice così?");
            Call(Popup, "Send");
            Talk talk = F<Talk>(Popup, "talk");
            Until(delegate { return !talk.Waiting; });
            List<Exchange> said = talk.Answered();
            Ok("answered: " + (said.Count == 1 ? said[0].Answer + " [" + said[0].Note + "]" : "no"), said.Count == 1 && said[0].Answer.StartsWith("Qui cats and dogs"));
            f.Mode = "limit";
            F<Field>(Popup, "field").Write("E allora?", false);
            Call(Popup, "Send");
            Until(delegate { return !talk.Waiting; });
            Ok("a limit while asking: the question goes back in the field", F<Field>(Popup, "field").Words == "E allora?");
            f.Mode = "";
            Popup.Escaped();
            Spin(50);
            Ok("Esc closes", !Popup.Visible);

            Item("every").PerformClick();
            Ok("every selection: " + F<NotifyIcon>(app, "tray").Text, F<bool>(app, "always") && s.Always && F<NotifyIcon>(app, "tray").Text == "Highlate: acceso, con OpenAI");
            Select(En);
            Ok("goes to the AI: " + Shown, Shown == "Piove a catinelle.");
            int before = f.Log.Count;
            Set(app, "gesture", F<int>(app, "gesture") + 1);
            Popup.Dismiss();
            object none = Call(F<Worker>(app, "worker"), "Unasked", new Passage { Text = "Questa frase è già scritta in italiano e non deve uscire dal computer." }, F<Ai>(app, "ai"), new Func<bool>(delegate { return false; }), new Action<Passage>(delegate { }));
            Ok("a text already in Italian is not sent", none == null && f.Log.Count == before);
            f.Mode = "limit";
            Select(En);
            Ok("when the AI cannot: " + Shown, Shown.EndsWith("[Limiti di OpenAI raggiunti: questa è la traduzione del PC]"));
            f.Mode = "";

            Call(app, "Switch", false, true);
            Ok("off: " + Shown, Shown == "Traduzione spenta" && !s.On);
            Call(app, "Quit");
            Start();
            Ok("next start: as it was left, without the window", !F<bool>(app, "on") && Window == null && F<bool>(app, "always"));
            Call(app, "Switch", true, false);
            Call(app, "Quit");
            Start();
            Ok("and on if it was on", F<bool>(app, "on"));
            Call(app, "Quit");
        }

        [DllImport("user32.dll")] static extern IntPtr GetThreadDesktop(uint thread);
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetUserObjectInformation(IntPtr h, int what, StringBuilder s, int size, out int need);
    }
}
