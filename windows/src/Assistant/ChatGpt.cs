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
        static ChatGptRecord record;
        /// <summary>Good for an hour; never written anywhere.</summary>
        static string pass;
        static DateTime until;

        // ------------------------------------------------------------------ What is remembered

        static bool IsTrial { get { return !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("KADRAJ_SETTINGS")); } }

        static string FileName { get { return Path.Combine(Path.GetDirectoryName(Settings.FileName), "chatgpt.bin"); } }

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
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FileName));
                byte[] data = ProtectedData.Protect(Encoding.UTF8.GetBytes(Json.Write(Json.From(r), false)), null, DataProtectionScope.CurrentUser);
                string fresh = FileName + ".new";
                File.WriteAllBytes(fresh, data);
                if (File.Exists(FileName)) File.Replace(fresh, FileName, null);
                else File.Move(fresh, FileName);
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
        public static void SignIn(Action<string> open, CancellationToken cancel)
        {
            ChatGptRecord known;
            lock (working)
            {
                known = Json.Copy(Record);
                if (known.Host.Length == 0) known.Host = "urn:uuid:" + Guid.NewGuid().ToString("D");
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
                if (isNew) known.Client = client;

                DateTime asked = DateTime.UtcNow;
                Dictionary<string, object> given = Question.Post(Address("/api/accounts/oauth/token"), new Dictionary<string, string>
                {
                    { "grant_type", "authorization_code" }, { "client_id", known.Client }, { "code", code }, { "code_verifier", proof },
                    { "redirect_uri", callback.Address }, { "resource", Resource }
                }, cancel);
                Dictionary<string, object> who = Verify(Question.Word(given, "id_token"), Question.Get(Address("/.well-known/jwks.json"), null, cancel), known.Client, nonce);
                string account = Question.Word(who, "sub") ?? "";
                if (account.Length == 0) throw Unfinished();
                if (known.Account.Length > 0 && known.Account != account)
                    throw new UserException(Text.Get("Bu, daha önce bağladığın ChatGPT hesabı değil. Başka bir hesap kullanmak için önce bağlantıyı kes."));
                known.Account = account;
                known.Mail = Question.Word(who, "email") ?? "";
                lock (working)
                {
                    if (Array.IndexOf((Question.Word(given, "scope") ?? "").Split(' '), Plan) < 0)
                    {
                        // They are who they are, but have not allowed that.
                        known.Refresh = "";
                        Keep(known);
                        throw new UserException(Text.Get("ChatGPT planının kullanılmasına izin verilmemiş. Yeniden bağlanıp izin verebilir ya da kendi anahtarını kullanabilirsin."));
                    }
                    Take(known, given, asked);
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
                        // Meanwhile the user may have signed out.
                        if (Record.Refresh != refresh) throw new SignedOutException();
                        Take(Json.Copy(Record), given, asked);
                        return pass;
                    }
                }
                catch (RefusedException e)
                {
                    if (!IsOver(e)) throw;
                    lock (working)
                    {
                        if (Record.Refresh != refresh) throw new SignedOutException();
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

        /// <summary>Forgets the account and tells OpenAI so. Whether that arrives does not matter: nothing is left here to use.</summary>
        public static void SignOut()
        {
            Leave();
        }

        /// <summary>
        /// The end of Kadraj on this computer: signs out, and takes away the file as well. It waits a moment for OpenAI, because the
        /// program ends right after that. Throws IOException and UnauthorizedAccessException.
        /// </summary>
        public static void Forget()
        {
            try
            {
                Leave().Wait(TimeSpan.FromSeconds(4));
            }
            catch (UserException) { }           // it cannot be written; then perhaps it can be deleted
            foreach (string file in new[] { FileName, FileName + ".new" }) if (File.Exists(file)) File.Delete(file);
        }

        static Task Leave()
        {
            string client, refresh;
            lock (working)
            {
                client = Record.Client;
                refresh = Record.Refresh;
                pass = null;
                Keep(new ChatGptRecord { Host = Record.Host });
            }
            if (refresh.Length == 0) return Task.FromResult(true);
            return Task.Run(delegate
            {
                try
                {
                    Question.Post(Address("/api/accounts/oauth/revoke"), new Dictionary<string, string>
                    {
                        { "token", refresh }, { "token_type_hint", "refresh_token" }, { "client_id", client }
                    }, CancellationToken.None);
                }
                catch (RefusedException) { }
                catch (NoAnswerException) { }
            });
        }
    }
}
