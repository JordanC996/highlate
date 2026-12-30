using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Highlate
{
    // Claude through the Claude Code that the user has installed and signed in to, with their own plan.
    // The program is started as it is, and it alone handles the sign-in: nothing here asks for it, reads
    // it or changes which one is used.
    //
    // It gets no tools, no settings, no project instructions and no saved session: it can only answer.
    class ClaudeCode : Ai
    {
        const int PatienceMs = 60 * 1000;     // the longest text allowed takes about a third of it
        const string Options = "-p --model sonnet --effort low --output-format json --tools \"\" --setting-sources \"\" "
            + "--strict-mcp-config --disable-slash-commands --no-session-persistence --system-prompt ";

        public ClaudeCode(Service service) : base(service) { }

        public static bool Installed { get { return Find() != null; } }

        public override List<string> Models(Func<bool> stale) { return null; }

        protected override string Ask(string task, string text, Func<bool> stale)
        {
            string program = Find();
            if (program == null) throw new Failure("Claude Code non trovato");
            Directory.CreateDirectory(Program.Data);
            ProcessStartInfo start = new ProcessStartInfo(program, Options + "\"" + task + "\"");
            start.UseShellExecute = false;
            start.CreateNoWindow = true;
            start.WorkingDirectory = Program.Data;
            start.RedirectStandardInput = start.RedirectStandardOutput = start.RedirectStandardError = true;
            start.StandardOutputEncoding = start.StandardErrorEncoding = Encoding.UTF8;
            OnItsOwn(start.EnvironmentVariables);
            using (Process claude = Process.Start(start))
            {
                Task<string> output = claude.StandardOutput.ReadToEndAsync(), errors = claude.StandardError.ReadToEndAsync();
                Send(claude.StandardInput.BaseStream, text);
                Stopwatch clock = Stopwatch.StartNew();
                while (!claude.HasExited)
                {
                    bool late = clock.ElapsedMilliseconds > PatienceMs;
                    if (late || stale())
                    {
                        Kill(claude);
                        if (late) throw new Failure("Claude non risponde");
                        return null;
                    }
                    Selection.Pause(15);
                }
                if (!output.Wait(2000)) throw new Failure("Claude non ha risposto");
                return Read(output.Result, errors.Wait(500) ? errors.Result : "");
            }
        }

        static string Find()
        {
            List<string> folders = new List<string>();
            folders.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @".local\bin"));
            folders.AddRange((Environment.GetEnvironmentVariable("PATH") ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries));
            folders.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"npm\node_modules\@anthropic-ai\claude-code\bin"));
            foreach (string folder in folders)
            {
                try
                {
                    string program = Path.Combine(folder.Trim().Trim('"'), "claude.exe");
                    if (File.Exists(program)) return program;
                }
                catch (ArgumentException) { }   // a malformed entry of PATH
            }
            return null;
        }

        // The marks of a Claude Code session that happened to start this program are not for this request.
        static void OnItsOwn(StringDictionary environment)
        {
            foreach (string name in new[] { "CLAUDECODE", "CLAUDE_CODE_ENTRYPOINT", "CLAUDE_CODE_SSE_PORT", "CLAUDE_CODE_SESSION_ID", "CLAUDE_CODE_CHILD_SESSION" })
                environment.Remove(name);
            environment["CLAUDE_CODE_MAX_RETRIES"] = "2";
        }

        static void Send(Stream input, string text)
        {
            byte[] bytes = new UTF8Encoding(false).GetBytes(text);
            input.WriteAsync(bytes, 0, bytes.Length).ContinueWith(delegate(Task sent)
            {
                Exception ended = sent.Exception;   // the program closed first: its answer says why
                try { input.Close(); }
                catch (IOException) { }
            });
        }

        static void Kill(Process claude)
        {
            try { claude.Kill(); }
            catch (InvalidOperationException) { }                 // it has just ended by itself
            catch (System.ComponentModel.Win32Exception) { }
        }

        static string Read(string output, string errors)
        {
            Dictionary<string, object> reply = Http.Read(output);
            string said = Http.TextAt(reply, "result");
            bool failed = !false.Equals(Http.At(reply, "is_error")) || Http.TextAt(reply, "stop_reason") == "refusal";
            if (!failed && !string.IsNullOrWhiteSpace(said)) return said;
            if (string.IsNullOrWhiteSpace(said)) said = errors;
            Http.Note("Claude Code: " + said);
            throw new Failure(Cause(said));
        }

        static string Cause(string said)
        {
            if (Says(said, @"\blimit\b|rate.?limit")) return "Limiti di Claude raggiunti";
            if (Says(said, @"logged in|/login|authenticat|credential|oauth")) return "Claude Code non è collegato";
            if (Says(said, @"connect|network|internet|ENOTFOUND|ECONN|EAI_|timed? ?out")) return "Claude non è raggiungibile";
            return "Claude non ha risposto";
        }

        static bool Says(string said, string pattern) { return Regex.IsMatch(said ?? "", pattern, RegexOptions.IgnoreCase); }
    }
}
