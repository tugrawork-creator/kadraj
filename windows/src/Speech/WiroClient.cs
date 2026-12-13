using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Kadraj.App;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Speech
{
    /// <summary>What the user can do about it when Wiro refuses something.</summary>
    enum WiroProblem
    {
        /// <summary>Nothing in particular; trying again later may help.</summary>
        Other,
        /// <summary>Another key is needed, or other rights for this one.</summary>
        Key,
        /// <summary>The account needs more money.</summary>
        Balance,
        /// <summary>Other tasks of this account have to end first.</summary>
        Busy,
    }

    /// <summary>The message is for the user.</summary>
    sealed class WiroException : Exception
    {
        public readonly WiroProblem Problem;
        /// <summary>The key is right but not enough: its project wants requests that are signed with a secret.</summary>
        public bool NeedsSecret;
        /// <summary>US dollars that were charged although nothing has come of it</summary>
        public double Cost;

        public WiroException(WiroProblem problem, string message) : base(message)
        {
            Problem = problem;
        }
    }

    /// <summary>A started task: the id stops it while it waits, the token does everything else.</summary>
    sealed class WiroRun
    {
        public string Id, Token;
        /// <summary>Somebody's voice was sent along.</summary>
        public bool HasSound;
    }

    /// <summary>What a key may do.</summary>
    enum WiroAccess
    {
        Unknown,
        /// <summary>Only look: nothing can be run with it.</summary>
        Read,
        /// <summary>Run models, but not delete what was sent</summary>
        Run,
        Full,
    }

    /// <summary>How a task is doing.</summary>
    sealed class WiroTask
    {
        public struct File
        {
            public string Name, Address;
        }

        public string Status = "";
        public bool IsOver, HasSucceeded;
        /// <summary>US dollars. Only tasks that have succeeded cost something.</summary>
        public double Cost;
        public string Error = "";
        /// <summary>What a language model has written</summary>
        public string Answer = "";
        public readonly List<File> Files = new List<File>();

        public bool IsWaiting { get { return Status == "task_queue"; } }
    }

    /// <summary>
    /// Runs models of wiro.ai with the user's own key: what they cost is paid from the account that key belongs to.
    /// Every method blocks its thread; cancelling ends it with an OperationCanceledException.
    ///
    /// The key goes to api.wiro.ai and to nobody else. Files that a model has made are public for everyone who knows their
    /// address, so they are fetched without it. A run is never repeated unless Wiro has said that it did not begin:
    /// the user would pay twice. And whoever is cancelled leaves nothing behind that costs money or keeps the user's sound.
    /// </summary>
    sealed class WiroClient
    {
        const string Home = "https://api.wiro.ai/v1/";
        const int MaximumBytes = 50000000;
        /// <summary>Seconds. An hour of sound takes a few minutes, a full queue a few more.</summary>
        const double LongestWait = 2400, LongestQueue = 240;
        /// <summary>Looks in a row that have shown nothing: about ten minutes without a network.</summary>
        const int MostFailures = 60;

        /// <summary>The tests are in a hurry: 1 = the pauses as they should be.</summary>
        public static double Pace = 1;

        readonly string key, secret;
        readonly CancellationToken cancel;

        /// <param name="secret">Only for projects that want signed requests; else empty</param>
        public WiroClient(string key, string secret, CancellationToken cancel)
        {
            this.key = key;
            this.secret = secret ?? "";
            this.cancel = cancel;
        }

        /// <summary>Tests bring a Wiro of their own, on this computer. No other address is accepted.</summary>
        static Uri Address
        {
            get
            {
                Uri test;
                return Uri.TryCreate(Environment.GetEnvironmentVariable("KADRAJ_WIRO_URL") ?? "", UriKind.Absolute, out test)
                    && test.Scheme == "http" && test.Host == "127.0.0.1" && test.UserInfo.Length == 0 ? test : new Uri(Home);
            }
        }

        static bool MayFetch(Uri u)
        {
            Uri home = Address;
            return u.UserInfo.Length == 0 && (u.Scheme == home.Scheme && u.Host == home.Host && u.Port == home.Port
                || u.Scheme == "https" && u.Port == 443 && (u.Host == "wiro.ai" || u.Host.EndsWith(".wiro.ai", StringComparison.Ordinal)));
        }

        // ------------------------------------------------------------------ What Wiro can do

        /// <summary>The money in the account, US dollars. Costs nothing, so this is how a key is tried.</summary>
        public double Balance()
        {
            double sum = 0;
            foreach (object o in List(Patiently("Wallet/List", "{}"), "wallet"))
            {
                Dictionary<string, object> w = o as Dictionary<string, object>;
                if (w != null && String(w, "symbol") == "USD") sum += Number(w, "amount") + Number(w, "giftedamount") + Number(w, "storeamount");
            }
            return sum;
        }

        /// <summary>What this key may do; asking costs nothing. Wiro tells it along with the spend limits.</summary>
        public WiroAccess Access()
        {
            Dictionary<string, object> answer;
            try
            {
                answer = Patiently("SpendLimit/List", "{}");
            }
            catch (WiroException e)
            {
                return e.Problem == WiroProblem.Key ? WiroAccess.Read : WiroAccess.Unknown;
            }
            object caller;
            answer.TryGetValue("caller", out caller);
            string access = caller is Dictionary<string, object> ? String((Dictionary<string, object>)caller, "keyaccess") : "";
            return access == "full" ? WiroAccess.Full : access == "run" ? WiroAccess.Run : access == "read" ? WiroAccess.Read : WiroAccess.Unknown;
        }

        /// <summary>Starts a model. If other tasks of the account are in the way, it waits for them for a while.</summary>
        /// <param name="fields">Name, value, name, value ... A value is a text, or a tree of JSON if there is no file.</param>
        /// <param name="file">Null: nothing to send</param>
        /// <param name="sent">0 ... 1 while the file is on its way</param>
        public WiroRun Run(string model, object[] fields, string fileField, string file, Action<double> sent)
        {
            Stopwatch clock = Stopwatch.StartNew();
            double pause = 5;
            while (true)
            {
                try
                {
                    return RunOnce(model, fields, fileField, file, sent);
                }
                catch (WiroException e)
                {
                    if (e.Problem != WiroProblem.Busy || clock.Elapsed.TotalSeconds > LongestQueue * Pace) throw;
                }
                Pause(pause);
                pause = Math.Min(60, pause * 2);
            }
        }

        WiroRun RunOnce(string model, object[] fields, string fileField, string file, Action<double> sent)
        {
            // The time for sending counts, too: 25 kB in a second have to be enough. A line that stands still is noticed before.
            HttpWebRequest r = Request(new Uri(Address, "Run/" + model), "POST", 300 + (file == null ? 0 : (int)(new FileInfo(file).Length / 25000)));
            // With a connection of its own: one that was used before may be closing just now, and then nobody could say whether
            // this has arrived.
            r.ConnectionGroupName = Guid.NewGuid().ToString("N");
            r.KeepAlive = false;
            Dictionary<string, object> answer;
            try
            {
                if (file == null)
                {
                    Dictionary<string, object> d = new Dictionary<string, object>();
                    for (int i = 0; i + 1 < fields.Length; i += 2) d[(string)fields[i]] = fields[i + 1];
                    byte[] body = Encoding.UTF8.GetBytes(Json.Write(d, false));
                    r.ContentType = "application/json";
                    r.ContentLength = body.Length;
                    answer = Understand(Send(r, null, body, true));
                }
                else answer = Understand(SendFile(r, fields, fileField, file, sent));
            }
            catch (NoAnswerException e)
            {
                if (!e.MayHaveArrived) throw new WiroException(WiroProblem.Other, Text.Get("Wiro'ya ulaşılamadı. İnternet bağlantını kontrol edip yeniden dene."));
                throw new WiroException(WiroProblem.Other, Text.Get("İstek gönderildi ama Wiro'dan cevap gelmedi. İş yine de başlamış olabilir; yeniden denemeden önce wiro.ai'daki işlerine bakabilirsin."));
            }
            WiroRun run = new WiroRun { Id = String(answer, "taskid"), Token = String(answer, "socketaccesstoken"), HasSound = file != null };
            if (run.Token.Length == 0) throw new WiroException(WiroProblem.Other, Text.Get("Wiro'nun cevabı anlaşılamadı."));
            return run;
        }

        Answer SendFile(HttpWebRequest r, object[] fields, string fileField, string file, Action<double> sent)
        {
            string boundary = "----Kadraj" + Guid.NewGuid().ToString("N");
            StringBuilder b = new StringBuilder();
            for (int i = 0; i + 1 < fields.Length; i += 2)
                b.Append("--" + boundary + "\r\nContent-Disposition: form-data; name=\"" + fields[i] + "\"\r\n\r\n" + fields[i + 1] + "\r\n");
            // The name says nothing about the recording.
            b.Append("--" + boundary + "\r\nContent-Disposition: form-data; name=\"" + fileField + "\"; filename=\"kadraj.m4a\"\r\nContent-Type: audio/mp4\r\n\r\n");
            byte[] head = Encoding.UTF8.GetBytes(b.ToString()), tail = Encoding.ASCII.GetBytes("\r\n--" + boundary + "--\r\n");
            using (FileStream f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                long length = f.Length;
                r.ContentType = "multipart/form-data; boundary=" + boundary;
                r.ContentLength = head.Length + length + tail.Length;
                r.AllowWriteStreamBuffering = false;
                return Send(r, delegate(Stream s)
                {
                    s.Write(head, 0, head.Length);
                    byte[] block = new byte[65536];
                    long done = 0;
                    while (done < length)
                    {
                        int n = f.Read(block, 0, (int)Math.Min(block.Length, length - done));
                        if (n <= 0) throw new EndOfStreamException();
                        s.Write(block, 0, n);
                        done += n;
                        if (sent != null) sent((double)done / length);
                    }
                }, tail, true);
            }
        }

        /// <summary>Waits until the task is over, however it ended.</summary>
        public WiroTask Wait(WiroRun run, Action<WiroTask> seen)
        {
            Stopwatch clock = Stopwatch.StartNew();
            int failures = 0;
            while (true)
            {
                double passed = clock.Elapsed.TotalSeconds / Pace;
                Pause(passed < 15 ? 2 : passed < 60 ? 5 : 10);
                WiroTask task;
                try
                {
                    task = Look(run);
                    failures = 0;
                }
                catch (NoAnswerException)
                {
                    // The computer may have slept, the network may come back.
                    if (++failures >= MostFailures) throw new WiroException(WiroProblem.Other, Text.Get("Wiro'ya ulaşılamadı. İnternet bağlantını kontrol edip yeniden dene."));
                    continue;
                }
                catch (WiroException e)
                {
                    // "Internal error": that says nothing about the task.
                    if (e.Problem == WiroProblem.Key || ++failures >= MostFailures) throw;
                    continue;
                }
                if (seen != null) seen(task);
                if (task.IsOver) return task;
                // Only now: while the computer slept the task may have come to its end.
                if (passed > LongestWait) throw new WiroException(WiroProblem.Other, Text.Get("Wiro işi çok uzun süredir bitiremedi. Biraz sonra yeniden dene."));
            }
        }

        WiroTask Look(WiroRun run)
        {
            List<object> rows = List(Ask("Task/Detail", Object("tasktoken", run.Token)), "tasklist");
            Dictionary<string, object> row = rows.Count > 0 ? rows[0] as Dictionary<string, object> : null;
            if (row == null) throw new NoAnswerException(true);
            WiroTask t = new WiroTask { Status = String(row, "status"), Error = String(row, "debugerror") };
            // A state Wiro may add some day is not the end either.
            t.IsOver = t.Status == "task_postprocess_end" || t.Status == "task_cancel";
            t.HasSucceeded = t.Status == "task_postprocess_end" && String(row, "pexit") == "0";
            // Until Wiro has written down what it has charged there is only the price, also for what is never charged.
            if (t.HasSucceeded) t.Cost = Number(row, String(row, "chargedcost").Length == 0 ? "totalcost" : "chargedcost");
            if (t.Error.Length == 0) t.Error = String(row, "debugoutput");
            foreach (object o in List(row, "outputs"))
            {
                Dictionary<string, object> f = o as Dictionary<string, object>;
                if (f == null) continue;
                object content;
                if (f.TryGetValue("content", out content) && content is Dictionary<string, object>) t.Answer += Written((Dictionary<string, object>)content);
                else t.Files.Add(new WiroTask.File { Name = String(f, "name"), Address = String(f, "url") });
            }
            if (t.Answer.Length == 0) t.Answer = String(row, "debugoutput");
            return t;
        }

        /// <summary>The answer of a language model: a text, or several that follow each other.</summary>
        static string Written(Dictionary<string, object> content)
        {
            string text = String(content, "answer");
            foreach (object o in List(content, "answer"))
            {
                Dictionary<string, object> part = o as Dictionary<string, object>;
                text += part == null ? o as string : String(part, "text");
            }
            return text.Trim().Length > 0 ? text : String(content, "raw");
        }

        /// <summary>A file that a task has made. It is paid for, so this is tried for two minutes.</summary>
        public byte[] Fetch(string address)
        {
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    return FetchOnce(address);
                }
                catch (NoAnswerException)
                {
                    if (attempt >= 12) throw new WiroException(WiroProblem.Other, Text.Get("Metin hazır ama Wiro'dan indirilemedi. Gönderilen sesle birlikte wiro.ai'daki işlerinde duruyor. Yeniden denersen ücreti yeniden alınır."));
                }
                Pause(Math.Min(attempt * 2, 20));
            }
        }

        byte[] FetchOnce(string address)
        {
            for (int hop = 0; hop < 4; hop++)
            {
                Uri u;
                if (!Uri.TryCreate(address, UriKind.Absolute, out u) || !MayFetch(u)) break;
                Answer a = Send(Request(u, "GET", 60, false), null, null);
                if (a.Status == 200) return a.Data;
                if (a.Status < 300 || a.Status >= 400 || string.IsNullOrEmpty(a.Location)) throw new NoAnswerException(true);
                address = new Uri(u, a.Location).AbsoluteUri;
            }
            throw Unreadable();
        }

        /// <summary>The text is there, but not in the form or at the place where it has always been.</summary>
        public static WiroException Unreadable()
        {
            return new WiroException(WiroProblem.Other, Text.Get("Metin hazır ama Kadraj onu okuyamadı. Gönderilen sesle birlikte wiro.ai'daki işlerinde duruyor. Yeniden denersen ücreti yeniden alınır."));
        }

        /// <summary>
        /// Deletes the sent file and the results of a task that is over. For some seconds after its end Wiro may refuse that.
        /// Null: they are gone. Otherwise Wiro keeps them for a month; WiroProblem.Key: because keys without "Full Access" may
        /// not do that. For a client that is not cancelled itself.
        /// </summary>
        public WiroProblem? Delete(WiroRun run, int attempts)
        {
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    Patiently("Task/InputOutputDelete", Object("tasktoken", run.Token));
                    return null;
                }
                catch (WiroException e)
                {
                    if (e.Problem == WiroProblem.Key || attempt >= attempts) return e.Problem;
                }
                Pause(Math.Min(attempt, 5));
            }
        }

        /// <summary>
        /// Ends a task that nobody needs any more and deletes its files. As long as it goes on it costs money, and Wiro deletes
        /// nothing before it is over: so Wiro is asked again and again until it has heard it. For a client that is not cancelled
        /// itself.
        /// </summary>
        public void Abandon(WiroRun run)
        {
            double? cost = null;
            WiroProblem? left = WiroProblem.Other;
            // About three quarters of an hour: by then every task has come to its end.
            for (int attempt = 1; attempt <= 90; attempt++)
            {
                if (!cost.HasValue) cost = Stop(run);
                if (cost.HasValue) left = Delete(run, 1);
                if (!left.HasValue || left == WiroProblem.Key) break;
                Pause(attempt <= 12 ? Math.Min(attempt, 5) : 30);
            }
            WiroAccount.HasGivenUp(cost ?? 0, run.HasSound && left.HasValue, run.HasSound && left == WiroProblem.Key ? false : (bool?)null);
        }

        /// <summary>What a task has cost nevertheless (US dollars), once it is over; null: it goes on, or nobody knows.</summary>
        double? Stop(WiroRun run)
        {
            try
            {
                // Only tasks that wait can be cancelled, the others have to be killed.
                try
                {
                    Patiently("Task/Cancel", Object("taskid", run.Id));
                }
                catch (WiroException)
                {
                    Patiently("Task/Kill", Object("socketaccesstoken", run.Token));
                }
            }
            catch (WiroException) { }           // shortly before its end a task can be neither
            try
            {
                WiroTask task = Look(run);
                if (task.IsOver) return task.Cost;
            }
            catch (NoAnswerException) { }
            catch (WiroException e)
            {
                if (e.Problem == WiroProblem.Key) return 0;     // with this key nobody can do anything any more
            }
            return null;
        }

        // ------------------------------------------------------------------ Questions and answers

        /// <summary>Nothing came back that makes sense.</summary>
        sealed class NoAnswerException : Exception
        {
            /// <summary>The question may have reached Wiro, and may have had its effect.</summary>
            public readonly bool MayHaveArrived;

            public NoAnswerException(bool mayHaveArrived)
            {
                MayHaveArrived = mayHaveArrived;
            }
        }

        sealed class Answer
        {
            public int Status;
            public string Location;
            public byte[] Data;
        }

        /// <summary>For questions that may be asked more than once.</summary>
        Dictionary<string, object> Patiently(string path, string body)
        {
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    return Ask(path, body);
                }
                catch (NoAnswerException)
                {
                    if (attempt >= 3) throw new WiroException(WiroProblem.Other, Text.Get("Wiro'ya ulaşılamadı. İnternet bağlantını kontrol edip yeniden dene."));
                }
                Pause(attempt);
            }
        }

        Dictionary<string, object> Ask(string path, string body)
        {
            byte[] data = Encoding.UTF8.GetBytes(body);
            HttpWebRequest r = Request(new Uri(Address, path), "POST", 30);
            r.ContentType = "application/json";
            r.ContentLength = data.Length;
            return Understand(Send(r, null, data));
        }

        HttpWebRequest Request(Uri address, string method, int timeout, bool withKey = true)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            HttpWebRequest r = (HttpWebRequest)WebRequest.Create(address);
            r.Method = method;
            r.UserAgent = "Kadraj";             // some gatekeepers want one; it tells nothing about the user
            r.Timeout = timeout * 1000;
            r.ReadWriteTimeout = 60000;
            r.AllowAutoRedirect = false;        // the key must not follow anybody to another place
            r.CachePolicy = new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.BypassCache);
            r.ServicePoint.Expect100Continue = false;
            if (!withKey) return r;
            r.Headers["x-api-key"] = key;
            if (secret.Length > 0)
            {
                string nonce = ((long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds).ToString(CultureInfo.InvariantCulture);
                r.Headers["x-nonce"] = nonce;
                r.Headers["x-signature"] = Signature(key, secret, nonce);
            }
            return r;
        }

        public static string Signature(string key, string secret, string nonce)
        {
            using (HMACSHA256 h = new HMACSHA256(Encoding.UTF8.GetBytes(key)))
            {
                StringBuilder b = new StringBuilder();
                foreach (byte x in h.ComputeHash(Encoding.UTF8.GetBytes(secret + nonce))) b.Append(x.ToString("x2"));
                return b.ToString();
            }
        }

        /// <param name="write">Sends everything but the last bytes; null = nothing before them</param>
        /// <param name="last">With them the request is complete; null = there is nothing to send</param>
        /// <param name="isRun">It may begin something that costs money, and only its answer tells how to stop that.</param>
        Answer Send(HttpWebRequest r, Action<Stream> write, byte[] last, bool isRun = false)
        {
            bool hasGone = last == null;
            using (cancel.Register(delegate
            {
                if (!isRun || !hasGone) r.Abort();
                else System.Threading.Tasks.Task.Delay((int)(60000 * Pace)).ContinueWith(delegate { r.Abort(); });
            }))
            {
                try
                {
                    if (last != null)
                    {
                        using (Stream s = r.GetRequestStream())
                        {
                            if (write != null) write(s);
                            hasGone = true;
                            s.Write(last, 0, last.Length);
                        }
                    }
                    using (HttpWebResponse response = (HttpWebResponse)r.GetResponse()) return Receive(response);
                }
                catch (WebException e)
                {
                    cancel.ThrowIfCancellationRequested();
                    HttpWebResponse response = e.Response as HttpWebResponse;
                    if (response == null) throw new NoAnswerException(hasGone);
                    using (response) return Receive(response);
                }
                catch (IOException)
                {
                    cancel.ThrowIfCancellationRequested();
                    throw new NoAnswerException(hasGone);
                }
                catch (ObjectDisposedException)     // cancelled at an unlucky moment
                {
                    cancel.ThrowIfCancellationRequested();
                    throw new NoAnswerException(hasGone);
                }
            }
        }

        static Answer Receive(HttpWebResponse response)
        {
            Answer a = new Answer { Status = (int)response.StatusCode, Location = response.Headers["Location"] };
            try
            {
                using (Stream s = response.GetResponseStream())
                using (MemoryStream m = new MemoryStream())
                {
                    byte[] block = new byte[65536];
                    int n;
                    while ((n = s.Read(block, 0, block.Length)) > 0)
                    {
                        m.Write(block, 0, n);
                        if (m.Length > MaximumBytes) throw new NoAnswerException(true);
                    }
                    a.Data = m.ToArray();
                }
            }
            catch (WebException)
            {
                throw new NoAnswerException(true);
            }
            return a;
        }

        static Dictionary<string, object> Understand(Answer a)
        {
            Dictionary<string, object> d = null;
            try
            {
                d = Json.Parse(Encoding.UTF8.GetString(a.Data)) as Dictionary<string, object>;
            }
            catch (FormatException) { }
            if (d == null || a.Status == 408 || a.Status == 429 || a.Status >= 500) throw new NoAnswerException(true);
            object result;
            if (a.Status == 200 && d.TryGetValue("result", out result) && true.Equals(result)) return d;
            List<object> errors = List(d, "errors");
            Dictionary<string, object> first = errors.Count > 0 ? errors[0] as Dictionary<string, object> : null;
            throw first == null ? Refusal(a.Status, 0, "") : Refusal(a.Status, (int)Number(first, "code"), String(first, "message"));
        }

        /// <summary>Wiro's codes are the stable part; where everything has the same code, its sentences are known from the documentation.</summary>
        static WiroException Refusal(int status, int code, string message)
        {
            if (status == 401 || code == 98 || code == 99)
            {
                if (Contains(message, "requires signature"))
                    return new WiroException(WiroProblem.Key, Text.Get("Bu anahtarın projesi imza istiyor. “API Secret” değerini de gir ya da wiro.ai'da türü “API Key Only” olan bir proje aç.")) { NeedsSecret = true };
                if (Contains(message, "is not valid")) return new WiroException(WiroProblem.Key, Text.Get("“API Secret” bu anahtara uymuyor.")) { NeedsSecret = true };
                if (Contains(message, "requested ip")) return new WiroException(WiroProblem.Key, Text.Get("Bu anahtar yalnızca belirli internet adreslerinden kullanılabiliyor. Sınırı wiro.ai'daki proje ayarlarından kaldırabilirsin."));
                return new WiroException(WiroProblem.Key, Text.Get("Wiro bu anahtarı tanımıyor. Eksik kopyalanmış ya da silinmiş olabilir."));
            }
            if (status == 403) return new WiroException(WiroProblem.Key, Text.Get("Bu anahtarın bu işe izni yok. wiro.ai'daki projede “Key Access” ayarını “Full Access” yap."));
            switch (code)
            {
                case 92: return new WiroException(WiroProblem.Other, Text.Get("Wiro hesabının model izinleri bu işe izin vermiyor. İzinleri wiro.ai'dan değiştirebilirsin."));
                case 93: return new WiroException(WiroProblem.Other, WithReason(Text.Get("wiro.ai'da koyduğun harcama sınırı doldu."), message));
                case 96: return new WiroException(WiroProblem.Busy, Text.Get("Wiro hesabında şu anda başka işler çalışıyor. Onlar bitince yeniden dene."));
                case 97: return new WiroException(WiroProblem.Balance, Text.Get("Wiro bakiyen yetmiyor. Bir işin başlaması için hesapta en az 0,50 $ olmalı."));
            }
            return new WiroException(WiroProblem.Other, WithReason(Text.Get("Wiro isteği kabul etmedi."), message));
        }

        /// <summary>The sentence and, in brackets, what Wiro says about it: one line, and not too long.</summary>
        public static string WithReason(string sentence, string reason)
        {
            reason = System.Text.RegularExpressions.Regex.Replace(reason ?? "", @"[\s\p{C}]+", " ").Trim();
            if (reason.Length == 0) return sentence;
            return sentence + " (" + (reason.Length > 200 ? "…" + reason.Substring(reason.Length - 200) : reason) + ")";
        }

        static bool Contains(string s, string part)
        {
            return s.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        void Pause(double seconds)
        {
            cancel.WaitHandle.WaitOne((int)(seconds * Pace * 1000));
            cancel.ThrowIfCancellationRequested();
        }

        // ------------------------------------------------------------------ JSON

        static string Object(string name, string value)
        {
            return Json.Write(new Dictionary<string, object> { { name, value } }, false);
        }

        /// <summary>Wiro writes most numbers as texts, but not all.</summary>
        static string String(Dictionary<string, object> d, string name)
        {
            object o;
            if (!d.TryGetValue(name, out o) || o == null) return "";
            return o as string ?? (o is double ? ((double)o).ToString("R", CultureInfo.InvariantCulture) : "");
        }

        static double Number(Dictionary<string, object> d, string name)
        {
            double n;
            return double.TryParse(String(d, name), NumberStyles.Float, CultureInfo.InvariantCulture, out n) && Maths.IsFinite(n) ? n : 0;
        }

        static List<object> List(Dictionary<string, object> d, string name)
        {
            object o;
            return d.TryGetValue(name, out o) && o is List<object> ? (List<object>)o : new List<object>();
        }
    }
}
