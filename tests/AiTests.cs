using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace Highlate
{
    // The connections to the AI services, against the fake server; with "vero" also against the real
    // ones, with a made-up key (free), and with "claude" one real translation through Claude Code.
    static class AiTests
    {
        static bool bad;
        static readonly Func<bool> No = delegate { return false; };
        const string En = "It's raining cats and dogs.", It = "Piove a catinelle.";

        static void Ok(string what, bool fine) { if (!fine) bad = true; Console.WriteLine((fine ? "ok   " : "FAIL ") + what); }

        static string Try(Func<string> what)
        {
            try { return what() ?? "(null)"; }
            catch (Ai.Failure f) { return "! " + f.Message; }
        }

        static Ai With(string id) { return Service.Find(id).Connect("chiave", "m-1"); }

        static int Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;
            Program.Data = Path.Combine(Path.GetTempPath(), "highlate-ai-tests-" + Process.GetCurrentProcess().Id);
            try
            {
                if (args.Contains("vero")) Real();
                else if (args.Contains("claude")) { Stopwatch c = Stopwatch.StartNew(); string said = Try(delegate { return Service.Find("claude-code").Connect(null, null).Translate("The release went off without a hitch and everybody called it a day before dinner.", No); }); Ok("Claude Code, " + c.ElapsedMilliseconds + " ms: " + said, !said.StartsWith("!")); }
                else { Fake(); Plan(); Kept(); }
            }
            finally { if (Directory.Exists(Program.Data)) Directory.Delete(Program.Data, true); }
            Console.WriteLine(bad ? "SOMETHING FAILED" : "all ok");
            return bad ? 1 : 0;
        }

        static void Fake()
        {
            Dictionary<string, string> real = Service.All.Where(s => s.Address != null).ToDictionary(s => s.Id, s => s.Address);
            FakeServer f = new FakeServer();
            f.Take();
            foreach (string id in new[] { "openai", "claude", "gemini", "mistral", "openrouter", "ollama", "lmstudio" })
            {
                string said = Try(delegate { return With(id).Translate(En, No); });
                Ok(id + " translates: " + said, said == It && f.Last.Contains("m-1") && f.Last.Contains("raining"));
            }
            Ok("local requests carry no think-little field", !f.Last.Contains("reasoning_effort"));
            Ok("Claude's own headers", f.Heads.Any(h => h["x-api-key"] == "chiave" && h["anthropic-version"] == "2026-10-21"));
            Ok("the others' key", f.Heads.Any(h => h["Authorization"] == "Bearer chiave"));
            Check(f, "gemini", "models", "gemini-3.8-flash,gemini-helium", "gemini-helium");
            Check(f, "claude", "models", null, "claude-sonnet-5-6");
            Check(f, "mistral", "models", "mistral-5-flash,mistral-5-nano,mistral-large-latest,mistral-small-latest", "mistral-5-flash");
            Check(f, "openai", "models", "gpt-5.6-terra,gpt-6-luna,gpt-6.1-terra,gpt-6.2-sol", "gpt-6.1-terra");
            Ok("OpenRouter's newest Sonnet", Service.Find("openrouter").Best(new List<string> { "anthropic/claude-sonnet-4.6", "anthropic/claude-sonnet-5.6", "anthropic/claude-sonnet-5.5", "openai/gpt-6-luna" }) == "anthropic/claude-sonnet-5.6");
            Ok("no preferred model: the first", Service.Find("ollama").Best(new List<string> { "qwen", "gemma" }) == "qwen");

            f.Mode = "noeffort";
            Ok("asks again without the field a model refuses: OpenAI", Try(delegate { return With("openai").Translate(En, No); }) == It && !f.Last.Contains("reasoning_effort"));
            Ok("the same for Claude", Try(delegate { return With("claude").Translate(En, No); }) == It && !f.Last.Contains("effort"));
            f.Mode = "talk";
            string answer = Try(delegate { return With("openai").Explain("\u27E6cats and dogs\u27E7", "gatti e cani", new List<Exchange> { new Exchange { Question = "prima?", Answer = "poi." } }, "Perché?", No); });
            Ok("explains, without formatting signs: " + answer, answer == "Qui cats and dogs vuol dire tantissimo." && f.Last.Contains("prima?") && f.Last.Contains("poi."));

            Fails(f, "badkey", "mistral", "La chiave di Mistral non è valida");
            Fails(f, "badkey", "gemini", "La chiave di Gemini non è valida");
            Fails(f, "badkey", "claude", "La chiave di Claude non è valida");
            Fails(f, "credit", "openai", "Il credito di OpenAI è finito");
            Fails(f, "error200", "openrouter", "Il credito di OpenRouter è finito");
            Fails(f, "limit", "gemini", "Limiti di Gemini raggiunti");
            Fails(f, "nomodel", "ollama", "Ollama non riesce a usare il modello scelto");
            Fails(f, "down", "mistral", "Mistral ha un problema, riprova fra poco");
            Fails(f, "refusal", "claude", "Claude ha preferito non rispondere");
            string cut = Try(delegate { f.Mode = "cut"; return With("openai").Translate(En, No); });
            Ok("answer cut short: " + cut, cut.StartsWith("! OpenAI "));
            f.Mode = "hang";
            Stopwatch clock = Stopwatch.StartNew();
            string left = Try(delegate { return With("openai").Translate(En, delegate { return clock.ElapsedMilliseconds > 300; }); });
            Ok("the user moves on: dropped after " + clock.ElapsedMilliseconds + " ms", left == "(null)" && clock.ElapsedMilliseconds < 900);
            f.Mode = "";
            Service.Find("ollama").Address = "http://127.0.0.1:9/v1";
            clock.Restart();
            Ok("nothing listening, " + clock.ElapsedMilliseconds + " ms", Try(delegate { return With("ollama").Translate(En, No); }) == "! Ollama non è raggiungibile");
            foreach (string id in real.Keys) Service.Find(id).Address = real[id];
        }

        static void Check(FakeServer f, string id, string what, string wanted, string best)
        {
            List<string> all = With(id).Models(No);
            Ok(id + " models: " + string.Join(",", all) + " -> " + Service.Find(id).Best(all), (wanted == null || string.Join(",", all) == wanted) && Service.Find(id).Best(all) == best);
        }

        static void Fails(FakeServer f, string mode, string id, string words)
        {
            f.Mode = mode;
            string said = Try(delegate { return With(id).Translate(En, No); });
            Ok(mode + ": " + said, said == "! " + words);
            f.Mode = "";
        }

        static void Plan()
        {
            FakeServer f = new FakeServer();
            f.Take();
            Settings s = Settings.Current;
            Dictionary<string, string> asked = null;
            Ok("before signing in: " + Try(delegate { return With("chatgpt").Translate(En, No); }), ChatGpt.SignedInAs == null);
            ChatGpt.Browse = f.Browser("no", null);
            string said = Try(delegate { return ChatGpt.SignIn(No).ToString(); });
            Ok("the user says no: " + said, said == "! Accesso a ChatGPT annullato");
            foreach (string wrong in new[] { "forged", "otheraud", "othernonce", "expired" })
            {
                f.Mode = wrong;
                ChatGpt.Browse = f.Browser("yes", null);
                said = Try(delegate { return ChatGpt.SignIn(No).ToString(); });
                Ok("refused when " + wrong + ": " + said, said.StartsWith("! Accesso a ChatGPT non riuscito") && ChatGpt.SignedInAs == null);
            }
            f.Mode = "";
            string all = f.Granted;
            f.Granted = "openid email";
            ChatGpt.Browse = f.Browser("yes", null);
            said = Try(delegate { return ChatGpt.SignIn(No).ToString(); });
            Ok("without the permission: " + said, said.StartsWith("! Non hai dato il permesso"));
            f.Granted = all;
            ChatGpt.Browse = f.Browser("yes", delegate(Dictionary<string, string> a) { asked = a; });
            Stopwatch clock = Stopwatch.StartNew();
            said = Try(delegate { return ChatGpt.SignIn(No).ToString(); });
            Ok("signs in, " + clock.ElapsedMilliseconds + " ms: " + ChatGpt.SignedInAs, said == "True" && ChatGpt.SignedInAs == "prova@example.com");
            Ok("asks as a new program, for this host", asked["client_id"] == "dynamic_agent_client" && asked["agent_name_hint"] == "Highlate" && asked["ext_agent_host_id"] == s.Host && s.Host.StartsWith("urn:uuid:")
                && asked["redirect_uri"].StartsWith("http://127.0.0.1:") && asked["code_challenge_method"] == "S256" && asked["scope"].Contains("chatgpt.tokens.use.direct"));
            List<string> models = With("chatgpt").Models(No);
            Ok("models: " + string.Join(",", models), string.Join(",", models) == "gpt-6.2-sol,gpt-6.1-terra" && Service.Find("chatgpt").Best(models) == "gpt-6.1-terra");
            said = Try(delegate { return With("chatgpt").Translate(En, No); });
            Ok("translates: " + said, said == "Piove a catinelle, perché sì." && f.Last.Contains("\"store\":false") && f.Last.Contains("\"stream\":true"));
            f.Mode = "planlimit";
            said = Try(delegate { return With("chatgpt").Translate(En, No); });
            Ok("limit: " + said, said == "! Limiti del tuo piano ChatGPT raggiunti");
            f.Mode = "planbroken";
            said = Try(delegate { return With("chatgpt").Translate(En, No); });
            Ok("incomplete: " + said, said == "! ChatGPT ha interrotto la risposta");
            f.Mode = "";
            f.Lasts = 100;                                     // nearly over: renewed before use
            ChatGpt.Browse = f.Browser("yes", delegate(Dictionary<string, string> a) { asked = a; });
            Ok("signs in again as the same program", ChatGpt.SignIn(No) && asked["client_id"] == f.Client && !asked.ContainsKey("agent_name_hint") && asked["login_hint"] == "prova@example.com");
            int before = f.Log.Count(l => l.Contains("grant_type=refresh_token"));
            With("chatgpt").Translate(En, No);
            With("chatgpt").Translate(En, No);
            Ok("renewed once for two requests", f.Log.Count(l => l.Contains("grant_type=refresh_token")) == before + 1);
            ChatGpt.Browse = f.Browser("yes", null);
            ChatGpt.SignIn(No);
            f.Mode = "revoked";
            said = Try(delegate { return With("chatgpt").Translate(En, No); });
            Ok("disconnected from ChatGPT's settings: " + said, said.Contains("è scaduto") && ChatGpt.SignedInAs == null);
            f.Mode = "";
            ChatGpt.Browse = f.Browser("yes", null);
            f.Lasts = 3600;
            ChatGpt.SignIn(No);
            string file = File.ReadAllText(Path.Combine(Program.Data, "settings.json"));
            Ok("nothing readable in the file", !file.Contains("acc") && !file.Contains("example.com") && !file.Contains(f.Client));
            ChatGpt.SignOut();
            System.Threading.Thread.Sleep(500);
            Ok("signs out, and tells OpenAI", ChatGpt.SignedInAs == null && f.Log.Any(l => l.StartsWith("POST /accounts/oauth/revoke token=ref")));
            clock.Restart();
            ChatGpt.Browse = delegate { };
            Ok("the user gives up waiting", !ChatGpt.SignIn(delegate { return clock.ElapsedMilliseconds > 300; }) && clock.ElapsedMilliseconds < 900);
        }

        static void Kept()
        {
            string file = Path.Combine(Program.Data, "settings.json");
            Settings s = Settings.Current;
            s.SetSecret("mistral", "segretissimo");
            s.SetModel("mistral", "mistral-5-flash");
            s.Ai = "mistral";
            s.Save();
            string text = File.ReadAllText(file);
            Settings again = new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<Settings>(text);
            Ok("settings read back", again.Ai == "mistral" && again.Model("mistral") == "mistral-5-flash" && again.Secret("mistral") == "segretissimo" && !text.Contains("segretissimo"));
            again.Secrets["mistral"] = Convert.ToBase64String(new byte[200]);
            Ok("a key of another computer counts as none", again.Secret("mistral") == null);
        }

        static void Real()
        {
            foreach (string id in new[] { "openai", "claude", "gemini", "mistral", "openrouter" })
            {
                Service s = Service.Find(id);
                string said = Try(delegate { return s.Connect("chiave-finta-di-prova", "claude-sonnet-5-6").Translate(En, No); });
                Ok(id + ", made-up key: " + said, said == "! La chiave di " + s.Name + " non è valida");
            }
            string list = string.Join(" ", Service.Find("openrouter").Connect("x", null).Models(No).Take(4)), best = Service.Find("openrouter").Best(Service.Find("openrouter").Connect("x", null).Models(No));
            Ok("OpenRouter's real list: " + list + "... -> " + best, best != null && best.StartsWith("anthropic/claude-sonnet-"));
        }
    }
}
