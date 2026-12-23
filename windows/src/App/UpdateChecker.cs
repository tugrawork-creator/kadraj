using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Threading.Tasks;
using System.Windows;
using Kadraj.Design;
using Kadraj.Interop;
using Kadraj.Models;
using Kadraj.Recorder;

namespace Kadraj.App
{
    /// <summary>
    /// Tells the user that a newer Kadraj is out. Never downloads or installs anything by itself.
    ///
    /// Once a day it asks GitHub for the latest release. All it takes from the answer is a version number, and the page
    /// it opens is fixed: whatever comes back, Kadraj can neither show nor open anything else.
    ///
    /// The Kadraj of the Microsoft Store never asks: the Store brings its updates.
    /// </summary>
    sealed class UpdateChecker
    {
        public static readonly UpdateChecker Shared = new UpdateChecker();

        const string DownloadPage = "https://kadraj.space", LatestRelease = "https://api.github.com/repos/tugrawork-creator/kadraj/releases/latest";
        const int MaximumBytes = 1000000;
        const string NotForWindows = "0";
        const double Day = 86400, DismissalTime = 7 * Day;

        static Settings Settings { get { return Settings.Shared; } }

        bool isStarted;

        /// <summary>A version such as "2.0.1" when a newer Kadraj is out and the user has not put it off; else null.</summary>
        public string AvailableVersion { get; private set; }
        public bool IsChecking { get; private set; }
        public event Action Changed;

        UpdateChecker()
        {
            Update();
        }

        /// <summary>"2.0" or "2.0.1"</summary>
        public static string CurrentVersion
        {
            get
            {
                Version v = typeof(UpdateChecker).Assembly.GetName().Version;
                return v.Build > 0 ? v.ToString(3) : v.ToString(2);
            }
        }

        /// <summary>Begins the daily check. Not called in developer commands.</summary>
        public async void Start()
        {
            if (isStarted || StorePackage.IsOurs) return;
            isStarted = true;
            await Task.Delay(10000);        // not while the program is busy starting
            while (true)
            {
                if (Settings.AutomaticUpdates && !IsChecking && !RecordingCoordinator.Shared.IsBusy && IsDue(Settings.LastCheck)) await Check();
                await Task.Delay(3600000);
            }
        }

        public static void OpenDownloadPage()
        {
            Outside.Open(DownloadPage);
        }

        /// <summary>"Later": hides the notice about this version for a week.</summary>
        public void Dismiss()
        {
            Settings.DismissedVersion = Settings.LatestVersion;
            Settings.DismissedAt = Timestamp.Now;
            Settings.Save();
            Update();
        }

        /// <summary>For the menu: always answers, even if there is nothing new.</summary>
        public async void CheckNow(Window owner)
        {
            if (IsChecking) return;
            IsChecking = true;
            string latest = await Check();
            IsChecking = false;
            if (RecordingCoordinator.Shared.IsBusy) return;     // a recording has begun meanwhile
            if (latest == null)
            {
                Dialog.Tell(owner, Text.Get("Güncellemeler denetlenemedi"), Text.Get("İnternet bağlantını kontrol edip biraz sonra yeniden dene."));
                return;
            }
            if (!IsNewer(latest, CurrentVersion))
            {
                Dialog.Tell(owner, Text.Get("Kadraj güncel"), Text.Format("En yeni sürümü kullanıyorsun: %@", CurrentVersion));
                return;
            }
            int answer = Dialog.Ask(owner, Text.Format("Kadraj %@ çıktı", latest), Text.Format("Sende %@ var. Yeni sürümü kadraj.space adresinden indirebilirsin.", CurrentVersion),
                new[] { Text.Get("İndirme Sayfasını Aç"), Text.Get("Daha Sonra") });
            if (answer == 0) OpenDownloadPage();
            else Dismiss();
        }

        static bool IsDue(Timestamp? lastCheck)
        {
            if (!lastCheck.HasValue) return true;
            // A last check in the future means that the clock was wrong; don't wait for that day to come.
            double passed = Timestamp.Now.Seconds - lastCheck.Value.Seconds;
            return passed < 0 || passed >= Day;
        }

        /// <summary>The version of the latest release, "0" if that one is not for Windows; null if it could not be found out.</summary>
        async Task<string> Check()
        {
            Timestamp? previous = Settings.LastCheck;
            Settings.LastCheck = Timestamp.Now;
            string version = null;
            try
            {
                version = VersionOf(await Task.Run(delegate { return Fetch(); }));
                if (version != null && version != NotForWindows) Settings.LatestVersion = version;
            }
            catch (WebException e)
            {
                // Nothing was sent: try again in an hour.
                if (e.Status == WebExceptionStatus.NameResolutionFailure || e.Status == WebExceptionStatus.ConnectFailure) Settings.LastCheck = previous;
            }
            catch (IOException) { }
            catch (FormatException) { }
            catch (Exception e)
            {
                CrashLog.Write(e);      // nothing that the user should be bothered with
            }
            Settings.Save();
            Update();
            return version;
        }

        public void Update()
        {
            // Remembered, so that the notice is still there when Kadraj is opened again before the next check.
            Timestamp? at = Settings.DismissedAt;
            double passed = at.HasValue ? Timestamp.Now.Seconds - at.Value.Seconds : -1;
            string seen = passed >= 0 && passed < DismissalTime ? Settings.DismissedVersion : "0";
            string latest = Settings.LatestVersion;
            AvailableVersion = !StorePackage.IsOurs && IsNewer(latest, CurrentVersion) && IsNewer(latest, seen) ? latest : null;
            Action changed = Changed;
            if (changed != null) changed();
        }

        // ------------------------------------------------------------------ Versions

        /// <summary>The numbers of "1.0.2" or "v1.0.2"; null for anything that is more than digits and dots.</summary>
        public static List<int> Numbers(string version)
        {
            string digits = version.StartsWith("v", StringComparison.Ordinal) ? version.Substring(1) : version;
            if (digits.Length == 0 || digits.Length > 20) return null;
            List<int> numbers = new List<int>();
            foreach (string part in digits.Split('.'))
            {
                int number;
                foreach (char c in part) if (c < '0' || c > '9') return null;
                if (!int.TryParse(part, out number)) return null;
                numbers.Add(number);
            }
            return numbers;
        }

        /// <summary>1.0.10 is newer than 1.0.9, and 1.0.1 is the same as v1.0.1. False for anything that is not a version.</summary>
        public static bool IsNewer(string version, string than)
        {
            List<int> a = Numbers(version), b = Numbers(than.Length == 0 ? "0" : than);
            if (a == null || b == null) return false;
            for (int i = 0; i < Math.Max(a.Count, b.Count); i++)
            {
                int x = i < a.Count ? a[i] : 0, y = i < b.Count ? b[i] : 0;
                if (x != y) return x > y;
            }
            return false;
        }

        /// <summary>
        /// GitHub's answer -> "2.0.1"; "0" for a release that brings nothing for Windows; null for drafts, test versions
        /// and everything that does not look like a release.
        /// </summary>
        public static string VersionOf(string answer)
        {
            Dictionary<string, object> release = Json.Parse(answer) as Dictionary<string, object>;
            object tag, draft, test, assets;
            if (release == null || !release.TryGetValue("tag_name", out tag) || !(tag is string)) return null;
            if (!release.TryGetValue("draft", out draft) || !false.Equals(draft) || !release.TryGetValue("prerelease", out test) || !false.Equals(test)) return null;
            bool forWindows = false;
            if (release.TryGetValue("assets", out assets) && assets is List<object>)
                foreach (object a in (List<object>)assets)
                {
                    Dictionary<string, object> asset = a as Dictionary<string, object>;
                    object name;
                    if (asset != null && asset.TryGetValue("name", out name) && name is string && ((string)name).IndexOf("windows", StringComparison.OrdinalIgnoreCase) >= 0) forWindows = true;
                }
            List<int> numbers = Numbers((string)tag);
            return numbers == null ? null : forWindows ? string.Join(".", numbers) : NotForWindows;
        }

        // ------------------------------------------------------------------ Network

        /// <summary>No cookies, no cache, nothing left behind.</summary>
        static string Fetch()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            HttpWebRequest r = (HttpWebRequest)WebRequest.Create(LatestRelease);
            r.Accept = "application/vnd.github+json";
            r.UserAgent = "Kadraj";             // GitHub wants one; it tells nothing about the user
            r.Timeout = r.ReadWriteTimeout = 10000;
            r.AllowAutoRedirect = false;
            r.CachePolicy = new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.BypassCache);
            using (HttpWebResponse response = (HttpWebResponse)r.GetResponse())
            using (Stream s = response.GetResponseStream())
            using (MemoryStream m = new MemoryStream())
            {
                if (response.StatusCode != HttpStatusCode.OK) return "";
                byte[] buffer = new byte[16384];
                int n;
                while ((n = s.Read(buffer, 0, buffer.Length)) > 0)
                {
                    m.Write(buffer, 0, n);
                    if (m.Length > MaximumBytes) return "";
                }
                return System.Text.Encoding.UTF8.GetString(m.ToArray());
            }
        }
    }
}
