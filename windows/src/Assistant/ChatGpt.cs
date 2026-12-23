using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Kadraj.App;
using Kadraj.Interop;
using Kadraj.Models;

namespace Kadraj.Assistant
{
    /// <summary>What Kadraj remembers of a sign-in with ChatGPT</summary>
    sealed class ChatGptRecord : Model
    {
        /// <summary>This installation of Kadraj, a random name</summary>
        public string Host = "";
        /// <summary>What OpenAI calls Kadraj in the account of this user</summary>
        public string Client = "";
        /// <summary>The account, and the address the user knows it by</summary>
        public string Account = "", Mail = "";
        /// <summary>With this a new pass is fetched every hour. Empty: the user has to sign in.</summary>
        public string Refresh = "";
        /// <summary>The last time they have signed in, but not allowed the use of their plan. OpenAI only asks again if it is told to.</summary>
        public bool HasDeclined;
    }

    /// <summary>The user has to sign in again.</summary>
    sealed class SignedOutException : Exception { }

    /// <summary>
    /// "Sign in with ChatGPT", as OpenAI offers it to open programs that run on the computer of their user: Kadraj may ask
    /// the models of OpenAI on the account of the user's ChatGPT plan. The user signs in with OpenAI in their own browser;
    /// Kadraj sees no password. (developers.openai.com/siwc, read on 24 December 2026)
    /// </summary>
    static class ChatGpt
    {
        public const string Usage = "https://chatgpt.com/settings/usage";
        const string Resource = "https://api.openai.com/v1", Issuer = "https://auth.openai.com", Plan = "chatgpt.tokens.use.direct";
        /// <summary>Whoever signs in for the first time has no name for Kadraj yet.</summary>
        const string Newcomer = "dynamic_agent_client";
        /// <summary>So long the user may take in the browser (milliseconds).</summary>
        const int Patience = 15 * 60 * 1000;

        /// <summary>What is remembered. Nobody holds this for long: the interface asks for it, too.</summary>
        static readonly object working = new object();
        /// <summary>New passes are fetched one after the other: the word for it changes each time, and the old one is worth nothing any more.</summary>
        static readonly object renewing = new object();
        /// <summary>One sign-in at a time, whatever window it was begun in: the later one would replace the other without a word.</summary>
        static readonly SemaphoreSlim signing = new SemaphoreSlim(1);
        static ChatGptRecord record;
        /// <summary>Good for an hour; never written anywhere.</summary>
        static string pass;
        static DateTime until;

        // ------------------------------------------------------------------ What is remembered

        /// <summary>Whoever tries out Kadraj with other settings (like the tests) is not signed in any more when the program ends.</summary>
        static bool IsTrial { get { return !IsKept && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("KADRAJ_SETTINGS")); } }
        /// <summary>For the test of the file: it lies beside those other settings then.</summary>
        internal static bool IsKept;
        /// <summary>The last time it could not be written: the file is older than what is known here.</summary>
        static bool isUnsaved;

        internal static string FileName { get { return Path.Combine(Path.GetDirectoryName(Settings.FileName), "chatgpt.bin"); } }

        static ChatGptRecord Record
        {
            get
            {
                if (record == null) record = Load();
                return record;
            }
        }

        static ChatGptRecord Load()
        {
            try
            {
                if (!IsTrial && File.Exists(FileName))
                    return Json.To<ChatGptRecord>(Json.Parse(Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(FileName), null, DataProtectionScope.CurrentUser))))
                        ?? new ChatGptRecord();
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (CryptographicException) { }          // from another computer: nobody can read it here
            catch (FormatException) { }
            return new ChatGptRecord();
        }

        /// <summary>Encrypted, for this user on this computer only. Throws UserException.</summary>
        static void Keep(ChatGptRecord r)
        {
            record = r;
            if (IsTrial) return;
            isUnsaved = true;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FileName));
                byte[] data = ProtectedData.Protect(Encoding.UTF8.GetBytes(Json.Write(Json.From(r), false)), null, DataProtectionScope.CurrentUser);
                string fresh = FileName + ".new";
                File.WriteAllBytes(fresh, data);
                Files.Move(fresh, FileName);
                isUnsaved = false;
            }
            catch (IOException e) { throw Unkept(e); }
            catch (UnauthorizedAccessException e) { throw Unkept(e); }
            catch (CryptographicException e) { throw Unkept(e); }
        }

        static UserException Unkept(Exception e)
        {
            return new UserException(UserException.Describe(e, Text.Get("ChatGPT girişin bu bilgisayara kaydedilemedi.")));
        }

        public static bool IsConnected
        {
            get { lock (working) return Record.Refresh.Length > 0; }
        }

        /// <summary>Somebody was signed in before and is not now: next time OpenAI expects the same account, unless another one is asked for.</summary>
        public static bool KnowsAccount
        {
            get { lock (working) return Record.Refresh.Length == 0 && Record.Client.Length > 0; }
        }

        /// <summary>The address of the account, but only its beginning and its end: the window may be seen in a stream. "" if it is not known.</summary>
        public static string Account
        {
            get { lock (working) return Hidden(Record.Mail); }
        }

        internal static string Hidden(string mail)
        {
            int at = mail.IndexOf('@');
            return at < 1 ? "" : mail.Substring(0, 1) + "•••" + mail.Substring(at);
        }

        // ------------------------------------------------------------------ Signing in

        static Uri Address(string path)
        {
            return new Uri(Question.Home("KADRAJ_CHATGPT_URL", Issuer), path);
        }

        static string Word(int bytes)
        {
            byte[] b = new byte[bytes];
            using (RandomNumberGenerator random = RandomNumberGenerator.Create()) random.GetBytes(b);
            return Plain(b);
        }

        /// <summary>base64url</summary>
        static string Plain(byte[] b)
        {
            return Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        static byte[] Bytes(string plain)
        {
            string s = plain.Replace('-', '+').Replace('_', '/');
            return Convert.FromBase64String(s.PadRight((s.Length + 3) / 4 * 4, '='));
        }

        /// <summary>
        /// Opens the browser and waits for the user. Throws OperationCanceledException also if they decline or do not come
        /// back; UserException if it is not possible.
        /// </summary>
        /// <param name="open">Opens the page, on whatever thread it is called</param>
        /// <param name="isOther">Not with the account that is known here, but with another one</param>
        public static void SignIn(Action<string> open, CancellationToken cancel, bool isOther = false)
        {
            // One that was given up a moment ago needs that long to end.
            if (!signing.Wait(3000, cancel)) throw new UserException(Text.Get("ChatGPT girişi başka bir pencerede zaten açık. Onu tamamla ya da vazgeç."));
            try
            {
                SignInNow(open, cancel, isOther);
            }
            finally
            {
                signing.Release();
            }
        }

        static void SignInNow(Action<string> open, CancellationToken cancel, bool isOther)
        {
            ChatGptRecord known;
            lock (working)
            {
                known = Json.Copy(Record);
                if (known.Host.Length == 0)
                {
                    // Always the same from now on, whatever comes of this sign-in.
                    known.Host = "urn:uuid:" + Guid.NewGuid().ToString("D");
                    Keep(Json.Copy(known));
                }
                if (isOther) known = new ChatGptRecord { Host = known.Host };
            }
            bool isNew = known.Client.Length == 0;
            string state = Word(32), nonce = Word(32), proof = Word(48), hash;
            using (SHA256 sha = SHA256.Create()) hash = Plain(sha.ComputeHash(Encoding.ASCII.GetBytes(proof)));
            using (Callback callback = new Callback(state))
            {
                Dictionary<string, string> question = new Dictionary<string, string>
                {
                    { "client_id", isNew ? Newcomer : known.Client }, { "ext_agent_host_id", known.Host }, { "response_type", "code" }, { "redirect_uri", callback.Address },
                    { "scope", "openid profile email offline_access resource.invoke " + Plan }, { "resource", Resource }, { "state", state }, { "nonce", nonce },
                    { "code_challenge_method", "S256" }, { "code_challenge", hash }
                };
                if (isNew) question["agent_name_hint"] = "Kadraj";
                else if (known.Mail.Length > 0) question["login_hint"] = known.Mail;
                if (!isNew && known.HasDeclined) question["prompt"] = "consent";
                StringBuilder address = new StringBuilder(Address("/api/accounts/authorize").AbsoluteUri);
                char next = '?';
                foreach (KeyValuePair<string, string> field in question)
                {
                    address.Append(next).Append(field.Key).Append('=').Append(Uri.EscapeDataString(field.Value));
                    next = '&';
                }
                open(address.ToString());
                Dictionary<string, string> answer = callback.Wait(Patience, cancel);
                string code, client;
                if (answer == null || !answer.TryGetValue("code", out code)) throw new OperationCanceledException();
                answer.TryGetValue("client_id", out client);
                if (isNew ? string.IsNullOrEmpty(client) || client == Newcomer : !string.IsNullOrEmpty(client) && client != known.Client) throw Unfinished();
                if (isNew)
                {
                    // Even if the rest goes wrong: the next time Kadraj need not introduce itself to this account again.
                    known.Client = client;
                    lock (working)
                    {
                        cancel.ThrowIfCancellationRequested();
                        Keep(Json.Copy(known));
                    }
                }

                DateTime asked = DateTime.UtcNow;
                Dictionary<string, object> given = Question.Post(Address("/api/accounts/oauth/token"), new Dictionary<string, string>
                {
                    { "grant_type", "authorization_code" }, { "client_id", known.Client }, { "code", code }, { "code_verifier", proof },
                    { "redirect_uri", callback.Address }, { "resource", Resource }
                }, cancel);
                bool isTaken = false;
                try
                {
                    Dictionary<string, object> who = Verify(Question.Word(given, "id_token"), Question.Get(Address("/.well-known/jwks.json"), null, cancel), known.Client, nonce);
                    string account = Question.Word(who, "sub") ?? "";
                    if (account.Length == 0) throw Unfinished();
                    if (known.Account.Length > 0 && known.Account != account)
                        throw new UserException(Text.Get("Bu, daha önce bağladığın ChatGPT hesabı değil. Bununla devam etmek için “Başka Bir Hesapla Gir” düğmesini kullan."));
                    known.Account = account;
                    known.Mail = Question.Word(who, "email") ?? "";
                    known.HasDeclined = Array.IndexOf((Question.Word(given, "scope") ?? "").Split(' '), Plan) < 0;
                    lock (working)
                    {
                        // From here on it counts. Whoever has given up before that is not signed in.
                        cancel.ThrowIfCancellationRequested();
                        if (Record.Client != known.Client || Record.Refresh.Length > 0) throw Unfinished();
                        if (known.HasDeclined)
                        {
                            // They are who they are, but have not allowed that.
                            Keep(known);
                            throw new UserException(Text.Get("ChatGPT planının kullanılmasına izin verilmemiş. Yeniden bağlanıp izin verebilir ya da kendi anahtarını kullanabilirsin."));
                        }
                        isTaken = true;
                        Take(known, given, asked);
                    }
                }
                finally
                {
                    // Nobody uses this sign-in, so nobody else shall either.
                    string unused = Question.Word(given, "refresh_token");
                    if (!isTaken && !string.IsNullOrEmpty(unused)) Job.Finish(delegate { Revoke(known.Client, unused); }, 0);
                }
            }
        }

        static UserException Unfinished()
        {
            return new UserException(Text.Get("OpenAI girişi tamamlamadı. Biraz sonra yeniden dene."));
        }

        /// <summary>Remembers what was given. The old words are worth nothing any more from now on.</summary>
        static void Take(ChatGptRecord r, Dictionary<string, object> given, DateTime asked)
        {
            string fresh = Question.Word(given, "access_token"), refresh = Question.Word(given, "refresh_token");
            if (string.IsNullOrEmpty(fresh)) throw Unfinished();
            if (!string.IsNullOrEmpty(refresh)) r.Refresh = refresh;
            if (r.Refresh.Length == 0) throw Unfinished();
            pass = fresh;
            until = asked.AddSeconds(Math.Max(60, Question.Number(given, "expires_in")));
            Keep(r);
        }

        /// <summary>Whether OpenAI has really written this, for Kadraj, and in answer to this very question. Returns what it says about the user.</summary>
        internal static Dictionary<string, object> Verify(string token, Dictionary<string, object> keys, string client, string nonce)
        {
            try
            {
                string[] parts = (token ?? "").Split('.');
                if (parts.Length != 3) throw Unfinished();
                Dictionary<string, object> head = Json.Parse(Encoding.UTF8.GetString(Bytes(parts[0]))) as Dictionary<string, object>,
                    who = Json.Parse(Encoding.UTF8.GetString(Bytes(parts[1]))) as Dictionary<string, object>;
                Dictionary<string, object> key = Question.List(keys, "keys").ConvertAll(k => k as Dictionary<string, object>)
                    .Find(k => k != null && Question.Word(k, "kty") == "RSA" && Question.Word(k, "kid") == Question.Word(head, "kid"));
                if (Question.Word(head, "alg") != "RS256" || key == null) throw Unfinished();
                using (RSACryptoServiceProvider rsa = new RSACryptoServiceProvider())
                {
                    rsa.PersistKeyInCsp = false;
                    rsa.ImportParameters(new RSAParameters { Modulus = Bytes(Question.Word(key, "n") ?? ""), Exponent = Bytes(Question.Word(key, "e") ?? "") });
                    if (!rsa.VerifyData(Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]), Bytes(parts[2]), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)) throw Unfinished();
                }
                object audience;
                who.TryGetValue("aud", out audience);
                List<object> several = audience as List<object>;
                bool isForUs = several != null ? several.Contains(client) : client.Equals(audience as string);
                if (Question.Word(who, "iss") != Issuer || !isForUs || Question.Word(who, "nonce") != nonce) throw Unfinished();
                // Clocks are often a few minutes wrong.
                double end = Question.Number(who, "exp"), now = (DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
                if (end + 600 < now) throw new UserException(Text.Get("Giriş tamamlanamadı: bilgisayarının saati yanlış görünüyor. Windows ayarlarından düzeltip yeniden dene."));
                return who;
            }
            catch (FormatException) { throw Unfinished(); }
            catch (CryptographicException) { throw Unfinished(); }
        }

        // ------------------------------------------------------------------ Being signed in

        /// <summary>The pass for the next question. Throws SignedOutException, RefusedException or NoAnswerException.</summary>
        /// <param name="isRefused">The last one was not accepted.</param>
        public static string Pass(bool isRefused, CancellationToken cancel)
        {
            lock (renewing)
            {
                string client, refresh;
                lock (working)
                {
                    client = Record.Client;
                    refresh = Record.Refresh;
                    if (refresh.Length == 0) throw new SignedOutException();
                    if (!isRefused && pass != null && DateTime.UtcNow < until.AddMinutes(-5)) return pass;
                    LookAgain();
                    refresh = Record.Refresh;
                }
                cancel.ThrowIfCancellationRequested();
                DateTime asked = DateTime.UtcNow;
                try
                {
                    // Not to be broken off: if the answer got lost, so would be the sign-in.
                    Dictionary<string, object> given = Question.Post(Address("/api/accounts/oauth/token"), new Dictionary<string, string>
                    {
                        { "grant_type", "refresh_token" }, { "client_id", client }, { "refresh_token", refresh }, { "resource", Resource }
                    }, CancellationToken.None);
                    lock (working)
                    {
                        // Meanwhile the user may have signed out. Then this one is not to be used by anybody.
                        if (Record.Refresh != refresh)
                        {
                            string unused = Question.Word(given, "refresh_token");
                            if (!string.IsNullOrEmpty(unused)) Job.Finish(delegate { Revoke(client, unused); }, 0);
                            throw new SignedOutException();
                        }
                        Take(Json.Copy(Record), given, asked);
                        return pass;
                    }
                }
                catch (RefusedException e)
                {
                    if (!IsOver(e)) throw;
                    lock (working)
                    {
                        LookAgain();
                        // Another Kadraj was faster: its word is the one that counts now.
                        if (Record.Refresh != refresh && Record.Refresh.Length > 0) return Pass(true, cancel);
                        if (Record.Refresh.Length == 0) throw new SignedOutException();
                        ChatGptRecord left = Json.Copy(Record);
                        left.Refresh = "";
                        pass = null;
                        Keep(left);
                    }
                    throw new SignedOutException();
                }
            }
        }

        static bool IsOver(RefusedException e)
        {
            foreach (string word in new[] { "invalid_grant", "invalid_refresh_token", "token_expired", "refresh_token_expired", "refresh_token_invalidated", "refresh_token_reused" })
                if (e.Is(word)) return true;
            return false;
        }

        /// <summary>
        /// Two Kadraj share this file if the one from the Store lies beside the other. If that one has fetched a new pass since,
        /// only its word is good. A file that cannot be read says nothing at all, and neither does one that this Kadraj could not write.
        /// </summary>
        static void LookAgain()
        {
            if (IsTrial || isUnsaved) return;
            ChatGptRecord other = Load();
            if (other.Refresh.Length == 0 || other.Client != Record.Client || other.Refresh == Record.Refresh) return;
            record = other;
            pass = null;
        }

        /// <summary>
        /// Forgets the sign-in and tells OpenAI so, in the background; Kadraj does not quit before that has arrived. Which account it
        /// was stays known by a number, without its address, so that Kadraj need not introduce itself to it again. Never throws.
        /// </summary>
        /// <param name="unsure">OpenAI has not confirmed it. Any thread.</param>
        /// <returns>False: the sign-in is still in a file on this computer.</returns>
        public static bool SignOut(Action unsure = null)
        {
            string client, refresh;
            bool isGone = Drop(out client, out refresh);
            if (refresh.Length > 0) Job.Finish(delegate { if (!Revoke(client, refresh) && unsure != null) unsure(); }, 0);
            return isGone;
        }

        /// <summary>
        /// The end of Kadraj on this computer: signs out, and takes away the file as well. It waits a moment for OpenAI, because the
        /// program ends right after that. Throws IOException and UnauthorizedAccessException.
        /// </summary>
        public static void Forget()
        {
            string client, refresh;
            Drop(out client, out refresh);
            if (refresh.Length > 0) Task.Run(() => Revoke(client, refresh)).Wait(TimeSpan.FromSeconds(4));
            lock (working) record = null;
            foreach (string file in new[] { FileName, FileName + ".new" }) if (File.Exists(file)) File.Delete(file);
        }

        static bool Drop(out string client, out string refresh)
        {
            lock (working)
            {
                client = Record.Client;
                refresh = Record.Refresh;
                pass = null;
                ChatGptRecord left = Json.Copy(Record);
                left.Refresh = left.Mail = "";
                try
                {
                    Keep(left);
                    return true;
                }
                catch (UserException) { }
                // It cannot be written. Then perhaps it can be deleted: next time nobody must be signed in.
                for (int tried = 1; ; tried++)
                {
                    try
                    {
                        foreach (string file in new[] { FileName, FileName + ".new" }) if (File.Exists(file)) File.Delete(file);
                        return true;
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                    if (tried == 3) return false;
                    Thread.Sleep(100);
                }
            }
        }

        /// <summary>Tells OpenAI that this sign-in is over. False: they have not confirmed it.</summary>
        static bool Revoke(string client, string refresh)
        {
            for (int tried = 1; ; tried++)
            {
                try
                {
                    Question.Post(Address("/api/accounts/oauth/revoke"), new Dictionary<string, string>
                    {
                        { "token", refresh }, { "token_type_hint", "refresh_token" }, { "client_id", client }
                    }, CancellationToken.None);
                    return true;
                }
                catch (RefusedException e)
                {
                    if (e.Status < 500 && e.Status != 429) return false;
                }
                catch (NoAnswerException) { }
                if (tried == 3) return false;
                Thread.Sleep(Talk.Hurry ? 0 : tried * 1500);
            }
        }
    }
}
