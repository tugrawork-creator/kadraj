using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Kadraj.Assistant;
using Kadraj.Models;

namespace Kadraj.App
{
    /// <summary>
    /// OpenAI, the sign-in with ChatGPT and Anthropic for tests, all in one small server on this computer: it answers what the
    /// test has written down for it, in the way that the real ones do, and complains about questions they would not accept.
    /// </summary>
    sealed class FakeMinds : IDisposable
    {
        /// <summary>One thing that the model does: it says something, wants tools, or something goes wrong.</summary>
        public sealed class Turn
        {
            public string Words = "";
            /// <summary>Tool and its fields as JSON, one after the other</summary>
            public string[] Tools = new string[0];
            /// <summary>Not 0: refused at once with this number and code; Words is what they say about it.</summary>
            public int Status;
            public string Code = "";
            /// <summary>For a refusal: its type if that is another word than the code, the word that Anthropic puts deeper, and more lines for the head of the answer.</summary>
            public string Type, Detail, Heads = "";
            /// <summary>Only Claude: another model has to go on, because the first one was stopped for this reason. If that one had wanted tools already, they are void.</summary>
            public string Stopped;
            public string[] Void = new string[0];
            /// <summary>Only Claude: a paragraph without a single letter comes first.</summary>
            public bool IsBlank;
            /// <summary>The connection ends in the middle of the answer.</summary>
            public bool IsBroken;
            /// <summary>The model does not want to. / The answer is too long.</summary>
            public bool IsRefused, IsCut;
            /// <summary>It waits for this before the last word.</summary>
            public ManualResetEvent Until;
        }

        public sealed class Asked
        {
            public string Method, Path, Body;
            /// <summary>When it came in (100 ns units)</summary>
            public readonly long At = Kadraj.Capture.RecordingClock.Now;
            public Dictionary<string, string> Heads = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, object> Json { get { return Models.Json.Parse(Body) as Dictionary<string, object>; } }
            public string Head(string name)
            {
                string value;
                return Heads.TryGetValue(name, out value) ? value : "";
            }
        }

        // Made up. None of these is a key.
        public const string OpenAiKey = "sk-proj-example-0000", ClaudeKey = "sk-ant-example-0000", Client = "app_kadraj_example";

        readonly TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
        readonly RSACryptoServiceProvider rsa = new RSACryptoServiceProvider(2048);
        readonly List<Asked> asked = new List<Asked>();
        readonly Queue<Turn> turns = new Queue<Turn>();
        readonly List<string> complaints = new List<string>();
        List<object> lastHistory;
        int calls, passes;
        string refresh = "", proof = "";

        /// <summary>For what is wrong with a sign-in: the word that the answer must bear, who it is for, and who has signed in.</summary>
        public string Nonce = "", Audience = Client, Account = "user-example-1", Scope = "openid profile email offline_access resource.invoke chatgpt.tokens.use.direct";
        public bool IsEligible = true, IsSignedOut;
        /// <summary>How long a pass is good for (seconds)</summary>
        public int PassFor = 3600;
        /// <summary>What the last sign-in has asked for</summary>
        public Dictionary<string, string> SignedInWith = new Dictionary<string, string>();
        /// <summary>The sign-ins that were ended, and how that is answered</summary>
        public readonly List<string> Revoked = new List<string>();
        public int RevokeStatus = 200;
        /// <summary>In the middle of a sign-in: OpenAI has given everything, but Kadraj has not looked at it yet.</summary>
        public Action Between;

        public FakeMinds()
        {
            rsa.PersistKeyInCsp = false;
            listener.Start();
            listener.BeginAcceptTcpClient(Accept, null);
        }

        public string Address { get { return "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port; } }

        public void Dispose()
        {
            listener.Stop();
            rsa.Dispose();
        }

        /// <summary>What the model does next. The old plan and everything that was asked is forgotten.</summary>
        public void Plan(params Turn[] next)
        {
            lock (asked)
            {
                turns.Clear();
                asked.Clear();
                complaints.Clear();
                foreach (Turn t in next) turns.Enqueue(t);
            }
        }

        /// <summary>Another conversation: what comes next need not go on where the last one ended.</summary>
        public void Forget()
        {
            lock (asked) lastHistory = null;
        }

        public List<Asked> All { get { lock (asked) return new List<Asked>(asked); } }
        public List<Asked> Questions { get { return All.FindAll(a => a.Path == "/v1/responses" || a.Path == "/v1/messages"); } }
        public int Left { get { lock (asked) return turns.Count; } }
        public string Complaints { get { lock (asked) return string.Join("; ", complaints); } }

        void Complain(string about)
        {
            lock (asked) complaints.Add(about);
        }

        // ------------------------------------------------------------------ The network

        void Accept(IAsyncResult result)
        {
            TcpClient client;
            try
            {
                client = listener.EndAcceptTcpClient(result);
                listener.BeginAcceptTcpClient(Accept, null);
            }
            catch (ObjectDisposedException) { return; }
            catch (SocketException) { return; }
            using (client)
            {
                try
                {
                    using (NetworkStream s = client.GetStream())
                    {
                        Asked a = Read(s);
                        if (a == null) return;
                        lock (asked) asked.Add(a);
                        Answer(s, a);
                    }
                }
                catch (IOException) { }                 // whoever asked has gone
                catch (ObjectDisposedException) { }
            }
        }

        static Asked Read(Stream s)
        {
            List<byte> head = new List<byte>();
            while (head.Count < 4 || head[head.Count - 1] != 10 || head[head.Count - 2] != 13 || head[head.Count - 3] != 10)
            {
                int b = s.ReadByte();
                if (b < 0) return null;
                head.Add((byte)b);
            }
            string[] lines = Encoding.ASCII.GetString(head.ToArray()).Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries), first = lines[0].Split(' ');
            Asked a = new Asked { Method = first[0], Path = first[1] };
            foreach (string line in lines.Skip(1)) a.Heads[line.Substring(0, line.IndexOf(':'))] = line.Substring(line.IndexOf(':') + 1).Trim();
            int length;
            int.TryParse(a.Head("content-length"), out length);
            byte[] body = new byte[length];
            for (int done = 0, n; done < length; done += n) if ((n = s.Read(body, done, length - done)) == 0) return null;
            a.Body = Encoding.UTF8.GetString(body);
            return a;
        }

        static void Send(Stream s, int status, string json, string more = "")
        {
            byte[] body = Encoding.UTF8.GetBytes(json), head = Encoding.ASCII.GetBytes("HTTP/1.1 " + status + " X\r\nContent-Type: application/json\r\n" + more
                + "Content-Length: " + body.Length + "\r\nConnection: close\r\n\r\n");
            s.Write(head, 0, head.Length);
            s.Write(body, 0, body.Length);
        }

        static Dictionary<string, object> Object(params object[] namesAndValues)
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            for (int i = 0; i < namesAndValues.Length; i += 2) d[(string)namesAndValues[i]] = namesAndValues[i + 1];
            return d;
        }

        static string Of(object json)
        {
            return Models.Json.Write(json, false);
        }

        static string Plain(byte[] b)
        {
            return Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        void Answer(Stream s, Asked a)
        {
            string pass = a.Head("authorization").Replace("Bearer ", "");
            switch (a.Path.Split('?')[0])
            {
                case "/v1/models":
                    if (a.Head("x-api-key").Length > 0)
                    {
                        if (a.Head("x-api-key") == ClaudeKey) Send(s, 200, "{\"data\":[{\"id\":\"claude-opus-5-6\"}]}");
                        else Send(s, 401, Of(Object("type", "error", "error", Object("type", "authentication_error", "message", "invalid x-api-key"))));
                    }
                    else if (pass.StartsWith("pass-", StringComparison.Ordinal))
                    {
                        if (!IsGood(s, pass)) return;
                        Send(s, 200, "{\"models\":[{\"slug\":\"gpt-6.2-sol\",\"display_name\":\"GPT-6.2 Sol\",\"visibility\":\"list\"},{\"slug\":\"gpt-6-luna\",\"display_name\":\"GPT-6 Luna\",\"visibility\":\"list\"},"
                            + "{\"slug\":\"hidden\",\"display_name\":\"Hidden\",\"visibility\":\"hide\"}]}");
                    }
                    else if (pass == OpenAiKey) Send(s, 200, "{\"object\":\"list\",\"data\":[{\"id\":\"gpt-6.2-sol\"}]}");
                    else Send(s, 401, Of(Object("error", Object("type", "invalid_request_error", "code", "invalid_api_key", "message", "Incorrect API key provided"))));
                    return;
                case "/v1/responses":
                    if (pass.StartsWith("pass-", StringComparison.Ordinal))
                    {
                        if (!IsGood(s, pass)) return;
                    }
                    else if (pass != OpenAiKey) Complain("yanlış anahtar");
                    Think(s, a, false);
                    return;
                case "/v1/messages":
                    if (a.Head("x-api-key") != ClaudeKey) Complain("yanlış anahtar");
                    if (a.Head("anthropic-version") != "2026-10-21") Complain("sürüm başlığı " + a.Head("anthropic-version"));
                    Think(s, a, true);
                    return;
                case "/api/accounts/oauth/token":
                    Sign(s, Fields(a.Body));
                    return;
                case "/api/accounts/oauth/revoke":
                    lock (asked) Revoked.Add(Fields(a.Body)["token"]);
                    if (Fields(a.Body)["client_id"] != Client) Complain("yanlış istemci");
                    if (RevokeStatus == 200) Send(s, 200, "");
                    else Send(s, RevokeStatus, "{}");
                    return;
                case "/.well-known/jwks.json":
                    if (Between != null) Between();
                    RSAParameters key = rsa.ExportParameters(false);
                    Send(s, 200, Of(Object("keys", new List<object> { Object("kty", "RSA", "kid", "example", "alg", "RS256", "n", Plain(key.Modulus), "e", Plain(key.Exponent)) })));
                    return;
                default:
                    Send(s, 200, "{}");
                    return;
            }
        }

        // ------------------------------------------------------------------ Signing in

        internal static Dictionary<string, string> Fields(string query)
        {
            return query.Split('&').Where(p => p.Contains("=")).ToDictionary(p => Uri.UnescapeDataString(p.Substring(0, p.IndexOf('='))), p => Uri.UnescapeDataString(p.Substring(p.IndexOf('=') + 1).Replace('+', ' ')));
        }

        bool IsGood(Stream s, string pass)
        {
            if (!IsEligible)
            {
                Send(s, 403, Of(Object("error", Object("code", "subscription_sharing_user_not_eligible", "message", "This account is not eligible."))));
                return false;
            }
            if (pass == "pass-" + passes) return true;
            Send(s, 401, Of(Object("error", Object("code", "token_expired", "message", "This token is not valid any more."))));
            return false;
        }

        /// <summary>What the browser of the user does with the page that Kadraj has opened: they agree, and are sent back.</summary>
        /// <returns>The number that Kadraj answers the browser with</returns>
        public int Agree(string page, bool isYes = true, string state = null)
        {
            Dictionary<string, string> q = Fields(new Uri(page).Query.TrimStart('?'));
            if (q["code_challenge_method"] != "S256" || q["response_type"] != "code" || q["resource"] != "https://api.openai.com/v1" || !q["scope"].Contains("chatgpt.tokens.use.direct")) Complain("giriş sorusu eksik");
            SignedInWith = q;
            if (Nonce != "wrong") Nonce = q["nonce"];
            proof = q["code_challenge"];
            string back = q["redirect_uri"] + "?state=" + Uri.EscapeDataString(state ?? q["state"]) + (isYes ? "&code=code-1" : "&error=access_denied")
                + (q["client_id"] == "dynamic_agent_client" ? "&client_id=" + Client : "");
            HttpWebRequest r = (HttpWebRequest)WebRequest.Create(back);
            r.Timeout = 5000;
            try
            {
                using (HttpWebResponse answer = (HttpWebResponse)r.GetResponse()) return (int)answer.StatusCode;
            }
            catch (WebException e)
            {
                HttpWebResponse answer = e.Response as HttpWebResponse;
                if (answer == null) return 0;
                using (answer) return (int)answer.StatusCode;
            }
        }

        void Sign(Stream s, Dictionary<string, string> f)
        {
            if (f["client_id"] != Client) Complain("yanlış istemci " + f["client_id"]);
            bool isNew = f["grant_type"] == "authorization_code";
            if (isNew)
            {
                string hash;
                using (SHA256 sha = SHA256.Create()) hash = Plain(sha.ComputeHash(Encoding.ASCII.GetBytes(f["code_verifier"])));
                if (hash != proof || f["code"] != "code-1") Complain("PKCE tutmuyor");
            }
            else if (IsSignedOut || f["refresh_token"] != refresh)
            {
                Send(s, 400, Of(Object("error", "invalid_grant", "error_description", "The refresh token is not valid any more.")));
                return;
            }
            passes++;
            refresh = "refresh-" + passes;
            double now = Math.Floor((DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds);
            string head = Plain(Encoding.UTF8.GetBytes("{\"alg\":\"RS256\",\"kid\":\"example\"}")), who = Plain(Encoding.UTF8.GetBytes(Of(Object("iss", "https://auth.openai.com", "aud", Audience,
                "sub", Account, "email", "ornek@example.com", "nonce", Nonce, "exp", now + 3600, "iat", now))));
            string sign = Plain(rsa.SignData(Encoding.ASCII.GetBytes(head + "." + who), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
            Dictionary<string, object> given = Object("access_token", "pass-" + passes, "refresh_token", refresh, "expires_in", (double)PassFor, "scope", Scope, "token_type", "Bearer");
            if (isNew) given["id_token"] = head + "." + who + "." + sign;
            Send(s, 200, Of(given));
        }

        // ------------------------------------------------------------------ Thinking

        /// <summary>The real ones only accept a conversation that goes on where it was: nothing of it may change afterwards.</summary>
        void CheckHistory(Asked a, bool isClaude)
        {
            Dictionary<string, object> q = a.Json;
            List<object> now = Question.List(q, isClaude ? "messages" : "input");
            lock (asked)
            {
                if (lastHistory != null && now.Count >= lastHistory.Count)
                    for (int i = 0; i < lastHistory.Count; i++) if (Of(lastHistory[i]) != Of(now[i])) complaints.Add("eski mesaj değişmiş: " + i);
                lastHistory = now;
            }
            HashSet<string> open = new HashSet<string>();
            if (isClaude)
                foreach (Dictionary<string, object> m in now)
                {
                    List<object> content = m["content"] as List<object>;
                    if (content == null) continue;
                    int last = content.FindLastIndex(b => Question.Word((Dictionary<string, object>)b, "type") == "fallback");
                    if (content.Take(Math.Max(0, last)).Any(b => Question.Word((Dictionary<string, object>)b, "type") != "text")) Complain("yarıda bırakılanın araçları ya da düşünceleri geri gönderilmiş");
                    if (content.Count == 0) Complain("boş mesaj");
                    foreach (Dictionary<string, object> b in content)
                    {
                        if (Question.Word(b, "type") == "text" && Question.Word(b, "text") == "") Complain("boş paragraf geri gönderilmiş");
                        if (Question.Word(b, "type") == "tool_use") open.Add(Question.Word(b, "id"));
                        if (Question.Word(b, "type") == "tool_result" && !open.Remove(Question.Word(b, "tool_use_id"))) Complain("sorulmamış bir araca yanıt");
                    }
                    if (Question.Word(m, "role") == "user" && open.Count > 0) Complain("yanıtsız araç");
                }
            else
            {
                foreach (Dictionary<string, object> item in now)
                {
                    if (Question.Word(item, "type") == "function_call") open.Add(Question.Word(item, "call_id"));
                    if (Question.Word(item, "type") == "function_call_output" && !open.Remove(Question.Word(item, "call_id"))) Complain("sorulmamış bir araca yanıt");
                    if (item.ContainsKey("created_by")) Complain("created_by geri gönderilmiş");
                }
                if (q.ContainsKey("max_output_tokens") == a.Head("authorization").StartsWith("Bearer pass-", StringComparison.Ordinal)) Complain("yanıtın sınırı yalnızca anahtarla söylenir");
                object store;
                if (!q.TryGetValue("store", out store) || !false.Equals(store)) Complain("store kapalı değil");
            }
            if (open.Count > 0) Complain("yanıtsız araç");
        }

        void Think(Stream s, Asked a, bool isClaude)
        {
            CheckHistory(a, isClaude);
            Turn t;
            lock (asked) t = turns.Count > 0 ? turns.Dequeue() : null;
            if (t == null)
            {
                Complain("beklenmeyen soru");
                t = new Turn { Words = "?" };
            }
            if (t.Status != 0)
            {
                Dictionary<string, object> error = Object("type", t.Type ?? t.Code, "message", t.Words.Length > 0 ? t.Words : "Made up: " + (t.Detail ?? t.Code));
                if (!isClaude) error["code"] = t.Code;
                else if (t.Detail != null) error["details"] = Object("error_code", t.Detail);
                Send(s, t.Status, Of(isClaude ? Object("type", "error", "error", error) : Object("error", error)), t.Heads.Length > 0 ? t.Heads : t.Status == 429 && t.Detail == null ? "retry-after: 1\r\n" : "");
                return;
            }
            byte[] head = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nConnection: close\r\n\r\n");
            s.Write(head, 0, head.Length);
            if (isClaude) Claude(s, t);
            else OpenAi(s, t);
        }

        static void Event(Stream s, Dictionary<string, object> e)
        {
            byte[] b = Encoding.UTF8.GetBytes("event: " + e["type"] + "\r\ndata: " + Of(e) + "\r\n\r\n");
            s.Write(b, 0, b.Length);
            s.Flush();
        }

        static IEnumerable<string> Pieces(string text)
        {
            for (int i = 0; i < text.Length; i += 7) yield return text.Substring(i, Math.Min(7, text.Length - i));
        }

        void OpenAi(Stream s, Turn t)
        {
            double index = 0;
            Event(s, Object("type", "response.created", "response", Object("id", "resp_1")));
            Event(s, Object("type", "response.output_item.done", "output_index", index++, "item", Object("type", "reasoning", "id", "rs_" + calls, "summary", new List<object>(), "encrypted_content", "secret" + calls)));
            if (t.Words.Length > 0)
            {
                foreach (string piece in Pieces(t.Words)) Event(s, Object("type", "response.output_text.delta", "output_index", index, "delta", piece));
                if (t.Until != null) t.Until.WaitOne(30000);
                if (t.IsBroken) return;
                Event(s, Object("type", "response.output_item.done", "output_index", index++, "item", Object("type", "message", "id", "msg_" + calls, "role", "assistant", "status", "completed", "created_by", "someone",
                    "content", new List<object> { Object("type", "output_text", "text", t.Words, "annotations", new List<object>()) })));
            }
            if (t.IsBroken) return;
            for (int i = 0; i + 1 < t.Tools.Length; i += 2)
            {
                calls++;
                Event(s, Object("type", "response.output_item.done", "output_index", index++, "item", Object("type", "function_call", "id", "fc_" + calls, "call_id", "call_" + calls, "name", t.Tools[i], "namespace", "kadraj",
                    "arguments", t.Tools[i + 1], "status", "completed")));
            }
            Dictionary<string, object> usage = Object("input_tokens", 20000.0, "input_tokens_details", Object("cached_tokens", 15000.0), "output_tokens", 1000.0);
            if (t.IsCut || t.IsRefused) Event(s, Object("type", "response.incomplete", "response", Object("incomplete_details", Object("reason", t.IsCut ? "max_output_tokens" : "content_filter"), "usage", usage)));
            else Event(s, Object("type", "response.completed", "response", Object("usage", usage)));
        }

        void Claude(Stream s, Turn t)
        {
            double index = 0;
            Dictionary<string, object> usage = Object("output_tokens", 1000.0);
            Event(s, Object("type", "message_start", "message", Object("usage", Object("input_tokens", 5000.0, "cache_read_input_tokens", 15000.0, "cache_creation_input_tokens", 0.0, "output_tokens", 1.0))));
            if (t.Stopped != null)
            {
                bool isLate = t.Void.Length > 0;
                if (isLate)
                {
                    Event(s, Object("type", "content_block_start", "index", index, "content_block", Object("type", "thinking", "thinking", "", "signature", "void")));
                    Event(s, Object("type", "content_block_stop", "index", index++));
                }
                for (int i = 0; i + 1 < t.Void.Length; i += 2)
                {
                    calls++;
                    Event(s, Object("type", "content_block_start", "index", index, "content_block", Object("type", "tool_use", "id", "toolu_" + calls, "name", t.Void[i], "input", new Dictionary<string, object>())));
                    Event(s, Object("type", "content_block_delta", "index", index, "delta", Object("type", "input_json_delta", "partial_json", t.Void[i + 1])));
                    Event(s, Object("type", "content_block_stop", "index", index++));
                }
                Event(s, Object("type", "content_block_start", "index", index, "content_block", Object("type", "fallback", "from", Object("model", "claude-opus-5-6"), "to", Object("model", "claude-opus-4-8"),
                    "trigger", Object("type", "refusal", "category", t.Stopped))));
                Event(s, Object("type", "content_block_stop", "index", index++));
                usage = Object("input_tokens", 6000.0, "cache_read_input_tokens", 0.0, "cache_creation_input_tokens", 15000.0, "output_tokens", 1000.0, "iterations", new List<object>
                {
                    Object("type", "message", "model", "claude-opus-5-6", "input_tokens", 5000.0, "cache_read_input_tokens", 15000.0, "cache_creation_input_tokens", 0.0, "output_tokens", isLate ? 300.0 : 0.0),
                    Object("type", "fallback_message", "model", "claude-opus-4-8", "input_tokens", 6000.0, "cache_read_input_tokens", 0.0, "cache_creation_input_tokens", 15000.0, "output_tokens", 1000.0)
                });
            }
            if (t.IsBlank)
            {
                Event(s, Object("type", "content_block_start", "index", index, "content_block", Object("type", "text", "text", "")));
                Event(s, Object("type", "content_block_stop", "index", index++));
            }
            Event(s, Object("type", "content_block_start", "index", index, "content_block", Object("type", "thinking", "thinking", "", "signature", "")));
            Event(s, Object("type", "content_block_delta", "index", index, "delta", Object("type", "signature_delta", "signature", "signed" + calls)));
            Event(s, Object("type", "content_block_stop", "index", index++));
            Event(s, Object("type", "ping"));
            if (t.Words.Length > 0)
            {
                Event(s, Object("type", "content_block_start", "index", index, "content_block", Object("type", "text", "text", "")));
                foreach (string piece in Pieces(t.Words)) Event(s, Object("type", "content_block_delta", "index", index, "delta", Object("type", "text_delta", "text", piece)));
                if (t.Until != null) t.Until.WaitOne(30000);
                if (t.IsBroken) return;
                Event(s, Object("type", "content_block_stop", "index", index++));
            }
            if (t.IsBroken) return;
            for (int i = 0; i + 1 < t.Tools.Length; i += 2)
            {
                calls++;
                Event(s, Object("type", "content_block_start", "index", index, "content_block", Object("type", "tool_use", "id", "toolu_" + calls, "name", t.Tools[i], "input", new Dictionary<string, object>())));
                foreach (string piece in Pieces(t.Tools[i + 1])) Event(s, Object("type", "content_block_delta", "index", index, "delta", Object("type", "input_json_delta", "partial_json", piece)));
                Event(s, Object("type", "content_block_stop", "index", index++));
            }
            Event(s, Object("type", "message_delta", "delta", Object("stop_reason", t.IsRefused ? "refusal" : t.IsCut ? "max_tokens" : t.Tools.Length > 0 ? "tool_use" : "end_turn"), "usage", usage));
            Event(s, Object("type", "message_stop"));
        }
    }
}
