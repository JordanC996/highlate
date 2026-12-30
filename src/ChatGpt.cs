using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Highlate
{
    // The user's ChatGPT plan, through "Sign in with ChatGPT" for open source programs:
    // https://developers.openai.com/siwc/token-sharing-open-source
    // The sign-in happens in the browser, on OpenAI's page; what comes back is kept encrypted (Settings).
    class ChatGpt : Ai
    {
        // Changed only by the tests.
        public static string Issuer = "https://auth.openai.com", Accounts = "https://auth.openai.com/api/accounts", Api = "https://api.openai.com/v1";
        public static Action<string> Browse = delegate(string address) { Process.Start(address); };

        const string Resource = "https://api.openai.com/v1";
        const string PlanScope = "chatgpt.tokens.use.direct";
        const int SignInMs = 5 * 60 * 1000;
        static readonly object refreshing = new object();   // a refresh token works once

        class Account
        {
            public string ClientId { get; set; }
            public string Subject { get; set; }
            public string Email { get; set; }
            public string Access { get; set; }
            public string Refresh { get; set; }
            public long Expires { get; set; }               // seconds since 1970
        }

        public ChatGpt(Service service) : base(service) { }

        // Null when nobody is signed in.
        public static string SignedInAs
        {
            get
            {
                Account a = Saved();
                return a == null || a.Refresh == null ? null : a.Email ?? "ChatGPT";
            }
        }

        static Account Saved()
        {
            string kept = Settings.Current.Secret("chatgpt");
            return kept == null ? null : new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<Account>(kept);
        }

        static void Keep(Account a)
        {
            Settings.Current.SetSecret("chatgpt", Http.Write(a));
            Settings.Current.Save();
        }

        protected override string Ask(string task, string text, Func<bool> stale)
        {
            Dictionary<string, object> body = new Dictionary<string, object>();
            body["model"] = Model;
            body["instructions"] = task;
            body["input"] = new object[] { new Dictionary<string, object> { { "role", "user" }, { "content", text } } };
            body["reasoning"] = new Dictionary<string, object> { { "effort", "low" } };
            body["store"] = false;     // both required on this road
            body["stream"] = true;
            string token = Token(stale);
            if (token == null) return null;
            Http.Reply reply = Http.Send(Name, Signed(Http.Post(Api + "/responses", body), token), 60 * 1000, stale);
            if (reply != null && reply.Status == 400 && body.Remove("reasoning") && reply.Body.Contains("reasoning"))
                reply = Http.Send(Name, Signed(Http.Post(Api + "/responses", body), token), 60 * 1000, stale);
            if (reply == null) return null;
            if (!reply.Fine) throw Refusal(reply);
            return Read(reply);
        }

        // The answer comes in pieces, one event per line; it counts only if the last one says it is complete.
        Ai.Failure Refusal(Http.Reply reply)
        {
            Http.Note("ChatGPT " + reply.Status + " " + reply.Body);
            if (reply.Body.Contains("usage_limit_exceeded")) return new Failure("Limiti del tuo piano ChatGPT raggiunti");
            if (reply.Body.Contains("user_not_eligible")) return new Failure("Il tuo piano ChatGPT non può essere usato qui");
            if (reply.Status == 401) return new Failure("L'accesso a ChatGPT è scaduto: rifallo dalle Impostazioni");
            if (reply.Status == 403) return new Failure("ChatGPT ha rifiutato la richiesta");
            return Http.Refused(Service, reply);
        }

        string Read(Http.Reply reply)
        {
            StringBuilder answer = new StringBuilder();
            foreach (string line in reply.Body.Split('\n'))
            {
                if (!line.StartsWith("data:")) continue;
                Dictionary<string, object> e = Http.Read(line.Substring(5).Trim());
                string type = Http.TextAt(e, "type");
                if (type == "response.output_text.delta") answer.Append(Http.TextAt(e, "delta"));
                else if (type == "response.completed") return answer.ToString();
                else if (type == "response.failed" || type == "response.incomplete" || type == "error")
                    throw Refusal(new Http.Reply { Status = reply.Status, Body = line });
            }
            throw new Failure("ChatGPT ha interrotto la risposta");
        }

        public override List<string> Models(Func<bool> stale)
        {
            string token = Token(stale);
            if (token == null) return null;
            Http.Reply reply = Http.Send(Name, Signed(Http.Get(Api + "/models"), token), 20 * 1000, stale);
            if (reply == null) return null;
            if (!reply.Fine) throw Refusal(reply);
            List<string> models = new List<string>();
            foreach (object model in Http.ListAt(Http.Read(reply.Body), "models"))
                if (Http.TextAt(model, "visibility") == "list") models.Add(Http.TextAt(model, "slug"));
            return models;
        }

        static HttpRequestMessage Signed(HttpRequestMessage request, string token)
        {
            request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + token);
            return request;
        }

        // A token that still lasts a while, renewed when it does not. Null when "stale" turned true.
        static string Token(Func<bool> stale)
        {
            lock (refreshing)
            {
                Account a = Saved();
                if (a == null || a.Refresh == null) throw new Failure("Non hai ancora fatto l'accesso a ChatGPT");
                if (a.Expires > Now() + 300) return a.Access;
                Http.Reply reply = Http.Send("ChatGPT", Form(Accounts + "/oauth/token", "grant_type", "refresh_token", "client_id", a.ClientId,
                    "refresh_token", a.Refresh, "resource", Resource), 20 * 1000, stale);
                if (reply == null) return null;
                if (reply.Fine && Take(a, Http.Read(reply.Body))) return a.Access;
                Http.Note("ChatGPT, rinnovo: " + reply.Status + " " + Regex.Replace(reply.Body, "\"[^\"]{60,}\"", "\"…\""));
                if (reply.Status >= 500 || reply.Status == 429) throw new Failure("ChatGPT ha un problema, riprova fra poco");
                a.Access = a.Refresh = null;
                Keep(a);
                throw new Failure("L'accesso a ChatGPT è scaduto: rifallo dalle Impostazioni");
            }
        }

        static bool Take(Account a, Dictionary<string, object> tokens)
        {
            string access = Http.TextAt(tokens, "access_token"), refresh = Http.TextAt(tokens, "refresh_token");
            if (access == null || refresh == null) return false;
            a.Access = access;
            a.Refresh = refresh;
            a.Expires = Now() + Convert.ToInt64(Http.At(tokens, "expires_in") ?? 3600);
            Keep(a);
            return true;
        }

        // Opens the browser and waits for the user to come back from it. False when "stale" turned true.
        public static bool SignIn(Func<bool> stale)
        {
            Settings settings = Settings.Current;
            if (settings.Host == null)
            {
                settings.Host = "urn:uuid:" + Guid.NewGuid();
                settings.Save();
            }
            Account known = Saved();
            string verifier = Random(), state = Random(), nonce = Random();
            TcpListener door = new TcpListener(IPAddress.Loopback, 0);
            door.Start();
            try
            {
                string back = "http://127.0.0.1:" + ((IPEndPoint)door.LocalEndpoint).Port + "/auth/callback";
                List<string> ask = new List<string> { "response_type", "code", "redirect_uri", back, "scope", "openid profile email offline_access resource.invoke " + PlanScope,
                    "resource", Resource, "state", state, "nonce", nonce, "code_challenge_method", "S256",
                    "code_challenge", Url64(SHA256.Create().ComputeHash(Encoding.ASCII.GetBytes(verifier))), "ext_agent_host_id", settings.Host };
                if (known == null) ask.AddRange(new[] { "client_id", "dynamic_agent_client", "agent_name_hint", Program.Name });
                else
                {
                    ask.AddRange(new[] { "client_id", known.ClientId });
                    if (known.Email != null) ask.AddRange(new[] { "login_hint", known.Email });
                }
                Browse(Accounts + "/authorize?" + Pairs(ask.ToArray()));
                Dictionary<string, string> came = Wait(door, state, stale);
                if (came == null) return false;
                if (!came.ContainsKey("code")) throw new Failure("Accesso a ChatGPT annullato");
                string client;
                if (!came.TryGetValue("client_id", out client)) client = known == null ? null : known.ClientId;
                if (client == null || (known != null && client != known.ClientId)) throw new Failure("Accesso a ChatGPT non riuscito");
                return Exchange(client, came["code"], verifier, back, nonce, stale);
            }
            finally { door.Stop(); }
        }

        static bool Exchange(string client, string code, string verifier, string back, string nonce, Func<bool> stale)
        {
            Http.Reply reply = Http.Send("ChatGPT", Form(Accounts + "/oauth/token", "grant_type", "authorization_code", "client_id", client, "code", code,
                "code_verifier", verifier, "redirect_uri", back, "resource", Resource), 30 * 1000, stale);
            if (reply == null) return false;
            Dictionary<string, object> tokens = Http.Read(reply.Body);
            string id = Http.TextAt(tokens, "id_token");
            if (!reply.Fine || id == null)
            {
                Http.Note("ChatGPT, accesso: " + reply.Status + " " + Regex.Replace(reply.Body, "\"[^\"]{60,}\"", "\"…\""));
                throw new Failure("Accesso a ChatGPT non riuscito");
            }
            Dictionary<string, object> who = Verified(id, client, nonce, stale);
            if (who == null) return false;
            if (Array.IndexOf((Http.TextAt(tokens, "scope") ?? "").Split(' '), PlanScope) < 0)
                throw new Failure("Non hai dato il permesso di usare il tuo piano ChatGPT");
            Account account = new Account { ClientId = client, Subject = Http.TextAt(who, "sub"), Email = Http.TextAt(who, "email") };
            if (!Take(account, tokens)) throw new Failure("Accesso a ChatGPT non riuscito");
            return true;
        }

        // Signed by OpenAI, for this program and for this very attempt. Null when "stale" turned true.
        static Dictionary<string, object> Verified(string token, string client, string nonce, Func<bool> stale)
        {
            Http.Reply reply = Http.Send("ChatGPT", Http.Get(Issuer + "/.well-known/jwks.json"), 20 * 1000, stale);
            if (reply == null) return null;
            try
            {
                string[] parts = token.Split('.');
                object head = Http.Read(Encoding.UTF8.GetString(Bytes(parts[0])));
                Dictionary<string, object> said = Http.Read(Encoding.UTF8.GetString(Bytes(parts[1])));
                bool signed = false;
                foreach (object key in Http.ListAt(Http.Read(reply.Body), "keys"))
                {
                    if (Http.TextAt(key, "kid") != Http.TextAt(head, "kid") || Http.TextAt(key, "kty") != "RSA" || Http.TextAt(head, "alg") != "RS256") continue;
                    using (RSACryptoServiceProvider rsa = new RSACryptoServiceProvider())
                    {
                        rsa.ImportParameters(new RSAParameters { Modulus = Bytes(Http.TextAt(key, "n")), Exponent = Bytes(Http.TextAt(key, "e")) });
                        signed |= rsa.VerifyData(Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]), Bytes(parts[2]), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                    }
                }
                bool forUs = client.Equals(Http.At(said, "aud"));
                foreach (object one in Http.ListAt(said, "aud")) forUs |= client.Equals(one);
                if (signed && forUs && Http.TextAt(said, "iss") == Issuer && Http.TextAt(said, "nonce") == nonce
                    && Convert.ToInt64(Http.At(said, "exp")) > Now() - 60) return said;
            }
            catch (FormatException) { }
            catch (IndexOutOfRangeException) { }
            catch (CryptographicException) { }
            throw new Failure("Accesso a ChatGPT non riuscito: la risposta non è firmata da OpenAI");
        }

        // Tells OpenAI to forget the session, and forgets it here whatever the answer.
        public static void SignOut()
        {
            Account a = Saved();
            if (a == null || a.Refresh == null) return;
            string refresh = a.Refresh;
            a.Access = a.Refresh = null;
            Keep(a);
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    Http.Send("ChatGPT", Form(Accounts + "/oauth/revoke", "token", refresh, "token_type_hint", "refresh_token", "client_id", a.ClientId),
                        20 * 1000, delegate { return false; });
                }
                catch (Failure) { }
            });
        }

        // The page the browser is sent back to. Browsers open connections they do not use and ask for
        // the icon of the site too: only the right address with the right state counts.
        static Dictionary<string, string> Wait(TcpListener door, string state, Func<bool> stale)
        {
            Stopwatch clock = Stopwatch.StartNew();
            while (!stale())
            {
                if (clock.ElapsedMilliseconds > SignInMs) throw new Failure("Accesso a ChatGPT non completato");
                if (!door.Pending()) { Thread.Sleep(50); continue; }
                using (TcpClient caller = door.AcceptTcpClient())
                {
                    try
                    {
                        caller.ReceiveTimeout = caller.SendTimeout = 1000;
                        NetworkStream line = caller.GetStream();
                        Match asked = Regex.Match(FirstLine(line), @"^GET /auth/callback\?(\S+) ");
                        Dictionary<string, string> came = asked.Success ? Split(asked.Groups[1].Value) : new Dictionary<string, string>();
                        string theirs;
                        bool right = came.TryGetValue("state", out theirs) && theirs == state;
                        string say = !right ? "" : came.ContainsKey("code") ? "Fatto. Puoi chiudere questa pagina e tornare a " + Program.Name + "."
                            : "Accesso annullato. Puoi chiudere questa pagina.";
                        byte[] page = Encoding.UTF8.GetBytes("<!doctype html><meta charset=utf-8><title>" + Program.Name + "</title>"
                            + "<body style='font:18px system-ui;color:#18274b;background:#e8f0fe;display:grid;place-items:center;height:100vh;margin:0'><p>" + say);
                        byte[] head = Encoding.ASCII.GetBytes("HTTP/1.1 " + (right ? "200 OK" : "404 Not Found")
                            + "\r\nContent-Type: text/html; charset=utf-8\r\nConnection: close\r\nContent-Length: " + page.Length + "\r\n\r\n");
                        line.Write(head, 0, head.Length);
                        line.Write(page, 0, page.Length);
                        if (right) return came;
                    }
                    catch (System.IO.IOException) { }
                }
            }
            return null;
        }

        static string FirstLine(NetworkStream line)
        {
            StringBuilder read = new StringBuilder();
            byte[] some = new byte[4096];
            while (read.ToString().IndexOf("\r\n\r\n", StringComparison.Ordinal) < 0 && read.Length < 32768)
            {
                int n = line.Read(some, 0, some.Length);
                if (n == 0) break;
                read.Append(Encoding.ASCII.GetString(some, 0, n));
            }
            return read.ToString().Split('\r')[0];
        }

        static Dictionary<string, string> Split(string query)
        {
            Dictionary<string, string> found = new Dictionary<string, string>();
            foreach (string pair in query.Split('&'))
            {
                int at = pair.IndexOf('=');
                if (at > 0) found[pair.Substring(0, at)] = Uri.UnescapeDataString(pair.Substring(at + 1).Replace('+', ' '));
            }
            return found;
        }

        static HttpRequestMessage Form(string address, params string[] pairs)
        {
            HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, address);
            request.Content = new StringContent(Pairs(pairs), new UTF8Encoding(false), "application/x-www-form-urlencoded");
            return request;
        }

        static string Pairs(params string[] pairs)
        {
            StringBuilder all = new StringBuilder();
            for (int i = 0; i < pairs.Length; i += 2)
                all.Append(i == 0 ? "" : "&").Append(pairs[i]).Append('=').Append(Uri.EscapeDataString(pairs[i + 1]));
            return all.ToString();
        }

        static string Random()
        {
            byte[] bytes = new byte[32];
            using (RandomNumberGenerator source = RandomNumberGenerator.Create()) source.GetBytes(bytes);
            return Url64(bytes);
        }

        static string Url64(byte[] bytes) { return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_'); }

        static byte[] Bytes(string url64)
        {
            string s = url64.Replace('-', '+').Replace('_', '/');
            return Convert.FromBase64String(s + new string('=', (4 - s.Length % 4) % 4));
        }

        static long Now() { return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds; }
    }
}
