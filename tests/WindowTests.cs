using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace Highlate
{
    // The first-start window and the settings, clicked through against the fake server. Only on a hidden
    // desktop (HiddenDesktop.exe). Leaves the pictures in the folder given and the results in windows.txt.
    static class WindowTests
    {
        const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
        static bool bad;
        static StreamWriter o;
        static string folder;
        static Setup w;

        static void Ok(string what, bool fine) { if (!fine) bad = true; o.WriteLine((fine ? "ok   " : "FAIL ") + what); o.Flush(); }
        static T F<T>(string name) { return (T)typeof(Setup).GetField(name, Any).GetValue(w); }
        static void Pick(string option) { ((Option)typeof(Setup).GetField(option, Any).GetValue(w)).Picked(); Spin(60); }
        static void Press(string button) { F<Press>(button).PerformClick(); }
        static string Status { get { return F<Label>("status").Text; } }
        static bool Ready { get { return F<Press>("done").Enabled; } }
        static bool Busy { get { return F<bool>("busy"); } }

        static void Spin(int ms) { Stopwatch c = Stopwatch.StartNew(); while (c.ElapsedMilliseconds < ms) { Application.DoEvents(); Thread.Sleep(4); } }
        static void Until(Func<bool> done) { Stopwatch c = Stopwatch.StartNew(); while (!done() && c.ElapsedMilliseconds < 15000) Spin(10); Spin(80); }
        static void Settle() { Until(delegate { return !Busy; }); }

        static void Shot(string name)
        {
            Spin(60);
            if (name[0] != '0') Overlaps(name);
            using (Bitmap all = new Bitmap(w.Width, w.Height))
            {
                w.DrawToBitmap(all, new Rectangle(Point.Empty, w.Size));
                all.Save(Path.Combine(folder, name + ".png"), ImageFormat.Png);
            }
        }

        // Nothing over anything else, and nothing out of the window.
        static void Overlaps(string when)
        {
            List<Control> seen = new List<Control>();
            Gather(w, seen);
            string wrong = "";
            foreach (Control x in seen)
            {
                if (x.Width == 0 || x.Height == 0 || !x.Parent.ClientRectangle.Contains(x.Bounds)) wrong += " out:" + x.Text;
                foreach (Control y in seen) if (x != y && x.Parent == y.Parent && x.Bounds.IntersectsWith(Rectangle.Inflate(y.Bounds, -2, -2))) wrong += " over:" + x.Text + "/" + y.Text;
            }
            Ok("layout, " + when + ", " + seen.Count + " parts" + wrong, wrong == "" && seen.Count > 10);
        }

        static void Gather(Control of, List<Control> seen) { foreach (Control c in of.Controls) if (c.Visible) { seen.Add(c); Gather(c, seen); } }

        static void Open(bool first, string reason)
        {
            w = new Setup(first, reason);
            w.Show();
            Spin(150);
        }

        [STAThread]
        static int Main(string[] a)
        {
            folder = a[0];
            o = new StreamWriter(Path.Combine(folder, "windows.txt"), false, Encoding.UTF8);
            StringBuilder desk = new StringBuilder(99);
            int need;
            GetUserObjectInformation(GetThreadDesktop(GetCurrentThreadId()), 2, desk, 198, out need);
            if (desk.ToString() == "Default") { o.WriteLine("not on a hidden desktop"); o.Close(); return 7; }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Program.Data = Path.Combine(Path.GetTempPath(), "highlate-window-tests-" + Process.GetCurrentProcess().Id);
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
            Open(true, null);
            Ok("first start: this computer only, ready at once", Ready && F<CheckBox>("autostart").Checked && F<Label>("privacy").Text.Contains("non escono"));
            Shot("1-first-start");
            Ok("height: " + w.Height, w.Height > 400);

            Setup.Tallest = 560;
            Pick("key");
            Ok("small screen: the rest scrolls", w.VerticalScroll.Visible && w.ClientSize.Height <= 560);
            w.AutoScrollPosition = new Point(0, 5000);
            Spin(60);
            Ok("down to the button", F<Press>("done").Bottom <= w.ClientSize.Height && F<Press>("done").Top > 0);
            Shot("0-small-screen");
            F<TextBox>("secret").Text = "x";
            Ok("and stays there", F<Press>("done").Bottom <= w.ClientSize.Height && F<Press>("done").Top > 0);
            F<TextBox>("secret").Text = "";
            Setup.Tallest = int.MaxValue;
            Pick("onlyPc");
            Pick("key");
            Ok("waits for a connection", !Ready && F<Label>("hint").Visible);
            Press("connect");
            Ok("no key: " + Status, Status.StartsWith("Incolla qui la chiave di OpenAI"));
            F<TextBox>("secret").Text = "sk due parole";
            Press("connect");
            Ok("spaces: " + Status, Status.Contains("spazi"));
            F<ComboBox>("services").SelectedItem = "Mistral";
            F<TextBox>("secret").Text = "sbagliata";
            f.Mode = "badkey";
            Press("connect");
            Settle();
            Ok("wrong key: " + Status, Status == "La chiave di Mistral non è valida." && !Ready);
            Shot("2-wrong-key");
            f.Mode = "slow";
            F<TextBox>("secret").Text = "segretissimo";
            Press("connect");
            Spin(200);
            Ok("while trying: " + Status, Busy && !F<Press>("connect").Enabled && Status.StartsWith("Faccio una prova con Mistral"));
            Shot("3-trying");
            Settle();
            Ok("connected: " + Status, Ready && Status.StartsWith("Funziona.") && (string)F<ComboBox>("models").SelectedItem == "mistral-5-flash");
            Ok("says what leaves: " + F<Label>("privacy").Text, F<Label>("privacy").Text.StartsWith("Un testo va a Mistral solo quando"));
            Shot("4-key-connected");
            F<CheckBox>("every").Checked = true;
            Ok("and when everything leaves", F<Label>("privacy").Text.StartsWith("Ogni testo che selezioni va a Mistral"));
            f.Mode = "";
            F<ComboBox>("models").SelectedItem = "mistral-5-nano";
            Settle();
            Ok("another model is tried too", Ready && f.Last.Contains("mistral-5-nano"));
            Press("done");
            Ok("kept", !w.Visible && s.Ai == "mistral" && s.Always && s.Welcomed && s.Model("mistral") == "mistral-5-nano" && s.Secret("mistral") == "segretissimo" && Autostart.On);

            Open(false, null);
            Settle();
            Spin(300);
            Ok("settings: " + Status, Ready && Status == "Stai usando Mistral." && F<ComboBox>("models").Items.Count == 4 && F<CheckBox>("every").Checked);
            Shot("5-settings");
            f.Mode = "onemodel";
            Pick("plan");
            Pick("key");
            F<ComboBox>("services").SelectedItem = "OpenAI";
            F<TextBox>("secret").Text = "k";
            Press("connect");
            Settle();
            Ok("a model that does not work: " + Status, !Ready && F<ComboBox>("models").Items.Count == 4 && Status == "OpenAI non riesce a usare il modello scelto.");
            F<ComboBox>("models").SelectedItem = "gpt-6.2-sol";
            Settle();
            Ok("another one does: " + Status, Ready && Status.StartsWith("Funziona."));
            f.Mode = "";
            w.Close();
            Ok("closed without saving: nothing changes", s.Ai == "mistral" && s.Secret("openai") == null);

            Open(false, "Per fare domande sul testo serve un'AI. Scegline una:");
            Pick("local");
            Settle();
            Ok("local ones found: " + Status, Status.StartsWith("Trovato.") && F<List<Press>>("found").TrueForAll(delegate(Press p) { return p.Visible; }));
            Shot("6-local-found");
            F<List<Press>>("found")[0].PerformClick();
            Settle();
            Ok("local: " + Status, Ready && Status.StartsWith("Funziona.") && F<Label>("privacy").Text.Contains("non escono"));
            f.Mode = "empty";
            F<List<Press>>("found")[1].PerformClick();
            Settle();
            Ok("no model yet: " + Status, !Ready && Status.StartsWith("LM Studio non ha ancora nessun modello"));
            f.Mode = "";
            foreach (string id in new[] { "ollama", "lmstudio" }) Service.Find(id).Address = "http://127.0.0.1:9";
            Press("again");
            Settle();
            Ok("none running: " + Status, Status.StartsWith("Non ne trovo") && !F<List<Press>>("found")[0].Visible && F<LinkLabel>("getOllama").Visible);
            Shot("7-local-missing");

            Pick("plan");
            Shot("8-plan");
            ChatGpt.Browse = f.Browser("no", null);
            Press("chatGpt");
            Settle();
            Ok("said no in the browser: " + Status, !Ready && Status == "Accesso a ChatGPT annullato.");
            ChatGpt.Browse = delegate { };
            Press("chatGpt");
            Spin(150);
            Ok("waiting for the browser: " + Status, Busy && Status.StartsWith("Completa l'accesso nel browser"));
            Pick("onlyPc");
            Ok("changing one's mind frees the window", !Busy && Ready);
            Pick("plan");
            ChatGpt.Browse = f.Browser("yes", null);
            Press("chatGpt");
            Settle();
            Until(delegate { return Ready; });
            Ok("signed in and tried: " + Status, Ready && Status.StartsWith("Funziona.") && F<LinkLabel>("usage").Visible && F<LinkLabel>("signOut").Visible);
            Shot("9-chatgpt-connected");
            Press("done");
            Ok("kept: ChatGPT", s.Ai == "chatgpt" && s.Model("chatgpt") == "gpt-6.1-terra");
            Open(false, null);
            Spin(500);
            Ok("settings: " + Status, Status == "Stai usando il tuo piano ChatGPT, come prova@example.com.");
            typeof(Setup).GetMethod("LeaveChatGpt", Any).Invoke(w, null);
            Ok("out: " + Status, s.Ai == "" && ChatGpt.SignedInAs == null && !Ready);
            w.Close();
            Ok("then only this computer", Ai.Chosen() == null);
        }

        [DllImport("user32.dll")] static extern IntPtr GetThreadDesktop(uint thread);
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetUserObjectInformation(IntPtr h, int what, StringBuilder s, int size, out int need);
    }
}
