using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Kadraj.Capture;
using Kadraj.Interop;
using Kadraj.Live;
using Kadraj.Models;
using Kadraj.Rendering;
using Kadraj.Shield;

namespace Kadraj.App
{
    static partial class ShieldTest
    {
        // ------------------------------------------------------------------ Whose window is seen where

        static bool Holds(RectI r, int x, int y)
        {
            return x >= r.Left && x < r.Right && y >= r.Top && y < r.Bottom;
        }

        static double Size(RectI r)
        {
            return r.Width * (double)r.Height;
        }

        static void CheckWindows()
        {
            Console.WriteLine("Kimin penceresi nerede görünüyor");
            Func<string, bool> allows = p => p == "game" || p == "chat";
            RectI display = new RectI(0, 0, 1920, 1080), toast = new RectI(1510, 900, 1900, 1040);
            List<SeenPart> parts = WindowWatch.Divide(display, new[] { new SeenWindow { Place = display, Program = "game" } }, allows);
            Check(parts.Count == 1 && parts[0].IsAllowed && Size(parts[0].Place) == Size(display), "tam ekran oyun: hepsi görünüyor");
            parts = WindowWatch.Divide(display, new[] { new SeenWindow { Place = toast, Program = "news" }, new SeenWindow { Place = display, Program = "game" } }, allows);
            List<SeenPart> hidden = parts.Where(p => !p.IsAllowed).ToList();
            Check(hidden.Count == 1 && hidden[0].Program == "news" && hidden[0].Place.Left == toast.Left && hidden[0].Place.Bottom == toast.Bottom && Size(hidden[0].Place) == Size(toast)
                && parts.Sum(p => Size(p.Place)) == Size(display), "üstündeki bildirim: yalnızca onun yeri kapanıyor");
            parts = WindowWatch.Divide(display, new[] { new SeenWindow { Place = display, Program = "game" }, new SeenWindow { Place = toast, Program = "news" } }, allows);
            Check(parts.Count == 1 && parts[0].IsAllowed, "oyunun altında kalan pencere hiçbir şey kapatmıyor");
            parts = WindowWatch.Divide(display, new SeenWindow[0], allows);
            Check(parts.Count == 1 && !parts[0].IsAllowed, "hiç pencere yoksa hepsi kapalı");
            parts = WindowWatch.Divide(display, new[] { new SeenWindow { Place = display } }, p => true);
            Check(parts.Count == 1 && !parts[0].IsAllowed, "kimin olduğu bilinmeyen pencere kapalı");
            parts = WindowWatch.Divide(display, new[] { new SeenWindow { Place = display, Program = "chat", IsClear = true }, new SeenWindow { Place = toast, Program = "news" }, new SeenWindow { Place = display, Program = "game" } }, allows);
            Check(parts.Where(p => !p.IsAllowed).Sum(p => Size(p.Place)) == Size(toast), "izinli ama saydam bir pencerenin arkasındaki bildirim de kapanıyor");
            parts = WindowWatch.Divide(display, new[] { new SeenWindow { Place = toast, Program = "news", Flies = true }, new SeenWindow { Place = display, Program = "game" } }, allows);
            Check(parts.Any(p => !p.IsAllowed && Size(p.Place) == Size(display)), "görev çubuğundan çıkan pencere yoldayken her yer kapalı");
            parts = WindowWatch.Divide(display, new[] { new SeenWindow { Place = display, Program = "chat", Flies = true }, new SeenWindow { Place = toast, Program = "news" }, new SeenWindow { Place = display, Program = "game" } }, allows);
            Check(parts.Where(p => !p.IsAllowed).Sum(p => Size(p.Place)) == Size(toast), "yoldaki izinli pencere hiçbir yeri açmıyor");

            CheckDragged(allows, display, toast);

            // Many made-up desktops, point by point: who is on top?
            Random random = new Random(1);
            RectI area = new RectI(-20, 10, 40, 50);
            int wrong = 0, most = 0, points = 0;
            for (int n = 0; n < 500; n++)
            {
                List<SeenWindow> windows = new List<SeenWindow>();
                for (int k = random.Next(0, 16); k > 0; k--)
                {
                    int left = random.Next(-40, 45), top = random.Next(-10, 55);
                    windows.Add(new SeenWindow { Place = new RectI(left, top, left + random.Next(1, 50), top + random.Next(1, 35)),
                        Program = random.Next(9) == 0 ? null : new[] { "game", "chat", "news", "mail", "desk" }[random.Next(5)], IsClear = random.Next(6) == 0 });
                }
                parts = WindowWatch.Divide(area, windows, allows);
                most = Math.Max(most, parts.Count);
                for (int y = area.Top; y < area.Bottom; y++)
                    for (int x = area.Left; x < area.Right; x++, points++)
                    {
                        int at = windows.FindIndex(w => Holds(w.Place, x, y) && !(w.IsClear && w.Program != null && allows(w.Program)));
                        string who = at < 0 ? null : windows[at].Program;
                        List<SeenPart> here = parts.Where(p => Holds(p.Place, x, y)).ToList();
                        if (here.Count != 1 || here[0].Program != who || here[0].IsAllowed != (who != null && allows(who))) wrong++;
                    }
            }
            Check(wrong == 0, Say("500 uydurma masaüstünde {0} noktanın hepsinde en üstteki pencere sayıldı (en çok {1} parça)", points, most));

            // The open programs of this computer. Their names are nobody's business, not even in the output of a test.
            Stopwatch asked = Stopwatch.StartNew();
            List<Programs.Shown> open = Programs.Open();
            Check(open.Select(p => p.Key).Distinct().Count() == open.Count && open.TrueForAll(p => p.IsOpen && p.Name.Length > 0) && open.Count >= 2 && open[open.Count - 2].Key == Programs.TheDesktop && open[open.Count - 1].Key == Programs.TheTaskbar,
                Say("açık programlar sayılabiliyor: {0}, {1} tanesinin simgesi var, {2} ms", open.Count, open.Count(p => p.Sign != null), asked.ElapsedMilliseconds));

            List<SeenWindow> confetti = new List<SeenWindow>();
            for (int n = 0; n < 6000; n++)
            {
                int left = random.Next(0, 1900), top = random.Next(0, 1060);
                confetti.Add(new SeenWindow { Place = new RectI(left, top, left + 8, top + 8), Program = "game" });
            }
            confetti.Add(new SeenWindow { Place = display, Program = "game" });
            Stopwatch watch = Stopwatch.StartNew();
            parts = WindowWatch.Divide(display, confetti, allows);
            Check(Math.Abs(parts.Sum(p => Size(p.Place)) - Size(display)) < 1 && parts.Any(p => !p.IsAllowed), Say("binlerce minik pencerede sayım bitiyor ve gerisi kapalı kalıyor ({0} parça, {1} ms)", parts.Count, watch.ElapsedMilliseconds));
        }

        // ------------------------------------------------------------------ From one moment to the next

        static bool Covers(IEnumerable<Area> places, Area what)
        {
            for (int y = 1; y < 20; y++)
                for (int x = 1; x < 20; x++)
                    if (!places.Any(p => p.Contains(what.Left + what.Width * x / 20, what.Top + what.Height * y / 20))) return false;
            return true;
        }

        static void CheckDragged(Func<string, bool> allows, RectI display, RectI toast)
        {
            // Dragged back and forth, with a look every few pictures: also where it was in between nothing may be open.
            Random hand = new Random(7);
            int open = 0, unsteady = 0, pictures = 0;
            for (int n = 0; n < 200; n++)
            {
                RectI dragged = new RectI(700, 400, 1200, 700), before = dragged;
                Desktop.PointI step = new Desktop.PointI(0, 0);
                int dx = hand.Next(-30, 31), dy = hand.Next(-30, 31);
                for (int look = 0; look < 12; look++)
                {
                    List<RectI> between = new List<RectI> { dragged };
                    // Three pictures from one look to the next. It turns back at most once meanwhile, not while it has only begun.
                    int turns = look > 0 && look % 3 == 0 ? hand.Next(3) : -1;
                    for (int picture = 0; picture < 3; picture++)
                    {
                        if (picture == turns)
                        {
                            dx = -dx;
                            dy = -dy;
                        }
                        dragged = new RectI(dragged.Left + dx, dragged.Top + dy, dragged.Right + dx, dragged.Bottom + dy);
                        between.Add(dragged);
                    }
                    SeenWindow hiddenOne = new SeenWindow { Place = dragged, Program = "news" }, shownOne = new SeenWindow { Place = dragged, Program = "chat" };
                    Desktop.PointI way = WindowWatch.Move(ref hiddenOne, before, step);
                    WindowWatch.Move(ref shownOne, before, step);
                    step = way;
                    before = dragged;
                    List<SeenPart> covers = WindowWatch.Divide(display, new[] { hiddenOne, new SeenWindow { Place = display, Program = "game" } }, allows),
                        opens = WindowWatch.Divide(display, new[] { shownOne }, allows);
                    foreach (RectI r in between)
                    {
                        pictures++;
                        if (covers.Where(p => p.IsAllowed).Any(p => p.Place.Left < r.Right && p.Place.Right > r.Left && p.Place.Top < r.Bottom && p.Place.Bottom > r.Top)) open++;
                        if (opens.Where(p => p.IsAllowed).Any(p => p.Place.Left < r.Left || p.Place.Right > r.Right || p.Place.Top < r.Top || p.Place.Bottom > r.Bottom)) unsteady++;
                    }
                }
            }
            Check(open == 0, "sürüklenen gizli pencere iki bakış arasında da kapalı: " + pictures + " resmin " + open + " tanesinde açık");
            Check(unsteady == 0, "sürüklenen izinli pencere, altındakini açmıyor: " + unsteady);
            SeenWindow still = new SeenWindow { Place = toast, Program = "news" };
            WindowWatch.Move(ref still, toast, new Desktop.PointI(0, 0));
            Check(!still.Moves, "duran pencerenin yalnızca kendi yeri kapanıyor");
        }

        static void CheckMoments()
        {
            Console.WriteLine("Bir pencere gelip giderken");
            const double from = 0.9, until = 1.2, breaks = 2.6;
            RectI display = new RectI(-1000, 0, 0, 500), toast = new RectI(-300, 300, 0, 400);
            Area place = new Area(0.7, 0.6, 1, 0.8);
            ShieldRules rules = new ShieldRules(new[] { "game" });
            Gpu gpu = new Gpu();
            // It takes a moment to begin, on a busy computer half a second. Until then everything is hidden. So the time counts from the first
            // moment whose windows the shield knows; before that only the game is there.
            long made = RecordingClock.Now, start = long.MaxValue;
            Func<double> seconds = () => (RecordingClock.Now - start) / (double)RecordingClock.Second;
            Func<double, long> clock = t => start + (long)(t * RecordingClock.Second);
            Func<List<SeenWindow>> windows = delegate
            {
                double t = seconds();
                // Nobody answers any more.
                if (t > breaks) Thread.Sleep(5000);
                List<SeenWindow> all = new List<SeenWindow>();
                if (t >= from && t < until) all.Add(new SeenWindow { Place = toast, Program = "news" });
                all.Add(new SeenWindow { Place = display, Program = "game" });
                return all;
            };
            using (gpu)
            using (StreamShield shield = new StreamShield(gpu, () => display, () => Area.Unit, rules, windows))
            {
                // The stream is so far behind the screen. A shield that needs longer would miss its first pictures.
                const long most = (long)(StreamShield.Behind * RecordingClock.Second);
                long first;
                do
                {
                    Thread.Sleep(5);
                    // A moment is known only when it is known what came right after it.
                    first = RecordingClock.Now - RecordingClock.Second / 4;
                }
                while (!shield.Hidden(first, new List<Area>()) && first - made < most);
                start = first;
                Check(first - made < most, Say("kalkan pencereleri {0} ms sonra biliyor", (first - made) / 10000));
                while (seconds() < 2) Thread.Sleep(5);
                int open = 0, covered = 0, wrong = 0, unknown = 0;
                for (double t = 0; t < 1.75; t += 0.005)
                {
                    List<Area> places = new List<Area>();
                    if (!shield.Hidden(clock(t), places))
                    {
                        unknown++;
                        continue;
                    }
                    bool isCovered = Covers(places, place), hasMore = places.Any(p => p.Left < 0.699 || p.Top < 0.599 || p.Bottom > 0.801);
                    if (isCovered) covered++;
                    else open++;
                    // Known a moment before it comes, and gone only when it has faded away. Not much longer than that, though.
                    if (t > from - 0.15 && t < until + 0.45 && !isCovered || (t < from - 0.3 || t > until + 0.65) && places.Count > 0 || hasMore) wrong++;
                }
                Check(wrong == 0 && unknown == 0 && open > 100 && covered > 150, Say("bildirim gelmeden önce kapanıyor, solana kadar kapalı: {0} an kapalı, {1} an açık, {2} yanlış, {3} bilinmeyen", covered, open, wrong, unknown));
                List<Area> now = new List<Area>();
                Check(!shield.Hidden(clock(seconds() + 0.01), now), "az sonrası bilinmeyen bir an: hepsi kapalı");
                Check(shield.IsHidden(0.8, 0.7, clock(1.1)) && !shield.IsHidden(0.2, 0.2, clock(1.1)) && !shield.IsHidden(0.8, 0.7, clock(0.5)), "bildirimin üstündeki tık sayılmıyor, oyundaki sayılıyor");

                rules.Set("news", true);
                now.Clear();
                shield.Hidden(clock(1), now);
                Check(Covers(now, place), "sonradan verilen izin, bekleyen eski resimleri açmıyor");
                rules.Set("game", false);
                Check(!shield.Hidden(clock(0.4), now), "geri alınan izin, bekleyen resimleri de kapatıyor");
                rules.Set("game", true);
                while (seconds() < breaks + 0.7) Thread.Sleep(5);
                now.Clear();
                Check(shield.Hidden(clock(breaks - 0.45), now) && !shield.Hidden(clock(breaks + 0.3), now), "Windows cevap vermezse o andan sonrası kapalı");
                List<HiddenPlace> hidden = shield.Notes.Of(t => t - start);
                Check(!IsHidden(hidden, 0.5, 0.8, 0.7) && IsHidden(hidden, 0.8, 0.8, 0.7) && IsHidden(hidden, 1.6, 0.8, 0.7) && !IsHidden(hidden, 1.1, 0.2, 0.2) && IsHidden(hidden, breaks + 0.1, 0.2, 0.2),
                    Say("kayda da öyle geçti ({0} kapak)", hidden.Count));
            }
        }

        static void CheckBlind()
        {
            // It takes a moment to begin, on a busy computer half a second. Until then everything is hidden.
            const double from = 1.4, until = 1.8;
            string folder = Path.Combine(Path.GetTempPath(), "kadraj-shield-" + Guid.NewGuid().ToString("N")), before = Environment.GetEnvironmentVariable("KADRAJ_SETTINGS");
            // That something went wrong is not to stand in the log of the user.
            Environment.SetEnvironmentVariable("KADRAJ_SETTINGS", Path.Combine(folder, "settings.json"));
            RectI display = new RectI(0, 0, 1000, 500);
            long start = RecordingClock.Now;
            Func<double> seconds = () => (RecordingClock.Now - start) / (double)RecordingClock.Second;
            Func<double, long> clock = t => start + (long)(t * RecordingClock.Second);
            // When it went wrong, and when somebody looked again after that: a slow computer is late with both.
            double broke = double.MaxValue, again = double.MaxValue;
            Func<List<SeenWindow>> windows = delegate
            {
                double t = seconds();
                if (t >= from && t < until)
                {
                    if (broke == double.MaxValue) Volatile.Write(ref broke, t);
                    throw new InvalidOperationException("Deneme");
                }
                if (broke != double.MaxValue && again == double.MaxValue) Volatile.Write(ref again, t);
                return new List<SeenWindow> { new SeenWindow { Place = display, Program = "game" } };
            };
            try
            {
                using (Gpu gpu = new Gpu())
                using (StreamShield shield = new StreamShield(gpu, () => display, () => Area.Unit, new ShieldRules(new[] { "game" }), windows))
                {
                    // The recording stays covered for half a second more, as if a window faded away.
                    const double fades = 0.75;
                    while (seconds() < Math.Min(Volatile.Read(ref again), 5) + fades + 0.3) Thread.Sleep(5);
                    double open = again + fades;
                    Check(again - broke < 1.6, Say("{0} ms sonra yeniden bakılıyor", (int)Math.Min((again - broke) * 1000, 9999)));
                    List<Area> now = new List<Area>();
                    bool isOpen = shield.Hidden(clock(0.95), now) && now.Count == 0, isClosed = !shield.Hidden(clock(1.7), now) && !shield.Hidden(clock(2.1), now);
                    now.Clear();
                    Check(isOpen && isClosed && shield.Hidden(clock(open), now) && now.Count == 0, "bakarken bir şey ters giderse hepsi kapanıyor, düzelince geri açılıyor");
                    List<HiddenPlace> hidden = shield.Notes.Of(t => t - start);
                    Check(!IsHidden(hidden, 0.95, 0.2, 0.2) && IsHidden(hidden, 1.7, 0.2, 0.2) && IsHidden(hidden, 2.1, 0.2, 0.2) && !IsHidden(hidden, open, 0.2, 0.2), "kayda da öyle geçti");
                    Check(File.Exists(CrashLog.FileName), "neden olduğu bir kez yazıldı");
                }
            }
            finally
            {
                Environment.SetEnvironmentVariable("KADRAJ_SETTINGS", before);
                try
                {
                    Directory.Delete(folder, true);
                }
                catch (IOException) { }
            }
        }

        /// <summary>The game is let in by itself, what lies over all of it later is not. And who is in front of the user although the viewers cannot see it?</summary>
        static void CheckGame()
        {
            Console.WriteLine("Oyun kendiliğinden görünüyor");
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows).ToLowerInvariant();
            RectI display = new RectI(0, 0, 1920, 1080), half = new RectI(100, 100, 1200, 800), small = new RectI(100, 100, 300, 200);
            SeenWindow desktop = new SeenWindow { Place = display, Program = Programs.TheDesktop, IsBare = true };
            List<SeenWindow> now = new List<SeenWindow> { desktop };
            ShieldRules rules = new ShieldRules(new[] { "chat" }) { LetsGameIn = true };
            using (Gpu gpu = new Gpu())
            using (StreamShield shield = new StreamShield(gpu, () => display, () => Area.Unit, rules, () => now))
            {
                Func<Func<bool>, int, bool> comes = delegate(Func<bool> what, int milliseconds)
                {
                    Stopwatch w = Stopwatch.StartNew();
                    while (w.ElapsedMilliseconds < milliseconds)
                    {
                        if (what()) return true;
                        Thread.Sleep(10);
                    }
                    return what();
                };
                Check(!comes(() => rules.Game != null, 2200) && shield.Status.IsAway, "masaüstü oyun sayılmıyor");
                now = new List<SeenWindow> { new SeenWindow { Place = display, Program = "flash", IsBare = true }, desktop };
                Thread.Sleep(700);
                now = new List<SeenWindow> { new SeenWindow { Place = display, Program = windows + "\\systemapps\\shell\\snip.exe", IsBare = true }, desktop };
                Check(!comes(() => rules.Game != null, 2200), "bir anlığına ekranı kaplayan ve Windows'un kendi pencereleri de sayılmıyor");
                now = new List<SeenWindow> { new SeenWindow { Place = display, Program = "game", IsBare = true }, desktop };
                Stopwatch watch = Stopwatch.StartNew();
                bool isIn = comes(() => rules.Game == "game", 4000);
                Check(isIn && watch.ElapsedMilliseconds > 1300 && rules.Allows("game"), Say("tam ekran oyun kendiliğinden görünüyor ({0} ms sonra)", watch.ElapsedMilliseconds));
                Check(comes(() => !shield.Status.IsAway && shield.Status.Front == null, 1000), "izleyicin onu görüyor, sorulacak bir şey yok");
                now = new List<SeenWindow> { new SeenWindow { Place = display, Program = "other", IsBare = true }, new SeenWindow { Place = display, Program = "game", IsBare = true }, desktop };
                Check(!comes(() => rules.Allows("other"), 2500) && shield.Status.IsAway && shield.Status.Front == "other", "sonradan üstünü kaplayan başka bir şey görünmüyor");
                rules.Set("game", false);
                now = new List<SeenWindow> { new SeenWindow { Place = display, Program = "game", IsBare = true }, desktop };
                Check(!comes(() => rules.Allows("game"), 2200), "izni geri alınan oyun gizli kalıyor");

                now = new List<SeenWindow> { new SeenWindow { Place = small, Program = "small" }, new SeenWindow { Place = half, Program = "chat" }, new SeenWindow { Place = half, Program = "under" }, desktop };
                Check(comes(() => shield.Status.Front == null, 1000), "küçük, altta kalan ve Windows'a ait pencereler sorulmuyor");
                now = new List<SeenWindow> { new SeenWindow { Place = half, Program = "mail" }, new SeenWindow { Place = display, Program = "back" }, desktop };
                Check(comes(() => shield.Status.Front == "mail", 1000), "en üstteki gizli program soruluyor: " + shield.Status.Front);
            }
            rules = new ShieldRules(new[] { "chosen" }) { LetsGameIn = true };
            now = new List<SeenWindow> { new SeenWindow { Place = display, Program = "chosen", IsBare = true } };
            using (Gpu gpu = new Gpu())
            using (StreamShield shield = new StreamShield(gpu, () => display, () => Area.Unit, rules, () => now))
            {
                Thread.Sleep(2300);
                now = new List<SeenWindow> { new SeenWindow { Place = display, Program = "other", IsBare = true } };
                Thread.Sleep(2300);
                Check(!rules.Allows("other"), "oyunu önceden seçilmişse başkası kendiliğinden görünmüyor");
            }
        }

        // ------------------------------------------------------------------ The cover

        /// <summary>Noise from a number: black and white points and all between.</summary>
        static byte[] Noise(int width, int height, int seed)
        {
            byte[] pixels = new byte[width * height * 4];
            new Random(seed).NextBytes(pixels);
            for (int i = 0; i < pixels.Length; i += 4)
            {
                // Blocks, too: points alone would even out when a picture gets smaller.
                int x = i / 4 % width / 16, y = i / 4 / width / 16;
                if ((x * 7 + y * 13 + seed) % 3 == 0) pixels[i] = pixels[i + 1] = pixels[i + 2] = (byte)((x * 31 + y * 17 + seed * 5) % 2 * 255);
                pixels[i + 3] = 255;
            }
            return pixels;
        }

        static void CheckCover()
        {
            Console.WriteLine("Örtü");
            Random random = new Random(3);
            using (Gpu gpu = new Gpu())
            using (PlaneReader light = new PlaneReader(gpu))
            using (PlaneReader color = new PlaneReader(gpu, true))
                foreach (int[] size in new[] { new[] { 1920, 1080, 1920, 1080 }, new[] { 3840, 2160, 2560, 1440 }, new[] { 2560, 1440, 1280, 720 }, new[] { 1366, 768, 1366, 768 }, new[] { 1080, 1920, 854, 1518 }, new[] { 1920, 1080, 1278, 718 } })
                {
                    int w = size[0], h = size[1], wide = size[2], high = size[3], leaks = 0, touched = 0, same = 0, inside = 0;
                    int rounds = w == wide ? 4 : 9;
                    for (int round = 0; round < rounds; round++)
                    {
                        List<RectI> places = new List<RectI>();
                        for (int k = round == 0 ? 1 : random.Next(1, 7); k > 0; k--)
                        {
                            int left = random.Next(-50, w - 10), top = random.Next(-50, h - 10);
                            RectI r = new RectI(Math.Max(0, left), Math.Max(0, top), Math.Min(w, left + random.Next(20, w / 2)), Math.Min(h, top + random.Next(20, h / 2)));
                            if (r.Width > 0 && r.Height > 0) places.Add(r);
                        }
                        // Two pictures that differ only where nobody may look
                        byte[] one = Noise(w, h, 10 + round), two = Noise(w, h, 100 + round);
                        for (int y = 0, i = 0; y < h; y++)
                            for (int x = 0; x < w; x++, i += 4)
                                if (!places.Any(p => Holds(p, x, y))) Buffer.BlockCopy(one, i, two, i, 4);
                        List<Area> hidden = places.Select(p => new Area(p.Left / (double)w, p.Top / (double)h, p.Right / (double)w, p.Bottom / (double)h)).ToList();
                        byte[][] lights = new byte[3][], colors = new byte[3][];
                        for (int n = 0; n < 3; n++)
                            using (Surface s = gpu.CreatePicture(n == 1 ? two : one, w, h))
                            using (PictureDelay pictures = new PictureDelay(gpu, 2))
                            using (ShieldPainter painter = new ShieldPainter(gpu))
                            {
                                VideoPicture p = pictures.Add(s, wide, high, 1).Picture;
                                if (n < 2) painter.Cover(p, hidden);
                                light.Ask(p);
                                color.Ask(p);
                                lights[n] = light.Take();
                                colors[n] = color.Take();
                            }
                        for (int i = 0; i < lights[0].Length; i++) if (lights[0][i] != lights[1][i]) leaks++;
                        for (int i = 0; i < colors[0].Length; i++) if (colors[0][i] != colors[1][i]) leaks++;
                        for (int y = 0, i = 0; y < high; y++)
                            for (int x = 0; x < wide; x++, i++)
                            {
                                bool isNear = hidden.Any(a => x + 6 > a.Left * wide && x - 6 < a.Right * wide && y + 6 > a.Top * high && y - 6 < a.Bottom * high);
                                if (!isNear && lights[0][i] != lights[2][i]) touched++;
                                if (!hidden.Any(a => a.Contains((x + 0.5) / wide, (y + 0.5) / high))) continue;
                                inside++;
                                if (lights[0][i] == lights[2][i]) same++;
                            }
                    }
                    Check(leaks == 0 && touched == 0 && same < inside / 8, Say("{0}x{1} -> {2}x{3}: gizli yer ne olursa olsun sonuç son bitine kadar aynı ({4} fark), dışına dokunulmadı ({5}), altındaki {6} noktadan {7} tanesi rastlantıyla eşit",
                        w, h, wide, high, leaks, touched, inside, same));
                }
        }

        static void TimeCover()
        {
            using (Gpu gpu = new Gpu())
                foreach (int[] size in new[] { new[] { 1920, 1080 }, new[] { 2560, 1440 } })
                    using (Surface s = gpu.CreatePicture(Noise(size[0], size[1], 5), size[0], size[1]))
                    using (PictureDelay pictures = new PictureDelay(gpu, 2))
                    using (ShieldPainter painter = new ShieldPainter(gpu))
                    {
                        VideoPicture p = pictures.Add(s, size[0], size[1], 1).Picture;
                        List<Area> all = new List<Area> { new Area(0, 0, 0.5, 1), new Area(0.5, 0, 1, 0.4), new Area(0.5, 0.4, 1, 1) }, toast = new List<Area> { new Area(0.8, 0.8, 1, 0.95) };
                        foreach (List<Area> hidden in new[] { toast, all })
                        {
                            for (int i = 0; i < 5; i++) painter.Cover(p, hidden);
                            gpu.Finish();
                            Stopwatch watch = Stopwatch.StartNew();
                            const int times = 60;
                            for (int i = 0; i < times; i++) painter.Cover(p, hidden);
                            double handed = watch.Elapsed.TotalMilliseconds / times;
                            gpu.Finish();
                            Console.WriteLine(Say("  {0}x{1}, {2}: resim başına {3:0.00} ms, bunun {4:0.00} ms'si bekletiyor{5}", size[0], size[1], hidden == toast ? "bildirim" : "her yer", watch.Elapsed.TotalMilliseconds / times, handed, gpu.IsSoftware ? " (ekran kartı olmadan)" : ""));
                        }
                    }
        }
    }
}
