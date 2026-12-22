using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Kadraj.Design;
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
            questions.Clear();
            running = LoadLibraryExW(Setup.InstalledFile, IntPtr.Zero, 0x20);
            Hold(Setup.ShortcutFile);
            new Speech.WiroKey("deneme-anahtar", "").Save();
            Kadraj.Live.LiveServices.SaveKey(Kadraj.Live.LiveServices.Twitch, "live_deneme_anahtari");
            Check(Setup.Uninstall() == 0 && questions.Count == 1, "kaldırıldı: " + string.Join(", ", questions));
            Check(Speech.WiroKey.Load() == null, "Wiro anahtarı da silindi");
            Check(Kadraj.Live.LiveServices.Key(Kadraj.Live.LiveServices.Twitch) == null, "yayın anahtarı da silindi");
            FreeLibrary(running);
            Check(!Directory.Exists(Path.GetDirectoryName(Setup.InstalledFile)) && !File.Exists(Setup.ShortcutFile) && !File.Exists(Settings.FileName), "geride dosya kalmadı");
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(Setup.RegistryPath)) Check(key == null, "uygulama listesinden çıktı");
            Check(Directory.Exists(place), "başka bir şeye dokunulmadı");
            Directory.Delete(place, true);
            return Finish();
        }
    }
}
