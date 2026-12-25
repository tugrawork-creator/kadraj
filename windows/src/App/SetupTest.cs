using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Controls;
using Kadraj.Claude;
using Kadraj.Design;
using Kadraj.Library;
using Kadraj.Recorder;
using Microsoft.Win32;

namespace Kadraj.App
{
    static partial class UiTest
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
        static extern IntPtr LoadLibraryExW(string file, IntPtr reserved, uint flags);

        [DllImport("kernel32.dll", ExactSpelling = true)]
        static extern bool FreeLibrary(IntPtr module);

        /// <summary>Looks at a file for a moment and lets nobody else near it, as a virus scanner does.</summary>
        static void Hold(string file)
        {
            FileStream stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None);
            new System.Threading.Thread(delegate()
            {
                System.Threading.Thread.Sleep(700);
                stream.Dispose();
            }).Start();
        }

        static string Speeches { get { return Path.Combine(Path.GetDirectoryName(CrashLog.FileName), "speech"); } }

        /// <summary>As if something had been fetched for writing speech down</summary>
        static void Fetched()
        {
            Directory.CreateDirectory(Path.Combine(Speeches, "tr-0"));
            File.WriteAllBytes(Path.Combine(Speeches, "tr-0", "tokens.txt"), new byte[4]);
        }

        /// <summary>
        /// "--ui-setup": installs, updates and removes Kadraj in a folder of its own, and takes pictures of the questions.
        /// Opens no other Kadraj; the test of the desktop does that.
        /// </summary>
        public static int SetUp(string output)
        {
            Start(output);
            string place = Path.Combine(folder, "kurulum");
            if (Directory.Exists(place)) Directory.Delete(place, true);
            if (File.Exists(Settings.FileName)) File.Delete(Settings.FileName);
            Environment.SetEnvironmentVariable("KADRAJ_SETUP", place);
            Environment.SetEnvironmentVariable("KADRAJ_SHOTS", Path.Combine(folder, "goruntuler"));
            string films = Kadraj.Shots.ShotPast.Folder;
            Action haveFilm = delegate
            {
                Directory.CreateDirectory(films);
                foreach (string name in new[] { "a.mp4", "a.json", "b.tmp" }) File.WriteAllBytes(Path.Combine(films, name), new byte[4]);
            };
            byte[] own = File.ReadAllBytes(Setup.OwnFile);
            byte[] other = own.Concat(new byte[] { 0 }).ToArray();
            Action<byte[]> haveInstalled = delegate(byte[] content)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Setup.InstalledFile));
                File.WriteAllBytes(Setup.InstalledFile, content);
            };

            Console.WriteLine("Windows'ta eksik olanlar");
            Check(Requirements.AreMet(), "bu Windows yeterli");
            ShootDialog("missing-media", delegate { Check(!Requirements.WantsMediaFoundation(), "kapatılınca ayarlar açılmıyor"); });
            ShootDialog("missing-windows", Requirements.TellAboutWindows);

            Console.WriteLine("Sorular");
            Check(!Setup.IsInstalled && Setup.IsDue, "kurulu değil, sorulacak");
            ShootDialog("setup-install", delegate { Check(!Setup.Begin(), "kapatılınca kurmadan devam ediyor"); });
            Check(!File.Exists(Setup.InstalledFile) && !Setup.IsDue, "bir daha sormuyor");
            haveInstalled(other);
            Check(Setup.IsDue, "başka bir sürüm kuruluysa soruyor");
            ShootDialog("setup-update", delegate { Check(!Setup.Begin(), "kapatılınca güncellemeden devam ediyor"); });
            Check(File.ReadAllBytes(Setup.InstalledFile).SequenceEqual(other), "kurulu olan yerinde");
            // That one is as old as this one. Here they are not:
            ShootDialog("setup-update-versions", delegate
            {
                Dialog.Present(null, Text.Get("Kadraj güncellensin mi?"), delegate { return Welcome.ToUpdate("2.5.1", "2.6"); }, new[] { Text.Get("Güncelle"), Text.Get("Kurmadan Aç") });
            });
            ShootDialog("setup-remove", delegate { Check(Setup.Uninstall() == 1, "kapatılınca kaldırılmıyor"); });
            Check(File.Exists(Setup.InstalledFile), "kurulu olan yerinde");

            Console.WriteLine("Güncelleme");
            List<string> questions = new List<string>();
            Dialog.Robot = delegate(string title, string[] buttons)
            {
                questions.Add(title);
                return 0;
            };
            // As if it was running
            IntPtr running = LoadLibraryExW(Setup.InstalledFile, IntPtr.Zero, 0x20);
            Check(running != IntPtr.Zero, "kurulu olan kullanımda");
            Hold(Setup.InstalledFile);
            Check(Setup.Begin() && Setup.OpenedInTest == 1, "güncellenince kurulu olan açılıyor");
            Check(questions.Count == 1 && questions[0] == Text.Get("Kadraj güncellensin mi?"), "bir soru soruldu: " + string.Join(", ", questions));
            Check(File.ReadAllBytes(Setup.InstalledFile).SequenceEqual(own), "yenisi yerinde");
            FreeLibrary(running);
            Check(Directory.GetFiles(Path.GetDirectoryName(Setup.InstalledFile)).Length == 1, "klasörde başka dosya yok");
            Check(Setup.Begin() && Setup.OpenedInTest == 2 && questions.Count == 1, "aynı sürüm sormadan açılıyor");

            Console.WriteLine("Windows'taki yeri");
            Check(string.Equals(Setup.TargetOf(Setup.ShortcutFile), Setup.InstalledFile, StringComparison.OrdinalIgnoreCase), "kısayol: " + Setup.TargetOf(Setup.ShortcutFile));
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(Setup.RegistryPath))
            {
                Check(key != null, "uygulama listesinde");
                if (key != null)
                {
                    foreach (string name in key.GetValueNames()) Console.WriteLine("    " + name + " = " + key.GetValue(name));
                    Check((string)key.GetValue("DisplayVersion") == UpdateChecker.CurrentVersion, "sürümü");
                    Check((string)key.GetValue("UninstallString") == "\"" + Setup.InstalledFile + "\" --uninstall", "kaldırma komutu");
                }
            }

            Console.WriteLine("Kaldırma");
            Settings.Shared.Save();
            string signIn = Path.Combine(Path.GetDirectoryName(Settings.FileName), "chatgpt.bin");
            foreach (string file in new[] { signIn, signIn + ".new" }) File.WriteAllBytes(file, new byte[8]);
            Kadraj.Assistant.Accounts.Connect(Kadraj.Assistant.Way.OpenAi, FakeMinds.OpenAiKey);
            Kadraj.Assistant.Accounts.Connect(Kadraj.Assistant.Way.Claude, FakeMinds.ClaudeKey);
            questions.Clear();
            running = LoadLibraryExW(Setup.InstalledFile, IntPtr.Zero, 0x20);
            Hold(Setup.ShortcutFile);
            Fetched();
            Kadraj.Shield.NeverShown.Keep("Deneme Sokağı");
            Kadraj.Live.LiveServices.SaveKey(Kadraj.Live.LiveServices.Twitch, "live_deneme_anahtari");
            haveFilm();
            Check(Setup.Uninstall() == 0 && questions.Count == 1, "kaldırıldı: " + string.Join(", ", questions));
            Check(!Directory.Exists(films), "ekran görüntülerinin kısa filmleri de silindi");
            Check(!Directory.Exists(Speeches), "indirilen konuşma dosyaları da silindi");
            Check(Kadraj.Assistant.Accounts.Current == Kadraj.Assistant.Way.None && !File.Exists(signIn) && !File.Exists(signIn + ".new"), "yapay zekâ anahtarları ve ChatGPT girişi de");
            Check(Kadraj.Shield.NeverShown.Words.Length == 0, "asla görünmesin denen sözler de");
            Check(Kadraj.Live.LiveServices.Key(Kadraj.Live.LiveServices.Twitch) == null, "yayın anahtarı da silindi");
            FreeLibrary(running);
            Check(!Directory.Exists(Path.GetDirectoryName(Setup.InstalledFile)) && !File.Exists(Setup.ShortcutFile) && !File.Exists(Settings.FileName), "geride dosya kalmadı");
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(Setup.RegistryPath)) Check(key == null, "uygulama listesinden çıktı");
            Check(Directory.Exists(place), "başka bir şeye dokunulmadı");

            Console.WriteLine("Microsoft Store");
            // The one from the Store is there as well, and needs what both of them use.
            haveInstalled(own);
            string alias = Path.Combine(place, StorePackage.Alias);
            Directory.CreateDirectory(Path.GetDirectoryName(alias));
            File.WriteAllBytes(alias, new byte[0]);
            Settings.Shared.Save();
            Fetched();
            Kadraj.Shield.NeverShown.Keep("Deneme Sokağı");
            Kadraj.Live.LiveServices.SaveKey(Kadraj.Live.LiveServices.Twitch, "live_deneme_anahtari");
            Kadraj.Assistant.Accounts.Connect(Kadraj.Assistant.Way.Claude, FakeMinds.ClaudeKey);
            haveFilm();
            Dialog.Robot = null;
            ShootDialog("setup-remove-store", delegate { Check(Setup.Uninstall() == 1, "kapatılınca kaldırılmıyor"); });
            Dialog.Robot = delegate { return 0; };
            Check(Setup.Uninstall() == 0 && !File.Exists(Setup.InstalledFile), "mağazadaki kalırken bu kaldırıldı");
            Check(File.Exists(Settings.FileName) && File.Exists(Path.Combine(Speeches, "tr-0", "tokens.txt")) && Kadraj.Live.LiveServices.Key(Kadraj.Live.LiveServices.Twitch) != null, "ayarlar ve anahtarlar ona kaldı");
            Check(Kadraj.Assistant.Accounts.Current == Kadraj.Assistant.Way.Claude, "yapay zekâ anahtarı da");
            Kadraj.Assistant.Accounts.Forget();
            Check(Kadraj.Shield.NeverShown.Words.Length == 1, "asla görünmesin denen sözler de");
            Kadraj.Shield.NeverShown.Forget();
            Check(Directory.GetFiles(films).Length == 3, "kısa filmler de");
            File.WriteAllBytes(Path.Combine(films, "baskasinin.txt"), new byte[4]);
            Kadraj.Shots.ShotPast.ForgetAll();
            Check(Directory.GetFiles(films).Length == 1, "o klasördeki başka bir dosyaya dokunulmuyor");
            Directory.Delete(films, true);
            Speech.SpeechModel.DeleteAll();
            Kadraj.Live.LiveServices.ForgetKey(Kadraj.Live.LiveServices.Twitch);

            haveInstalled(other);
            Settings.Shared.LatestVersion = "99.0";
            UpdateChecker.Shared.Update();
            string offered = UpdateChecker.Shared.AvailableVersion;
            string items = Updates(KadrajApp.OpenLibrary);
            StorePackage.Pretended = "Kadraj.Deneme_0123456789abc";
            try
            {
                questions.Clear();
                Dialog.Robot = delegate(string title, string[] buttons)
                {
                    questions.Add(title);
                    return 0;
                };
                Check(Setup.IsInstalled && !Setup.IsDue, "mağazadan gelen kurulu sayılıyor, eskisi yanında dursa da sormuyor");
                Check(Setup.Uninstall() == 1 && questions.Count == 0 && File.Exists(Setup.InstalledFile), "kendini kaldırmıyor");
                UpdateChecker.Shared.Update();
                Check(offered == "99.0" && UpdateChecker.Shared.AvailableVersion == null, "yeni sürümü yalnızca mağaza haber veriyor");
                string left = Updates(null);
                Check(items == "3 3" && left == "0 0", "menülerde güncelleme ve kurma yok: " + items + " yerine " + left);
                Check(Introduction.CommandLine.Contains(Setup.OwnFile) || Introduction.CommandLine.Contains(StorePackage.AliasFile), "Claude bir yol buluyor");
            }
            finally
            {
                StorePackage.Pretended = null;
                Dialog.Robot = null;
                Settings.Shared.LatestVersion = "";
                UpdateChecker.Shared.Update();
            }
            Open<LibraryWindow>().Close();
            Wait(300);
            Directory.Delete(place, true);
            return Finish();
        }

        /// <summary>How many of the items for updates and for installing are in the menu of the library and in the one beside the clock.</summary>
        static string Updates(Action open)
        {
            if (open != null)
            {
                open();
                Wait(500);
            }
            LibraryWindow library = Open<LibraryWindow>();
            string counted = "";
            foreach (ContextMenu menu in new[] { library.BuildMenu(library), TrayIcon.BuildMenu(RecordingPhase.Idle, false, Coordinator.Status) })
            {
                int found = 0;
                bool isTorn = menu.Items[0] is Separator || menu.Items[menu.Items.Count - 1] is Separator;
                for (int i = 0; i < menu.Items.Count; i++)
                {
                    MenuItem item = menu.Items[i] as MenuItem;
                    if (item == null) isTorn |= i > 0 && menu.Items[i - 1] is Separator;
                    else if (new[] { Text.Get("Güncellemeleri Denetle…"), Text.Get("Güncellemeleri Otomatik Denetle"), Text.Get("Kadraj'ı Bilgisayara Kur…") }.Contains(item.Header as string)) found++;
                }
                Check(!isTorn, "menüde boş yere çizgi yok");
                counted += (counted.Length == 0 ? "" : " ") + found;
            }
            return counted;
        }
    }
}
