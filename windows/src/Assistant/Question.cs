using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Assistant
{
    /// <summary>Somebody has answered, but not with what was asked for. Kadraj makes a sentence for the user of it.</summary>
    sealed class RefusedException : Exception
    {
        /// <summary>0: it was refused in the middle of an answer that had begun well</summary>
        public readonly int Status;
        /// <summary>The words for programs: they stay the same, the sentences do not. Never null.</summary>
        public readonly string Type, Code;
        public readonly string Words;
        /// <summary>After so many seconds it may be asked again; null: nobody has said so.</summary>
        public double? Wait;
        /// <summary>They say themselves that asking again is of no use.</summary>
        public bool IsFinal;

        public RefusedException(int status, string type, string code, string words) : base(status + " " + type + " " + code)
        {
            Status = status;
            Type = type ?? "";
            Code = code ?? "";
            Words = words ?? "";
        }

        public bool Is(string word)
        {
            return Type == word || Code == word;
        }

        /// <summary>
        /// Somebody has set how much may be spent or used in a month, and that is reached. Neither money nor patience helps:
        /// OpenAI names the organization, the project or the key; Anthropic means the cap of the account, or what its owner has set.
        /// </summary>
        public bool IsLimit
        {
            get
            {
                return Code.EndsWith("spend_limit_exceeded", StringComparison.Ordinal) || Code == "organization_usage_limit_exceeded" || Code == "enforced_spend_limit_reached" || IsOwnLimit;
            }
        }

        /// <summary>
        /// The limit that the owner has set at Anthropic, for all or for one workspace. For this one there is no word of its own: their
        /// documentation names the beginning of the sentence. Should that change, the user still reads what they write.
        /// </summary>
        public bool IsOwnLimit
        {
            get { return Status == 400 && Type == "invalid_request_error" && Words.StartsWith("You have reached your specified", StringComparison.OrdinalIgnoreCase); }
        }

        /// <summary>All of them write their refusals in nearly the same way: {"error":{"type","code","message"}} or {"detail"}.</summary>
        public static RefusedException From(int status, byte[] answer)
        {
            Dictionary<string, object> all = null;
            try
            {
                all = Json.Parse(Encoding.UTF8.GetString(answer)) as Dictionary<string, object>;
            }
            catch (FormatException) { }
            return From(status, all);
        }

        public static RefusedException From(int status, Dictionary<string, object> all)
        {
            if (all == null) return new RefusedException(status, null, null, null);
            Dictionary<string, object> error = Question.Part(all, "error");
            // Anthropic puts the word that says it exactly one step deeper.
            if (error != null)
                return new RefusedException(status, Question.Word(error, "type"), Question.Word(error, "code") ?? Question.Word(Question.Part(error, "details"), "error_code"), Question.Word(error, "message"));
            // Those who sign people in write {"error":"invalid_grant","error_description":"..."}.
            return new RefusedException(status, Question.Word(all, "error"), Question.Word(all, "code"),
                Question.Word(all, "error_description") ?? Question.Word(all, "detail") ?? Question.Word(all, "message"));
        }
    }

    /// <summary>Nothing came back, or only the beginning of an answer.</summary>
    sealed class NoAnswerException : Exception { }

    /// <summary>
    /// One question over the internet, and its answer: all at once, or as events while it is being written. It never follows
    /// anybody to another address, because the key would come along. Any thread but that of the interface.
    /// </summary>
    static class Question
    {
        /// <summary>Longer answers are none (bytes).</summary>
        const int Longest = 48 * 1024 * 1024;
        /// <summary>A model may think for a while before its first word, and between two (milliseconds).</summary>
        const int Patience = 300000;

        /// <summary>Tests bring services of their own, on this computer. No other address is accepted.</summary>
        /// <param name="variable">Where such a test tells its address</param>
        public static Uri Home(string variable, string address)
        {
            Uri test;
            return Uri.TryCreate(Environment.GetEnvironmentVariable(variable) ?? "", UriKind.Absolute, out test)
                && test.Scheme == "http" && test.Host == "127.0.0.1" && test.UserInfo.Length == 0 ? test : new Uri(address);
        }

        static HttpWebRequest Request(Uri address, string method, Dictionary<string, string> heads, int patience)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            HttpWebRequest r = (HttpWebRequest)WebRequest.Create(address);
            r.Method = method;
            r.UserAgent = "Kadraj";             // it tells nothing about the user
            r.Timeout = r.ReadWriteTimeout = patience;
            r.AllowAutoRedirect = false;
            r.CachePolicy = new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.BypassCache);
            r.ServicePoint.Expect100Continue = false;
            if (heads != null) foreach (KeyValuePair<string, string> head in heads) r.Headers[head.Key] = head.Value;
            return r;
        }

        /// <summary>Asks for something small. Throws RefusedException or NoAnswerException.</summary>
        public static Dictionary<string, object> Get(Uri address, Dictionary<string, string> heads, CancellationToken cancel)
        {
            return Understand(Send(Request(address, "GET", heads, 30000), null, cancel));
        }

        /// <summary>Sends the fields of a form, the way signing in wants it.</summary>
        public static Dictionary<string, object> Post(Uri address, Dictionary<string, string> fields, CancellationToken cancel)
        {
            StringBuilder b = new StringBuilder();
            foreach (KeyValuePair<string, string> field in fields)
                b.Append(b.Length > 0 ? "&" : "").Append(Uri.EscapeDataString(field.Key)).Append('=').Append(Uri.EscapeDataString(field.Value));
            HttpWebRequest r = Request(address, "POST", null, 30000);
            r.ContentType = "application/x-www-form-urlencoded";
            return Understand(Send(r, Encoding.ASCII.GetBytes(b.ToString()), cancel));
        }

        static Dictionary<string, object> Understand(byte[] answer)
        {
            if (answer.Length == 0) return new Dictionary<string, object>();
            try
            {
                Dictionary<string, object> all = Json.Parse(Encoding.UTF8.GetString(answer)) as Dictionary<string, object>;
                if (all != null) return all;
            }
            catch (FormatException) { }
            throw new NoAnswerException();
        }

        static byte[] Send(HttpWebRequest r, byte[] body, CancellationToken cancel)
        {
            byte[] answer = null;
            Send(r, body, cancel, s => answer = All(s));
            return answer;
        }

        /// <summary>Sends JSON and hands over each event of the answer as it comes. Whether the answer is complete the events themselves say.</summary>
        public static void Stream(Uri address, Dictionary<string, string> heads, string body, Action<Dictionary<string, object>> happened, CancellationToken cancel)
        {
            HttpWebRequest r = Request(address, "POST", heads, Patience);
            r.ContentType = "application/json";
            r.Accept = "text/event-stream";
            Send(r, new UTF8Encoding(false).GetBytes(body), cancel, delegate(Stream s)
            {
                foreach (string data in Events(s))
                {
                    cancel.ThrowIfCancellationRequested();
                    if (data == "[DONE]") continue;
                    Dictionary<string, object> e;
                    try
                    {
                        e = Json.Parse(data) as Dictionary<string, object>;
                    }
                    catch (FormatException)
                    {
                        throw new NoAnswerException();
                    }
                    if (e != null) happened(e);
                }
            });
        }

        static void Send(HttpWebRequest r, byte[] body, CancellationToken cancel, Action<Stream> read)
        {
            using (cancel.Register(r.Abort))
            {
                try
                {
                    if (body != null)
                    {
                        r.ContentLength = body.Length;
                        using (Stream s = r.GetRequestStream()) s.Write(body, 0, body.Length);
                    }
                    using (HttpWebResponse response = (HttpWebResponse)r.GetResponse())
                    using (Stream s = response.GetResponseStream())
                    {
                        // A redirection is an answer, too, but none to this question.
                        if ((int)response.StatusCode >= 300) throw new RefusedException((int)response.StatusCode, null, null, null);
                        read(s);
                    }
                }
                catch (WebException e)
                {
                    cancel.ThrowIfCancellationRequested();
                    HttpWebResponse response = e.Response as HttpWebResponse;
                    if (response == null) throw new NoAnswerException();
                    using (response)
                    using (Stream s = response.GetResponseStream())
                    {
                        RefusedException refusal = RefusedException.From((int)response.StatusCode, Rest(s));
                        refusal.Wait = Pause(response.Headers["retry-after-ms"], response.Headers["retry-after"]);
                        refusal.IsFinal = string.Equals(response.Headers["x-should-retry"], "false", StringComparison.OrdinalIgnoreCase);
                        throw refusal;
                    }
                }
                catch (IOException)
                {
                    cancel.ThrowIfCancellationRequested();
                    throw new NoAnswerException();
                }
                catch (ObjectDisposedException)     // cancelled at an unlucky moment
                {
                    cancel.ThrowIfCancellationRequested();
                    throw new NoAnswerException();
                }
            }
        }

        /// <summary>After how many seconds they want to be asked again; null: they do not say, or nobody understands it.</summary>
        /// <param name="exactly">Milliseconds</param>
        /// <param name="after">Seconds, or the time of day as a date</param>
        internal static double? Pause(string exactly, string after)
        {
            double n;
            if (double.TryParse(exactly, NumberStyles.Float, CultureInfo.InvariantCulture, out n) && n >= 0 && Maths.IsFinite(n)) return n / 1000;
            if (double.TryParse(after, NumberStyles.Float, CultureInfo.InvariantCulture, out n)) return n >= 0 && Maths.IsFinite(n) ? n : (double?)null;
            DateTimeOffset when;
            if (DateTimeOffset.TryParse(after, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out when)) return Math.Max(0, (when - DateTimeOffset.UtcNow).TotalSeconds);
            return null;
        }

        static byte[] All(Stream s)
        {
            using (MemoryStream m = new MemoryStream())
            {
                byte[] block = new byte[65536];
                for (int n; (n = s.Read(block, 0, block.Length)) > 0; )
                {
                    m.Write(block, 0, n);
                    if (m.Length > Longest) throw new NoAnswerException();
                }
                return m.ToArray();
            }
        }

        /// <summary>What a refusal says about itself. If even that breaks off, its number is enough.</summary>
        static byte[] Rest(Stream s)
        {
            try
            {
                return All(s);
            }
            catch (IOException) { }
            catch (WebException) { }
            catch (NoAnswerException) { }
            return new byte[0];
        }

        /// <summary>
        /// What stands behind "data:", event by event: an event ends with an empty line. One that was not finished is none.
        /// </summary>
        internal static IEnumerable<string> Events(Stream s)
        {
            long length = 0;
            using (StreamReader reader = new StreamReader(s, new UTF8Encoding(false)))
            {
                StringBuilder data = new StringBuilder();
                bool isBegun = false;
                for (string line; (line = reader.ReadLine()) != null; )
                {
                    length += line.Length + 1;
                    if (length > Longest) throw new NoAnswerException();
                    if (line.Length == 0)
                    {
                        if (isBegun) yield return data.ToString();
                        data.Clear();
                        isBegun = false;
                    }
                    else if (line.StartsWith("data:", StringComparison.Ordinal))
                    {
                        if (isBegun) data.Append('\n');
                        data.Append(line, line.Length > 5 && line[5] == ' ' ? 6 : 5, line.Length - (line.Length > 5 && line[5] == ' ' ? 6 : 5));
                        isBegun = true;
                    }
                }
            }
        }

        // ------------------------------------------------------------------ JSON

        /// <summary>Null: there is none, or it is no text.</summary>
        public static string Word(Dictionary<string, object> d, string name)
        {
            object o;
            return d != null && d.TryGetValue(name, out o) ? o as string : null;
        }

        /// <summary>Null: there is none.</summary>
        public static Dictionary<string, object> Part(Dictionary<string, object> d, string name)
        {
            object o;
            return d != null && d.TryGetValue(name, out o) ? o as Dictionary<string, object> : null;
        }

        /// <summary>Empty: there is none.</summary>
        public static List<object> List(Dictionary<string, object> d, string name)
        {
            object o;
            return (d != null && d.TryGetValue(name, out o) ? o as List<object> : null) ?? new List<object>();
        }

        public static double Number(Dictionary<string, object> d, string name)
        {
            object o;
            return d != null && d.TryGetValue(name, out o) && o is double && Maths.IsFinite((double)o) ? (double)o : 0;
        }
    }
}
