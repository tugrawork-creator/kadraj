using System;
using System.Windows;
using Kadraj.App;

namespace Kadraj.Speech
{
    /// <summary>
    /// The account at wiro.ai that the user's key belongs to, the same for all windows. Nobody is asked about it before
    /// the user connects it or has something done there. Thread of the interface.
    /// </summary>
    static class WiroAccount
    {
        public const string NewProject = "https://wiro.ai/panel/project/new", Projects = "https://wiro.ai/panel/project", Deposit = "https://wiro.ai/panel/wallet/deposit/credit-card";

        /// <summary>US dollars. With less in the account no task begins.</summary>
        public const double Least = 0.5;

        static WiroKey key;
        static bool isLoaded;

        /// <summary>Connected, not connected any more, or other numbers. It outlives the windows: they must let go of it.</summary>
        public static event Action Changed;

        /// <summary>Null: not connected.</summary>
        public static WiroKey Key
        {
            get
            {
                if (!isLoaded) key = WiroKey.Load();
                isLoaded = true;
                return key;
            }
        }

        /// <summary>US dollars; null: not known since Kadraj was started</summary>
        public static double? Balance { get; private set; }

        /// <summary>The key may not delete what was sent, so it stays at Wiro for a month.</summary>
        public static bool KeepsFiles { get { return Settings.Shared.WiroKeepsFiles; } }

        /// <summary>For the user: what has become of something that was given up; null: there is nothing to say about it.</summary>
        public static string Notice { get; private set; }

        /// <summary>The key works. Throws Win32Exception if Windows cannot store it; then nothing has changed.</summary>
        public static void Connect(WiroKey tried, double balance, bool keepsFiles)
        {
            tried.Save();
            key = tried;
            isLoaded = true;
            Balance = balance;
            Keeps(keepsFiles);
            Tell();
        }

        public static void Disconnect()
        {
            WiroKey.Delete();
            key = null;
            isLoaded = true;
            Balance = null;
            Notice = null;
            Keeps(false);
            Tell();
        }

        /// <summary>Something new is done there: what was before is no news any more.</summary>
        public static void Begins()
        {
            Notice = null;
            Tell();
        }

        /// <summary>From any thread: somebody has changed their mind, or nothing was heard of a task any more. Now it is over.</summary>
        /// <param name="cost">What it has cost nevertheless, US dollars</param>
        /// <param name="mayDelete">Whether the key may delete what was sent; null = nobody knows</param>
        public static void HasGivenUp(double cost, bool hasLeftSound, bool? mayDelete)
        {
            string news = ((cost > 0 ? Text.Get("Vazgeçilen bir iş durdurulamadan Wiro'da bitti.") + Spent(cost) : "") + Leftovers(hasLeftSound, mayDelete)).Trim();
            if (news.Length == 0) return;
            Application app = Application.Current;
            if (app == null)                    // only in tests, or at the very end
            {
                Notice = news;
                return;
            }
            // Nobody waits for that: the thread of the interface may have other things to do.
            app.Dispatcher.BeginInvoke((Action)delegate
            {
                Notice = news;
                Tell();
                if (cost > 0) WasUsed();
            });
        }

        /// <summary>What something has cost (US dollars), as a sentence that follows another one; "" if it was nothing.</summary>
        public static string Spent(double cost)
        {
            return cost > 0 ? " " + Text.Format("Wiro hesabından giden: %@.", Format.Dollars(cost)) : "";
        }

        /// <summary>What stays at Wiro, as a sentence that follows another one; "" if the sound was deleted there.</summary>
        /// <param name="mayDelete">Whether the key may do that; null = nobody knows</param>
        public static string Leftovers(bool hasLeftFiles, bool? mayDelete)
        {
            return mayDelete == false ? " " + Text.Get("Bu anahtarın silme izni olmadığı için gönderilen ses Wiro'da bir ay kalacak.")
                : hasLeftFiles ? " " + Text.Get("Gönderilen ses Wiro'dan silinemedi, bir ay orada kalacak.") : "";
        }

        /// <summary>Sound was sent there.</summary>
        /// <param name="sender">Another key may be connected by now.</param>
        /// <param name="mayDelete">Whether this one was allowed to delete it; null = nobody knows.</param>
        public static void HasSent(WiroKey sender, bool? mayDelete)
        {
            if (sender == Key && mayDelete.HasValue) Keeps(!mayDelete.Value);
            Tell();
            WasUsed();
        }

        /// <summary>Something was done there: how much is left in the account?</summary>
        public static void WasUsed()
        {
            WiroKey asked = Key;
            if (asked == null) return;
            new Job<object>("Balance", (cancel, progress) => new WiroClient(asked.Key, asked.Secret, cancel).Balance(), delegate(object balance, Exception problem)
            {
                // It is only good to know; whatever is wrong will be said when it matters.
                if (problem != null || Key != asked) return;
                Balance = (double)balance;
                Tell();
            });
        }

        static void Keeps(bool keepsFiles)
        {
            if (Settings.Shared.WiroKeepsFiles == keepsFiles) return;
            Settings.Shared.WiroKeepsFiles = keepsFiles;
            Settings.Shared.Save();
        }

        static void Tell()
        {
            if (Changed != null) Changed();
        }
    }
}
