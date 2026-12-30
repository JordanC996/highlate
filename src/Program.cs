// Highlate: a notification-area icon that, while on, translates the text selected
// with the mouse in any program from English to Italian and shows it next to the pointer. That runs on
// this computer: the text is not sent anywhere. Who wants can also connect an AI (Ai.cs), for better
// translations and for questions about the text.
//
// Built by build.ps1 with the C# 5 compiler of .NET Framework 4.x, which every Windows 10 and 11 has:
// no newer syntax ($"", ?., nameof) and no packages. THIRD-PARTY-NOTICES.txt tells where the engine, the model and
// the font come from.
//
// `Highlate.exe --translate in.txt out.txt` translates a file; `--quit` closes the running one.

using System;
using System.IO;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle(Highlate.Program.Name)]
[assembly: AssemblyProduct(Highlate.Program.Name)]
[assembly: AssemblyVersion(Highlate.Program.Version)]
[assembly: TargetFramework(".NETFramework,Version=v4.8")]

namespace Highlate
{
    static class Program
    {
        public const string Name = "Highlate";
        public const string Version = "0.1.0";

        // What was installed, and what is the user's.
        public static readonly string Folder = AppDomain.CurrentDomain.BaseDirectory;
        public static string Data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Name);

        public static Engine NewEngine() { return new Engine(Path.Combine(Folder, @"models\enit")); }

        [STAThread]
        static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (args.Length == 3 && args[0] == "--translate")
            {
                bool cut;
                string text = Prose.Prepare(File.ReadAllText(args[1], Encoding.UTF8), out cut);
                File.WriteAllText(args[2], text == null ? "" : NewEngine().Translate(text), new UTF8Encoding(false));
                return;
            }
            bool leave = args.Length == 1 && args[0] == "--quit", first;
            using (Mutex only = new Mutex(true, @"Local\" + Name, out first))
            using (EventWaitHandle open = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\" + Name + "-open"))
            using (EventWaitHandle close = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\" + Name + "-quit"))
            {
                if (leave)
                {
                    if (first) return;
                    close.Set();
                    try { only.WaitOne(8000); }
                    catch (AbandonedMutexException) { }
                    Thread.Sleep(700);   // its files are free only when the process is really gone
                    return;
                }
                if (!first)
                {
                    // Whoever starts it again is looking for it: the icon may be hidden by Windows.
                    AllowSetForegroundWindow(-1);
                    open.Set();
                    return;
                }
                close.Reset();
                open.Reset();
                Application.Run(new TrayApp(open, close));
                only.ReleaseMutex();
            }
        }

        [DllImport("user32.dll")]
        static extern bool AllowSetForegroundWindow(int process);
    }
}
