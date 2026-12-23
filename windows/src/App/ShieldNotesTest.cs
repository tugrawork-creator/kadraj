using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Media.Imaging;
using Kadraj.Capture;
using Kadraj.Claude;
using Kadraj.Library;
using Kadraj.Live;
using Kadraj.Models;
using Kadraj.Recorder;
using Kadraj.Rendering;
using Kadraj.Shield;

namespace Kadraj.App
{
    /// <summary>What a stream did not show has to stay hidden in the recording.</summary>
    static partial class ShieldTest
    {
        /// <summary>What was hidden for a while, as the test knows it.</summary>
        struct Truth
        {
            public double From, Until;
            public List<Area> Places;
        }

        static bool IsHidden(List<HiddenPlace> hidden, double t, double x, double y)
        {
            foreach (HiddenPlace h in hidden) if (h.Contains(t, x, y)) return true;
            return false;
        }

        static void CheckNotes()
        {
            Console.WriteLine("Kayda geçen kapaklar");
            CheckWindowNotes(40, 7);
            CheckTextNotes(30, 11, 0.01);
            CheckTextNotes(30, 12, 0.12);
            CheckLongRest();

            // Nobody has looked for the last two seconds: what was seen then nobody knows.
            ShieldNotes notes = new ShieldNotes();
            long now = RecordingClock.Now, second = RecordingClock.Second;
            for (int i = 0; i < 50; i++) notes.AddWindows(now - 5 * second + i * second / 25, second / 5, second / 2, new List<Area>());
            List<HiddenPlace> hidden = notes.Of(t => t - now + 5 * second);
            Check(!IsHidden(hidden, 1.9, 0.5, 0.5) && IsHidden(hidden, 2.1, 0.5, 0.5) && IsHidden(hidden, 100, 0.01, 0.99), "kimse bakmıyorsa sonrası kayıtta da kapalı");

            // A permission that is taken back counts for the last second, too.
            notes = new ShieldNotes();
            Area left = new Area(0, 0, 0.5, 1);
            for (int i = 0; i <= 125; i++) notes.AddWindows(now - 5 * second + i * second / 25, i == 60 ? 11 * second / 10 : second / 5, second / 2, i < 60 ? new List<Area>() : new List<Area> { left });
            hidden = notes.Of(t => t - now + 5 * second);
            Check(!IsHidden(hidden, 1.2, 0.2, 0.5) && IsHidden(hidden, 1.4, 0.2, 0.5) && IsHidden(hidden, 4.9, 0.2, 0.5) && !hidden.Exists(h => h.X + h.Width > 0.501), "geri alınan izin kayıtta da bir saniye öncesinden sayılıyor");

            // Only the last moments are kept.
            notes = new ShieldNotes { Memory = 10 * second };
            for (int i = 0; i < 1500; i++) notes.AddWindows(now - 60 * second + i * second / 25, second / 5, second / 2, i / 50 % 2 == 0 ? new List<Area> { left } : new List<Area>());
            hidden = notes.Of(t => t - now + 60 * second);
            Check(hidden.Count >= 2 && hidden.All(h => h.End > 49) && IsHidden(hidden, 53, 0.2, 0.5) && !IsHidden(hidden, 55, 0.2, 0.5), Say("yalnızca son saniyeler saklanırken eskisi unutuluyor ({0} kapak)", hidden.Count));

            // A clip of them: what was hidden ten seconds before it has begun must not flash up in its first picture.
            notes = new ShieldNotes();
            for (int i = 0; i <= 500; i++) notes.AddWindows(now - 20 * second + i * second / 25, second / 5, second / 2, i < 50 ? new List<Area> { new Area(0, 0, 1, 1) } : i >= 300 && i < 350 ? new List<Area> { left } : new List<Area>());
            double end;
            hidden = notes.Of(t => t - now + 20 * second, out end, 5 * second);
            Check(!IsHidden(hidden, 0, 0.2, 0.5) && !IsHidden(hidden, 0, 0.8, 0.5) && IsHidden(hidden, 8, 0.2, 0.5) && !IsHidden(hidden, 8, 0.8, 0.5) && !IsHidden(hidden, 12, 0.2, 0.5), "klibin başında ondan önceki kapaklar yok, içindekiler var");

            CheckLongNotes();
            CheckWays();
            CheckResumed();
            CheckUnseenPause();

            // Nobody looks at what is covered: the video does not zoom in there, either.
            RecordingEvents events = new RecordingEvents { CaptureWidth = 1920, CaptureHeight = 1080 };
            for (int i = 0; i < 3; i++) events.Clicks.Add(new ClickEvent { T = 5 + i * 0.5, X = 0.8, Y = 0.8 });
            int before = AutoZoom.Generate(events, 20, 2).Count;
            events.Hidden.Add(new HiddenPlace { Start = 4, End = 8, X = 0.7, Y = 0.7, Width = 0.2, Height = 0.2 });
            Check(before == 1 && AutoZoom.Generate(events, 20, 2).Count == 0, "kapalı bir pencereye tıklanınca zoom yok");
        }

        /// <summary>The way that something has gone while nobody looked is covered as long as the recording shows those pictures, and not for longer.</summary>
        static void CheckWays()
        {
            long second = RecordingClock.Second, start = RecordingClock.Now - 20 * second;
            Func<double, long> at = t => start + (long)(t * second);
            Func<double, List<NamedPlace>> place = y => new List<NamedPlace> { new NamedPlace { Place = new Area(0.1, y, 0.3, y + 0.05) } };
            Func<double, List<Area>> fog = y => new List<Area> { new Area(0.6, y, 0.8, y + 0.05) };
            ShieldNotes notes = new ShieldNotes { AreTextsRead = true };
            for (int i = 0; i <= 50; i++) notes.AddTexts(at(0.04 * i + 0.01), at(0.04 * i), at(0.04 * i), place(0.7), fog(0.7), null);
            notes.AddTexts(at(2.35), at(2.3), at(2.05), place(0.1), fog(0.1), new[] { 0.6 });
            for (int i = 0; i < 40; i++) notes.AddTexts(at(2.4 + 0.04 * i), at(2.39 + 0.04 * i), at(2.39 + 0.04 * i), place(0.1), fog(0.1), null);
            notes.AddWindows(RecordingClock.Now, 0, 0, new List<Area>());
            List<HiddenPlace> hidden = notes.Of(t => t - start);
            foreach (double x in new[] { 0.2, 0.7 })
                Check(IsHidden(hidden, 1.9, x, 0.72) && !IsHidden(hidden, 1.9, x, 0.4) && new[] { 2.05, 2.17, 2.3 }.All(t => new[] { 0.12, 0.4, 0.72 }.All(y => IsHidden(hidden, t, x, y))) && !IsHidden(hidden, 2.36, x, 0.4) && IsHidden(hidden, 2.36, x, 0.12) && IsHidden(hidden, 3.5, x, 0.12),
                    (x < 0.5 ? "özel bir yazının" : "okunmamış bir yerin") + " kimse bakmazken gittiği yol yalnızca o sırada kapalı");

            // The computer is late: the recording has the picture before this one until shortly before somebody looks.
            notes = new ShieldNotes { AreTextsRead = true };
            for (int i = 0; i <= 50; i++) notes.AddTexts(at(0.04 * i + 0.01), at(0.04 * i), at(0.04 * i), place(0.7), fog(0.7), null);
            notes.AddTexts(at(2.45), at(2.3), at(2.05), place(0.1), fog(0.1), new[] { 0.6 });
            for (int i = 0; i < 40; i++) notes.AddTexts(at(2.6 + 0.04 * i), at(2.59 + 0.04 * i), at(2.59 + 0.04 * i), place(0.1), fog(0.1), null);
            notes.AddWindows(RecordingClock.Now, 0, 0, new List<Area>());
            hidden = notes.Of(t => t - start);
            Check(new[] { 0.2, 0.7 }.All(x => IsHidden(hidden, 2.44, x, 0.4) && !IsHidden(hidden, 2.47, x, 0.4)), "resimler geç gelirse o yol, sonrakine bakılana kadar kapalı");

            // One has gone, and another one stands exactly where it stood.
            notes = new ShieldNotes { AreTextsRead = true };
            for (int i = 0; i <= 50; i++) notes.AddTexts(at(0.04 * i + 0.01), at(0.04 * i), at(0.04 * i), place(0.5), new List<Area>(), null);
            List<NamedPlace> next = new List<NamedPlace> { new NamedPlace { Place = new Area(0.1, 0.5, 0.3, 0.55), Name = 7 } };
            notes.AddTexts(at(2.35), at(2.3), at(2.05), next, new List<Area>(), new[] { 0.45 });
            notes.AddWindows(RecordingClock.Now, 0, 0, new List<Area>());
            hidden = notes.Of(t => t - start);
            Check(new[] { 0.1, 0.3, 0.52, 0.7, 0.96 }.All(y => IsHidden(hidden, 2.17, 0.2, y)), "yerine başkası gelen bir yazının gittiği yol da kapalı");

            // Something rests, and is found by two readings. What is beside it is scrolled.
            notes = new ShieldNotes { AreTextsRead = true };
            List<NamedPlace> twice = place(0.7).Concat(place(0.7)).ToList();
            List<Area> low = new List<Area> { new Area(0.6, 0.97, 0.8, 1.007) };
            for (int i = 0; i <= 50; i++) notes.AddTexts(at(0.04 * i + 0.01), at(0.04 * i), at(0.04 * i), place(0.7), low, null);
            for (int i = 0; i < 10; i++) notes.AddTexts(at(2.11 + 0.1 * i), at(2.1 + 0.1 * i), at(2.02 + 0.1 * i), twice, low, new[] { 0.2 });
            notes.AddWindows(RecordingClock.Now, 0, 0, new List<Area>());
            hidden = notes.Of(t => t - start);
            Check(new[] { 2.05, 2.25, 2.75 }.All(t => IsHidden(hidden, t, 0.2, 0.72) && !IsHidden(hidden, t, 0.2, 0.6) && !IsHidden(hidden, t, 0.2, 0.85) && IsHidden(hidden, t, 0.7, 0.98) && !IsHidden(hidden, t, 0.7, 0.85)), "yerinde duran bir şey, yanındaki kayarken bir yol almıyor");
        }

        /// <summary>The recorder waits for a new picture after a pause, and only then: at the beginning it would wait for ever.</summary>
        static void CheckResumed()
        {
            long second = RecordingClock.Second, now = RecordingClock.Now, within = second / 5;
            RecordingClock clock = new RecordingClock();
            clock.Start(now);
            bool atFirst = clock.HasJustResumed(now, within) || clock.HasJustResumed(now + second, within) || clock.HasResumed;
            clock.Pause(now + second);
            bool during = clock.HasJustResumed(now + second, within) || clock.HasResumed;
            clock.Resume(now + 2 * second);
            Check(!atFirst && !during && clock.HasResumed && clock.HasJustResumed(now + 2 * second + within / 2, within) && !clock.HasJustResumed(now + 2 * second + within, within),
                "kaydedici yalnızca duraklatmanın hemen ardından yeni resim bekliyor");
        }

        /// <summary>The user pauses because something comes up, and the computer is so slow that nobody has looked by then.</summary>
        static void CheckUnseenPause()
        {
            long second = RecordingClock.Second, start = RecordingClock.Now - 20 * second;
            Func<double, long> at = t => start + (long)(t * second);
            List<NamedPlace> places = new List<NamedPlace> { new NamedPlace { Place = new Area(0.1, 0.1, 0.3, 0.15) } };
            // Pictures come until 3.2 seconds, and from 3.9 on again.
            Func<long, long> position = t => t < at(3.2) ? t - start : t < at(3.9) ? at(3.2) - start : t - start - 7 * second / 10;
            foreach (bool isSeen in new[] { false, true })
            {
                ShieldNotes notes = new ShieldNotes { AreTextsRead = true };
                for (int i = 0; i <= 75; i++) notes.AddTexts(at(0.04 * i + 0.01), at(0.04 * i), at(0.04 * i), places, new List<Area>(), null);
                if (isSeen) notes.AddTexts(at(3.3), at(3.19), at(3.02), places, new List<Area>(), Unseen.Resting);
                notes.AddTexts(at(3.95), at(3.93), at(isSeen ? 3.92 : 3.02), places, new List<Area>(), Unseen.Resting);
                for (int i = 0; i < 25; i++) notes.AddTexts(at(4 + 0.04 * i), at(3.99 + 0.04 * i), at(3.99 + 0.04 * i), places, new List<Area>(), null);
                notes.AddWindows(RecordingClock.Now, 0, 0, new List<Area>());
                List<HiddenPlace> hidden = notes.Of(position);
                bool isHidden = IsHidden(hidden, 3.05, 0.8, 0.8) && IsHidden(hidden, 3.19, 0.8, 0.8);
                Check(isHidden == !isSeen && !IsHidden(hidden, 2.98, 0.8, 0.8) && !IsHidden(hidden, 3.4, 0.8, 0.8) && IsHidden(hidden, 3.1, 0.2, 0.12) && IsHidden(hidden, 4, 0.2, 0.12),
                    isSeen ? "duraklatılırken görülen yerde yalnızca özel olan kapalı" : "duraklatmadan önce kimsenin görmediği an kayıtta tümüyle kapalı");
            }

            // The screen is as before again while the recording still stands. The film shows its last picture until the next one is due.
            ShieldNotes back = new ShieldNotes { AreTextsRead = true };
            for (int i = 0; i <= 75; i++) back.AddTexts(at(0.04 * i + 0.01), at(0.04 * i), at(0.04 * i), places, new List<Area>(), null);
            back.AddTexts(at(3.95), at(3.6), at(3.17), places, new List<Area>(), Unseen.Resting);
            back.AddWindows(RecordingClock.Now, 0, 0, new List<Area>());
            List<HiddenPlace> late = back.Of(position);
            Check(IsHidden(late, 3.19, 0.8, 0.8) && IsHidden(late, 3.235, 0.8, 0.8) && !IsHidden(late, 3.3, 0.8, 0.8), "sonra da, film o resmi göstermeyi bırakana kadar");

            // A slow computer gives the pictures of a pause so late that the recording gets one of them, and nobody has looked at that.
            Action<double, bool> film = (t, isStray) => back.AddPicture(at(t), position(at(t)), isStray);
            foreach (bool isSeen in new[] { false, true })
            {
                back = new ShieldNotes { AreTextsRead = true };
                for (int i = 0; i <= 75; i++) back.AddTexts(at(0.04 * i + 0.01), at(0.04 * i), at(0.04 * i), places, new List<Area>(), null);
                film(3, false);
                film(3.7, true);
                film(3.92, false);
                // These still saw what was there before, one of them when the recording had already gone on.
                back.AddTexts(at(3.8), at(3), at(3), places, new List<Area>(), null);
                back.AddTexts(at(3.91), at(3), at(3), places, new List<Area>(), null);
                back.AddTexts(at(3.95), at(isSeen ? 3.7 : 3.92), at(3.7), places, new List<Area>(), Unseen.Resting);
                back.AddWindows(RecordingClock.Now, 0, 0, new List<Area>());
                late = back.Of(position);
                Check(IsHidden(late, 3.21, 0.8, 0.8) == !isSeen && !IsHidden(late, 3.3, 0.8, 0.8), isSeen ? "ona biri baktıysa boşuna kapanan yok" : "duraklatma sırasından kalan bir resim kayda girerse kapalı");
            }

            // The computer is so busy that the film goes on showing it for a while. It does not matter what somebody has seen since then.
            foreach (bool isLast in new[] { false, true })
            {
                back = new ShieldNotes { AreTextsRead = true };
                for (int i = 0; i <= 75; i++) back.AddTexts(at(0.04 * i + 0.01), at(0.04 * i), at(0.04 * i), places, new List<Area>(), null);
                film(3, false);
                film(3.7, true);
                back.AddTexts(at(3.85), at(3.8), at(3.7), places, new List<Area>(), Unseen.Resting);
                if (!isLast) film(4.5, false);
                back.AddWindows(RecordingClock.Now, 0, 0, new List<Area>());
                late = back.Of(position);
                Check(!IsHidden(late, 3.1, 0.8, 0.8) && IsHidden(late, 3.21, 0.8, 0.8) && IsHidden(late, 3.79, 0.8, 0.8) && IsHidden(late, 3.9, 0.8, 0.8) == isLast,
                    isLast ? "ve filmin son resmi oysa sonuna kadar" : "film onu ne kadar gösterirse o kadar");
            }

            // The same if somebody has seen it, and private texts are not looked for any more when it goes on.
            back = new ShieldNotes { AreTextsRead = true };
            for (int i = 0; i <= 80; i++) back.AddTexts(at(0.04 * i + 0.01), at(0.04 * i), at(0.04 * i), places, new List<Area>(), null);
            back.AreTextsRead = false;
            back.AddWindows(RecordingClock.Now, 0, 0, new List<Area>());
            late = back.Of(position);
            Check(IsHidden(late, 3.235, 0.2, 0.12) && !IsHidden(late, 3.3, 0.2, 0.12) && !IsHidden(late, 3.235, 0.8, 0.8), "görülmüş olan da o zamana kadar kapalı");
        }

        /// <summary>Windows that come, go and are moved. The rule is that of the stream: from a moment before until they have faded away.</summary>
        static void CheckWindowNotes(double seconds, int seed)
        {
            const double coming = 0.2, fading = 0.5;
            Random random = new Random(seed);
            ShieldNotes notes = new ShieldNotes();
            List<Truth> looks = new List<Truth>();
            long second = RecordingClock.Second, start = RecordingClock.Now - (long)(seconds * second);
            Area moving = new Area(0.1, 0.1, 0.4, 0.5);
            List<double[]> popups = Enumerable.Range(0, 14).Select(i => new[] { random.NextDouble() * seconds, 0.05 + 2 * random.NextDouble(), 0.8 * random.NextDouble(), 0.9 * random.NextDouble() }).ToList();
            for (double t = 0; t < seconds; t += 0.04 + 0.01 * random.NextDouble())
            {
                List<Area> places = new List<Area> { new Area(0, 0.96, 1, 1) };
                // Somebody drags a window around, in circles and with pauses.
                bool moves = t % 9 > 5;
                double at = t % 9 > 5 ? t : t - t % 9;
                double dx = 0.25 + 0.25 * Math.Sin(at * 2.1), dy = 0.2 + 0.2 * Math.Cos(at * 1.7);
                if (t % 20 < 14) places.Add(moving.Offset(dx, dy));
                foreach (double[] p in popups) if (t >= p[0] && t < p[0] + p[1]) places.Add(new Area(p[2], p[3], p[2] + 0.18, p[3] + 0.09));
                double took = 0.002 * random.NextDouble();
                looks.Add(new Truth { From = t, Until = t + took, Places = places });
                notes.AddWindows(start + (long)((t + took) * second), (long)((took + coming) * second), (long)(fading * second), ShieldNotes.Tidy(places));
            }
            List<HiddenPlace> hidden = notes.Of(t => t - start);
            int open = 0, all = 0, needless = 0, free = 0;
            double end = looks[looks.Count - 1].Until;
            for (int i = 0; i < 20000; i++)
            {
                double t = random.NextDouble() * end, x = random.NextDouble(), y = random.NextDouble();
                bool isHidden = looks.Exists(l => l.From - coming <= t && t <= l.Until + fading && l.Places.Exists(p => p.Contains(x, y)));
                bool isNoted = IsHidden(hidden, t, x, y);
                if (isHidden)
                {
                    all++;
                    if (!isNoted) open++;
                }
                else
                {
                    free++;
                    if (isNoted) needless++;
                }
            }
            Check(open == 0 && all > 3000 && needless < 0.12 * free && hidden.Count < 1200, Say("pencereler: {0} gizli noktanın {1} tanesi açık kaldı, {2} noktanın %{3:0.0} kadarı boşuna kapandı, {4} kapak", all, open, free, 100.0 * needless / free, hidden.Count));
        }

        /// <summary>
        /// A page with private lines that rests and is scrolled under a bar, read again and again and each time a little
        /// differently. The screen is another one 60 times a second. Somebody looks 30 times a second, and sees what came a
        /// while before: less than one picture on a fast computer, several on a slow one.
        /// </summary>
        /// <param name="late">So much later at most (seconds)</param>
        static void CheckTextNotes(double seconds, int seed, double late)
        {
            const double bar = 0.07, across = 32 / 1920.0, down = 32 / 1080.0;
            Random random = new Random(seed);
            ShieldNotes notes = new ShieldNotes();
            long second = RecordingClock.Second, start = RecordingClock.Now - (long)(seconds * second);
            Area[] lines = Enumerable.Range(0, 16).Select(i => new Area(0.05 + 0.5 * random.NextDouble(), 0.1 + 0.17 * i, 0, 0)).Select(a => new Area(a.Left, a.Top, a.Left + 0.08 + 0.25 * random.NextDouble(), a.Top + 0.028)).ToArray();
            // Rests, then goes on by almost a page, sometimes back
            double[] stops = Enumerable.Range(0, 12).Select(i => i == 0 ? 0 : 1.9 * random.NextDouble()).ToArray();
            Func<int, double> scrolled = delegate(int picture)
            {
                double t = picture / 60.0;
                int n = Math.Min(stops.Length - 2, (int)(t / 2.6));
                double way = Math.Max(0, Math.Min(1, (t - 2.6 * n - 1.6) / 0.9));
                return stops[n] + (stops[n + 1] - stops[n]) * way * way * (3 - 2 * way);
            };
            double[][] jitter = null;
            int reading = 0, nameless = 100, seen = 0;
            int[] called = Enumerable.Range(0, lines.Length).ToArray(), calledBefore = called;
            double before = scrolled(0);
            List<int> looks = new List<int>();
            for (double t = 0; t < seconds; t += 1 / 30.0 + (random.Next(40) == 0 ? 0.1 : 0))
            {
                List<NamedPlace> places = new List<NamedPlace>();
                List<Area> fog = new List<Area>();
                if (jitter == null || random.Next(14) == 0)
                {
                    jitter = lines.Select(l => new[] { 0.0015 * random.NextDouble(), 0.001 * random.NextDouble() }).ToArray();
                    reading++;
                    // Now and then somebody does not recognise one of them.
                    calledBefore = called;
                    called = called.Select(n => random.Next(60) == 0 ? nameless++ : n).ToArray();
                }
                seen = Math.Max(seen, (int)(60 * (t - late * random.NextDouble())));
                looks.Add(seen);
                double s = scrolled(seen);
                int since = seen;
                while (since > 0 && scrolled(since - 1) == s) since--;
                // Between two readings both have a say.
                for (int r = random.Next(3) == 0 && reading > 1 ? reading - 1 : reading; r <= reading; r++)
                    for (int i = 0; i < lines.Length; i++)
                    {
                        // Nobody finds what lies under the bar.
                        Area p = lines[i].Offset(0, -s);
                        if (p.Bottom <= bar || p.Top >= 1) continue;
                        // Some of them have never been read while they were on their way.
                        if (i % 4 == 3 && seen - since < 12)
                        {
                            for (double y = Math.Floor(Math.Max(bar, p.Top) / down) * down; y < Math.Min(1, p.Bottom); y += down)
                                fog.Add(new Area(Math.Floor(p.Left / across) * across, y, Math.Ceiling(p.Right / across) * across, y + down));
                            continue;
                        }
                        double off = r == reading ? 1 : 0.5;
                        places.Add(new NamedPlace
                        {
                            Place = new Area(p.Left - off * jitter[i][0], p.Top - off * jitter[i][1], p.Right + off * jitter[i][0], p.Bottom + off * jitter[i][1]),
                            Name = (r == reading ? called : calledBefore)[i]
                        });
                    }
                // Two of them say where it has gone, one of them is wrong.
                double[] lower = s == before ? Unseen.Resting : random.Next(12) == 0 ? new[] { s - before, 0.2 * random.NextDouble() } : new[] { s - before };
                // The first picture that was another one than what was seen before
                int first = looks.Count > 1 ? looks[looks.Count - 2] : 0;
                while (first < since && scrolled(first) == before) first++;
                notes.AddTexts(start + (long)(t * second), start + since * second / 60, start + Math.Min(first, since) * second / 60, places, fog, lower);
                before = s;
            }
            List<HiddenPlace> hidden = notes.Of(t => t - start);
            int open = 0, all = 0, passed = 0;
            // While it rests, and while it is scrolled
            int[] needless = new int[2], free = new int[2];
            for (int i = 0; i < 6000; i++)
            {
                double t = random.NextDouble() * (seconds - 0.5);
                int picture = (int)(60 * t);
                double s = scrolled(picture);
                // The looks before and after this picture
                int after = looks.FindIndex(l => l >= picture);
                double[] seenAt = { scrolled(looks[Math.Max(0, after - 1)]), scrolled(looks[after]) };
                foreach (Area l in lines)
                {
                    Area p = l.Offset(0, -s);
                    double x = p.Left + p.Width * random.NextDouble(), y = p.Top + p.Height * random.NextDouble();
                    if (y < bar || y >= 1) continue;
                    if (!seenAt.Any(o => l.Bottom - o > bar && l.Top - o < 1))
                    {
                        // It came and went between two looks: nobody can know that it was there.
                        passed++;
                        continue;
                    }
                    all++;
                    if (!IsHidden(hidden, t, x, y)) open++;
                }
                double fx = random.NextDouble(), fy = bar + (1 - bar) * random.NextDouble();
                if (lines.Any(l => l.Offset(0, -s).Inset(-0.004).Contains(fx, fy))) continue;
                int moves = Enumerable.Range(picture - 25, 50).All(n => scrolled(Math.Max(0, n)) == s) ? 0 : 1;
                free[moves]++;
                if (IsHidden(hidden, t, fx, fy)) needless[moves]++;
            }
            Check(open == 0 && all > 10000 && passed < all / 200, Say("özel yazılar, {0:0} ms'ye kadar geç bakınca: {1} noktanın {2} tanesi açık kaldı ({3} tanesini kimse göremezdi)", 1000 * late, all, open, passed));
            double resting = needless[0] / (double)Math.Max(1, free[0]), moving = needless[1] / (double)Math.Max(1, free[1]);
            Check(resting < 0.02 && moving < 0.4 && hidden.Count < 1200, Say("    boşuna kapanan: dururken %{0:0.0}, kayarken %{1:0.0}; {2} kapak", 100 * resting, 100 * moving, hidden.Count));
        }

        /// <summary>A line that has rested for a minute goes away under a bar, and another one comes: only then is the way covered.</summary>
        static void CheckLongRest()
        {
            ShieldNotes notes = new ShieldNotes();
            long second = RecordingClock.Second, start = RecordingClock.Now - 62 * second;
            Area line = new Area(0.2, 0.6, 0.5, 0.63);
            double before = 0;
            for (int i = 0; i < 62 * 30; i++)
            {
                // Up by half a page within three pictures, then it rests again.
                double s = 0.2 * Math.Max(0, Math.Min(3, i - 60 * 30));
                List<NamedPlace> places = new List<NamedPlace>();
                if (0.63 - s > 0.07) places.Add(new NamedPlace { Place = line.Offset(0, -s), Name = 1 });
                long since = start + (s == before ? 0 : i * second / 30);
                notes.AddTexts(start + i * second / 30, since, s == before ? since : since - second / 60, places, new List<Area>(), s == before ? Unseen.Resting : new[] { s - before });
                before = s;
            }
            List<HiddenPlace> hidden = notes.Of(t => t - start);
            bool isExact = IsHidden(hidden, 30, 0.3, 0.61) && !IsHidden(hidden, 30, 0.3, 0.5) && !IsHidden(hidden, 59.7, 0.3, 0.3) && !IsHidden(hidden, 61, 0.3, 0.3) && !IsHidden(hidden, 61, 0.3, 0.61);
            bool isWhole = Enumerable.Range(0, 100).All(n => IsHidden(hidden, 60.05, 0.3, 0.08 + n * 0.0053));
            Check(isExact && isWhole && hidden.Count <= 5, Say("uzun süre duran bir yazı kayıp gidince yalnızca o an yolu da kapalı ({0} kapak)", hidden.Count));
        }

        /// <summary>Two hours in which nothing ever rests: that has to stay so few covers that one can work with them.</summary>
        static void CheckLongNotes()
        {
            const double seconds = 7200;
            Random random = new Random(3);
            ShieldNotes notes = new ShieldNotes();
            long second = RecordingClock.Second, start = RecordingClock.Now - (long)(seconds * second);
            List<Truth> truth = new List<Truth>();
            Stopwatch watch = Stopwatch.StartNew();
            int calls = 0;
            for (double t = 0; t < seconds; t += 1 / 30.0)
            {
                List<Area> places = new List<Area>(), fog = new List<Area>();
                for (int i = 0; i < 5; i++)
                {
                    double x = 0.4 + 0.4 * Math.Sin(t * (0.3 + 0.1 * i) + i), y = 0.45 + 0.45 * Math.Sin(t * (0.5 + 0.13 * i) + 2 * i);
                    places.Add(new Area(x, y, x + 0.15, y + 0.03));
                }
                fog.Add(new Area(0.1, 0.9 * random.NextDouble(), 0.9, 1));
                long at = start + (long)(t * second);
                notes.AddTexts(at, at, at - second / 60, places.Select((p, i) => new NamedPlace { Place = p, Name = (int)(t / 20) * 5 + i }).ToList(), fog, Unseen.Resting);
                if (calls++ % 2 == 0) notes.AddWindows(at, second / 5, second / 2, ShieldNotes.Tidy(new List<Area> { places[0], places[1], places[2] }));
                if (random.Next(400) == 0) truth.Add(new Truth { From = t, Places = places });
            }
            double each = watch.Elapsed.TotalMilliseconds / calls;
            watch.Restart();
            List<HiddenPlace> hidden = notes.Of(t => t - start);
            double took = watch.Elapsed.TotalMilliseconds;
            int open = truth.Sum(h => h.Places.Count(p => !IsHidden(hidden, h.From, p.CenterX, p.CenterY)));
            RecordingEvents events = new RecordingEvents { Hidden = hidden };
            int bytes = Json.Write(Json.From(events), false).Length;
            Check(open == 0 && hidden.Count <= 3600 && each < 1 && took < 4000, Say("iki saat hiç durmadan: {0} kapak, {1} açık, resim başına {2:0.000} ms, sonunda {3:0} ms, dosyada {4} KB", hidden.Count, open, each, took, bytes / 1024));
        }

        // ------------------------------------------------------------------ A whole recording

        /// <summary>
        /// Records a window with private lines in it while it is streamed to nobody. They change right before a pause and right
        /// before the end: the stream never sends those pictures, but the recording has them.
        /// </summary>
        /// <param name="isBusy">Something else needs the graphics card nearly all the time, as on a slow computer.</param>
        static void CheckRecording(bool isBusy = false)
        {
            string where = isBusy ? "ekran kartı meşgulken kayıtta" : "kayıtta";
            Console.WriteLine("Kaydın kendisi" + (isBusy ? ", ekran kartı meşgulken" : ""));
            string folder = Path.Combine(Path.GetTempPath(), "kadraj-shield-" + Guid.NewGuid().ToString("N")), before = Environment.GetEnvironmentVariable("KADRAJ_SETTINGS");
            if (string.IsNullOrEmpty(before)) Environment.SetEnvironmentVariable("KADRAJ_SETTINGS", Path.Combine(folder, "settings", "settings.json"));
            string[] first = { "Bugün hava çok güzel", "E-posta: deniz.kaya@example.com", "Yeni harita yarın açılıyor", "Tel: 0591 555 01 47" };
            string[] second = { "Bugün hava çok güzel", "IBAN: TR33 0006 1005 1978 6457 8413 26", "Yeni harita yarın açılıyor", "Tel: 0592 555 01 83" };
            string[] last = { "Bugün hava çok güzel", "Kart: 5555 5555 5555 4444", "Yeni harita yarın açılıyor", "Tel: 0593 555 01 12" };
            TestWindow window = TestWindow.Open(0, false, !ShotTest.IsOnGitHub);
            try
            {
                window.Says = first;
                Thread.Sleep(100);
                RecordingOptions o = new RecordingOptions { Source = CaptureSource.Window(window.Window), SystemAudio = false, Fps = 30, Countdown = false };
                // Nobody is at home at this address.
                o.Live = new LiveTarget { Url = "rtmp://127.0.0.1:9/live", Key = "test", Name = "Deneme" };
                o.Live.Settings.Shield = new ShieldRules(null) { ReadsTexts = true };
                Guid id = Guid.NewGuid();
                ProjectStore store = new ProjectStore(Path.Combine(folder, "Kadraj"));
                RecordingSession s = new RecordingSession(id, o, store.MakeFolder(id), null);
                s.WaitForDevices(3000);
                s.Begin();
                Thread.Sleep(2000);
                bool isOver = false;
                Random random = new Random(7);
                Thread other = new Thread(delegate()
                {
                    while (!Volatile.Read(ref isOver))
                    {
                        lock (s.Card.Sync) Thread.Sleep(random.Next(150, 300));
                        Thread.Sleep(random.Next(20, 90));
                    }
                }) { IsBackground = true };
                if (isBusy) other.Start();
                Thread.Sleep(600);
                bool cannotRead = s.Poll().Shield == null || s.Poll().Shield.CannotRead;
                window.Says = second;
                Thread.Sleep(120);
                s.Clock.Pause(RecordingClock.Now);
                Thread.Sleep(400);
                window.Says = first;
                Thread.Sleep(200);
                s.Clock.Resume(RecordingClock.Now);
                Thread.Sleep(2000);
                window.Says = last;
                Thread.Sleep(150);
                Volatile.Write(ref isOver, true);
                RecordingResult r = s.Finish();
                Exception problem = r.Project == null ? new UserException(r.Reason) : store.Save(r.Project);
                s.Close(problem == null);
                if (!Check(problem == null, "kaydedildi" + (problem == null ? "" : ": " + problem.Message))) return;
                if (cannotRead)
                {
                    Console.WriteLine("  bu Windows'ta yazı tanıma yok, gerisi denenemedi");
                    return;
                }
                string place = store.FolderOf(r.Project);
                Project saved = Json.To<Project>(Json.Parse(File.ReadAllText(Path.Combine(place, Project.FileName))));
                Check(saved.Masks.Count > 0 && saved.Masks.All(m => m.Origin == MaskOrigin.Shield) && saved.Masks.Exists(m => m.Kind == MaskKind.Cover), Say("kaydın yanında {0} kapak var", saved.Masks.Count));
                // Where nobody comes to reading, more is covered than has to be. But not everything.
                Compare(saved, place, HiddenPlace.Forever, where, isBusy ? 0.25 : 0.5);
                if (isBusy) return;

                BitmapDecoder decoder;
                using (FileStream f = File.OpenRead(Path.Combine(place, Project.ThumbnailFileName))) decoder = BitmapDecoder.Create(f, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                byte[] small = Bgra(decoder.Frames[0]);
                Check(Math.Max(Letters(small, 1), Letters(small, 3)) <= Letters(small, 0) / 20 && Letters(small, 0) > 50, Say("kütüphanedeki resminde de kapalı ({0} ve {1} çizgi, zararsız satırda {2})", Letters(small, 1), Letters(small, 3), Letters(small, 0)));

                // The computer has gone off in the middle: what came after the last time that somebody has noted it is not to be made out.
                string file = Path.Combine(place, Project.EventsFileName), more = Path.Combine(place, RecordingJournal.HiddenFile);
                RecordingEvents events = RecordingEvents.Load(file), later = new RecordingEvents { ShieldedUntil = 2 };
                Check(events.ShieldedUntil == HiddenPlace.Forever && !File.Exists(more), "biten kayıtta eksik bir şey yok");
                later.Hidden = events.Hidden.Where(h => h.Start < 2).Select(h => new HiddenPlace { Kind = h.Kind, Start = h.Start, End = Math.Min(h.End, 2), X = h.X, Y = h.Y, Width = h.Width, Height = h.Height }).ToList();
                later.Save(more);
                events.Hidden.Clear();
                events.ShieldedUntil = 1;
                events.Save(file);
                Compare(RecordingRebuilder.Rebuild(place, id, null, null), place, 2, "yarım kalan kayıtta");
                // It was cut off before anything was saved.
                File.Delete(file);
                File.Delete(more);
                Project bare = RecordingRebuilder.Rebuild(place, id, new RecordingMarker { Id = id, Kind = "window", Shield = true }, null);
                Check(bare.Masks.Count == 1 && bare.Masks[0].Kind == MaskKind.Blur && bare.Masks[0].Start == 0 && bare.Masks[0].End >= bare.Duration, "hiçbir şey kaydedilemediyse hepsi bulanık");
                File.Delete(file);
                Check(RecordingRebuilder.Rebuild(place, id, null, null).Masks.Count == 0, "yayın yoksa kapak da yok");
            }
            finally
            {
                window.End();
                Environment.SetEnvironmentVariable("KADRAJ_SETTINGS", before);
                try
                {
                    Directory.Delete(folder, true);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        /// <summary>The same for a clip, while only the last seconds are kept. In between the computer has slept for a moment.</summary>
        static void CheckClip()
        {
            Console.WriteLine("Son saniyelerden bir klip");
            for (int tries = 1; !TryClip(tries == 3); tries++) { }
        }

        /// <returns>False: Windows did not let the test window paint, so there is nothing to see in the clip.</returns>
        static bool TryClip(bool isLast)
        {
            string folder = Path.Combine(Path.GetTempPath(), "kadraj-shield-" + Guid.NewGuid().ToString("N")), before = Environment.GetEnvironmentVariable("KADRAJ_SETTINGS");
            if (string.IsNullOrEmpty(before)) Environment.SetEnvironmentVariable("KADRAJ_SETTINGS", Path.Combine(folder, "settings", "settings.json"));
            string[] first = { "Bugün hava çok güzel", "E-posta: deniz.kaya@example.com", "Yeni harita yarın açılıyor", "Tel: 0591 555 01 47" };
            string[] second = { "Bugün hava çok güzel", "IBAN: TR33 0006 1005 1978 6457 8413 26", "Yeni harita yarın açılıyor", "Tel: 0592 555 01 83" };
            string[] last = { "Bugün hava çok güzel", "Kart: 5555 5555 5555 4444", "Yeni harita yarın açılıyor", "Tel: 0593 555 01 12" };
            TestWindow window = TestWindow.Open(0, false, !ShotTest.IsOnGitHub);
            try
            {
                window.Says = new[] { first[0], "", first[2], "" };
                Thread.Sleep(100);
                RecordingOptions o = new RecordingOptions { Source = CaptureSource.Window(window.Window), SystemAudio = false, Fps = 30, Countdown = false, Replay = 5 };
                o.Live = new LiveTarget { Url = "rtmp://127.0.0.1:9/live", Key = "test", Name = "Deneme" };
                o.Live.Settings.Shield = new ShieldRules(null) { ReadsTexts = true };
                ProjectStore store = new ProjectStore(Path.Combine(folder, "Kadraj"));
                RecordingSession s = new RecordingSession(Guid.NewGuid(), o, null, null);
                s.WaitForDevices(3000);
                s.Begin();
                Thread.Sleep(3000);
                bool cannotRead = s.Poll().Shield == null || s.Poll().Shield.CannotRead;
                window.Says = first;
                Thread.Sleep(1500);
                window.Says = second;
                Thread.Sleep(1000);
                s.Clock.Pause(RecordingClock.Now);
                Thread.Sleep(700);
                s.Clock.Resume(RecordingClock.Now);
                Thread.Sleep(1000);
                window.Says = last;
                Thread.Sleep(500);
                Guid id = Guid.NewGuid();
                string place = store.MakeFolder(id);
                s.Hold();
                RecordingClip clip = null;
                string problem = "";
                try
                {
                    clip = s.SaveLast(id, place, s.Clock.Position(RecordingClock.Now), Timestamp.Now);
                }
                catch (UserException e)
                {
                    problem = ": " + e.Message;
                }
                s.LetGo();
                s.Discard();
                long still = window.LongestPause();
                if (still > 1000) Console.WriteLine("  test penceresi " + still + " ms çizilemedi");
                if (still > 1000 && !isLast)
                {
                    if (clip != null) clip.Close(true);
                    return false;
                }
                if (!Check(clip != null, "klip kaydedildi" + problem)) return true;
                clip.Close(true);
                if (cannotRead) Console.WriteLine("  bu Windows'ta yazı tanıma yok, gerisi denenemedi");
                else Compare(clip.Project, place, HiddenPlace.Forever, "klipte");
                return true;
            }
            finally
            {
                window.End();
                Environment.SetEnvironmentVariable("KADRAJ_SETTINGS", before);
                try
                {
                    Directory.Delete(folder, true);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        /// <summary>Every picture of a recording with and without its covers: nothing private may be left, and the rest has to be there.</summary>
        /// <param name="known">After that nothing at all may be read (seconds).</param>
        /// <param name="least">In so many of the pictures the rest has to be there. How many there are depends on how often a busy machine misses a picture: then the whole way is covered on purpose. How long that lasts is what CheckWays looks at.</param>
        static void Compare(Project p, string folder, double known, string where, double least = 0.5)
        {
            Project covered = Sheet.ScreenOnly(p, null), bare = Json.Copy(covered);
            bare.Masks.Clear();
            RecordingEvents events = new RecordingEvents();
            int shown = 0, leaks = 0, readable = 0, harmless = 0;
            List<string> times = new List<string>();
            using (Painter with = new Painter(covered, events, folder, 640))
            using (Painter without = new Painter(bare, events, folder, 640))
                for (double t = 0; t < p.Duration; t += 1 / 30.0)
                {
                    byte[] a = Bgra(with.At(t)), b = Bgra(without.At(t));
                    for (int line = 0; line < 4; line++)
                    {
                        if (line % 2 == 0 && t < known) continue;
                        int there = Letters(b, line);
                        if (there < 50) continue;
                        shown++;
                        int left = Letters(a, line, b);
                        if (left <= there / 20) continue;
                        leaks++;
                        times.Add(Say("{0:0.00} s ({1}. satır, {2} / {3})", t, line, left, there));
                    }
                    // Before the first text is read everything is covered, and a slow machine needs a second for that.
                    for (int line = 0; line < 4 && t >= 1 && t < known; line += 2)
                    {
                        harmless++;
                        if (Letters(a, line) >= 0.9 * Letters(b, line)) readable++;
                    }
                }
            foreach (string t in times.Take(8)) Console.WriteLine("      açık: " + t);
            Check(leaks == 0 && shown > 60, Say("{0}: özel yazı {1} resimde var, {2} tanesinde okunuyor", where, shown, leaks));
            Check(readable > least * harmless, Say("{0}: zararsız satırlar %{1:0} resimde okunuyor", where, 100.0 * readable / Math.Max(1, harmless)));
        }

        static byte[] Bgra(BitmapSource picture)
        {
            FormatConvertedBitmap converted = new FormatConvertedBitmap(picture, System.Windows.Media.PixelFormats.Bgra32, null, 0);
            byte[] pixels = new byte[picture.PixelWidth * picture.PixelHeight * 4];
            converted.CopyPixels(pixels, picture.PixelWidth * 4, 0);
            return pixels;
        }

        /// <summary>How much is written in a line of the test window (TestWindow.Says), behind the word that tells what it is.</summary>
        /// <param name="bare">The same picture without covers: only what is in it, too, counts. Where one cover lies on another there is an edge, but no letter.</param>
        static int Letters(byte[] pixels, int line, byte[] bare = null)
        {
            int left = line % 2 == 1 ? 332 + 66 : 332, count = 0;
            for (int x = left; x < 638; x++)
            {
                int some = 0;
                for (int y = 192 + line * 30; y < 216 + line * 30; y++)
                {
                    Kadraj.Interop.RectI here = new Kadraj.Interop.RectI(x, y, x + 2, y + 1);
                    if (ReadingStream.Strokes(pixels, 640, here) > 0 && (bare == null || ReadingStream.Strokes(bare, 640, here) > 0)) some++;
                }
                // From top to bottom: that is the edge of a cover.
                if (some < 24) count += some;
            }
            return count;
        }
    }
}
