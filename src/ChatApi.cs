using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;

namespace Highlate
{
    // The "chat completions" of OpenAI, which most services speak: OpenAI, Gemini, Mistral, OpenRouter,
    // and Ollama and LM Studio on this computer.
    class ChatApi : Ai
    {
        // Listed next to the others, but not for a text.
        static readonly Regex NotForText = new Regex(@"embed|rerank|moderation|tts|speech|whisper|transcri|audio|voxtral|realtime|live|image|banana|omni|video|veo|imagen|sora|ocr|:batch$|codex",
            RegexOptions.IgnoreCase);

        readonly string key;

        public ChatApi(Service service, string key) : base(service) { this.key = key; }

        bool Local { get { return Service.Access == Access.Local; } }

        protected override string Ask(string task, string text, Func<bool> stale)
        {
            Dictionary<string, object> body = new Dictionary<string, object>();
            body["model"] = Model;
            body["messages"] = new object[] { Message("system", task), Message("user", text) };
            if (Service.Effort) body["reasoning_effort"] = "low";
            // A local model may have to be loaded first, and that can take minutes.
            int patience = (Local ? 240 : 60) * 1000;
            Http.Reply reply = Http.Send(Name, Signed(Http.Post(Service.Address + "/chat/completions", body)), patience, stale);
            if (reply != null && reply.Status == 400 && body.Remove("reasoning_effort") && reply.Body.Contains("reasoning"))   // not every model has it
                reply = Http.Send(Name, Signed(Http.Post(Service.Address + "/chat/completions", body)), patience, stale);
            if (reply == null) return null;
            object said = Http.Read(reply.Body), content = Http.At(said, "choices", 0, "message", "content");
            if (!reply.Fine || content == null) throw Http.Refused(Service, reply);   // OpenRouter reports some errors in a fine reply
            return content as string ?? Joined(content);
        }

        static Dictionary<string, object> Message(string role, string text)
        {
            return new Dictionary<string, object> { { "role", role }, { "content", text } };
        }

        // Models that think answer in pieces: only the text ones are the answer.
        static string Joined(object pieces)
        {
            StringBuilder text = new StringBuilder();
            foreach (object piece in Http.ListAt(pieces))
                if (Http.TextAt(piece, "type") == "text") text.Append(Http.TextAt(piece, "text"));
            return text.ToString();
        }

        public override List<string> Models(Func<bool> stale)
        {
            Http.Reply reply = Http.Send(Name, Signed(Http.Get(Service.Address + "/models")), Local ? 3000 : 20 * 1000, stale);
            if (reply == null) return null;
            if (!reply.Fine) throw Http.Refused(Service, reply);
            List<string> models = new List<string>();
            foreach (object model in Http.ListAt(Http.Read(reply.Body), "data"))
            {
                string id = Http.TextAt(model, "id") ?? "";
                if (id.StartsWith("models/")) id = id.Substring(7);   // Gemini
                if (id.Length > 0 && !NotForText.IsMatch(id) && !models.Contains(id)) models.Add(id);
            }
            if (!Local) models.Sort(StringComparer.OrdinalIgnoreCase);
            return models;
        }

        HttpRequestMessage Signed(HttpRequestMessage request)
        {
            if (!string.IsNullOrEmpty(key)) request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + key);
            return request;
        }
    }

    // Claude with a key of its Console. By plain HTTP like the others: this program is one file built
    // with the compiler of Windows, without packages.
    class ClaudeApi : Ai
    {
        readonly string key;

        public ClaudeApi(Service service, string key) : base(service) { this.key = key; }

        protected override string Ask(string task, string text, Func<bool> stale)
        {
            Dictionary<string, object> body = new Dictionary<string, object>();
            body["model"] = Model;
            body["max_tokens"] = 16000;
            body["system"] = task;
            body["messages"] = new object[] { new Dictionary<string, object> { { "role", "user" }, { "content", text } } };
            body["output_config"] = new Dictionary<string, object> { { "effort", "low" } };
            Http.Reply reply = Http.Send(Name, Signed(Http.Post(Service.Address + "/messages", body)), 60 * 1000, stale);
            if (reply != null && reply.Status == 400 && body.Remove("output_config") && reply.Body.Contains("effort"))   // the older models do not have it
                reply = Http.Send(Name, Signed(Http.Post(Service.Address + "/messages", body)), 60 * 1000, stale);
            if (reply == null) return null;
            if (!reply.Fine) throw Http.Refused(Service, reply);
            object said = Http.Read(reply.Body);
            if (Http.TextAt(said, "stop_reason") == "refusal") throw new Failure(Name + " ha preferito non rispondere");
            StringBuilder answer = new StringBuilder();
            foreach (object block in Http.ListAt(said, "content"))
                if (Http.TextAt(block, "type") == "text") answer.Append(Http.TextAt(block, "text"));
            return answer.ToString();
        }

        public override List<string> Models(Func<bool> stale)
        {
            Http.Reply reply = Http.Send(Name, Signed(Http.Get(Service.Address + "/models?limit=100")), 20 * 1000, stale);
            if (reply == null) return null;
            if (!reply.Fine) throw Http.Refused(Service, reply);
            List<string> models = new List<string>();
            foreach (object model in Http.ListAt(Http.Read(reply.Body), "data")) models.Add(Http.TextAt(model, "id"));
            return models;
        }

        HttpRequestMessage Signed(HttpRequestMessage request)
        {
            request.Headers.TryAddWithoutValidation("x-api-key", key);
            request.Headers.Add("anthropic-version", "2026-10-21");
            return request;
        }
    }
}
