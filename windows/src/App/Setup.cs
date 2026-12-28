using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Threading;
using System.Windows;
using Kadraj.Design;
using Kadraj.Library;
using Microsoft.Win32;

namespace Kadraj.App
{
    /// <summary>
    /// Kadraj is one file that runs from anywhere. Whoever wants has it in the start menu and in Windows' list of apps: the
    /// file copies itself to the programs of this user, which takes no administrator. A newer Kadraj that is opened offers
    /// to take the place of the installed one, and that is all there is to an update.
    /// The Kadraj of the Microsoft Store does none of this, see StorePackage.
    /// </summary>
    static class Setup
    {
        public const string UninstallCommand = "--uninstall", StartedByCommand = "--started-by";

        /// <summary>Tests keep everything in a folder of their own.</summary>
        static string TestFolder { get { return Environment.GetEnvironmentVariable("KADRAJ_SETUP"); } }
        static bool IsTest { get { return !string.IsNullOrEmpty(TestFolder); } }

        static string LocalFolder { get { return IsTest ? TestFolder : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData); } }
        static string Folder { get { return Path.Combine(LocalFolder, "Programs", "Kadraj"); } }

        public static string InstalledFile { get { return Path.Combine(Folder, "Kadraj.exe"); } }
        public static string ShortcutFile { get { return Path.Combine(IsTest ? TestFolder : Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Kadraj.lnk"); } }
        public static string RegistryPath { get { return IsTest ? @"Software\Kadraj.Test" : @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Kadraj"; } }

        public static string OwnFile { get { return typeof(Setup).Assembly.Location; } }

        /// <summary>What other programs start, today and after the next update.</summary>
        public static string FileForOthers { get { return StorePackage.IsOurs && File.Exists(StorePackage.AliasFile) ? StorePackage.AliasFile : OwnFile; } }

        /// <summary>This is the installed one.</summary>
        public static bool IsInstalled { get { return StorePackage.IsOurs || string.Equals(Path.GetFullPath(OwnFile), Path.GetFullPath(InstalledFile), StringComparison.OrdinalIgnoreCase); } }

        // ------------------------------------------------------------------ Questions

        /// <summary>Whether there is something to clear up before Kadraj opens.</summary>
        public static bool IsDue
        {
            get { return !StorePackage.IsOurs && !IsInstalled && (File.Exists(InstalledFile) || !Settings.Shared.UsedWithoutSetup && !KadrajApp.IsRunning); }
        }

        /// <summary>When Kadraj is started from anywhere else. True = the installed one is open now, and this one has nothing left to do.</summary>
        public static bool Begin()
        {
            bool isFirst;
            using (new Mutex(false, @"Local\Kadraj.Setup", out isFirst))
            {
                if (!isFirst) return true;          // a second click; the question is on the screen already
                if (!File.Exists(InstalledFile))
                {
                    if (WantsToInstall(null)) return Replace();
                    Settings.Shared.UsedWithoutSetup = true;        // asked only once; it stays in the menu
                    Settings.Shared.Save();
                    return false;
                }
                if (IsUpToDate()) return Open();    // the download was opened once more
                return Present(null, Text.Get("Kadraj güncellensin mi?"), delegate { return Welcome.ToUpdate(Short(VersionOf(InstalledFile)), Short(VersionOf(OwnFile))); },
                    new[] { Text.Get("Güncelle"), Text.Get("Kurmadan Aç") }) == 0 && Replace();
            }
        }

        static int Ask(string title, string text, string[] buttons)
        {
            KadrajApp.Create();
            return Dialog.Ask(null, title, text, buttons);
        }

        /// <summary>One of the questions of Welcome.</summary>
        static int Present(Window owner, string title, Func<UIElement> content, string[] buttons, int cancel = -1, int dangerous = -1)
        {
            KadrajApp.Create();
            return Dialog.Present(owner, title, content, buttons, cancel, dangerous);
        }

        static bool WantsToInstall(Window owner)
        {
            return Present(owner, Text.Get("Kadraj kurulsun mu?"), Welcome.ToInstall, new[] { Text.Get("Kur"), Text.Get("Kurmadan Kullan") }) == 0;
        }

        /// <summary>From the menu of a Kadraj that runs from somewhere else.</summary>
        public static void AskToInstall(Window owner)
        {
            if (WantsToInstall(owner)) MoveIn(owner);
        }

        /// <summary>It goes on as the installed one.</summary>
        public static void MoveIn(Window owner)
        {
            string problem = Install();
            if (problem != null) Dialog.Tell(owner, Text.Get("Kadraj kurulamadı"), problem);
            else KadrajApp.Quit(delegate { Open(); });
        }

        static bool Replace()
        {
            while (true)
            {
                if (!CloseRunning()) return false;
                string problem = Install();
                if (problem == null) return Open();
                if (Ask(Text.Get("Kadraj kurulamadı"), problem, new[] { Text.Get("Yeniden Dene"), Text.Get("Vazgeç") }) != 0) return false;
            }
        }

        /// <summary>The user has decided that the running one stays: it is not asked to leave again.</summary>
        public static bool IsLeftOpen { get; private set; }

        /// <summary>The one that waits beside the clock. False = it stays open, and so the user wants to leave it at that.</summary>
        public static bool CloseRunning()
        {
            while (!KadrajApp.QuitOther(8000))
                if (Ask(Text.Get("Kadraj hâlâ açık"), Text.Get("Süren bir kaydı ya da dışa aktarmayı bitiriyor olabilir. Bitince yeniden dene."),
                    new[] { Text.Get("Yeniden Dene"), Text.Get("Vazgeç") }) != 0)
                {
                    IsLeftOpen = true;
                    return false;
                }
            return true;
        }

        /// <summary>Counts instead of opening anything, in the tests of the interface.</summary>
        public static int OpenedInTest;

        /// <summary>The installed one. False if that is not possible; then this one goes on.</summary>
        static bool Open()
        {
            if (KadrajWindow.IsTest)
            {
                OpenedInTest++;
                return true;
            }
            ProcessStartInfo start = new ProcessStartInfo(InstalledFile, StartedByCommand + " " + Process.GetCurrentProcess().Id) { UseShellExecute = false, WorkingDirectory = Folder };
            try
            {
                using (Process.Start(start)) return true;
            }
            catch (System.ComponentModel.Win32Exception e)
            {
                CrashLog.Write(e);
                return false;
            }
        }

        /// <summary>The installed one waits until the one that started it is gone.</summary>
        public static void WaitFor(string process)
        {
            int id;
            if (!int.TryParse(process, out id)) return;
            try
            {
                using (Process p = Process.GetProcessById(id)) p.WaitForExit(15000);
            }
            catch (ArgumentException) { }           // gone already
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
        }

        // ------------------------------------------------------------------ Versions

        static bool IsUpToDate()
        {
            try
            {
                return UpdateChecker.IsNewer(VersionOf(InstalledFile), VersionOf(OwnFile)) || HaveSameContent(InstalledFile, OwnFile);
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        static string VersionOf(string file)
        {
            return FileVersionInfo.GetVersionInfo(file).FileVersion ?? "0";
        }

        /// <summary>"2.0.1.0" -> "2.0.1", "2.0.0.0" -> "2.0"</summary>
        static string Short(string version)
        {
            List<int> numbers = UpdateChecker.Numbers(version);
            if (numbers == null) return version;
            while (numbers.Count > 2 && numbers[numbers.Count - 1] == 0) numbers.RemoveAt(numbers.Count - 1);
            return string.Join(".", numbers);
        }

        static bool HaveSameContent(string a, string b)
        {
            if (new FileInfo(a).Length != new FileInfo(b).Length) return false;
            byte[] x = File.ReadAllBytes(a), y = File.ReadAllBytes(b);
            for (int i = 0; i < x.Length; i++) if (x[i] != y[i]) return false;
            return true;
        }

        // ------------------------------------------------------------------ Files and entries

        /// <summary>Null, or what went wrong.</summary>
        public static string Install()
        {
            try
            {
                Directory.CreateDirectory(Folder);
                string fresh = InstalledFile + ".new";
                File.WriteAllBytes(fresh, File.ReadAllBytes(OwnFile));
                Patiently(delegate { Remove(InstalledFile); });
                Patiently(delegate { File.Move(fresh, InstalledFile); });
                Patiently(MakeShortcut);
                Register();
                return null;
            }
            catch (IOException e) { return e.Message; }
            catch (UnauthorizedAccessException e) { return e.Message; }
            catch (System.Security.SecurityException e) { return e.Message; }
            catch (COMException e) { return e.Message; }
        }

        /// <summary>Somebody else may be looking at a file just now, the start menu or a virus scanner, but not for long.</summary>
        internal static void Patiently(Action step)
        {
            for (int i = 0; i < 20; i++)
            {
                try
                {
                    step();
                    return;
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                Thread.Sleep(150);
            }
            step();
        }

        static void Remove(string file)
        {
            if (!File.Exists(file)) return;
            try
            {
                File.Delete(file);
            }
            catch (UnauthorizedAccessException)
            {
                // A program that runs cannot be deleted, but it can be moved on the same drive: to the temporary files.
                string temporary = Path.Combine(LocalFolder, "Temp");
                Directory.CreateDirectory(temporary);
                File.Move(file, Path.Combine(temporary, "Kadraj-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp"));
            }
        }

        static void MakeShortcut()
        {
            IShellLink link = (IShellLink)new ShellLink();
            link.SetPath(InstalledFile);
            link.SetWorkingDirectory(Folder);
            link.SetDescription(Text.Get("Ekran kaydı ve düzenleme"));
            Directory.CreateDirectory(Path.GetDirectoryName(ShortcutFile));
            ((IPersistFile)link).Save(ShortcutFile, true);
            Marshal.ReleaseComObject(link);
        }

        /// <summary>Windows' list of apps.</summary>
        static void Register()
        {
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RegistryPath))
            {
                key.SetValue("DisplayName", "Kadraj");
                key.SetValue("DisplayVersion", Short(VersionOf(InstalledFile)));
                key.SetValue("DisplayIcon", InstalledFile);
                key.SetValue("Publisher", "kadraj.space");
                key.SetValue("URLInfoAbout", "https://kadraj.space");
                key.SetValue("InstallLocation", Folder);
                key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture));
                key.SetValue("EstimatedSize", (int)(new FileInfo(InstalledFile).Length / 1024), RegistryValueKind.DWord);
                key.SetValue("UninstallString", "\"" + InstalledFile + "\" " + UninstallCommand);
                key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }
        }

        // ------------------------------------------------------------------ The end

        /// <summary>Started by Windows, from the list of apps.</summary>
        public static int Uninstall()
        {
            if (StorePackage.IsOurs) return 1;          // Windows does it, and does not call this
            if (Present(null, Text.Get("Kadraj kaldırılsın mı?"), delegate { return Welcome.ToRemove(ProjectStore.Shared.Root, IsInStoreToo); }, new[] { Text.Get("Kadraj'ı Kaldır"), Text.Get("Vazgeç") }, 1, 0) != 0) return 1;
            if (!CloseRunning()) return 1;
            string problem = Clear();
            if (problem == null) return 0;
            Dialog.Tell(null, Text.Get("Kadraj tam olarak kaldırılamadı"), problem);
            return 1;
        }

        /// <summary>Kadraj is there from the Store as well. It uses the same settings and keys.</summary>
        public static bool IsInStoreToo { get { return File.Exists(Path.Combine(LocalFolder, StorePackage.Alias)); } }

        /// <summary>
        /// Takes away what Install() made, the settings, what was fetched for writing speech down, the keys for OpenAI and Claude and the sign-in with ChatGPT,
        /// the stream keys, the words that are never to be seen and the films of the seconds before a screenshot, unless another Kadraj still needs those. Saved styles stay: somebody
        /// made them. Null, or what went wrong.
        /// </summary>
        public static string Clear()
        {
            try
            {
                bool isNeeded = IsInStoreToo;
                if (!isNeeded)
                {
                    Patiently(Speech.SpeechModel.DeleteAll);
                    Patiently(Kadraj.Assistant.Accounts.Forget);
                    foreach (string service in Kadraj.Live.LiveServices.All) Kadraj.Live.LiveServices.ForgetKey(service);
                    Kadraj.Shield.NeverShown.Forget();
                    Kadraj.Shots.ShotPast.ForgetAll();
                    RemoveIfEmpty(Kadraj.Shots.ShotPast.Folder);
                }
                Environment.CurrentDirectory = Path.GetTempPath();          // a folder that somebody is in cannot be deleted
                foreach (string file in isNeeded ? new[] { ShortcutFile } : new[] { ShortcutFile, Settings.FileName, CrashLog.FileName }) Patiently(delegate { if (File.Exists(file)) File.Delete(file); });
                Patiently(delegate { Remove(InstalledFile); });
                Registry.CurrentUser.DeleteSubKeyTree(RegistryPath, false);     // not before, for one may have to try again from there
                foreach (string file in new[] { InstalledFile, Settings.FileName, CrashLog.FileName }) RemoveIfEmpty(Path.GetDirectoryName(Path.GetFullPath(file)));
                return null;
            }
            catch (IOException e) { return e.Message; }
            catch (UnauthorizedAccessException e) { return e.Message; }
            catch (System.Security.SecurityException e) { return e.Message; }
        }

        static void RemoveIfEmpty(string folder)
        {
            if (!Directory.Exists(folder) || Directory.GetFileSystemEntries(folder).Length > 0) return;
            for (int i = 0; i < 10; i++)
            {
                try
                {
                    Directory.Delete(folder);
                    return;
                }
                catch (IOException) { }         // a virus scanner is still looking at what was in it
                Thread.Sleep(200);
            }
        }

        // ------------------------------------------------------------------ Shortcuts

        /// <summary>Where a shortcut leads. For tests.</summary>
        public static string TargetOf(string shortcut)
        {
            IShellLink link = (IShellLink)new ShellLink();
            ((IPersistFile)link).Load(shortcut, 0);
            StringBuilder target = new StringBuilder(1024);
            link.GetPath(target, target.Capacity, IntPtr.Zero, 0);
            Marshal.ReleaseComObject(link);
            return target.ToString();
        }

        [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
        class ShellLink { }

        [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellLink
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int length, IntPtr data, uint flags);
            void _VtblGap1_3();
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
            void _VtblGap2_1();
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string folder);
            void _VtblGap3_10();
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
        }
    }
}
