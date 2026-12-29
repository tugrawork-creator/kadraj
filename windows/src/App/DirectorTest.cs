using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using Kadraj.Capture;
using Kadraj.Characters;
using Kadraj.Direction;
using Kadraj.Live;
using Kadraj.Models;
using Kadraj.Recorder;
using Kadraj.Rendering;

namespace Kadraj.App
{
    /// <summary>--director-test: what the director makes of made-up evenings, and of a whole stream to nobody. Nothing is seen or heard of it.</summary>
    static class DirectorTest
    {
        static int failures;

        static void Check(bool ok, string text)
        {
            if (!ok) failures++;
            Console.WriteLine((ok ? "  tamam  " : "  HATA   ") + text);
        }

        static string Say(double seconds)
        {
            return seconds.ToString("0.00", CultureInfo.InvariantCulture);
        }

        public static int Run(string part)
        {
            failures = 0;
            if (part == null || part == "rules")
            {
                Moments();
                Evening();
                Looks();
            }
            if (part == null || part == "stream") Stream();
            Console.WriteLine(failures == 0 ? "TÜMÜ GEÇTİ" : failures + " SORUN");
            return failures == 0 ? 0 : 1;
        }

        // ------------------------------------------------------------------ A recording

        /// <summary>Only times and looks: what is said in it nobody finds out.</summary>
        public static int Direct(string folder)
        {
            Project p = Project.FromText(File.ReadAllText(Path.Combine(folder, "project.json")));
            // Whoever was not filmed gets somebody for this.
            if (!p.HasCameraVideo) p.Character = new CharacterStyle();
            p.CameraStyle.Visible = true;
            p.CameraStyle.Layout = LayoutKind.Bubble;
            if (!FilmDirector.CanDirect(p)) throw new InvalidDataException("mikrofon sesi yok");
            Stopwatch clock = Stopwatch.StartNew();
            List<LayoutPart> parts = FilmDirector.Direct(p, RecordingEvents.Load(folder), folder, share => { }, CancellationToken.None);
            double talk = FilmLength(parts, l => l.Layout == LayoutKind.Bubble && l.Size < 0.45), chat = FilmLength(parts, l => l.Layout == LayoutKind.Split), shout = FilmLength(parts, l => l.Size >= 0.45);
            foreach (LayoutPart l in parts) Console.WriteLine("  " + Say(l.Start) + " - " + Say(l.End) + "  " + (l.Layout == LayoutKind.Split ? "yan yana" : "boy " + Say(l.Size)));
            Console.WriteLine(Say(p.Duration) + " sn'de " + parts.Count + " görünüm: büyük " + Say(talk) + ", yan yana " + Say(chat) + ", bağırış " + Say(shout) + " sn; dinlemek " + Say(clock.Elapsed.TotalSeconds) + " sn sürdü");
            return 0;
        }

        static double FilmLength(List<LayoutPart> parts, Predicate<LayoutPart> which)
        {
            return parts.FindAll(which).Sum(l => l.End - l.Start);
        }

        // ------------------------------------------------------------------ The rules

        /// <summary>An evening, told in steps: who speaks, and how loud the game is.</summary>
        sealed class Tale
        {
            /// <summary>So far back a change can still be made: a stream one second behind, and what is heard takes a moment.</summary>
            public const double Reach = 0.7;
            readonly Random random = new Random(7);
            public readonly DirectorRules Rules;
            long at;
            double game = 1e-9;
            /// <summary>When each shot began, and the second in which that was decided.</summary>
            public readonly List<KeyValuePair<Shot, double>> Shots = new List<KeyValuePair<Shot, double>>();
            public double WorstReach = double.MaxValue;
            readonly CameraStyle look = new CameraStyle();

            public Tale(bool knowsMouse = false)
            {
                Rules = new DirectorRules(knowsMouse);
            }

            public double Now { get { return at * DirectorRules.Step; } }

            /// <summary>From now on the game is so loud (dB).</summary>
            public Tale Game(double level)
            {
                game = Math.Pow(10, level / 10);
                return this;
            }

            public Tale Go(double seconds, bool speaks = false, bool shouts = false)
            {
                long loud = at, end = at + (long)Math.Round(seconds / DirectorRules.Step);
                for (; at < end; at++)
                {
                    Shot before = Rules.Now;
                    bool isKnown = shouts && at - loud >= 7;
                    // Between words nobody is heard for a moment.
                    bool voice = shouts || speaks && random.Next(100) < 82;
                    double earliest = Now + DirectorRules.Step - Reach;
                    Rules.Next(new HeardStep { At = at, Speaks = voice, LoudFrom = isKnown ? loud : -1, LoudUntil = isKnown ? at : -1, Computer = game * (0.7 + 0.6 * random.NextDouble()) }, earliest);
                    if (Rules.Now == before) continue;
                    double from = Starts();
                    Shots.Add(new KeyValuePair<Shot, double>(Rules.Now, from));
                    WorstReach = Math.Min(WorstReach, from - earliest);
                }
                return this;
            }

            /// <summary>Where the newest shot began: the usual look begins where the last part ends.</summary>
            double Starts()
            {
                List<LayoutPart> parts = Rules.Parts(look, true, 0, 1e9);
                LayoutPart last = parts[parts.Count - 1];
                return Rules.Now == Shot.Usual ? last.End : last.Start;
            }

            public double? When(Shot shot, double since = 0)
            {
                foreach (KeyValuePair<Shot, double> s in Shots) if (s.Key == shot && s.Value >= since - 1) return s.Value;
                return null;
            }

            public string Story { get { return Shots.Count == 0 ? "hep aynı" : string.Join(", ", Shots.Select(s => s.Key + " " + Say(s.Value))); } }
        }

        static void Moments()
        {
            Console.WriteLine("Kurallar");
            Tale t = new Tale().Go(12).Go(0.5, true).Go(6);
            Check(t.Shots.Count == 0, "tek sözcük bir şeyi değiştirmiyor: " + t.Story);

            t = new Tale().Go(12).Go(5, true).Go(8);
            double talk = t.When(Shot.Talk) ?? 99, back = t.When(Shot.Usual) ?? 99;
            Check(t.Shots.Count == 2 && talk > 11.5 && talk < 12.6, "konuşunca öne geliyor, ilk sözcükle: " + t.Story);
            Check(back > 17 && back < 19.5, "susunca yerine dönüyor");

            t = new Tale().Game(-40).Go(40).Game(-24).Go(3).Go(6, true).Go(4, true);
            Check(t.Shots.Count == 0, "çatışmada konuşmak kamerayı büyütmüyor: " + t.Story);

            t = new Tale().Game(-40).Go(40).Go(5, true).Game(-24).Go(5, true);
            talk = t.When(Shot.Talk) ?? 99;
            back = t.When(Shot.Usual) ?? 99;
            Check(t.Shots.Count == 2 && back > 44.5 && back < 46.2, "oyun kızışınca köşeye çekiliyor: " + t.Story);

            t = new Tale().Game(-40).Go(40).Game(-24).Go(6).Go(1.2, false, true).Go(8);
            double shout = t.When(Shot.Shout) ?? 99;
            back = t.When(Shot.Usual) ?? 99;
            Check(t.Shots.Count == 2 && Math.Abs(shout - 46) < 0.3 && back - shout >= 2.2 && back - shout < 3.5, "bağırınca öne fırlıyor, çatışmada bile, ilk anından: " + t.Story);

            t = new Tale().Go(20).Go(1.2, false, true).Go(6);
            Check(t.Shots.Count == 2 && t.When(Shot.Talk) == null, "bağırıp susunca doğrudan yerine: " + t.Story);
            t = new Tale().Go(20).Go(4, true).Go(1.2, false, true).Go(4, true);
            Check(t.Rules.Now != Shot.Usual && t.When(Shot.Shout) != null && !t.Shots.Exists(s => s.Key == Shot.Usual), "bağırıp konuşmaya devam edince önde kalıyor: " + t.Story);

            t = new Tale(true).Go(20).Go(14, true).Go(6);
            Check((t.When(Shot.Chat) ?? 99) > 27 && t.When(Shot.Chat) < 30 && t.When(Shot.Talk) < 21, "uzun anlatınca yan yana: " + t.Story);

            t = new Tale().Game(-30).Go(30).Go(20, true);
            Check(t.When(Shot.Chat) == null && t.When(Shot.Talk) != null, "oyun sürerken anlatınca oyun küçülmüyor: " + t.Story);
            t = new Tale().Game(-30).Go(60).Game(-42).Go(3).Go(14, true).Game(-30).Go(6, true);
            Check(t.When(Shot.Chat) > 65 && t.Rules.Now == Shot.Talk, "oyun susunca yan yana, başlayınca yerini geri veriyor: " + t.Story);

            t = new Tale(true).Go(20).Go(12, true);
            t.Rules.Click(t.Now);
            t.Go(4, true);
            Check(t.Rules.Now == Shot.Chat, "tek tıklama sohbeti bozmuyor");
            for (int i = 0; i < 5; i++)
            {
                t.Rules.Click(t.Now);
                t.Go(0.2, true);
            }
            t.Go(0.5, true);
            Check(t.Rules.Now == Shot.Usual, "ardı ardına tıklayınca ekran geri geliyor: " + t.Story);

            t = new Tale(true).Go(20);
            for (int i = 0; i < 60; i++)
            {
                t.Rules.Move(t.Now, 0.05);
                t.Go(0.25, true);
            }
            Check(t.When(Shot.Chat) == null && t.When(Shot.Talk) != null, "fareyle gösterirken ekran küçülmüyor: " + t.Story);

            t = new Tale().Go(20).Go(5, true);
            t.Rules.Rest(t.Now);
            Check(t.Rules.Now == Shot.Usual, "kapatılınca kendi görünümüne dönüyor");
        }

        /// <summary>Two hours of somebody who speaks often: nobody may get dizzy.</summary>
        static void Evening()
        {
            Random random = new Random(3);
            Tale t = new Tale(true);
            for (int i = 0; t.Now < 7200; i++)
            {
                t.Game(random.Next(4) == 0 ? -24 : -38);
                int kind = random.Next(10);
                if (kind == 0) t.Go(0.5 + random.NextDouble() * 1.5, false, true);
                else if (kind < 6) t.Go(0.4 + random.NextDouble() * (kind < 4 ? 4 : 15), true);
                else t.Go(random.NextDouble() * 8);
                if (random.Next(3) == 0) for (int k = 0; k < 5; k++)
                {
                    t.Rules.Click(t.Now);
                    t.Go(0.3);
                }
            }
            double least = double.MaxValue;
            for (int i = 1; i < t.Shots.Count; i++) least = Math.Min(least, t.Shots[i].Value - t.Shots[i - 1].Value);
            Check(t.WorstReach >= -1e-6, "gönderilmiş olan hiç değişmiyor: " + t.Shots.Count + " değişiklik");
            Check(least >= 1.19, "hiçbiri yarım kalmıyor, en kısası " + Say(least) + " sn");
            double each = t.Now / Math.Max(1, t.Shots.Count);
            Check(each > 4, "ortalama " + Say(each) + " saniyede bir değişiyor");
            foreach (Shot s in new[] { Shot.Talk, Shot.Chat, Shot.Shout }) Check(t.Shots.Exists(x => x.Key == s), "akşamda var: " + s);
        }

        static void Looks()
        {
            Project p = Project.New("Deneme", 60, new ScreenSource { PixelWidth = 1920, PixelHeight = 1080 }, new CameraSource { HasVideo = true, PixelWidth = 1280, PixelHeight = 720 });
            p.CameraStyle.Corner = ScreenCorner.TopLeft;
            Check(DirectorRules.CanDirect(p), "köşedeki kamera yönetilir");
            Tale t = new Tale(true).Go(12).Go(4, true).Go(5).Go(1, false, true).Go(6).Go(14, true).Go(5);
            List<LayoutPart> parts = t.Rules.Parts(p.CameraStyle, true, 0, t.Now);
            LayoutPart talk = parts[0], shout = parts.Find(x => x.Size > 0.5), chat = parts.Find(x => x.Layout == LayoutKind.Split);
            Check(parts.TrueForAll(x => x.IsAuto && x.Corner == ScreenCorner.TopLeft && x.End > x.Start), "hep aynı köşede: " + parts.Count + " bölüm");
            Check(talk.Layout == LayoutKind.Bubble && talk.Size > p.CameraStyle.Size * 1.3 && shout != null && shout.Size > talk.Size, "konuşunca büyük, bağırınca daha büyük");
            Check(chat != null && chat.Side == CameraSide.Left, "yan yanayken de aynı tarafta");
            p.Layouts.AddRange(parts);
            Project again = Project.FromText(p.ToText());
            Check(again.Layouts.Count == parts.Count && again.Layouts[0].IsAuto && Json.Same(again.Layouts[0], parts[0]), "projede olduğu gibi duruyor");
            // Two clips of the same stream, the first one from its beginning
            Project early = Json.Copy(p), late = Json.Copy(p);
            early.Layouts.Clear();
            late.Layouts.Clear();
            early.Duration = late.Duration = 15;
            LiveDirector.Keep(parts, early, 0);
            LiveDirector.Keep(parts, late, t.Now - 15);
            Check(early.Layouts.Count > 0 && late.Layouts.Count > 0 && early.Layouts.Concat(late.Layouts).All(x => x.IsAuto && x.Start >= 0 && x.End <= 15 && x.End > x.Start) && Json.Same(again.Layouts, parts),
                "ardı ardına iki klip de görünümlerini alıyor: " + early.Layouts.Count + " ve " + late.Layouts.Count);
            LayoutPart mine = Json.Copy(parts[0]);
            mine.Id = Guid.NewGuid();
            mine.IsAuto = false;
            again.Layouts.Add(mine);
            Arrangement.Stack(again);
            Check(again.Layouts.Count == 1 && again.Layouts[0].Id == mine.Id, "yüz üstte, oyun altta olunca yalnızca kullanıcının görünümleri kalıyor");
            p.CameraStyle.Layout = LayoutKind.Split;
            Check(!DirectorRules.CanDirect(p), "zaten yan yanaysa karışmaz");
        }

        // ------------------------------------------------------------------ A stream

        /// <summary>A voice in "Amount": words with short pauses between them.</summary>
        internal static void Voice(float[] samples, long from, double level)
        {
            for (int i = 0; i < samples.Length; i++)
            {
                double t = (from + i) / 48000.0, sum = 0;
                for (int k = 1; k <= 8; k++) sum += Math.Sin(2 * Math.PI * 160 * k * t) / Math.Sqrt(k);
                double word = t % 0.4 < 0.32 ? 1 : 0;
                samples[i] = (float)(sum * 0.35 * word * level + 0.0002 * Math.Sin(2 * Math.PI * 700 * t));
            }
        }

        static void Stream()
        {
            const int width = 640, height = 360;
            Console.WriteLine("Yayın");
            Project look = Project.New("Deneme", 1, new ScreenSource { PixelWidth = width, PixelHeight = height, Scale = 1 }, null);
            look.Character = new CharacterStyle();
            look.CameraStyle.Visible = true;
            using (Gpu gpu = new Gpu())
            using (Surface screen = gpu.CreatePicture(Enumerable.Repeat((byte)200, width * height * 4).ToArray(), width, height))
            {
                RecordingClock clock = new RecordingClock();
                LiveTarget target = LiveTarget.Nobody;
                target.Settings.Width = width;
                target.Settings.Height = height;
                target.Settings.Directs = true;
                // How this voice usually is, as from the last time
                target.Settings.Voice = new VoiceLevel { Usual = -28, Loud = -25, Heard = 60 };
                target.Settings.Sounds = new LiveSounds();
                clock.Start(RecordingClock.Now);
                using (LiveSession live = new LiveSession(gpu, () => screen, width, height, null, from => new RecordingEvents { CaptureWidth = width, CaptureHeight = height }, clock, look, target.Settings, target.All))
                {
                    Check(live.Director != null, "yönetmen iş başında");
                    // Looked at where only a large camera reaches: at the edge of its card, where nobody moves.
                    List<KeyValuePair<double, bool>> large = new List<KeyValuePair<double, bool>>();
                    int number = 0;
                    live.Drawn = delegate(Surface canvas, long now, long moment)
                    {
                        if (number++ % 3 != 0) return;
                        byte[] pixels = gpu.ReadPixels(canvas);
                        // The camera lies in the lower right corner; usually it is 86 pixels wide there, and 14 away from the edge.
                        int at = ((height - 14 - 62) * width + width - 14 - 117) * 4;
                        bool isScreen = Math.Abs(pixels[at] - 200) < 12 && Math.Abs(pixels[at + 1] - 200) < 12 && Math.Abs(pixels[at + 2] - 200) < 12;
                        bool isRunning;
                        lock (large) large.Add(new KeyValuePair<double, bool>(clock.Position(moment, out isRunning) / (double)RecordingClock.Second, !isScreen));
                    };
                    float[] piece = new float[480], silence = new float[960];
                    for (long said = 0; said < 48000 * 20L; said += 480)
                    {
                        double t = said / 48000.0;
                        Voice(piece, said, t >= 5 && t < 9 ? 0.06 : t >= 14 && t < 15.2 ? 0.8 : 0);
                        while (clock.Position(RecordingClock.Now) < (said + 480) * RecordingClock.Second / 48000) Thread.Sleep(3);
                        long position = said * RecordingClock.Second / 48000;
                        live.Director.HearComputer(silence, 480, 2, position);
                        live.Director.HearMicrophone(piece, 480, 1, position);
                    }
                    List<LayoutPart> parts = live.Director.Parts();
                    Console.WriteLine("  " + string.Join(", ", parts.Select(p => Say(p.Start) + "-" + Say(p.End) + " boy " + Say(p.Size))));
                    Check(parts.Count == 2 && Math.Abs(parts[0].Start - 5) < 0.7 && parts[0].End > 9 && parts[0].End < 11.8, "konuşma: 5-9. saniyeler");
                    Check(parts.Count == 2 && Math.Abs(parts[1].Start - 14) < 0.5 && parts[1].Size > parts[0].Size, "bağırış: 14. saniye");
                    KeyValuePair<double, bool>[] seen;
                    lock (large) seen = large.ToArray();
                    Console.WriteLine("  " + string.Join(" ", seen.Select((s, i) => i > 0 && seen[i - 1].Value == s.Value ? "" : Say(s.Key) + (s.Value ? " büyük" : " küçük")).Where(s => s.Length > 0)));
                    Func<double, double, bool, bool> all = (a, b, isLarge) => seen.Any(s => s.Key > a && s.Key < b) && seen.Where(s => s.Key > a && s.Key < b).All(s => s.Value == isLarge);
                    Check(parts.Count == 2 && all(1.5, parts[0].Start - 0.1, false) && all(parts[0].Start + 0.7, parts[0].End - 0.1, true), "görüntüde de o anda büyüyor: " + seen.Length + " kareye bakıldı");
                    Check(parts.Count == 2 && all(parts[0].End + 0.7, parts[1].Start - 0.1, false) && all(parts[1].Start + 0.7, parts[1].End - 0.1, true), "sonra küçülüyor, bağırınca yine büyüyor");
                }
            }
        }
    }
}
