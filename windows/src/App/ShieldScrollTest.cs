using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows.Media;
using Kadraj.Capture;
using Kadraj.Models;
using Kadraj.Rendering;
using Kadraj.Shield;

namespace Kadraj.App
{
    /// <summary>
    /// A page is scrolled up and down as it happens to be, on a computer that does not manage to look at every picture. Whatever
    /// is private in it must be covered or blurred in each of them, from the first one in which all of it can be seen.
    /// </summary>
    static partial class ShieldTest
    {
        /// <summary>A picture that was on the screen</summary>
        sealed class Scrolled
        {
            public long Time;
            public int Offset;
            public bool IsLookedAt;
        }

        static Page PageToScroll()
        {
            return new Page(Lines(144, 4, "E-posta:|deniz.kaya@example.com", 13, "Telefon:|0591 555 01 47", 40, "IBAN:|TR33 0006 1005 1978 6457 8413 26", 47, "Giriş yapan:|mehmet_oz41@gmail.com",
                58, "Stream key:|" + Made("live_384920175_", 30), 71, "WhatsApp|+90 592 555 01 83", 90, "Kart:|5555 5555 5555 4444", 103, "Kimden:|elif.novak@example.org", 118, "IP adresi:|203.0.113.77:25565"), 2600, Color.FromRgb(0x20, 0x21, 0x24), Colors.White);
        }

        /// <summary>A page is read in pieces. Whatever row a line stands in, one of them has to say that it is there.</summary>
        static void CheckBorders()
        {
            Console.WriteLine("Sayfanın parçaları");
            int[] upper = { 32, 267 }, lower = { 267, 502 };
            Check(TextWatch.IsOf(upper, 258.1, 275.9, 0, 307) && TextWatch.IsOf(lower, 257.8, 275.5, 227, 542), "sınırdaki bir satırı iki parça da kendinin sayıyor");
            Check(!TextWatch.IsOf(upper, 268, 285, 0, 307) && !TextWatch.IsOf(lower, 249, 266, 227, 542) && !TextWatch.IsOf(lower, 228, 268, 227, 542), "ötekinin satırını saymıyor");
            Page page = PageToScroll();
            byte[] light = LightOf(page), picture = new byte[Page.Width * ReadingStream.Height];
            List<string> open = new List<string>();
            int count = 0;
            // The telephone number goes over the border of two pieces point by point.
            for (int offset = 1066; offset < 1094; offset++)
                using (TextWatch watch = TextWatch.Create(null, () => nobody))
                {
                    if (watch == null) return;
                    for (int i = 0; i < Page.Width * ReadingStream.Bar; i++) picture[i] = 120;
                    Buffer.BlockCopy(light, offset * Page.Width, picture, ReadingStream.Bar * Page.Width, picture.Length - ReadingStream.Bar * Page.Width);
                    long now = RecordingClock.Now;
                    watch.Look(picture, Page.Width, ReadingStream.Height, now, now, now);
                    watch.Wait(() => false);
                    count += Judge(page, new Scrolled { Time = now, Offset = offset, IsLookedAt = true }, watch.Hidden(now), offset, 0, open);
                }
            foreach (string o in open.Take(8)) Console.WriteLine("      " + o);
            Check(count >= 28 && open.Count == 0, Say("satır satır denendi: özel yazılara {0} kez bakıldı, {1} kez açıktı", count, open.Count));
        }

        static readonly string[] nobody = new string[0];

        static unsafe TileMap MapOf(byte[] light)
        {
            TileMap spare = null;
            fixed (byte* p = light) return TileMap.Of(p, Page.Width, Page.Width, ReadingStream.Height, null, null, ref spare);
        }

        /// <summary>A line of which only the lower part could be seen when the page was read: nobody knows yet what it says.</summary>
        static void CheckCutOff()
        {
            Page page = PageToScroll();
            byte[] light = LightOf(page), cut = new byte[Page.Width * ReadingStream.Height], whole = (byte[])cut.Clone();
            Written mail = page.Texts.Find(w => w.Text.StartsWith("deniz"));
            const int bar = ReadingStream.Bar;
            for (int i = 0; i < Page.Width * bar; i++) cut[i] = whole[i] = 120;
            Func<int, bool> isKnown = delegate(int hidden)
            {
                int offset = mail.Place.Top + hidden;
                Buffer.BlockCopy(light, offset * Page.Width, cut, bar * Page.Width, cut.Length - bar * Page.Width);
                Buffer.BlockCopy(light, 0, whole, bar * Page.Width, whole.Length - bar * Page.Width);
                TileMap then = MapOf(cut), now = MapOf(whole);
                then.Prepare();
                int row = (mail.Place.Top + mail.Place.Bottom) / 2 + bar, tile = row / TileMap.Side * now.Columns + (mail.Place.Left + 60) / TileMap.Side;
                return now.IsIn(tile, then, new[] { -offset });
            };
            Check(isKnown(-20) && !isKnown(8) && !isKnown(12), "kenarda yarısı görünen bir satır okunmuş sayılmıyor");
        }

        /// <summary>
        /// Nobody can tell how far a page was scrolled: then all of the way counts. Something in between that has not moved says
        /// nothing: it may lie above the page or below it, like a window that is always on top, or a picture behind the letters.
        /// </summary>
        static void CheckUnknownWays()
        {
            Page page = PageToScroll();
            byte[] light = LightOf(page), one = new byte[Page.Width * ReadingStream.Height], other = (byte[])one.Clone(), far = (byte[])one.Clone();
            const int bar = ReadingStream.Bar, line = Page.Line, top = bar + 10;
            for (int i = 0; i < Page.Width * bar; i++) one[i] = far[i] = 120;
            Buffer.BlockCopy(light, 0, one, bar * Page.Width, one.Length - bar * Page.Width);
            Buffer.BlockCopy(light, 1500 * Page.Width, far, bar * Page.Width, far.Length - bar * Page.Width);
            Buffer.BlockCopy(far, 0, other, 0, far.Length);
            // The fifth line stands where it stood.
            Buffer.BlockCopy(one, (top + 4 * line) * Page.Width, other, (top + 4 * line) * Page.Width, line * Page.Width);
            Func<byte[], byte[]> onPicture = delegate(byte[] letters)
            {
                byte[] all = (byte[])letters.Clone();
                for (int i = Page.Width * bar; i < all.Length; i++) if (all[i] >= 160) all[i] = (byte)(200 + (i * 7 + i / Page.Width * 13 ^ i / 5) % 24);
                return all;
            };
            Func<byte[], byte[], Area> way = delegate(byte[] then, byte[] now)
            {
                Drift drift = Drift.Between(MapOf(now), MapOf(then), null, null);
                Area place = new Area(40.0 / Page.Width, (top + 2.0 * line) / ReadingStream.Height, 340.0 / Page.Width, (top + 2.0 * line + 24) / ReadingStream.Height);
                return drift == null ? place : drift.Way(place);
            };
            Action<Area, string> check = (all, what) => Check(all.Top * ReadingStream.Height <= top + line && all.Bottom * ReadingStream.Height >= ReadingStream.Height - 2 * line,
                Say("{0} bütün yol kapanıyor: {1:0} ... {2:0}", what, all.Top * ReadingStream.Height, all.Bottom * ReadingStream.Height));
            check(way(one, far), "ne kadar kaydığı bilinmeyince");
            check(way(one, other), "arada bir satır yerinde dursa da");
            check(way(onPicture(one), onPicture(far)), "yazının arkasındaki resim yerinde dursa da");
        }

        static void CheckScrolling()
        {
            CheckBorders();
            CheckCutOff();
            CheckUnknownWays();
            Console.WriteLine("Rastgele kaydırılan sayfa");
            List<string> open = new List<string>();
            int looks;
            if (!Scroll(1, 12, 2, open, out looks))
            {
                Console.WriteLine("  bu Windows'ta yazı tanıma yok, bu bölüm denenemedi");
                return;
            }
            foreach (string o in open.Take(12)) Console.WriteLine("      " + o);
            Check(looks > 400 && open.Count == 0, Say("12 kez kaydırıldı: yayında ve kayıtta özel yazılara {0} kez bakıldı, {1} kez açıktı", looks, open.Count));
        }

        /// <summary>As a film keeps it: 16 ... 235</summary>
        static byte[] LightOf(Page page)
        {
            byte[] light = new byte[Page.Width * page.Height];
            for (int i = 0; i < light.Length; i++) light[i] = (byte)(16 + (page.Pixels[i * 4] * 25 + page.Pixels[i * 4 + 1] * 129 + page.Pixels[i * 4 + 2] * 66) / 257);
            return light;
        }

        /// <summary>For development: many more of them</summary>
        public static int Scrolls(int first, int count)
        {
            List<string> open = new List<string>();
            int looks;
            if (!Scroll(first, count, 3, open, out looks)) return 3;
            foreach (string o in open) Console.WriteLine(o);
            Console.WriteLine(count + " kaydırma, özel yazılara " + looks + " bakış, " + open.Count + " kez açık");
            return open.Count > 0 ? 1 : 0;
        }

        /// <param name="first">Each number is another way to scroll.</param>
        /// <param name="atOnce">So many pages at the same time</param>
        /// <returns>false: this Windows cannot read.</returns>
        static bool Scroll(int first, int count, int atOnce, List<string> open, out int looks)
        {
            Page page = PageToScroll();
            byte[] light = LightOf(page);
            int next = first - 1, all = 0;
            bool canRead = true;
            Exception problem = null;
            Thread[] threads = new Thread[atOnce];
            for (int n = 0; n < atOnce; n++)
            {
                threads[n] = new Thread(delegate()
                {
                    try
                    {
                        for (int seed = Interlocked.Increment(ref next); seed < first + count; seed = Interlocked.Increment(ref next))
                        {
                            int some = Scroll(page, light, seed, open);
                            if (some < 0) canRead = false;
                            else Interlocked.Add(ref all, some);
                        }
                    }
                    catch (Exception e)
                    {
                        problem = e;
                    }
                });
                threads[n].Start();
            }
            foreach (Thread t in threads) t.Join();
            if (problem != null) throw problem;
            looks = all;
            return canRead;
        }

        /// <returns>How often something private was seen; -1: this Windows cannot read.</returns>
        static int Scroll(Page page, byte[] light, int seed, List<string> open)
        {
            const int width = Page.Width, height = ReadingStream.Height, bar = ReadingStream.Bar;
            const double rests = 0.7;
            Random random = new Random(seed);
            int from = random.Next(0, 1500), to = Math.Max(0, Math.Min(page.Height - (height - bar), from + random.Next(250, 1300) * (random.Next(3) == 0 ? -1 : 1))), step = random.Next(16, 60);
            // In every third of them the graphics card has so much else to do that many a picture is never looked at.
            double lasts = 0.4 + 0.9 * random.NextDouble(), ends = rests + lasts + rests, misses = seed % 3 == 0 ? 0.4 : 0;
            int count = 0;
            ShieldNotes notes = new ShieldNotes { AreTextsRead = true };
            using (TextWatch watch = TextWatch.Create(null, () => nobody))
            {
                if (watch == null) return -1;
                List<Scrolled> shown = new List<Scrolled>();
                byte[] picture = new byte[width * height];
                for (int i = 0; i < width * bar; i++) picture[i] = 120;
                long begin = RecordingClock.Now, since = begin, looked = long.MinValue, firstNew = begin;
                for (int asked = 0; ;)
                {
                    long now = RecordingClock.Now;
                    double t = (now - begin) / (double)RecordingClock.Second;
                    if (t < ends)
                    {
                        double way = Math.Max(0, Math.Min(1, (t - rests) / lasts));
                        Scrolled s = new Scrolled { Time = now, Offset = (int)(from + (to - from) * way * way * (3 - 2 * way)), IsLookedAt = shown.Count == 0 || random.NextDouble() >= misses };
                        if (shown.Count > 0 && shown[shown.Count - 1].Offset != s.Offset)
                        {
                            since = now;
                            if (firstNew <= looked) firstNew = now;
                        }
                        if (s.IsLookedAt)
                        {
                            Buffer.BlockCopy(light, s.Offset * width, picture, bar * width, (height - bar) * width);
                            watch.Look(picture, width, height, now, since, Math.Min(firstNew, since));
                            looked = now;
                        }
                        shown.Add(s);
                    }
                    // As a stream does it, a second later
                    for (; asked < shown.Count && shown[asked].Time <= now - RecordingClock.Second; asked++)
                    {
                        Unseen hidden = watch.Hidden(shown[asked].Time);
                        count += Judge(page, shown[asked], hidden, seed, (shown[asked].Time - begin) / (double)RecordingClock.Second, open);
                        notes.AddWindows(shown[asked].Time, RecordingClock.Second / 10, RecordingClock.Second / 2, new List<Area>());
                        if (hidden.IsLook) notes.AddTexts(shown[asked].Time, hidden.Since, hidden.First, hidden.Places, hidden.Fog == null ? new List<Area>() : hidden.Fog.Places(), hidden.Lower, hidden.Drift);
                    }
                    if (t >= ends && asked == shown.Count) return count + JudgeRecording(page, shown, notes, begin, seed, open);
                    Thread.Sleep(t < ends ? step : 5);
                }
            }
        }

        /// <summary>The recording has every picture from the moment on when it came, until the next one comes.</summary>
        static int JudgeRecording(Page page, List<Scrolled> shown, ShieldNotes notes, long begin, int seed, List<string> open)
        {
            int count = 0;
            double until;
            List<HiddenPlace> all = notes.Of(t => t - begin, out until);
            for (int i = 0; i + 1 < shown.Count; i++)
                foreach (double part in new[] { 0.02, 0.5, 0.98 })
                {
                    double at = (shown[i].Time + part * (shown[i + 1].Time - shown[i].Time) - begin) / RecordingClock.Second;
                    // Whoever saves a recording waits for the last look.
                    if (at >= until) continue;
                    Unseen hidden = new Unseen();
                    foreach (HiddenPlace h in all) if (h.Start <= at && h.End > at) hidden.Places.Add(new NamedPlace { Place = new Area(h.X, h.Y, h.X + h.Width, h.Y + h.Height) });
                    count += Judge(page, shown[i], hidden, seed, at, open, "kayıtta ");
                }
            return count;
        }

        static int Judge(Page page, Scrolled s, Unseen hidden, int seed, double at, List<string> open, string where = "")
        {
            const int width = Page.Width, height = ReadingStream.Height, bar = ReadingStream.Bar;
            int count = 0;
            foreach (Written w in page.Texts)
            {
                int top = w.Place.Top - s.Offset + bar;
                if (!w.IsPrivate || top < bar || w.Place.Bottom - s.Offset + bar > height) continue;
                count++;
                int hits = 0, points = 0;
                for (double x = 0.03; x < 1; x += 0.047)
                    foreach (double y in new[] { 0.3, 0.5, 0.7 })
                    {
                        points++;
                        double px = (w.Place.Left + x * w.Place.Width) / width, py = (top + y * w.Place.Height) / height;
                        Fog fog = hidden.Fog;
                        if (hidden.Places.Exists(p => p.Place.Left <= px && p.Place.Right >= px && p.Place.Top <= py && p.Place.Bottom >= py) || fog != null && fog.Tiles[(int)(py / fog.Height) * fog.Columns + (int)(px / fog.Width)]) hits++;
                    }
                if (hits >= 0.85 * points) continue;
                lock (open) open.Add(where + Say("{0}. kaydırma, {1:0.000} s, kayma {2} ({3}): {4}, %{5} kadarı kapalı", seed, at, s.Offset, s.IsLookedAt ? "bakıldı" : "bakılmadı", w.Text, 100 * hits / points));
            }
            return count;
        }
    }
}
