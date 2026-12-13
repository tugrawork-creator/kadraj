using System;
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
            Keeps(false);
            Tell();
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
