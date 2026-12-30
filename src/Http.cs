using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Highlate
{
    // Requests to an AI, with what they have in common: they stop when the user moves on, and a refusal
    // becomes a few words that say what to do about it.
    static class Http
    {
        public class Reply
        {
            public int Status;
            public string Body;
            public bool Fine { get { return Status >= 200 && Status < 300; } }
        }

        static readonly HttpClient client = NewClient();

        static HttpClient NewClient()
        {
            ServicePointManager.SecurityProtocol = 0;   // the versions of TLS that Windows trusts today
            HttpClient made = new HttpClient();
            made.Timeout = Timeout.InfiniteTimeSpan;    // each request has its own
            made.DefaultRequestHeaders.Add("User-Agent", Program.Name);
            return made;
        }

        // Null when "stale" turned true first.
        public static Reply Send(string name, HttpRequestMessage request, int patienceMs, Func<bool> stale)
        {
            using (request)
            using (CancellationTokenSource stop = new CancellationTokenSource())
            {
                Task<Reply> going = Whole(request, stop.Token);
                Stopwatch clock = Stopwatch.StartNew();
                while (!going.IsCompleted)
                {
                    bool late = clock.ElapsedMilliseconds > patienceMs;
                    if (late || stale())
                    {
                        stop.Cancel();
                        going.ContinueWith(delegate(Task<Reply> t) { Exception seen = t.Exception; });
                        if (late) throw new Ai.Failure(name + " non risponde");
                        return null;
                    }
                    Selection.Pause(15);
                }
                try { return going.GetAwaiter().GetResult(); }
                catch (HttpRequestException) { throw new Ai.Failure(name + " non è raggiungibile"); }
                catch (IOException) { throw new Ai.Failure(name + " ha interrotto la risposta"); }
                catch (OperationCanceledException) { throw new Ai.Failure(name + " non risponde"); }
            }
        }

        static async Task<Reply> Whole(HttpRequestMessage request, CancellationToken stop)
        {
            using (HttpResponseMessage answer = await client.SendAsync(request, stop).ConfigureAwait(false))
            {
                byte[] bytes = await answer.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                return new Reply { Status = (int)answer.StatusCode, Body = Encoding.UTF8.GetString(bytes) };
            }
        }

        public static HttpRequestMessage Get(string address) { return new HttpRequestMessage(HttpMethod.Get, address); }

        public static HttpRequestMessage Post(string address, object body)
        {
            HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, address);
            request.Content = new StringContent(Write(body), new UTF8Encoding(false), "application/json");
            return request;
        }

        public static string Write(object value) { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(value); }

        // Null when it is not JSON, or not an object.
        public static Dictionary<string, object> Read(string json)
        {
            try { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 200 }.DeserializeObject(json) as Dictionary<string, object>; }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
        }

        // A value inside others: At(reply, "choices", 0, "message", "content"). Null when it is not there.
        public static object At(object value, params object[] path)
        {
            foreach (object step in path)
            {
                Dictionary<string, object> named = value as Dictionary<string, object>;
                IList listed = value as IList;
                object next = null;
                if (step is int) { if (listed != null && (int)step < listed.Count) next = listed[(int)step]; }
                else if (named != null) named.TryGetValue((string)step, out next);
                if (next == null) return null;
                value = next;
            }
            return value;
        }

        public static string TextAt(object value, params object[] path) { return At(value, path) as string; }

        public static IEnumerable<object> ListAt(object value, params object[] path)
        {
            IList listed = At(value, path) as IList;
            if (listed != null) foreach (object item in listed) yield return item;
        }

        // What went wrong, in words for the popup. The whole answer goes in a file of the data folder,
        // for whoever wants to know more.
        public static Ai.Failure Refused(Service service, Reply reply)
        {
            Note(service.Name + " " + reply.Status + " " + reply.Body);
            string name = service.Name, said = reply.Body ?? "";
            if (reply.Status == 402 || Says(said, @"insufficient_quota|credit|billing|balance")) return new Ai.Failure("Il credito di " + name + " è finito");
            if (reply.Status == 401 || (reply.Status < 500 && Says(said, @"api.?key"))) return new Ai.Failure("La chiave di " + name + " non è valida");
            if (reply.Status == 429) return new Ai.Failure("Limiti di " + name + " raggiunti");
            if (reply.Status == 404 || Says(said, @"model.{0,60}(not found|not exist|not loaded|unknown)|no models? loaded|failed to load")) return new Ai.Failure(name + " non riesce a usare il modello scelto");
            if (reply.Status == 403) return new Ai.Failure(name + " ha rifiutato la richiesta");
            if (reply.Status >= 500) return new Ai.Failure(name + " ha un problema, riprova fra poco");
            return new Ai.Failure(name + " non ha risposto");
        }

        public static void Note(string said)
        {
            try
            {
                Directory.CreateDirectory(Program.Data);
                File.WriteAllText(Path.Combine(Program.Data, "last-error.txt"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + said.Substring(0, Math.Min(said.Length, 4000)), Encoding.UTF8);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        static bool Says(string said, string pattern) { return Regex.IsMatch(said, pattern, RegexOptions.IgnoreCase | RegexOptions.Singleline); }
    }
}
