using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace Highlate
{
    // For the tests: a server on this computer that answers like the AI services and like OpenAI's
    // sign-in, so that nothing is sent out and nothing is paid. "Mode" chooses what goes wrong.
    class FakeServer
    {
        public string Mode = "";
        public readonly List<string> Log = new List<string>();        // method, path and body of each request
        public readonly List<System.Collections.Specialized.NameValueCollection> Heads = new List<System.Collections.Specialized.NameValueCollection>();
        public readonly string Address;
        public string Nonce, Challenge, Client = "oaiapp_prova", Granted = "openid profile email offline_access resource.invoke chatgpt.tokens.use.direct";
        public int Lasts = 3600;
        readonly HttpListener listener = new HttpListener();
        readonly RSACryptoServiceProvider signer = new RSACryptoServiceProvider(2048), other = new RSACryptoServiceProvider(2048);
        int served;

        public FakeServer()
        {
            TcpListener free = new TcpListener(IPAddress.Loopback, 0);
            free.Start();
            Address = "http://127.0.0.1:" + ((IPEndPoint)free.LocalEndpoint).Port;
            free.Stop();
            listener.Prefixes.Add(Address + "/");
            listener.Start();
            Thread t = new Thread(delegate() { while (true) { HttpListenerContext c = listener.GetContext(); ThreadPool.QueueUserWorkItem(delegate { try { Serve(c); } catch (Exception) { } }); } });
            t.IsBackground = true;
            t.Start();
        }

        // All the services answer from here.
        public void Take()
        {
            foreach (Service s in Service.All) if (s.Address != null) s.Address = Address + "/" + s.Id;
            ChatGpt.Issuer = Address;
            ChatGpt.Accounts = Address + "/accounts";
            ChatGpt.Api = Address + "/plan";
        }

        public string Last { get { return Log[Log.Count - 1]; } }

        void Serve(HttpListenerContext c)
        {
            string body = new StreamReader(c.Request.InputStream, Encoding.UTF8).ReadToEnd(), path = c.Request.Url.AbsolutePath;
            lock (Log) { Log.Add(c.Request.HttpMethod + " " + path + " " + body); Heads.Add(c.Request.Headers); }
            if (Mode == "hang") { Thread.Sleep(20000); return; }
            if (Mode == "slow") Thread.Sleep(1200);
            if (Mode == "cut") { c.Response.ContentLength64 = 5000; c.Response.OutputStream.Write(new byte[10], 0, 10); c.Response.OutputStream.Flush(); c.Response.Abort(); return; }
            int status = 200;
            string say = Reply(path, body, c.Request, ref status);
            byte[] bytes = Encoding.UTF8.GetBytes(say);
            c.Response.StatusCode = status;
            c.Response.OutputStream.Write(bytes, 0, bytes.Length);
            c.Response.Close();
        }

        string Reply(string path, string body, HttpListenerRequest request, ref int status)
        {
            served++;
            if (path == "/.well-known/jwks.json")
            {
                RSAParameters k = signer.ExportParameters(false);
                return "{\"keys\":[{\"kty\":\"RSA\",\"kid\":\"altra\",\"n\":\"AQAB\",\"e\":\"AQAB\"},{\"kty\":\"RSA\",\"kid\":\"k1\",\"alg\":\"RS256\",\"n\":\"" + Url64(k.Modulus) + "\",\"e\":\"" + Url64(k.Exponent) + "\"}]}";
            }
            if (path == "/accounts/oauth/revoke") return "";
            if (path == "/accounts/oauth/token")
            {
                if (body.Contains("grant_type=refresh_token"))
                {
                    if (Mode == "revoked") { status = 400; return "{\"error\":\"invalid_grant\"}"; }
                    return "{\"access_token\":\"acc" + served + "\",\"refresh_token\":\"ref" + served + "\",\"expires_in\":3600}";
                }
                string verifier = Part(body, "code_verifier"), made = Url64(SHA256.Create().ComputeHash(Encoding.ASCII.GetBytes(verifier)));
                if (made != Challenge) { status = 400; return "{\"error\":\"invalid_grant\"}"; }
                return "{\"access_token\":\"acc" + served + "\",\"refresh_token\":\"ref" + served + "\",\"expires_in\":" + Lasts + ",\"scope\":\"" + Granted + "\",\"id_token\":\"" + IdToken() + "\"}";
            }
            if (Mode == "badkey") { status = path.StartsWith("/gemini") ? 400 : 401; return path.StartsWith("/gemini") ? "[{\"error\":{\"code\":400,\"message\":\"Please pass a valid API key\"}}]" : "{\"detail\":\"Invalid API Key\"}"; }
            if (path == "/plan/models") return "{\"models\":[{\"slug\":\"gpt-6.2-sol\",\"visibility\":\"list\"},{\"slug\":\"gpt-6.1-terra\",\"visibility\":\"list\"},{\"slug\":\"nascosto\",\"visibility\":\"hide\"}]}";
            if (path == "/claude/models") return "{\"data\":[{\"id\":\"claude-opus-5-6\"},{\"id\":\"claude-sonnet-5-5\"},{\"id\":\"claude-sonnet-5-6\"},{\"id\":\"claude-haiku-5-5\"}]}";
            if (path == "/gemini/models") return "{\"data\":[{\"id\":\"models/gemini-3.8-flash\"},{\"id\":\"models/gemini-helium\"},{\"id\":\"models/gemini-3.8-flash-tts\"},{\"id\":\"models/gemini-live-1\"}]}";
            if (path == "/mistral/models") return "{\"data\":[{\"id\":\"mistral-large-latest\"},{\"id\":\"mistral-5-flash\"},{\"id\":\"mistral-5-nano\"},{\"id\":\"mistral-embed\"},{\"id\":\"mistral-small-latest\"}]}";
            if (path == "/lmstudio/models" && Mode == "empty") return "{\"data\":[{\"id\":\"text-embedding-nomic\"}]}";
            if (path.EndsWith("/models")) return "{\"data\":[{\"id\":\"gpt-6-luna\"},{\"id\":\"gpt-5.6-terra\"},{\"id\":\"gpt-6.1-terra\"},{\"id\":\"gpt-6.2-sol\"},{\"id\":\"gpt-image-2.6-flare\"},{\"id\":\"text-embedding-4\"}]}";
            if (Mode == "credit") { status = 429; return "{\"error\":{\"code\":\"insufficient_quota\",\"message\":\"You exceeded your current quota\"}}"; }
            if (Mode == "limit") { status = 429; return "{\"error\":{\"message\":\"Too many requests\"}}"; }
            if (Mode == "nomodel") { status = 404; return "{\"error\":{\"message\":\"model not found\"}}"; }
            if (Mode == "down") { status = 503; return "<html>no</html>"; }
            if (Mode == "error200") return "{\"error\":{\"code\":402,\"message\":\"Insufficient credits\"}}";
            if (Mode == "onemodel" && !body.Contains("-sol")) { status = 404; return "{\"error\":{\"message\":\"model not found\"}}"; }
            if (path == "/plan/responses")
            {
                if (Mode == "planlimit") return "event: response.failed\ndata: {\"type\":\"response.failed\",\"response\":{\"error\":{\"code\":\"subscription_sharing_usage_limit_exceeded\"}}}\n\n";
                if (Mode == "planbroken") return "data: {\"type\":\"response.output_text.delta\",\"delta\":\"Piove\"}\n\n";
                return "event: response.created\ndata: {\"type\":\"response.created\"}\n\ndata: {\"type\":\"response.output_text.delta\",\"delta\":\"Piove a \"}\n\ndata: {\"type\":\"response.output_text.delta\",\"delta\":\"catinelle, perché sì.\"}\n\ndata: {\"type\":\"response.completed\",\"response\":{}}\n\n";
            }
            if (path == "/claude/messages")
            {
                if (Mode == "refusal") return "{\"stop_reason\":\"refusal\",\"content\":[]}";
                if (Mode == "noeffort" && body.Contains("effort")) { status = 400; return "{\"error\":{\"message\":\"This model does not support the effort parameter.\"}}"; }
                return "{\"stop_reason\":\"end_turn\",\"content\":[{\"type\":\"thinking\",\"thinking\":\"\"},{\"type\":\"text\",\"text\":\"Piove a catinelle.\"}]}";
            }
            if (Mode == "noeffort" && body.Contains("reasoning_effort")) { status = 400; return "{\"error\":{\"message\":\"Unsupported parameter: 'reasoning_effort'\"}}"; }
            string said = "\"Piove a catinelle.\"";
            if (path.StartsWith("/mistral")) said = "[{\"type\":\"thinking\",\"thinking\":[{\"type\":\"text\",\"text\":\"boh\"}]},{\"type\":\"text\",\"text\":\"Piove a catinelle.\"}]";
            if (path.StartsWith("/ollama")) said = "\"<think>\\nIt is an idiom.\\n</think>\\n\\nPiove a catinelle.\"";
            if (Mode == "talk") said = "\"Qui **cats and dogs** vuol dire `tantissimo`.\"";
            return "{\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":" + said + "}}]}";
        }

        string IdToken()
        {
            string head = Url64(Encoding.UTF8.GetBytes("{\"alg\":\"RS256\",\"kid\":\"k1\"}"));
            long now = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds;
            string aud = Mode == "otheraud" ? "un-altro" : Client, nonce = Mode == "othernonce" ? "vecchio" : Nonce;
            string said = Url64(Encoding.UTF8.GetBytes("{\"iss\":\"" + Address + "\",\"aud\":\"" + aud + "\",\"sub\":\"u1\",\"email\":\"prova@example.com\",\"nonce\":\"" + nonce + "\",\"exp\":" + (now + (Mode == "expired" ? -900 : 900)) + "}"));
            RSACryptoServiceProvider with = Mode == "forged" ? other : signer;
            return head + "." + said + "." + Url64(with.SignData(Encoding.ASCII.GetBytes(head + "." + said), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
        }

        // What a browser does after the user has agreed: noise first, then the way back.
        public Action<string> Browser(string how, Action<Dictionary<string, string>> look)
        {
            return delegate(string address)
            {
                Dictionary<string, string> asked = new Dictionary<string, string>();
                foreach (string pair in address.Substring(address.IndexOf('?') + 1).Split('&')) asked[pair.Split('=')[0]] = Uri.UnescapeDataString(pair.Split('=')[1]);
                if (look != null) look(asked);
                Nonce = asked["nonce"];
                Challenge = asked["code_challenge"];
                ThreadPool.QueueUserWorkItem(delegate
                {
                    Uri back = new Uri(asked["redirect_uri"]);
                    TcpClient idle = new TcpClient("127.0.0.1", back.Port);           // a connection opened and not used
                    try { new WebClient().DownloadString("http://127.0.0.1:" + back.Port + "/favicon.ico"); } catch (WebException) { }
                    try { new WebClient().DownloadString(back + "?code=rubato&state=falso"); } catch (WebException) { }
                    string query = how == "no" ? "?error=access_denied&state=" + asked["state"] : "?code=c1&scope=openid+email&state=" + asked["state"] + "&client_id=" + Client;
                    try { new WebClient().DownloadString(back + query); } catch (WebException) { }
                    idle.Close();
                });
            };
        }

        static string Part(string form, string name)
        {
            foreach (string pair in form.Split('&')) if (pair.StartsWith(name + "=")) return Uri.UnescapeDataString(pair.Substring(name.Length + 1));
            return "";
        }

        static string Url64(byte[] b) { return Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_'); }
    }
}
