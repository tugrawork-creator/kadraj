using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kadraj.Capture;
using Kadraj.Interop;
using Kadraj.Shots;

namespace Kadraj.App
{
    /// <summary>
    /// Screenshots without anybody seeing it: what is chosen on made-up displays, and pictures of a window that is invisible.
    /// The display, the clipboard and the pictures of the user are left alone.
    /// </summary>
    static partial class ShotTest
    {
        static int problems;

        static void Check(bool good, string what)
        {
            Console.WriteLine((good ? "  geçti  " : "  SORUN  ") + what);
            if (!good) problems++;
        }

        public static int Run()
        {
            problems = 0;
            CheckRules();
            CheckFiles();
            CheckClipboard();
            CheckKeys();
            CheckEditing();
            CheckTaking();
            CheckPast();
            Console.WriteLine(problems == 0 ? "TÜMÜ GEÇTİ" : problems + " SORUN");
            return problems == 0 ? 0 : 1;
        }

        /// <summary>There nobody works whom a window could disturb.</summary>
        internal static bool IsOnGitHub { get { return Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true"; } }

        static bool Is(RectI r, int left, int top, int right, int bottom)
        {
            return r.Left == left && r.Top == top && r.Right == right && r.Bottom == bottom;
        }

        // ------------------------------------------------------------------ What is meant

        static void CheckRules()
        {
            Console.WriteLine("Ne seçildi");
            RectI main = new RectI(0, 0, 1920, 1080), left = new RectI(-1280, 200, 0, 920);
            Check(ShotRules.IsClick(new Desktop.PointI(10, 10), new Desktop.PointI(13, 7), 1) && !ShotRules.IsClick(new Desktop.PointI(10, 10), new Desktop.PointI(14, 10), 1)
                && ShotRules.IsClick(new Desktop.PointI(10, 10), new Desktop.PointI(17, 10), 2), "tıklarken kayan el alan çizmiyor");
            Check(Is(ShotRules.Between(new Desktop.PointI(300, 200), new Desktop.PointI(100, 50), main), 100, 50, 301, 201), "her yöne çizilebiliyor");
            Check(Is(ShotRules.Between(new Desktop.PointI(-100, 300), new Desktop.PointI(400, 5000), left), -100, 300, 0, 920), "başladığı ekranda kalıyor");
            List<RectI> windows = new List<RectI> { new RectI(100, 100, 500, 400), new RectI(-200, 50, 800, 600) };
            Check(Is(ShotRules.Under(new Desktop.PointI(150, 150), windows, main), 100, 100, 500, 400), "öndeki pencere");
            Check(Is(ShotRules.Under(new Desktop.PointI(50, 500), windows, main), 0, 50, 800, 600), "arkadaki pencerenin bu ekrandaki kısmı");
            Check(Is(ShotRules.Under(new Desktop.PointI(-50, 300), windows, left), -200, 200, 0, 600), "aynı pencerenin öbür ekrandaki kısmı");
            Check(Is(ShotRules.Under(new Desktop.PointI(1500, 900), windows, main), 0, 0, 1920, 1080), "boş yerde bütün ekran");
            Check(ShotRules.IsFullScreen(main, main, false) && ShotRules.IsFullScreen(new RectI(-8, -8, 1928, 1088), main, false), "ekranı kaplayan çerçevesiz pencere oyundur");
            Check(!ShotRules.IsFullScreen(main, main, true) && !ShotRules.IsFullScreen(new RectI(0, 0, 1920, 1040), main, false), "büyütülmüş pencere oyun değil");
            Shot half = new Shot { Width = 640, Height = 360, Bounds = left };
            Check(Is(ShotRules.InPicture(new RectI(-1280, 200, -640, 560), half), 0, 0, 320, 180) && Is(ShotRules.InPicture(new RectI(-100, 800, 300, 2000), half), 590, 300, 640, 360),
                "resimdeki yeri, küçük çekilmişse de");
            Check(Is(ShotRules.Common(main, left), 0, 0, 0, 0), "ayrık alanların ortağı yok");
        }

        // ------------------------------------------------------------------ Files

        static void CheckFiles()
        {
            Console.WriteLine("Dosya");
            DateTime time = new DateTime(2026, 12, 5, 9, 7, 3);
            Check(ShotStore.NameFor("Minecraft", time) == "Minecraft 2026-12-05 09.07.03", "adı: " + ShotStore.NameFor("Minecraft", time));
            Check(ShotStore.NameFor("  ", time) == Text.Get("Ekran Görüntüsü") + " 2026-12-05 09.07.03", "programı bilinmeyenin adı: " + ShotStore.NameFor("  ", time));
            string strange = ShotStore.NameFor("a:b/c\\d*?\"<>|\u0001.", time);
            Check(strange.IndexOfAny(Path.GetInvalidFileNameChars()) < 0, "yasak işaretler gidiyor: " + strange);
            string end = new string('x', 59) + "\U0001F3AE" + new string('y', 200);
            Check(ShotStore.NameFor(end, time) == new string('x', 59) + " 2026-12-05 09.07.03", "uzun ad kısalıyor, bir simgenin ortasından değil");

            string folder = Path.Combine(Path.GetTempPath(), "kadraj-shot-" + Guid.NewGuid().ToString("N"));
            Environment.SetEnvironmentVariable("KADRAJ_SHOTS", folder);
            try
            {
                Check(ShotStore.Folder == folder, "denemenin kendi klasörü");
                byte[] png = { 1, 2, 3 };
                string first = ShotStore.Save(png, "Oyun"), second = ShotStore.Save(png, "Oyun");
                Check(Path.GetFileName(first) == "Oyun.png" && Path.GetFileName(second) == "Oyun (2).png", "aynı saniyede ikinci: " + Path.GetFileName(second));
                string[] names = Enumerable.Range(0, 12).AsParallel().WithDegreeOfParallelism(12).Select(i => ShotStore.Save(png, "Hep birden")).ToArray();
                Check(names.Distinct().Count() == 12 && Directory.GetFiles(folder).Length == 14 && Directory.GetFiles(folder, "*.tmp").Length == 0, "aynı anda on iki resim, hiçbiri öbürünün yerine geçmiyor");
                Directory.CreateDirectory(Path.Combine(folder, "Klasör.png"));
                string beside = ShotStore.Save(png, "Klasör");
                Directory.Delete(Path.Combine(folder, "Klasör.png"));
                Check(Path.GetFileName(beside) == "Klasör (2).png", "o adda bir klasör varsa sonraki numara");
                string problem = null;
                try
                {
                    ShotStore.Save(png, new string('x', 300));
                }
                catch (UserException e)
                {
                    problem = e.Message;
                }
                Check(problem != null && Directory.GetFiles(folder, "*.tmp").Length == 0, "olmayınca yarım dosya kalmıyor: " + problem);
            }
            finally
            {
                Environment.SetEnvironmentVariable("KADRAJ_SHOTS", null);
                foreach (string file in Directory.GetFiles(folder)) File.Delete(file);
                Directory.Delete(folder);
            }
        }

        // ------------------------------------------------------------------ Clipboard

        /// <summary>A small picture in which each pixel is different; five wide, because rows of a bitmap end at multiples of four bytes.</summary>
        static Shot Colourful()
        {
            Shot s = new Shot { Width = 5, Height = 3, Pixels = new byte[5 * 3 * 4], Bounds = new RectI(0, 0, 5, 3) };
            for (int i = 0; i < 15; i++)
            {
                s.Pixels[i * 4] = (byte)(i * 16);
                s.Pixels[i * 4 + 1] = (byte)(255 - i * 9);
                s.Pixels[i * 4 + 2] = (byte)(i * 5 + 3);
                s.Pixels[i * 4 + 3] = (byte)(i * 11);       // Transparency means nothing here
            }
            return s;
        }

        static bool IsSame(BitmapSource b, Shot shot)
        {
            byte[] pixels = new byte[shot.Width * shot.Height * 4];
            if (b.PixelWidth != shot.Width || b.PixelHeight != shot.Height) return false;
            new FormatConvertedBitmap(b, PixelFormats.Bgra32, null, 0).CopyPixels(pixels, shot.Width * 4, 0);
            for (int i = 0; i < pixels.Length; i++)
                if (pixels[i] != (i % 4 == 3 ? 255 : shot.Pixels[i])) return false;
            return true;
        }

        static void CheckClipboard()
        {
            Console.WriteLine("Pano");
            Shot shot = Colourful();
            DataObject data = Kadraj.Design.Ui.PictureData(ShotStore.Png(shot), ShotStore.Bitmap(shot));
            MemoryStream png = data.GetData("PNG", false) as MemoryStream, bitmap = data.GetData(DataFormats.Dib, false) as MemoryStream;
            Check(png != null && IsSame(BitmapFrame.Create(png, BitmapCreateOptions.None, BitmapCacheOption.OnLoad), shot), "sohbetlerin okuduğu PNG");
            // A file is the same with a few bytes in front.
            MemoryStream file = new MemoryStream();
            if (bitmap != null)
            {
                BinaryWriter w = new BinaryWriter(file);
                w.Write((ushort)0x4D42);
                w.Write((int)bitmap.Length + 14);
                w.Write(0);
                w.Write(14 + 40);
                w.Write(bitmap.ToArray());
                file.Position = 0;
            }
            Check(bitmap != null && bitmap.Length == 40 + 3 * 16 && IsSame(BitmapFrame.Create(file, BitmapCreateOptions.None, BitmapCacheOption.OnLoad), shot), "eski programların okuduğu resim");
            Shot part = shot.Part(new RectI(3, 1, 9, 9));
            Check(part.Width == 2 && part.Height == 2 && Is(part.Bounds, 3, 1, 5, 3) && part.Pixels[0] == shot.Pixels[(5 + 3) * 4] && part.Pixels[12] == shot.Pixels[14 * 4], "resmin bir parçası");
            BitmapSource small = ShotStore.Small(new Shot { Width = 400, Height = 100, Pixels = new byte[400 * 100 * 4] }, 200, 200);
            Check(small.PixelWidth == 200 && small.PixelHeight == 50 && small.IsFrozen, "küçüğü: " + small.PixelWidth + "x" + small.PixelHeight);
        }

        // ------------------------------------------------------------------ Shortcut

        [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "LoadKeyboardLayoutW", ExactSpelling = true, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern IntPtr LoadKeyboardLayout(string name, uint flags);

        [System.Runtime.InteropServices.DllImport("user32.dll", ExactSpelling = true)]
        static extern bool UnloadKeyboardLayout(IntPtr layout);

        static void CheckKeys()
        {
            Console.WriteLine("Kısayol");
            foreach (IntPtr layout in Desktop.KeyboardLayouts)
            {
                Console.WriteLine("         klavye " + (layout.ToInt64() & 0xFFFFFFFF).ToString("X8") + ": AltGr ile " + string.Join(" ", "QEFSGH".Select(k => k + "=" + Desktop.WrittenWithAltGr(k, layout))));
                if ((layout.ToInt64() & 0xFFFF) == 0x41F) Check(Desktop.WrittenWithAltGr('Q', layout) == "@" || Desktop.WrittenWithAltGr('E', layout).Length > 0, "Türkçe klavyenin AltGr işaretleri görülüyor");
            }
            // A layout belongs to the user, except where nobody works.
            if (!IsOnGitHub) return;
            Written("00000405", "Çekçe", "[]", "FG");
            Written("0000040E", "Macarca", "[]", "FG");
            Written("00000415", "Lehçe", "\u015B", "S");
            Written("0000041F", "Türkçe", "@\u00DF", "QS");
            Written("00000409", "Amerikan", "", "");
        }

        /// <param name="keys">These write those signs; F writes nothing if it is not among them.</param>
        static void Written(string name, string language, string signs, string keys)
        {
            const uint quietly = 0x80;
            IntPtr layout = LoadKeyboardLayout(name, quietly);
            string found = string.Concat(keys.Select(k => Desktop.WrittenWithAltGr(k, layout)));
            Check(layout != IntPtr.Zero && found == signs && (keys.Contains('F') || Desktop.WrittenWithAltGr('F', layout) == ""), language + " klavyede AltGr+" + keys + ": " + found);
            UnloadKeyboardLayout(layout);
        }

        // ------------------------------------------------------------------ Taking the picture

        /// <summary>The milliseconds that TestWindow shows as bars.</summary>
        static int Bars(Shot shot)
        {
            int ms = 0;
            for (int b = 0; b < TestWindow.Bars; b++)
                if (At(shot, (2 * b + 1) * shot.Width / (2 * TestWindow.Bars), shot.Height / 4).G > 128) ms |= 1 << b;
            return ms;
        }

        static Color At(Shot shot, int x, int y)
        {
            int i = (y * shot.Width + x) * 4;
            return Color.FromRgb(shot.Pixels[i + 2], shot.Pixels[i + 1], shot.Pixels[i]);
        }

        static bool IsLike(Color a, Color b)
        {
            return Math.Abs(a.R - b.R) <= 3 && Math.Abs(a.G - b.G) <= 3 && Math.Abs(a.B - b.B) <= 3;
        }

        /// <summary>Takes some pictures and tells how long after the press each of them was drawn; negative: before it.</summary>
        static Shot Watch(ShotCamera camera, List<CaptureSource> source, TestWindow window, int count, string when)
        {
            List<double> taken = new List<double>(), late = new List<double>();
            Shot shot = null;
            for (int i = 0; i < count; i++)
            {
                long pressed = RecordingClock.Now;
                shot = camera.Take(source)[0];
                taken.Add((RecordingClock.Now - pressed) / 10000.0);
                late.Add(Bars(shot) - ((pressed - window.Origin) / 10000 & 0xFFFF));
                Thread.Sleep(30 + 7 * i);
            }
            Console.WriteLine("         " + when + ": basıştan " + string.Join(" ", late.Select(t => t.ToString("0"))) + " ms sonrası; " + string.Join(" ", taken.Select(t => t.ToString("0"))) + " ms sürdü");
            // Nothing older than the picture that was on the display when the key went down.
            Check(late.All(t => t > -50 && t < 3000), when + ": resim tuşa basılan ana ait");
            return shot;
        }

        static void CheckTaking()
        {
            Console.WriteLine("Resim");
            // Windows Server gives no pictures of a window that is almost transparent.
            TestWindow window = TestWindow.Open(0, false, !IsOnGitHub);
            try
            {
                List<CaptureSource> source = new List<CaptureSource> { CaptureSource.Window(window.Window) };
                using (ShotCamera camera = new ShotCamera())
                {
                    Watch(camera, source, window, 1, "ilk resim");
                    camera.Dispose();
                    ShotCamera.WarmUp();
                    Watch(camera, source, window, 1, "ısındıktan sonra");
                    camera.GetReady();
                    Shot shot = Watch(camera, source, window, 8, "hazır beklerken");
                    Check(shot.Width == 640 && shot.Height == 360, "boyu pencerenin boyu: " + shot.Width + "x" + shot.Height);
                    Check(IsLike(At(shot, 40, 200), Colors.Orange) && IsLike(At(shot, 600, 200), Colors.SteelBlue), "renkler aynı: " + At(shot, 40, 200) + " " + At(shot, 600, 200));
                }
            }
            finally
            {
                window.End();
            }
        }
    }
}
