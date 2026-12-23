using System;
using System.Diagnostics;
using System.IO;
using Kadraj.Capture;
using Kadraj.Claude;
using Kadraj.Interop;

namespace Kadraj.App
{
    /// <summary>
    /// --store-test: what is different for a Kadraj in a package of the Microsoft Store. windows\tests\store-test.ps1 installs one
    /// and looks from outside at what this one leaves behind. It uses the real settings and keys of whoever is signed in, so it
    /// runs on GitHub's computers and nowhere else.
    /// </summary>
    static class StoreTest
    {
        const string KeyName = "Kadraj.StoreTest";

        static int problems;

        static void Check(bool good, string what)
        {
            if (!good) problems++;
            Console.WriteLine((good ? "  tamam  " : "  HATA   ") + what);
        }

        /// <param name="part">"before": as the downloaded Kadraj, which has been here first. "inside": in the package. "new": in the package, for somebody who has never had
        /// another Kadraj. "updated": in the package that has taken its place.</param>
        public static int Run(string part, string folder)
        {
            if (Environment.GetEnvironmentVariable("CI") != "true" || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("KADRAJ_SETTINGS")))
            {
                Console.WriteLine("Yalnızca GitHub'ın bilgisayarlarında, gerçek ayarlarla.");
                return 2;
            }
            Directory.CreateDirectory(folder);
            if (part == "before") Before();
            else if (part == "new") New();
            else if (part == "updated") Updated();
            else Inside(folder);
            Console.WriteLine(problems == 0 ? "TÜMÜ GEÇTİ" : problems + " SORUN");
            return problems == 0 ? 0 : 1;
        }

        static void Before()
        {
            Check(!StorePackage.IsOurs, "indirilen Kadraj paketsiz");
            Check(StorePackage.TemporaryFolder == Path.GetTempPath(), "geçici klasörü Windows'unki");
            Settings.Shared.LatestVersion = "99.0";
            Settings.Shared.UsedWithoutSetup = true;
            Settings.Shared.Save();
            Check(File.Exists(Settings.FileName), "ayarları: " + Settings.FileName);
            Credentials.Write(KeyName, "test", "eski");
        }

        static void New()
        {
            Check(StorePackage.IsOurs && Settings.Shared.LatestVersion != "99.2", "ayarları olmadan başlıyor");
            Settings.Shared.LatestVersion = "99.2";
            Settings.Shared.UsedWithoutSetup = true;
            Settings.Shared.Save();
            Check(Settings.Load().LatestVersion == "99.2", "ayarlar kaydediliyor");
        }

        static void Updated()
        {
            Console.WriteLine("Paket: " + StorePackage.Family + ", " + Setup.OwnFile);
            Check(StorePackage.IsOurs && Setup.IsInstalled && !Setup.IsDue, "güncellenen Kadraj da pakette");
            Check(Settings.Shared.LatestVersion == "99.2" && Settings.Shared.UsedWithoutSetup, "ayarlar duruyor");
            Check(Credentials.Read(KeyName) == "yeni", "anahtar duruyor");
            Check(File.Exists(StorePackage.AliasFile), "başka programlar için adı aynı: " + StorePackage.AliasFile);
        }

        static void Inside(string folder)
        {
            Console.WriteLine("Paket: " + StorePackage.Family + ", " + Setup.OwnFile);
            Check(StorePackage.IsOurs, "Kadraj pakette olduğunu biliyor");
            Check(Setup.IsInstalled && !Setup.IsDue, "kurmayı önermiyor");
            Check(Settings.Shared.LatestVersion == "99.0" && Settings.Shared.UsedWithoutSetup, "indirilen Kadraj'ın ayarlarıyla başlıyor");
            Check(UpdateChecker.Shared.AvailableVersion == null, "yeni sürümü mağazaya bırakıyor");
            Check(File.Exists(StorePackage.AliasFile), "başka programlar için adı: " + StorePackage.AliasFile);
            Check(Introduction.CommandLine.Contains("\"" + StorePackage.AliasFile + "\""), "Claude onu bu adla açacak");

            // Over the settings of the downloaded one, and then over its own
            for (int i = 1; i <= 2; i++)
            {
                Settings.Shared.LatestVersion = "99." + i;
                Settings.Shared.Save();
                Check(Settings.Load().LatestVersion == "99." + i, "ayarlar kaydediliyor (" + i + ")");
            }

            Check(Credentials.Read(KeyName) == "eski", "indirilen Kadraj'ın anahtarını okuyor");
            Credentials.Write(KeyName, "test", "yeni");
            Check(Credentials.Read(KeyName) == "yeni", "anahtarı değiştiriyor");

            Directory.CreateDirectory(Path.GetDirectoryName(Introduction.ExtensionFile));
            Introduction.WriteExtension(Introduction.ExtensionFile);
            Check(File.Exists(Introduction.ExtensionFile), "Claude uzantısı: " + Introduction.ExtensionFile);
            string hidden = Path.Combine(Path.GetTempPath(), "Kadraj-StoreTest.txt");
            File.WriteAllText(hidden, "x");
            // For the test outside: what has to be found there, and what is only interesting to know
            File.WriteAllLines(Path.Combine(folder, "outside.txt"), new[] { Introduction.ExtensionFile, hidden });

            Stopwatch watch = Stopwatch.StartNew();
            string answer = GraphicsCapture.HideBorder(null);
            Console.WriteLine("Sarı çerçevesiz kayıt: " + (answer ?? "sorulmadı") + ", " + watch.ElapsedMilliseconds + " ms");
            Check(answer == "Allowed", "sarı çerçevesiz kaydedebiliyor");
        }
    }
}
