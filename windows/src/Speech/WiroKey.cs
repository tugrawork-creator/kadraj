using System;
using Kadraj.Interop;

namespace Kadraj.Speech
{
    /// <summary>
    /// The user's own key for wiro.ai. It lies in the credential store of Windows and nowhere else: in no settings file,
    /// no project, no log, and no message shows it.
    /// </summary>
    sealed class WiroKey
    {
        const string Target = "Kadraj/Wiro";

        public readonly string Key, Secret;

        public WiroKey(string key, string secret)
        {
            Key = key;
            Secret = secret;
        }

        /// <summary>Whoever tries out Kadraj with other settings (like the tests) gets a store that ends with the program.</summary>
        static bool IsTrial { get { return !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("KADRAJ_SETTINGS")); } }
        static string trial;

        /// <summary>Null: there is none yet.</summary>
        public static WiroKey Load()
        {
            string stored = IsTrial ? trial : Credentials.Read(Target);
            if (string.IsNullOrEmpty(stored)) return null;
            string[] parts = stored.Split('\n');
            return new WiroKey(parts[0], parts.Length > 1 ? parts[1] : "");
        }

        /// <summary>Throws Win32Exception.</summary>
        public void Save()
        {
            string text = Secret.Length > 0 ? Key + "\n" + Secret : Key;
            if (IsTrial) trial = text;
            else Credentials.Write(Target, "wiro.ai", text);
        }

        public static void Delete()
        {
            if (IsTrial) trial = null;
            else Credentials.Delete(Target);
        }

        /// <summary>What was pasted without what often comes along: spaces, line breaks, quotes. Null if it cannot be a key.</summary>
        public static string Clean(string pasted)
        {
            string s = (pasted ?? "").Trim().Trim('"', '\'', '“', '”', '`').Trim();
            if (s.Length < 8 || s.Length > 300) return null;
            foreach (char c in s) if (c <= ' ' || c > '~') return null;
            return s;
        }
    }
}
