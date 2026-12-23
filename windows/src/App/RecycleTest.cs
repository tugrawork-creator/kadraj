using System;
using System.IO;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using System.Threading;
using Kadraj.Interop;
using Kadraj.Library;
using Kadraj.Models;
using Microsoft.Win32;

namespace Kadraj.App
{
    /// <summary>
    /// Deleted recordings go to the recycle bin, and what that cannot take stays until somebody says otherwise. Puts something
    /// in the recycle bin only on GitHub's machines.
    /// </summary>
    static class RecycleTest
    {
        [StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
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

        /// <summary>
        /// The user saves again and again while Claude writes the same file. Claude only goes on from what it finds, so the number
        /// of the user never gets smaller.
        /// </summary>
        static void AtTheSameMoment(string folder)
        {
            string file = Path.Combine(folder, "same.json");
            File.WriteAllText(file, "0:");
            bool isOver = false;
            int written = 0, refused = 0, lost = 0;
            Task claude = Task.Run(delegate
            {
                while (!Volatile.Read(ref isOver))
                {
                    Thread.Sleep(12);       // whoever reads without a pause lets nobody write
                    string old;
                    try
                    {
                        old = File.ReadAllText(file);
                    }
                    catch (IOException) { continue; }
                    catch (UnauthorizedAccessException) { continue; }
                    if (Files.WriteIfStill(file, old.Split(':')[0] + ":" + Guid.NewGuid(), old)) written++;
                    else refused++;
                }
            });
            const int times = 400;
            for (int n = 1; n <= times; n++)
            {
                string text = n + ":";
                Files.InTurn(file, () => Files.WriteSafely(file, text));
                // Now and then the user stops to think: on a slow disk Claude would never get its turn otherwise.
                Thread.Sleep(n % 10 == 0 ? 60 : n % 5 + 3);
                for (int tries = 0; tries < 50; tries++)
                {
                    try
                    {
                        if (File.ReadAllText(file).Split(':')[0] != n.ToString()) lost++;
                        break;
                    }
                    catch (IOException) { Thread.Sleep(1); }
                    catch (UnauthorizedAccessException) { Thread.Sleep(1); }
                }
            }
            Volatile.Write(ref isOver, true);
            claude.Wait();
            Check(lost == 0 && written > 10, "Claude aynı anda yazarken kullanıcının kaydı ezilmiyor: " + times + " kayıtta " + lost + " kayıp, Claude " + written + " kez yazdı, " + refused + " kez vazgeçti");
        }

        /// <summary>A recording that is being saved at this moment is not missing from the library.</summary>
        static void WhileWritten()
        {
            string root = Path.Combine(folder, "yazilirken");
            ProjectStore store = new ProjectStore(root);
            Project p = Recorder.RecordingRebuilder.MakeProject(Guid.NewGuid(), Timestamp.Now, 1, new ScreenSource { PixelWidth = 640, PixelHeight = 360, Scale = 1 }, null, new RecordingEvents());
            Directory.CreateDirectory(store.FolderOf(p));
            Exception problem = store.Save(p);
            string file = Path.Combine(store.FolderOf(p), Project.FileName), text = File.ReadAllText(file);
            bool isOver = false;
            int written = 0, missing = 0, times = 0;
            Thread writer = new Thread(delegate()
            {
                while (!Volatile.Read(ref isOver))
                {
                    // Not in one step, as Kadraj does it: whoever reads meets a locked file, or half of it.
                    try
                    {
                        using (FileStream f = new FileStream(file, FileMode.Create, FileAccess.Write, written % 2 == 0 ? FileShare.None : FileShare.ReadWrite))
                        using (StreamWriter w = new StreamWriter(f))
                        {
                            w.Write(text.Substring(0, text.Length / 2));
                            w.Flush();
                            Thread.Sleep(15);
                            w.Write(text.Substring(text.Length / 2));
                        }
                        written++;
                    }
                    catch (IOException) { }
                    Thread.Sleep(60);
                }
            });
            writer.Start();
            for (; times < 40; times++)
            {
                if (new ProjectStore(root).Projects.Count != 1) missing++;
                Thread.Sleep(7);
            }
            Volatile.Write(ref isOver, true);
            writer.Join();
            Check(problem == null && missing == 0 && written > 3, "yazılırken okunan kayıt kütüphanede eksik değil: " + times + " okumada " + missing + ", " + written + " yazma");
            File.WriteAllText(file, "bozuk");
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(-1));
            Check(new ProjectStore(root).Projects.Count == 0, "gerçekten bozuk olan beklenmiyor");
        }

        public static int Run(string output)
        {
            folder = Path.GetFullPath(output);
            WhileWritten();
            AtTheSameMoment(folder);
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
