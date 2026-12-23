using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Interop;

namespace Kadraj.Shield
{
    /// <summary>
    /// Words that the user never wants to be seen: their name, their street, the name of a customer. The shield covers them in a
    /// stream, and the searches in a recording and in a screenshot find them, too. A list of all that somebody wants to hide does
    /// not belong into a file that any program can read: it lies where Windows keeps passwords.
    /// </summary>
    static class NeverShown
    {
        const string Target = "Kadraj/never-shown";
        /// <summary>Windows takes 2560 bytes, and a letter can need three of them.</summary>
        const int Most = 800;
        /// <summary>Shorter ones would be found everywhere.</summary>
        public const int Shortest = 3;

        /// <summary>As for the keys of streams: whoever tries out Kadraj with other settings gets a store that ends with the program.</summary>
        static bool IsTrial { get { return !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("KADRAJ_SETTINGS")); } }
        static readonly object gate = new object();
        static string[] words;

        /// <summary>Another array each time they have changed; nobody changes one. Any thread.</summary>
        public static string[] Words
        {
            get
            {
                lock (gate) return words ?? (words = Divide(IsTrial ? "" : Credentials.Read(Target) ?? ""));
            }
        }

        static string[] Divide(string text)
        {
            return text.Split(',', ';', '\n').Select(w => w.Trim()).Where(w => w.Count(char.IsLetterOrDigit) >= Shortest).Distinct(StringComparer.CurrentCultureIgnoreCase).ToArray();
        }

        /// <param name="text">With commas between them</param>
        /// <exception cref="Win32Exception">They cannot be kept. Then those from before still count.</exception>
        public static void Keep(string text)
        {
            string[] next = Divide(text);
            string all = string.Join(", ", next);
            if (!IsTrial)
            {
                if (next.Length > 0) Credentials.Write(Target, "Kadraj", all);
                else if (!Credentials.Delete(Target)) throw new Win32Exception();
            }
            lock (gate) words = next;
        }

        /// <summary>Whoever removes Kadraj does not leave them behind.</summary>
        public static void Forget()
        {
            if (!IsTrial) Credentials.Delete(Target);
            lock (gate) words = new string[0];
        }

        /// <summary>What stands on a button that leads here.</summary>
        public static string Title
        {
            get { return Words.Length == 0 ? Text.Get("Asla Görünmesin…") : Text.Format("Asla görünmesin: %lld söz", Words.Length); }
        }

        /// <summary>Lets the user change them. False: nothing has changed.</summary>
        public static bool Edit(Window owner)
        {
            string before = string.Join(", ", Words);
            string text = Dialog.Input(owner, Text.Get("Asla görünmesin"), before, Text.Get("Kaydet"),
                Text.Get("Adın, sokağın, çalıştığın yer… Sözleri virgülle ayır. Yayında, kayıtta ve ekran görüntüsünde aranırken bunlar da kapatılır. Windows'un kimlik kasasında saklanır."));
            if (text == null || text == before) return false;
            if (string.Join(", ", Divide(text)).Length > Most)
            {
                Dialog.Tell(owner, Text.Get("Bu kadar uzun bir liste saklanamıyor"), Text.Get("Birkaç sözü çıkarıp yeniden dene."));
                return false;
            }
            try
            {
                Keep(text);
                return true;
            }
            catch (Win32Exception e)
            {
                Dialog.Tell(owner, Text.Get("Sözler saklanamadı"), e.Message);
                return false;
            }
        }
    }
}
