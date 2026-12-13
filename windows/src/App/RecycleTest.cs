using System;
using System.IO;
using System.Runtime.InteropServices;
using Kadraj.Interop;
using Kadraj.Library;
using Microsoft.Win32;

namespace Kadraj.App
{
    /// <summary>
    /// Deleted recordings go to the recycle bin, and what that cannot take stays until somebody says otherwise. Puts something
    /// in the recycle bin only on GitHub's machines.
    /// </summary>
    static class RecycleTest
    {
        [StructLayout(LayoutKind.Sequential)]
        struct BinContent
        {
            public int Size;
            public long Bytes, Items;
        }

        [DllImport("shell32.dll", EntryPoint = "SHQueryRecycleBinW", ExactSpelling = true, CharSet = CharSet.Unicode)]
        static extern int SHQueryRecycleBin(string root, ref BinContent content);

        [DllImport("kernel32.dll", ExactSpelling = true)]
        static extern bool DeviceIoControl(SafeHandle file, uint code, IntPtr input, int inputSize, IntPtr output, int outputSize, out int returned, IntPtr overlapped);

        static string folder;
        static int problems;

        public static int Run(string output)
        {
            folder = Path.GetFullPath(output);
            string path = Make("kutuya");
            Check(RecycleBin.Takes(path) && Exists(path), "sıradan bir klasör kutuya gidebilir");
            string single = Path.Combine(folder, "altyazi-" + Guid.NewGuid().ToString("N") + ".srt");
            File.WriteAllText(single, "1");
            Check(RecycleBin.Takes(single) && File.Exists(single), "tek bir dosya da gidebilir");
            if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true")
            {
                long before = Items();
                Check(RecycleBin.Move(single) && !File.Exists(single) && Items() == before + 1, "dosya kutuda: " + before + " -> " + Items());
                before = Items();
                Check(ProjectStore.Remove(path, false) && !Directory.Exists(path), "kutuya taşınan yerinde değil");
                Check(Items() == before + 1, "Geri Dönüşüm Kutusu'nda " + before + " -> " + Items());

                path = Make("acik");
                using (File.Open(Path.Combine(path, "screen.mov"), FileMode.Open, FileAccess.Read, FileShare.Read))
                    Check(!ProjectStore.Remove(path, false) && Exists(path), "başka bir programda açık olan yerinde kalıyor");
                Check(Items() == before + 1, "kutuda hâlâ " + Items());

                using (RegistryKey bin = Registry.CurrentUser.CreateSubKey(RecycleBin.SettingsOf(path)))
                {
                    object present = bin.GetValue("NukeOnDelete");
                    bin.SetValue("NukeOnDelete", 1, RegistryValueKind.DWord);
                    Refused(path, "kutu kapalıyken");
                    if (present != null) bin.SetValue("NukeOnDelete", present);
                    else bin.DeleteValue("NukeOnDelete");
                }
            }

            // A file that only looks large.
            path = Make("buyuk");
            using (FileStream f = new FileStream(Path.Combine(path, "camera.mov"), FileMode.Create))
            {
                const uint sparse = 0x900c4;
                int returned;
                if (DeviceIoControl(f.SafeFileHandle, sparse, IntPtr.Zero, 0, IntPtr.Zero, 0, out returned, IntPtr.Zero)) f.SetLength(Desktop.DriveSize(Path.GetPathRoot(path)) / 2);
            }
            Refused(path, "kutudan büyük kayıt");

            path = Make("aga");
            string remote = @"\\localhost\" + path[0] + "$" + path.Substring(2);
            if (Directory.Exists(remote)) Refused(remote, "ağ klasörü");
            else Console.WriteLine("  (" + remote + " açılmıyor)");
            Console.WriteLine(problems == 0 ? "TÜMÜ GEÇTİ" : problems + " SORUN");
            return problems == 0 ? 0 : 1;
        }

        static void Refused(string path, string what)
        {
            Check(!RecycleBin.Takes(path), what + ": kutuya gidemez");
            Check(!ProjectStore.Remove(path, false) && Exists(path), what + ": kendiliğinden silinmiyor");
            Check(ProjectStore.Remove(path, true) && !Directory.Exists(path), what + ": istenince siliniyor");
        }

        static void Check(bool fine, string what)
        {
            if (!fine) problems++;
            Console.WriteLine((fine ? "  tamam  " : "  HATA   ") + what);
        }

        static string Make(string name)
        {
            string path = Path.Combine(folder, name + "-" + Guid.NewGuid().ToString("N") + ".kadraj");
            Directory.CreateDirectory(path);
            File.WriteAllBytes(Path.Combine(path, "screen.mov"), new byte[100000]);
            return path;
        }

        static bool Exists(string path)
        {
            return File.Exists(Path.Combine(path, "screen.mov"));
        }

        static long Items()
        {
            BinContent c = new BinContent { Size = Marshal.SizeOf(typeof(BinContent)) };
            return SHQueryRecycleBin(Path.GetPathRoot(folder), ref c) == 0 ? c.Items : -1;
        }
    }
}
