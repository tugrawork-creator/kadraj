using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kadraj.Capture;
using Kadraj.Library;
using Kadraj.Live;
using Kadraj.Media;
using Kadraj.Models;
using Kadraj.Recorder;
using Kadraj.Rendering;
using Kadraj.Shield;

namespace Kadraj.App
{
    /// <summary>Tries the shield of a stream on pictures. For development.</summary>
    static class ShieldTools
    {
        /// <summary>Writes what is read in a picture, word by word: line, left, top, right, bottom (pixels of the picture), text.</summary>
        public static int Read(string path, double scale, string to)
        {
            int w, h;
            byte[] pixels = Gray(path, scale, out w, out h);
            ScreenReader reader = ScreenReader.Create();
            if (reader == null)
            {
                Console.WriteLine("bu Windows'ta yazı tanıma yok");
                return 3;
            }
            long best = long.MaxValue;
            List<ReadLine> lines = null;
            for (int i = 0; i < 3; i++)
            {
                Stopwatch watch = Stopwatch.StartNew();
                lines = reader.Read(pixels, w, h);
                best = Math.Min(best, watch.ElapsedMilliseconds);
            }
            using (StreamWriter f = new StreamWriter(to))
                for (int n = 0; n < lines.Count; n++)
                    foreach (ReadWord word in lines[n].Words)
                        f.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0}\t{1:F1}\t{2:F1}\t{3:F1}\t{4:F1}\t{5}", n, word.Place.Left / scale, word.Place.Top / scale, word.Place.Right / scale, word.Place.Bottom / scale, word.Text));
            Console.WriteLine(w + "x" + h + ", " + lines.Count + " satır, " + best + " ms, en büyük resim " + ScreenReader.Largest);
            return 0;
        }

        /// <summary>How long it takes to find out whose windows are seen on the displays. Numbers only: whose they are is nobody's business.</summary>
        public static int Windows()
        {
            WindowWatch watch = new WindowWatch();
            List<double> times = new List<double>();
            List<SeenWindow> seen = null;
            TimeSpan began = Process.GetCurrentProcess().TotalProcessorTime;
            Stopwatch all = Stopwatch.StartNew();
            for (int i = 0; i < 200; i++)
            {
                Stopwatch one = Stopwatch.StartNew();
                seen = watch.List();
                times.Add(one.Elapsed.TotalMilliseconds);
                Thread.Sleep(25);
            }
            double busy = (Process.GetCurrentProcess().TotalProcessorTime - began).TotalMilliseconds;
            Say("ilk bakış {0:0.0} ms, sonra ortanca {1:0.00} ms, en uzun {2:0.00} ms; bir çekirdeğin %{3:0.0} kadarı", times[0], times.Skip(1).OrderBy(t => t).ElementAt(100), times.Skip(1).Max(), 100 * busy / all.Elapsed.TotalMilliseconds);
            Say("{0} pencere görünüyor, {1} tanesinin programı bilinmiyor, {2} tanesinin arkası görünebilir, {3} program tıkları geçiren pencere açmış", seen.Count, seen.Count(w => w.Program == null), seen.Count(w => w.IsClear), watch.Glasses.Count);
            foreach (CaptureSource display in CaptureSource.Displays())
            {
                List<SeenPart> parts = WindowWatch.Divide(display.Bounds, seen, p => false);
                Say("{0}x{1}: {2} parça, {3} program; %{4:0.0} kadarında pencere yok, %{5:0.0} masaüstü, %{6:0.0} görev çubuğu", display.Bounds.Width, display.Bounds.Height, parts.Count, parts.Select(p => p.Program).Distinct().Count(),
                    Part(parts, display, p => p == null), Part(parts, display, p => p == Programs.TheDesktop), Part(parts, display, p => p == Programs.TheTaskbar));
            }
            return 0;
        }

        static double Part(List<SeenPart> parts, CaptureSource display, Func<string, bool> of)
        {
            return 100 * parts.Where(p => of(p.Program)).Sum(p => p.Place.Width * (double)p.Place.Height) / (display.Bounds.Width * (double)display.Bounds.Height);
        }

        static void Say(string text, params object[] values)
        {
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, text, values));
        }

        /// <summary>A picture as a stream shows it when nobody may see these places.</summary>
        /// <param name="places">Each: left, top, right, bottom in fractions of the picture, with commas</param>
        public static int Cover(string path, string to, IEnumerable<string> places)
        {
            BitmapSource picture = new FormatConvertedBitmap(Pictures.Open(path, int.MaxValue), PixelFormats.Bgra32, null, 0);
            int w = picture.PixelWidth, h = picture.PixelHeight;
            byte[] pixels = new byte[w * h * 4];
            picture.CopyPixels(pixels, w * 4, 0);
            List<Area> hidden = new List<Area>();
            foreach (string p in places)
            {
                string[] n = p.Split(',');
                hidden.Add(new Area(Number(n[0]), Number(n[1]), Number(n[2]), Number(n[3])));
            }
            Project look = RecordingRebuilder.MakeProject(Guid.NewGuid(), Timestamp.Now, 1, new ScreenSource { PixelWidth = w, PixelHeight = h, Scale = 1 }, null, new RecordingEvents());
            look.Style.Padding = look.Style.CornerRadius = look.Style.ShadowOpacity = 0;
            using (Gpu gpu = new Gpu())
            using (Surface s = gpu.CreatePicture(pixels, w, h))
            using (Surface canvas = gpu.CreateCanvas(w & ~1, h & ~1))
            using (PictureDelay pictures = new PictureDelay(gpu, 1))
            using (ShieldPainter painter = new ShieldPainter(gpu))
            using (FrameRenderer renderer = new FrameRenderer(gpu))
            {
                VideoPicture p = pictures.Add(s, w & ~1, h & ~1, 0).Picture;
                painter.Cover(p, hidden);
                renderer.Draw(new Scene(look, new RecordingEvents(), canvas.Width, canvas.Height), p, null, 0.5, canvas);
                Pictures.Save(Pictures.FromPixels(gpu.ReadPixels(canvas), canvas.Width, canvas.Height), to);
            }
            return 0;
        }

        static double Number(string text)
        {
            return double.Parse(text, CultureInfo.InvariantCulture);
        }

        /// <summary>Writes what is private in each picture of a folder: kind, left, top, right, bottom (pixels), into a file beside it.</summary>
        public static int Find(string folder, string ending, string own, double letters)
        {
            PrivatePlaces places = PrivatePlaces.Create();
            if (places == null)
            {
                Console.WriteLine("bu Windows'ta yazı tanıma yok");
                return 3;
            }
            places.Letters = letters;
            if (!string.IsNullOrEmpty(own)) places.Own = own.Split(';');
            string[] paths = Directory.GetFiles(folder, "*.png");
            Array.Sort(paths, string.CompareOrdinal);
            long all = 0, longest = 0;
            foreach (string path in paths)
            {
                int w, h;
                byte[] pixels = Gray(path, 1, out w, out h);
                long best = long.MaxValue;
                List<PrivatePlace> found = null;
                for (int i = 0; i < 3; i++)
                {
                    Stopwatch watch = Stopwatch.StartNew();
                    found = places.Find(pixels, w, h);
                    best = Math.Min(best, watch.ElapsedMilliseconds);
                }
                all += best;
                longest = Math.Max(longest, best);
                using (StreamWriter f = new StreamWriter(Path.ChangeExtension(path, ending)))
                    foreach (PrivatePlace p in found)
                        f.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0}\t{1:F1}\t{2:F1}\t{3:F1}\t{4:F1}", p.Kind, p.Place.Left, p.Place.Top, p.Place.Right, p.Place.Bottom));
                using (StreamWriter f = new StreamWriter(Path.ChangeExtension(path, ending + ".txt")))
                {
                    foreach (ReadLine l in places.Lines) f.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0:F0}\t{1:F0}\t{2}", l.Words[0].Place.Left, l.Words[0].Place.Top, l));
                    foreach (Area a in places.Unread) f.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0:F0}\t{1:F0}\t(okunmadı, {2:F0}x{3:F0})", a.Left, a.Top, a.Width, a.Height));
                }
            }
            Console.WriteLine(paths.Length + " resim, ortalama " + all / Math.Max(1, paths.Length) + " ms, en uzun " + longest + " ms");
            return 0;
        }

        /// <summary>How many places of a film count as private, how much of the picture they cover on the average, and how long the search takes. Tells no texts.</summary>
        /// <param name="list">Where to write them down: kind, begin, end (seconds), left, top, width, height (fractions); null: nowhere</param>
        public static int Search(string path, double letters, string list)
        {
            double length;
            using (Gpu gpu = new Gpu())
            using (VideoReader film = new VideoReader(gpu, path)) length = film.Duration;
            Stopwatch watch = Stopwatch.StartNew();
            List<HiddenPlace> found = FilmSearch.Find(path, length, letters, new string[0], delegate { }, () => false);
            double took = watch.Elapsed.TotalSeconds;
            foreach (HiddenKind kind in new[] { HiddenKind.Text, HiddenKind.Unread })
            {
                List<HiddenPlace> some = found.FindAll(h => h.Kind == kind);
                Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0}: {1} kapak, ortalama görüntünün %{2:0.00} kadarı", kind, some.Count, 100 * some.Sum(h => (h.End - h.Start) * h.Width * h.Height) / Math.Max(0.001, length)));
            }
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0:0.0} saniyelik video {1:0.0} saniyede arandı", length, took));
            if (list != null) File.WriteAllLines(list, found.Select(h => string.Format(CultureInfo.InvariantCulture, "{0}\t{1:0.00}\t{2:0.00}\t{3:0.0000}\t{4:0.0000}\t{5:0.0000}\t{6:0.0000}", h.Kind, h.Start, h.End, h.X, h.Y, h.Width, h.Height)));
            return 0;
        }

        static byte[] Gray(string path, double scale, out int w, out int h)
        {
            BitmapSource picture = Pictures.Open(path, int.MaxValue);
            if (picture == null) throw new FileNotFoundException(path);
            if (scale != 1) picture = new TransformedBitmap(picture, new ScaleTransform(scale, scale));
            FormatConvertedBitmap gray = new FormatConvertedBitmap(picture, PixelFormats.Gray8, null, 0);
            w = gray.PixelWidth;
            h = gray.PixelHeight;
            byte[] pixels = new byte[w * h];
            gray.CopyPixels(pixels, w, 0);
            return pixels;
        }
    }
}
