using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Kadraj.App;
using Kadraj.Assistant;

namespace Kadraj.Speech
{
    /// <summary>
    /// What this computer has to have to understand a language. It is fetched once, when somebody wants a recording written
    /// down for the first time, and stays until Kadraj is removed. Nothing about the user goes out for it.
    /// </summary>
    sealed class SpeechModel
    {
        /// <summary>
        /// A place of its own among the downloads of Kadraj: a model stays the same when Kadraj gets a new version. How it gets
        /// there: scripts/speech_model.py.
        /// </summary>
        const string Source = "https://github.com/tugrawork-creator/kadraj/releases/download/speech/";
        /// <summary>Tests bring a service of their own, on this computer.</summary>
        public const string Variable = "KADRAJ_SPEECH";
        /// <summary>The files of a model; nothing else is taken out of what was fetched.</summary>
        internal static readonly string[] Files = { "encoder.onnx", "decoder.onnx", "joiner.onnx", "tokens.txt" };
        /// <summary>Who has made it, and under which licence. / The checksums of the files as they were unpacked</summary>
        const string Notice = "NOTICE.txt", Sums = "sums.txt";
        const int Patience = 30000;

        static SpeechModel[] All =
        {
            new SpeechModel { Language = "tr", Name = "tr-1", Size = 34553833, Hash = "9b90f6ce1419bb083a87824f41c7d4b30e309107a693706330fa5b13d19f9fa7" },
            new SpeechModel { Language = "en", Name = "en-1", Size = 104588024, Hash = "daf9ff56875eb12d9fec204b340653baa9c0875149d4504320584b96dae382dc" },
        };

        /// <summary>One window fetches it, the others wait for that.</summary>
        static readonly SemaphoreSlim Turn = new SemaphoreSlim(1);

        public string Language { get; private set; }
        string Name { get; set; }
        /// <summary>Of what is fetched (bytes)</summary>
        public long Size { get; private set; }
        /// <summary>SHA-256 of what is fetched</summary>
        string Hash { get; set; }

        SpeechModel() { }

        /// <summary>Windows can work with models since 2018, but some editions come without that.</summary>
        static readonly bool CanWork = File.Exists(Path.Combine(Environment.SystemDirectory, "Windows.AI.MachineLearning.dll"));

        /// <summary>Null: this computer cannot write down that language by itself.</summary>
        public static SpeechModel For(string language)
        {
            return CanWork ? Array.Find(All, m => m.Language == language) : null;
        }

        /// <summary>For tests: there are only these, and their files are what the test has made. "KADRAJ_SPEECH" says where they are.</summary>
        internal static void Pretend(params SpeechModel[] made)
        {
            All = made;
        }

        internal static SpeechModel Made(string language, byte[] packed)
        {
            using (SHA256 sha = SHA256.Create())
                return new SpeechModel { Language = language, Name = language + "-0", Size = packed.Length, Hash = BitConverter.ToString(sha.ComputeHash(packed)).Replace("-", "") };
        }

        /// <summary>The languages that this computer can write down by itself</summary>
        public static string[] Languages
        {
            get { return CanWork ? Array.ConvertAll(All, m => m.Language) : new string[0]; }
        }

        static string Root
        {
            get { return Path.Combine(Path.GetDirectoryName(CrashLog.FileName), "speech"); }
        }

        public string Folder { get { return Path.Combine(Root, Name); } }

        public bool IsHere { get { return Array.TrueForAll(Files, f => File.Exists(Path.Combine(Folder, f))); } }

        /// <summary>Whether its files are still what was unpacked. It reads all of them.</summary>
        public bool IsWhole
        {
            get
            {
                try
                {
                    string sums = Path.Combine(Folder, Sums);
                    return File.Exists(sums) && File.ReadAllText(sums) == SumsOf(Folder);
                }
                // Another program has one of them: that is no damage.
                catch (IOException) { return true; }
                catch (UnauthorizedAccessException) { return true; }
            }
        }

        static string SumsOf(string folder)
        {
            StringBuilder all = new StringBuilder();
            using (SHA256 sha = SHA256.Create())
                foreach (string name in Files)
                    using (FileStream s = File.OpenRead(Path.Combine(folder, name))) all.Append(BitConverter.ToString(sha.ComputeHash(s)).Replace("-", "")).Append('\n');
            return all.ToString();
        }

        /// <summary>Whoever needs one again fetches it again. Throws IOException and UnauthorizedAccessException.</summary>
        public static void DeleteAll()
        {
            if (Directory.Exists(Root)) Directory.Delete(Root, true);
        }

        /// <summary>The next one who needs it fetches it again.</summary>
        public void Forget()
        {
            try
            {
                if (Directory.Exists(Folder)) Directory.Delete(Folder, true);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        // ------------------------------------------------------------------ Fetching

        /// <summary>
        /// Fetches it if it is not there. What broke off goes on where it was. Throws UserException with a message for the user.
        /// </summary>
        /// <param name="progress">0 ... 1; not called if there is nothing to do</param>
        public void Fetch(CancellationToken cancel, Action<double> progress)
        {
            if (IsHere) return;
            Turn.Wait(cancel);
            try
            {
                if (IsHere) return;
                Directory.CreateDirectory(Root);
                string part = Path.Combine(Root, Name + ".part");
                // The second time from the beginning: what was there before may have been something else.
                for (int attempt = 0; ; attempt++)
                {
                    Load(part, cancel, progress);
                    if (Matches(part)) break;
                    File.Delete(part);
                    if (attempt > 0) throw new UserException(Text.Get("Konuşma dosyası eksik ya da bozuk indi. İnternet bağlantını kontrol edip yeniden dene."));
                }
                Unpack(part);
                try
                {
                    Setup.Patiently(delegate { File.Delete(part); });
                }
                catch (IOException) { }                 // what was in it is there already
                catch (UnauthorizedAccessException) { }
            }
            catch (WebException e)
            {
                cancel.ThrowIfCancellationRequested();
                throw Unreachable(e);
            }
            catch (IOException e)
            {
                cancel.ThrowIfCancellationRequested();
                throw new UserException(UserException.Describe(e, Text.Get("Konuşma dosyası kaydedilemedi.")));
            }
            catch (UnauthorizedAccessException e)
            {
                throw new UserException(UserException.Describe(e, Text.Get("Konuşma dosyası kaydedilemedi.")));
            }
            finally
            {
                Turn.Release();
            }
        }

        static UserException Unreachable(WebException e)
        {
            HttpWebResponse answer = e.Response as HttpWebResponse;
            string why = answer != null ? "HTTP " + (int)answer.StatusCode : e.Status.ToString();
            if (e.Response != null) e.Response.Close();
            return new UserException(Text.Get("Konuşma dosyası indirilemedi. İnternet bağlantını kontrol edip yeniden dene; kaldığı yerden sürer.") + " (" + why + ")");
        }

        void Load(string part, CancellationToken cancel, Action<double> progress)
        {
            using (FileStream file = new FileStream(part, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None))
            {
                if (file.Length > Size) file.SetLength(0);
                file.Position = file.Length;
                progress((double)file.Length / Size);
                if (file.Length == Size) return;
                HttpWebRequest request = null;
                using (cancel.Register(delegate { HttpWebRequest r = request; if (r != null) r.Abort(); }))
                using (HttpWebResponse answer = Ask(new Uri(Question.Home(Variable, Source), Name + ".zip"), file.Length, r => { request = r; cancel.ThrowIfCancellationRequested(); }))
                using (Stream data = answer.GetResponseStream())
                {
                    // Whoever does not want to continue sends all of it.
                    if (answer.StatusCode != HttpStatusCode.PartialContent) file.SetLength(0);
                    long end = file.Length + answer.ContentLength;
                    byte[] some = new byte[81920];
                    int count;
                    while ((count = Read(data, some, cancel)) > 0)
                    {
                        cancel.ThrowIfCancellationRequested();
                        // More than was promised is something else.
                        if (file.Length + count > Size) break;
                        file.Write(some, 0, count);
                        progress((double)file.Length / Size);
                    }
                    cancel.ThrowIfCancellationRequested();
                    // The connection has ended early, and .NET says nothing about it. What is there stays for the next time.
                    if (file.Length < end && file.Length < Size) throw new WebException("", WebExceptionStatus.ConnectionClosed);
                }
            }
        }

        /// <summary>.NET tells about a connection that has broken as if it were a file.</summary>
        static int Read(Stream data, byte[] some, CancellationToken cancel)
        {
            try
            {
                return data.Read(some, 0, some.Length);
            }
            catch (IOException)
            {
                cancel.ThrowIfCancellationRequested();
                throw new WebException("", WebExceptionStatus.ConnectionClosed);
            }
        }

        /// <summary>GitHub keeps its downloads at another address of its own, and says so. To nobody else.</summary>
        static HttpWebResponse Ask(Uri address, long from, Action<HttpWebRequest> begins)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            for (int hops = 0; ; hops++)
            {
                HttpWebRequest r = (HttpWebRequest)WebRequest.Create(address);
                r.UserAgent = "Kadraj";             // it tells nothing about the user
                r.Timeout = r.ReadWriteTimeout = Patience;
                r.AllowAutoRedirect = false;
                if (from > 0) r.AddRange(from);
                begins(r);
                HttpWebResponse answer = (HttpWebResponse)r.GetResponse();
                if ((int)answer.StatusCode < 300) return answer;
                Uri next;
                string told = answer.Headers["Location"];
                answer.Close();
                if (hops >= 3 || !Uri.TryCreate(address, told, out next) || next.Scheme != "https" || !(next.Host == "github.com" || next.Host.EndsWith(".githubusercontent.com", StringComparison.Ordinal)))
                    throw new WebException("Location", WebExceptionStatus.ProtocolError);
                address = next;
            }
        }

        bool Matches(string file)
        {
            using (FileStream s = File.OpenRead(file))
            using (SHA256 sha = SHA256.Create())
                return s.Length == Size && BitConverter.ToString(sha.ComputeHash(s)).Replace("-", "").Equals(Hash, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Whoever finds the folder finds all of it: it only gets its name at the end.</summary>
        void Unpack(string packed)
        {
            string fresh = Folder + ".new";
            foreach (string old in new[] { fresh, Folder }) Remove(old);
            try
            {
                Directory.CreateDirectory(fresh);
                using (FileStream s = File.OpenRead(packed))
                using (ZipArchive zip = new ZipArchive(s))
                    foreach (string name in new List<string>(Files) { Notice })
                    {
                        ZipArchiveEntry entry = zip.GetEntry(name);
                        if (entry == null && name == Notice) continue;      // those of the tests
                        using (Stream from = entry.Open())
                        using (FileStream to = File.Create(Path.Combine(fresh, name))) from.CopyTo(to);
                    }
                File.WriteAllText(Path.Combine(fresh, Sums), SumsOf(fresh));
                // A virus scanner looks at new files, and as long as it does the folder cannot get another name.
                Setup.Patiently(delegate { Directory.Move(fresh, Folder); });
            }
            catch (Exception)
            {
                // Perhaps the disk is full: then this is what is in the way.
                try
                {
                    Remove(fresh);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                throw;
            }
        }

        static void Remove(string folder)
        {
            Setup.Patiently(delegate { if (Directory.Exists(folder)) Directory.Delete(folder, true); });
        }
    }
}
