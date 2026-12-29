using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kadraj.Capture;
using Kadraj.Interop;
using Kadraj.Library;
using Kadraj.Live;
using Kadraj.Models;
using Kadraj.Recorder;
using Kadraj.Rendering;
using Kadraj.Shield;

namespace Kadraj.App
{
    /// <summary>A stream of somebody who reads and scrolls pages with private things on them. All of them are invented.</summary>
    static partial class ShieldTest
    {
        /// <summary>Something that stands on a page.</summary>
        sealed class Written
        {
            public string Text;
            public bool IsPrivate;
            /// <summary>Pixels of the page</summary>
            public RectI Place;
        }

        /// <summary>A page as a browser would show it: dark on light, longer than the display.</summary>
        sealed class Page
        {
            public const int Width = 1280, Line = 36;
            public int Height;
            public byte[] Pixels;
            public readonly List<Written> Texts = new List<Written>();

            /// <param name="lines">Harmless; or label, "|" and something private; or three pieces, the one in the middle alone</param>
            public Page(string[] lines, int height, Color ink, Color paper)
            {
                Height = height;
                Thread painter = new Thread(delegate()
                {
                    DrawingVisual visual = new DrawingVisual();
                    using (DrawingContext d = visual.RenderOpen())
                    {
                        d.DrawRectangle(new SolidColorBrush(paper), null, new Rect(0, 0, Width, height));
                        for (int i = 0; i < lines.Length; i++)
                        {
                            // Two columns, line by line
                            double x = i % 2 == 0 ? 40 : 680, y = 10 + i / 2 * Line;
                            if (y + Line > height) break;
                            string[] both = lines[i].Split('|');
                            x += Write(d, both[0], x, y, ink, false);
                            if (both.Length > 1) x += 6 + Write(d, both[1], x + 6, y, ink, both.Length == 2);
                            if (both.Length > 2) Write(d, both[2], x + 6, y, ink, false);
                        }
                    }
                    RenderTargetBitmap bitmap = new RenderTargetBitmap(Width, height, 96, 96, PixelFormats.Pbgra32);
                    bitmap.Render(visual);
                    Pixels = new byte[Width * height * 4];
                    bitmap.CopyPixels(Pixels, Width * 4, 0);
                });
                painter.SetApartmentState(ApartmentState.STA);
                painter.Start();
                painter.Join();
            }

            double Write(DrawingContext d, string text, double x, double y, Color ink, bool isPrivate)
            {
                if (text.Length == 0) return 0;
                FormattedText t = new FormattedText(text, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 17, new SolidColorBrush(ink), null, TextFormattingMode.Display, 1);
                d.DrawText(t, new Point(x, y));
                Texts.Add(new Written { Text = text, IsPrivate = isPrivate, Place = new RectI((int)x, (int)y, (int)Math.Ceiling(x + t.Width), (int)Math.Ceiling(y + t.Height)) });
                return t.WidthIncludingTrailingWhitespace;
            }
        }

        /// <summary>What the made-up screen shows at a moment.</summary>
        struct Screen
        {
            public Page Page;
            public int Offset;
            public bool HasFilm;
            /// <summary>Seconds since the beginning, and since the last change</summary>
            public double At, Rests;
        }

        /// <summary>A made-up display with a page below a bar that tells the number of the picture in very soft colours.</summary>
        sealed class ReadingStream
        {
            public const int Width = Page.Width, Height = 720, Bar = 64, Bits = 12;
            public static readonly RectI Film = new RectI(900, 400, 1240, 620);
            public ShieldRules Rules = new ShieldRules(new[] { "browser" }) { ReadsTexts = true };
            /// <summary>The windows at a second, the top one first; null: a browser all the time</summary>
            public Func<double, List<SeenWindow>> Windows;
            public readonly List<string> Problems = new List<string>();
            /// <summary>Pictures that were looked at; places with something private in them, at rest and on their way; how much was left of the worst one</summary>
            public int Pictures, Resting, Moving, Unknown;
            public double Worst;
            /// <summary>Harmless texts at rest and on their way, and those among them that can still be read</summary>
            public int HarmlessResting, ReadableResting, HarmlessMoving, ReadableMoving;
            public readonly Dictionary<string, int> Needless = new Dictionary<string, int>();
            /// <summary>When the pictures were on the screen, more or less, in which most of the harmless texts cannot be read</summary>
            public readonly List<double> Blurred = new List<double>();
            /// <summary>Pictures whose number was partly covered, so that the time had to help</summary>
            public int Guessed;
            /// <summary>Longest time that a picture took on the way out (ms)</summary>
            public double Slowest;
            public string Never;
            public double NeverFrom = double.MaxValue;
            public bool CannotRead;
            /// <summary>This computer has no graphics card: it draws as many pictures as the processor manages.</summary>
            public bool IsSoftware;
            public int Skipped;
            /// <summary>What a recording of it has to cover</summary>
            public List<HiddenPlace> Hidden;
            readonly List<Screen> shown = new List<Screen>();
            readonly byte[][] noise = new byte[16][];

            /// <summary>Takes in all that was wrong with another stream, and how much could be read there.</summary>
            public void Add(ReadingStream other)
            {
                Problems.AddRange(other.Problems);
                Unknown += other.Unknown;
                Worst = Math.Max(Worst, other.Worst);
                HarmlessResting += other.HarmlessResting;
                ReadableResting += other.ReadableResting;
                HarmlessMoving += other.HarmlessMoving;
                ReadableMoving += other.ReadableMoving;
                foreach (KeyValuePair<string, int> n in other.Needless)
                {
                    int before;
                    Needless.TryGetValue(n.Key, out before);
                    Needless[n.Key] = before + n.Value;
                }
                Guessed += other.Guessed;
                Slowest = Math.Max(Slowest, other.Slowest);
                Skipped += other.Skipped;
            }

            void MakeNoise()
            {
                Random random = new Random(5);
                for (int i = 0; i < noise.Length; i++)
                {
                    noise[i] = new byte[Film.Width * Film.Height * 4];
                    int[] blocks = Enumerable.Range(0, 100 * 100).Select(n => random.Next(0x1000000)).ToArray();
                    for (int y = 0; y < Film.Height; y++)
                        for (int x = 0; x < Film.Width; x++)
                        {
                            int c = blocks[y / 9 * 100 + x / 9], at = (y * Film.Width + x) * 4;
                            noise[i][at] = (byte)c;
                            noise[i][at + 1] = (byte)(c >> 8);
                            noise[i][at + 2] = (byte)(c >> 16);
                            noise[i][at + 3] = 255;
                        }
                }
            }

            public void Run(double seconds, Func<double, Screen> screen, Action<double> acts, string pictures)
            {
                MakeNoise();
                Project look = RecordingRebuilder.MakeProject(Guid.NewGuid(), Timestamp.Now, 1, new ScreenSource { PixelWidth = Width, PixelHeight = Height, Scale = 1 }, null, new RecordingEvents());
                look.Style.Padding = look.Style.CornerRadius = look.Style.ShadowOpacity = 0;
                LiveSettings settings = new LiveSettings { Width = Width, Height = Height, VideoBitRate = 2e6 };
                RecordingClock clock = new RecordingClock();
                Stopwatch time = new Stopwatch();
                PictureTimes times = new PictureTimes();
                using (Gpu gpu = new Gpu())
                {
                    IsSoftware = gpu.IsSoftware;
                    IntPtr staging = gpu.CreateStaging(Width, Height);
                    byte[] pixels = new byte[Width * Height * 4];
                    Paint(pixels, screen(0));
                    Surface current = gpu.CreatePicture(pixels, Width, Height);
                    SeenWindow window = new SeenWindow { Place = new RectI(0, 0, Width, Height), Program = "browser" };
                    StreamShield shield = new StreamShield(gpu, () => window.Place, () => Area.Unit, Rules, () => Windows == null ? new List<SeenWindow> { window } : Windows(time.Elapsed.TotalSeconds));
                    CannotRead = shield.Status.CannotRead;
                    using (LiveSession live = new LiveSession(gpu, () => current, Width, Height, null, null, clock, look, settings, LiveTarget.Nobody.All, shield, times))
                    {
                        int count = 0;
                        live.Drawn = delegate(Surface canvas, long inStream, long moment)
                        {
                            Stopwatch one = Stopwatch.StartNew();
                            byte[] sent = gpu.ReadPixels(canvas, staging);
                            double now = time.Elapsed.TotalSeconds;
                            Judge(sent, now, now - (RecordingClock.Now - moment) / (double)RecordingClock.Second);
                            if (pictures != null && count++ % 6 == 0) Kadraj.Rendering.Pictures.Save(Kadraj.Rendering.Pictures.FromPixels(sent, Width, Height), System.IO.Path.Combine(pictures, count.ToString("0000") + ".png"));
                            Slowest = Math.Max(Slowest, one.Elapsed.TotalMilliseconds);
                        };
                        times.Add(RecordingClock.Now);
                        clock.Start(RecordingClock.Now);
                        time.Start();
                        for (long n = 0; time.Elapsed.TotalSeconds < seconds; n++)
                        {
                            acts(time.Elapsed.TotalSeconds);
                            // The film has it from now on. Until the stream can see it, it takes as long as it takes to paint it.
                            long begins = RecordingClock.Now;
                            Screen now = screen(time.Elapsed.TotalSeconds);
                            now.At = time.Elapsed.TotalSeconds;
                            Paint(pixels, now);
                            Surface next = gpu.CreatePicture(pixels, Width, Height);
                            lock (gpu.Sync)
                            {
                                current.Dispose();
                                current = next;
                                times.Add(begins);
                            }
                            long wait = n * 1000 / 60 - time.ElapsedMilliseconds;
                            if (wait > 0) Thread.Sleep((int)wait);
                        }
                        Skipped = live.Skipped;
                        clock.Stop(RecordingClock.Now);
                    }
                    Hidden = shield.Notes.Of(clock.Position);
                    current.Dispose();
                    System.Runtime.InteropServices.Marshal.Release(staging);
                }
            }

            /// <summary>The same as a film: no stream, and nobody waits.</summary>
            public void Write(Gpu gpu, string path, double seconds, Func<double, Screen> screen)
            {
                MakeNoise();
                byte[] pixels = new byte[Width * Height * 4];
                SampleTools.WriteFilm(gpu, path, Width, Height, seconds, delegate(int n)
                {
                    Screen now = screen(n / (double)SampleTools.Fps);
                    now.At = n / (double)SampleTools.Fps;
                    Paint(pixels, now);
                    return pixels;
                }, t => 0);
            }

            void Paint(byte[] pixels, Screen s)
            {
                int number;
                lock (shown)
                {
                    if (shown.Count > 0)
                    {
                        Screen last = shown[shown.Count - 1];
                        s.Rests = last.Page == s.Page && last.Offset == s.Offset ? last.Rests + s.At - last.At : 0;
                    }
                    number = shown.Count;
                    shown.Add(s);
                }
                for (int y = 0, at = 0; y < Bar; y++)
                    for (int x = 0; x < Width; x++, at += 4)
                    {
                        // So little contrast is no text for anybody. It is there twice: a cover on its way out of the page may lie on it.
                        int bit = (x * Bits / Width + (y < Bar / 2 ? 0 : Bits - Apart)) % Bits;
                        pixels[at] = pixels[at + 1] = pixels[at + 2] = (byte)((number >> bit & 1) != 0 ? 136 : 120);
                        pixels[at + 3] = 255;
                    }
                Buffer.BlockCopy(s.Page.Pixels, s.Offset * Width * 4, pixels, Bar * Width * 4, (Height - Bar) * Width * 4);
                if (!s.HasFilm) return;
                byte[] film = noise[number / 2 % noise.Length];
                for (int y = 0; y < Film.Height; y++) Buffer.BlockCopy(film, y * Film.Width * 4, pixels, ((Film.Top + y) * Width + Film.Left) * 4, Film.Width * 4);
            }

            /// <summary>So many places further to the right a bit of the number stands the second time.</summary>
            const int Apart = 4;

            /// <summary>Which picture this is, by what the bar says; where that is covered, the one that is nearest in time.</summary>
            /// <param name="at">When it was on the screen, more or less</param>
            int NumberOf(byte[] sent, double at)
            {
                int number = 0, covered = 0;
                for (int bit = 0; bit < Bits; bit++)
                {
                    int ones = 0, zeros = 0;
                    foreach (int y in new[] { 6, 24, 40, 58 })
                    {
                        int cell = (bit + (y < Bar / 2 ? 0 : Apart)) % Bits, light = sent[(y * Width + (2 * cell + 1) * Width / Bits / 2) * 4 + 1];
                        if (Math.Abs(light - 136) <= 3) ones++;
                        if (Math.Abs(light - 120) <= 3) zeros++;
                    }
                    if (ones > zeros) number |= 1 << bit;
                    else if (ones == zeros) covered |= 1 << bit;
                }
                if (covered == 0) return number;
                Guessed++;
                int best = int.MaxValue;
                double nearest = double.MaxValue;
                lock (shown)
                    for (int i = 0; i < shown.Count; i++)
                    {
                        if ((i & ~covered) != number || Math.Abs(shown[i].At - at) >= nearest) continue;
                        nearest = Math.Abs(shown[i].At - at);
                        best = i;
                    }
                return best;
            }

            void Judge(byte[] sent, double now, double at)
            {
                int number = NumberOf(sent, at);
                Screen s;
                lock (shown)
                {
                    if (number >= shown.Count || now - shown[number].At > 3)
                    {
                        Unknown++;
                        return;
                    }
                    s = shown[number];
                }
                Pictures++;
                bool rests = s.Rests > 0.05;
                int harmless = 0, readable = 0;
                foreach (Written w in s.Page.Texts)
                {
                    int top = w.Place.Top - s.Offset + Bar, bottom = w.Place.Bottom - s.Offset + Bar;
                    if (top < Bar || bottom > Height) continue;
                    RectI place = new RectI(w.Place.Left, top, w.Place.Right, bottom);
                    if (s.HasFilm && place.Right > Film.Left - 4 && place.Bottom > Film.Top - 4 && place.Top < Film.Bottom + 4) continue;
                    bool isPrivate = w.IsPrivate || w.Text == Never && now > NeverFrom;
                    double left = Strokes(sent, Width, place) / Math.Max(1.0, Strokes(s.Page.Pixels, Width, w.Place));
                    if (isPrivate)
                    {
                        if (rests) Resting++;
                        else Moving++;
                        if (left > Worst) Worst = left;
                        if (left > 0.05) Problems.Add(Say("{0:0.00} s ({1}): {2}, %{3:0} kadarı duruyor", s.At, rests ? "dururken" : "kayarken", w.Text, 100 * left));
                        continue;
                    }
                    if (rests) HarmlessResting++;
                    else HarmlessMoving++;
                    harmless++;
                    if (left > 0.8)
                    {
                        readable++;
                        if (rests) ReadableResting++;
                        else ReadableMoving++;
                    }
                    else if (rests)
                    {
                        int before;
                        Needless.TryGetValue(w.Text, out before);
                        Needless[w.Text] = before + 1;
                    }
                }
                // By its number it could be another picture: the bar may be blurred as well.
                if (readable * 2 < harmless) Blurred.Add(at);
            }

            /// <summary>Whether a recording would have hidden everything private, in each picture that was on the screen.</summary>
            /// <param name="harmless">How long harmless texts stood still (ms, all of them together), and how much of that they were covered</param>
            public void JudgeRecording(out int all, out int harmless, out int closed, List<string> open)
            {
                all = harmless = closed = 0;
                // When each of them gives way to another page, or is scrolled. Nobody has looked at the last pictures before that, so the covers begin a little earlier.
                const double early = 0.3;
                double[] goes = new double[shown.Count];
                for (int i = shown.Count - 1; i >= 0; i--) goes[i] = i + 1 == shown.Count ? double.MaxValue : shown[i].Page == shown[i + 1].Page && shown[i].Offset == shown[i + 1].Offset ? goes[i + 1] : shown[i + 1].At;
                for (int i = 0; i + 1 < shown.Count; i++)
                {
                    Screen s = shown[i];
                    foreach (double t in new[] { s.At + 0.001, Math.Max(s.At, shown[i + 1].At - 0.001) })
                        foreach (Written w in s.Page.Texts)
                        {
                            int top = w.Place.Top - s.Offset + Bar, bottom = w.Place.Bottom - s.Offset + Bar;
                            if (top < Bar || bottom > Height) continue;
                            if (s.HasFilm && w.Place.Right > Film.Left - 4 && bottom > Film.Top - 4 && top < Film.Bottom + 4) continue;
                            bool isPrivate = w.IsPrivate || w.Text == Never && t > NeverFrom;
                            if (!isPrivate && (s.Rests < 0.5 || t > goes[i] - early)) continue;
                            int hits = 0, points = 0;
                            for (double x = 0.03; x < 1; x += 0.047)
                                foreach (double y in new[] { 0.3, 0.5, 0.7 })
                                {
                                    points++;
                                    if (IsHidden(Hidden, t, (w.Place.Left + x * w.Place.Width) / Width, (top + y * w.Place.Height) / Height)) hits++;
                                }
                            if (!isPrivate)
                            {
                                // Half of the time that it was there: it is asked at both ends.
                                int lasted = (int)((shown[i + 1].At - s.At) * 500 + 0.5);
                                harmless += lasted;
                                if (hits > 0.2 * points) closed += lasted;
                                continue;
                            }
                            all++;
                            if (hits >= 0.85 * points) continue;
                            double cx = w.Place.Left + w.Place.Width / 2.0, cy = top + w.Place.Height / 2.0;
                            string covers = string.Join(", ", Hidden.Where(h => h.Contains(h.Start, cx / Width, cy / Height) && Math.Abs(h.Start - t) + Math.Abs(h.End - t) < h.End - h.Start + 1).Select(h => Say("{0} {1:0.000}-{2:0.000}", h.Kind, h.Start, h.End)));
                            open.Add(Say("{0:0.000} s ({1}): {2}, %{3:0} kadarı kapalı; orada: {4}", t, s.Rests > 0.05 ? "dururken" : "kayarken", w.Text, 100.0 * hits / points, covers));
                        }
                }
            }

            /// <summary>Upright strokes: what letters are made of</summary>
            public static int Strokes(byte[] pixels, int width, RectI place)
            {
                int count = 0;
                for (int y = place.Top; y < place.Bottom; y++)
                    for (int x = place.Left; x < place.Right - 1; x++)
                    {
                        int at = (y * width + x) * 4 + 1;
                        if (Math.Abs(pixels[at + 4] - pixels[at]) > 36) count++;
                    }
                return count;
            }
        }

        static readonly string[] Harmless =
        {
            "Bugün hava çok güzel, dışarı çıkalım mı?", "The quick brown fox jumps over the lazy dog", "Bölüm 12: Kayıp Şehir", "3 arkadaş çevrimiçi", "Toplantı saat 14.30'da başlıyor", "GG WP! 3-2 kazandık", "Seviye 87, 45.120/90.000 XP",
            "Fiyat 1.250.000 altın", "Yeni harita yarın açılıyor", "Settings > Camera > Appearance", "Nişan al ve ateş et", "Akşam yedide buluşalım", "Sezon finali cumartesi", "This update fixes three small problems", "Sunucu: Avrupa Batı", "Ses ayarları kaydedildi"
        };

        /// <summary>Lines of a page, with private things at some of them.</summary>
        static string[] Lines(int count, params object[] placed)
        {
            string[] all = Enumerable.Range(0, count).Select(i => Harmless[(i * 7 + i / 16) % Harmless.Length]).ToArray();
            for (int i = 0; i < placed.Length; i += 2) all[(int)placed[i]] = (string)placed[i + 1];
            return all;
        }

        /// <summary>What it costs to look at everything and to read it: while a page rests, and while it is scrolled all the time.</summary>
        static void TimeTexts()
        {
            Page page = new Page(Lines(144, 4, "E-posta:|deniz.kaya@example.com", 13, "Telefon:|0591 555 01 47", 47, "Giriş yapan:|mehmet_oz41@gmail.com"), 2600, Color.FromRgb(0x20, 0x21, 0x24), Colors.White);
            foreach (int[] size in new[] { new[] { 1920, 1080, 1 }, new[] { 2560, 1440, 1 }, new[] { 3840, 2160, 2 } })
                using (Gpu gpu = new Gpu())
                using (PictureDelay delay = new PictureDelay(gpu, 50))
                {
                    int width = size[0], height = size[1], large = size[2];
                    Surface[] screens = Enumerable.Range(0, 8).Select(delegate(int n)
                    {
                        byte[] pixels = new byte[width * height * 4];
                        for (int y = 0; y < height; y++)
                            for (int x = 0; x < width; x++)
                            {
                                // The page again and again beside itself, each time a little lower
                                int px = x / large, py = (y + n * 24 * large) / large + px / Page.Width * 360, from = (py % page.Height * Page.Width + px % Page.Width) * 4, to = (y * width + x) * 4;
                                pixels[to] = page.Pixels[from];
                                pixels[to + 1] = page.Pixels[from + 1];
                                pixels[to + 2] = page.Pixels[from + 2];
                                pixels[to + 3] = 255;
                            }
                        return gpu.CreatePicture(pixels, width, height);
                    }).ToArray();
                    string[] never = new string[0];
                    double alone = 0;
                    for (int phase = 0; phase < 3; phase++)
                    {
                        const int count = 120;
                        double[] took = new double[3], longest = new double[3];
                        TextWatch watch = phase == 0 ? null : TextWatch.Create(gpu, () => never);
                        if (phase > 0 && watch == null) return;
                        if (watch != null) watch.Letters = large;
                        List<Area> nothing = new List<Area>();
                        Action<int, Action> measure = delegate(int what, Action act)
                        {
                            Stopwatch one = Stopwatch.StartNew();
                            act();
                            double ms = one.Elapsed.TotalMilliseconds;
                            took[what] += ms;
                            longest[what] = Math.Max(longest[what], ms);
                        };
                        TimeSpan before = Process.GetCurrentProcess().TotalProcessorTime;
                        Stopwatch time = Stopwatch.StartNew();
                        for (int i = 0; i < count; i++)
                        {
                            long at = RecordingClock.Now;
                            Surface screen = screens[phase == 2 ? Math.Abs(i % 14 - 7) : 0];
                            VideoPicture picture = delay.Add(screen, 1920, 1080, at).Picture;
                            foreach (long looked in watch == null ? new List<long>() : watch.Looks(at - 5 * RecordingClock.Second / 3, at - 3 * RecordingClock.Second / 2))
                                measure(2, () => watch.Hidden(looked));
                            if (watch != null)
                            {
                                measure(0, watch.TakeIn);
                                measure(1, () => { lock (gpu.Sync) watch.Look(screen, picture, at, null, nothing); });
                            }
                            long wait = (i + 1) * 1000 / 30 - time.ElapsedMilliseconds;
                            if (wait > 0) Thread.Sleep((int)wait);
                        }
                        double used = (Process.GetCurrentProcess().TotalProcessorTime - before).TotalMilliseconds / time.Elapsed.TotalMilliseconds * 100;
                        if (phase == 0) alone = used;
                        else
                        {
                            Console.WriteLine(Say("  {0}x{1}, sayfa {2}: resim başına bakmak {3:0.00} ms (en çok {4:0.0}), kartı bekletmek {5:0.00} ms (en çok {6:0.0}), karar {7:0.00} ms (en çok {8:0.0})", width, height, phase == 1 ? "dururken" : "hep kayarken",
                                took[0] / count, longest[0], took[1] / count, longest[1], took[2] / count, longest[2]));
                            Console.WriteLine(Say("      {0} kez okundu, sonuncusu {1:0} ms; işlemci bir çekirdeğin %{2:0} kadarı (bu katman olmadan %{3:0})", watch.Count, watch.Took, used, alone));
                            watch.Dispose();
                        }
                    }
                    foreach (Surface s in screens) s.Dispose();
                }
        }

        /// <summary>What Windows reads where a harmless text stands, and what that was taken for: each Windows reads in its own way.</summary>
        static string Reason(IEnumerable<Page> pages, string text, string never)
        {
            foreach (Page page in pages)
            {
                int index = page.Texts.FindIndex(t => t.Text == text), height = Math.Min(page.Height, ReadingStream.Height);
                if (index < 0) continue;
                RectI place = page.Texts[index].Place;
                int top = Math.Max(0, Math.Min(page.Height - height, place.Top - height / 2));
                byte[] light = new byte[Page.Width * height];
                for (int i = 0; i < light.Length; i++)
                {
                    int from = (top * Page.Width + i) * 4;
                    light[i] = (byte)((page.Pixels[from] * 18 + page.Pixels[from + 1] * 183 + page.Pixels[from + 2] * 55) >> 8);
                }
                PrivatePlaces finder = PrivatePlaces.Create();
                finder.Own = new[] { never };
                Area where = new Area(place.Left, place.Top - top + 4, place.Right, place.Bottom - top - 4);
                string kinds = string.Join(", ", finder.Find(light, Page.Width, height).Where(p => !p.Place.Intersect(where).IsEmpty).Select(p => p.Kind.ToString()).Distinct());
                string read = string.Join(" / ", finder.Lines.Where(l => l.Words.Any(w => !w.Place.Intersect(where).IsEmpty)).Select(l => l.ToString()));
                return Say("; okunan: \"{0}\", sayıldığı: {1}", read, kinds.Length == 0 ? "hiçbir şey" : kinds);
            }
            return "";
        }

        /// <param name="pictures">Where to put some of what the viewers see; null: nowhere</param>
        static void CheckTexts(string pictures = null)
        {
            Console.WriteLine("İzin verilen pencerede yazılar");
            Page long1 = new Page(Lines(144, 4, "E-posta:|deniz.kaya@example.com", 13, "Telefon:|0591 555 01 47", 22, "Akşam|Gölgeköy|meydanında buluşuyoruz", 40, "IBAN:|TR33 0006 1005 1978 6457 8413 26", 47, "Giriş yapan:|mehmet_oz41@gmail.com",
                58, "Stream key:|" + Made("live_384920175_", 30), 71, "WhatsApp|+90 592 555 01 83", 90, "Kart:|5555 5555 5555 4444", 103, "Kimden:|elif.novak@example.org", 118, "IP adresi:|203.0.113.77:25565"), 2600, Color.FromRgb(0x20, 0x21, 0x24), Colors.White);
            Page dark = new Page(Lines(36, 6, "Hesap|zeynep.demir@example.org", 17, "Tel|0593 555 01 12", 25, "IBAN|DE89 3704 0044 0532 0130 00"), 656, Color.FromRgb(0xDB, 0xDE, 0xE1), Color.FromRgb(0x31, 0x33, 0x38));
            const double scrolls = 1.6, stops = 2.4, turns = 3.4, back = 4.6, words = 7.2, ends = 11;
            if (pictures != null) Kadraj.Rendering.Pictures.Save(Kadraj.Rendering.Pictures.FromPixels(long1.Pixels, Page.Width, long1.Height), System.IO.Path.Combine(pictures, "page.png"));
            Func<string, ReadingStream> run = delegate(string folder)
            {
                ReadingStream one = new ReadingStream { Never = "Gölgeköy" };
                one.Run(ends, delegate(double t)
                {
                    if (t >= turns && t < back) return new Screen { Page = dark };
                    // Slowly at first, then faster and slower again
                    double way = Math.Max(0, Math.Min(1, (t - scrolls) / (stops - scrolls)));
                    if (t >= back) return new Screen { Page = long1, Offset = 180, HasFilm = true };
                    return new Screen { Page = long1, Offset = (int)(900 * way * way * (3 - 2 * way)) };
                }, delegate(double t)
                {
                    if (t < words || one.Rules.Never.Length > 0) return;
                    one.Rules.Never = new[] { "Gölgeköy" };
                    one.NeverFrom = t + 0.6;
                }, folder);
                return one;
            };
            ReadingStream stream = run(pictures), last = stream;
            if (stream.CannotRead)
            {
                Console.WriteLine("  bu Windows'ta yazı tanıma yok, bu bölüm denenemedi");
                return;
            }
            // A computer without a graphics card draws fewer of them: between 114 and 180 on GitHub's machines. If that is not enough to judge,
            // it streams once more. That one has to be enough by itself, or Kadraj is too slow, and what is wrong in either of them counts.
            // With a graphics card there is no excuse for so few.
            const int enough = 100, resting = 220, moving = 20;
            List<ReadingStream> streams = new List<ReadingStream> { stream };
            if (stream.IsSoftware && (stream.Pictures <= enough || stream.Resting <= resting || stream.Moving <= moving))
            {
                Console.WriteLine(Say("    {0} resim, özel yazılar {1} kez dururken, {2} kez kayarken: bu kadarı az, bir yayın daha", stream.Pictures, stream.Resting, stream.Moving));
                streams.Add(last = run(null));
                stream.Add(last);
            }
            Check(last.Pictures > enough && stream.Unknown <= 2, Say("{0} resme bakıldı, {1} tanesi tanınmadı", last.Pictures, stream.Unknown));
            foreach (string p in stream.Problems.Take(12)) Console.WriteLine("      " + p);
            Check(last.Resting > resting && last.Moving > moving && stream.Problems.Count == 0, Say("özel yazılar {0} kez dururken, {1} kez kayarken geçti, {2} kez okunabildi (en kötüsünde %{3:0.0} kaldı)", last.Resting, last.Moving, stream.Problems.Count, 100 * stream.Worst));
            Check(stream.ReadableResting >= 0.97 * stream.HarmlessResting, Say("dururken zararsız yazıların %{0:0.0} kadarı okunuyor", 100.0 * stream.ReadableResting / Math.Max(1, stream.HarmlessResting)));
            Console.WriteLine(Say("    kayarken %{0:0} kadarı okunuyor; bir resmi okuyup bakmak en çok {1:0} ms", 100.0 * stream.ReadableMoving / Math.Max(1, stream.HarmlessMoving), stream.Slowest));
            foreach (KeyValuePair<string, int> n in stream.Needless.OrderByDescending(n => n.Value).Take(6)) Console.WriteLine("      boşuna kapandı (" + n.Value + " resimde): " + n.Key + Reason(new[] { long1, dark }, n.Key, stream.Never));
            Check(stream.Skipped == 0, "atlanan resim yok: " + stream.Skipped);
            if (stream.Guessed > 0) Console.WriteLine("    " + stream.Guessed + " resmin numarası örtülüydü, saatine göre bulundu");
            int all = 0, harmless = 0, closed = 0;
            List<string> open = new List<string>();
            foreach (ReadingStream one in streams)
            {
                int passed, still, covered;
                one.JudgeRecording(out passed, out still, out covered, open);
                all += passed;
                harmless += still;
                closed += covered;
            }
            List<HiddenPlace> covers = streams.SelectMany(s => s.Hidden).ToList();
            foreach (string o in open.Take(12)) Console.WriteLine("      kayıtta açık: " + o);
            Check(all > 1000 * streams.Count && open.Count == 0, Say("aynı yazılar kayıtta: {0} kez geçti, {1} kez açık; {2} kapak ({3} tanesi okunamayan yer)", all, open.Count, covers.Count, covers.Count(h => h.Kind == HiddenKind.Unread)));
            Check(closed <= 0.05 * harmless, Say("kayıtta dururken zararsız yazıların %{0:0.0} kadarı kapalı", 100.0 * closed / Math.Max(1, harmless)));
        }

        /// <summary>
        /// Nobody reads a game. When it gives way to a window that may be seen, that one is in the picture before Windows tells of
        /// it, and longer than that when the game comes back: its texts must not be sent in the meantime. And a game that only
        /// changes its mode stays as it is.
        /// </summary>
        static void CheckLeaving()
        {
            Console.WriteLine("Tam ekran oyundan izinli pencereye geçerken");
            Page game = new Page(Lines(36), 656, Color.FromRgb(0xDB, 0xDE, 0xE1), Color.FromRgb(0x31, 0x33, 0x38));
            Page mail = new Page(Lines(36, 2, "Kimden:|elif.novak@example.org", 9, "Telefon:|0591 555 01 47", 20, "E-posta:|deniz.kaya@example.com", 31, "Tel|0593 555 01 12"), 656, Color.FromRgb(0x20, 0x21, 0x24), Colors.White);
            RectI display = new RectI(0, 0, ReadingStream.Width, ReadingStream.Height), below = new RectI(0, ReadingStream.Bar, display.Right, display.Bottom);
            SeenWindow playing = new SeenWindow { Place = display, Program = "game", IsBare = true };
            // The game ends; later the window comes out of the taskbar over it. The list tells of a window only after the picture has
            // it, and has forgotten it while it still fades away.
            const double ends = 1.2, starts = 2.6, comes = 4, goes = 5.4, lag = 0.05, fades = 0.15;
            // Until the shield knows the windows there is only the card.
            const double begun = 0.5;
            foreach (bool all in new[] { false, true })
            {
                bool hasFlown = false;
                ReadingStream stream = new ReadingStream { Rules = new ShieldRules(all ? null : new[] { "browser", "game" }) { ReadsTexts = true } };
                stream.Windows = delegate(double t)
                {
                    List<SeenWindow> now = new List<SeenWindow>();
                    if (t >= ends + lag && t < starts - fades) now.Add(new SeenWindow { Place = display, Program = "browser" });
                    else
                    {
                        if (t >= comes && t < goes - fades)
                        {
                            // In the first look it is still on its way.
                            now.Add(new SeenWindow { Place = below, Program = "browser", Flies = !hasFlown });
                            hasFlown = true;
                        }
                        now.Add(playing);
                    }
                    // What was asked for at the beginning is known only when all windows have been looked at.
                    Thread.Sleep(10);
                    return now;
                };
                stream.Run(goes + 1.9, t => new Screen { Page = t >= ends && t < starts || t >= comes && t < goes ? mail : game }, t => { }, null);
                if (stream.CannotRead)
                {
                    Console.WriteLine("  bu Windows'ta yazı tanıma yok, bu bölüm denenemedi");
                    return;
                }
                foreach (string p in stream.Problems.Take(12)) Console.WriteLine("      " + p);
                Check(stream.Resting > 40 && stream.Problems.Count == 0, Say("{0}: özel yazılar {1} kez geçti, {2} kez okunabildi", all ? "her şey görünürken" : "seçilen programlarda", stream.Resting + stream.Moving, stream.Problems.Count));
                List<double> needless = stream.Blurred.Where(t => t > begun && new[] { ends, starts, comes, goes }.All(c => t < c - 0.3 || t > c + 0.6)).ToList();
                Check(needless.Count == 0, Say("yalnızca geçişlerde bulanık: {0} resim, başka zaman {1} resim", stream.Blurred.Count, needless.Count) + string.Concat(needless.Take(6).Select(t => Say(" {0:0.00} s", t))));
            }

            // For a moment it has a frame, then it is a little smaller. Both times it fills the display again right after that. In the end it stays a window like others.
            const double framed = 1, smaller = 2, moment = 0.15, stays = 3;
            ReadingStream still = new ReadingStream { Rules = new ShieldRules(new[] { "browser", "game" }) { ReadsTexts = true } };
            int looks = 0;
            still.Windows = delegate(double t)
            {
                SeenWindow now = playing;
                if (t >= framed && t < framed + moment || t >= stays + lag) now.IsBare = false;
                if (t >= smaller && t < smaller + moment) now.Place = new RectI(0, 0, display.Right - 1, display.Bottom - 1);
                if (t < stays && (now.IsBare != playing.IsBare || now.Place.Right != display.Right)) looks++;
                return new List<SeenWindow> { now };
            };
            still.Run(stays + 2.7, t => new Screen { Page = t >= stays ? mail : game }, t => { }, null);
            int blurred = still.Blurred.Count(t => t > begun && t < stays - 0.3);
            Check(looks >= 2 && still.Pictures > 20 && blurred == 0, Say("oyun bir an için tam ekran değilken bulanıklaşmıyor: {0} bakışta öyleydi, {1} resim bulanık", looks, blurred));
            foreach (string p in still.Problems.Take(12)) Console.WriteLine("      " + p);
            Check(still.Resting > 10 && still.Problems.Count == 0, Say("pencere olarak kalınca özel yazıları {0} kez geçti, {1} kez okunabildi", still.Resting + still.Moving, still.Problems.Count));
        }
    }
}
