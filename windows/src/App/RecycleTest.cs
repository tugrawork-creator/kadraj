using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Kadraj.Interop;

namespace Kadraj.App
{
    /// <summary>
    /// Deleted recordings go to the recycle bin, and where there is none Windows has to ask first. Shows that question on
    /// the screen and leaves something in the recycle bin: made for GitHub's machines. The second part needs an administrator.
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

        [DllImport("user32.dll", EntryPoint = "PostMessageW", ExactSpelling = true)]
        static extern bool PostMessage(IntPtr window, uint message, IntPtr w, IntPtr l);

        static string folder;
        static int problems;

        public static int Run(string output)
        {
            folder = Path.GetFullPath(output);
            Directory.CreateDirectory(folder);

            string path = Make("kutuya");
            long before = Items();
            string question;
            bool isKept, isGone = Recycle(path, out question, out isKept);
            Check(isGone && !isKept && !Directory.Exists(path), "silinen klasör yerinde değil");
            Check(Items() == before + 1, "Geri Dönüşüm Kutusu'nda " + before + " -> " + Items());
            Check(question == null, "soru yok " + question);

            path = Make("aga");
            string remote = @"\\localhost\" + path[0] + "$" + path.Substring(2);
            if (Directory.Exists(remote))
            {
                isGone = Recycle(remote, out question, out isKept);
                Check(question != null, "kutusu olmayan yerde Windows soruyor: " + question);
                Check(!isGone && isKept, "vazgeçildiği anlaşıldı");
                Check(File.Exists(Path.Combine(path, "screen.mov")), "vazgeçince dosyalar yerinde");
            }
            else Console.WriteLine("  (" + remote + " açılmıyor, kutusu olmayan yer sınanamadı)");
            Console.WriteLine(problems == 0 ? "TÜMÜ GEÇTİ" : problems + " SORUN");
            return problems == 0 ? 0 : 1;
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

        static long Items()
        {
            BinContent c = new BinContent { Size = Marshal.SizeOf(typeof(BinContent)) };
            return SHQueryRecycleBin(Path.GetPathRoot(folder), ref c) == 0 ? c.Items : -1;
        }

        /// <summary>From a thread like the one that calls a recording off. Says no to the question if there is one.</summary>
        static bool Recycle(string path, out string question, out bool isKept)
        {
            bool kept = false;
            Task<bool> task = Task.Run(delegate { return Desktop.Recycle(path, out kept); });
            question = null;
            uint own = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
            for (int i = 0; i < 100 && !task.Wait(100); i++)
            {
                IntPtr found = IntPtr.Zero;
                Desktop.EnumWindows(delegate(IntPtr window, IntPtr data)
                {
                    if (Desktop.ProcessOf(window) == own && Desktop.IsWindowVisible(window)) found = window;
                    return found == IntPtr.Zero;
                }, IntPtr.Zero);
                if (found == IntPtr.Zero) continue;
                const uint close = 0x10;
                if (question == null)
                {
                    question = "“" + Desktop.WindowText(found) + "” (" + Desktop.ClassName(found) + ")";
                    Thread.Sleep(700);      // until it has been drawn
                    Shoot();
                }
                PostMessage(found, close, IntPtr.Zero, IntPtr.Zero);
            }
            if (!task.IsCompleted) throw new TimeoutException("Windows bitirmiyor: " + question);
            isKept = kept;
            return task.Result;
        }

        static void Shoot()
        {
            RectI area = Capture.CaptureSource.Displays()[0].Bounds;
            using (Bitmap b = new Bitmap(area.Width, area.Height))
            {
                using (Graphics g = Graphics.FromImage(b)) g.CopyFromScreen(area.Left, area.Top, 0, 0, b.Size);
                b.Save(Path.Combine(folder, "soru.png"));
            }
        }
    }
}
