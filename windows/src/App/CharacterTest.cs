using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Kadraj.Characters;
using Kadraj.Live;
using Kadraj.Models;
using Kadraj.Recorder;
using Kadraj.Rendering;

namespace Kadraj.App
{
    /// <summary>
    /// --character-test: a made-up voice, of which it is known what a mouth does with it, for recordings and for streams; and
    /// the pictures of all characters. --character and --character-voice: pictures to look at. Nothing is seen or heard of any.
    /// </summary>
    static partial class CharacterTest
    {
        static readonly Figure[] All = Array.ConvertAll((CharacterKind[])Enum.GetValues(typeof(CharacterKind)), Cast.Of);

        static CharacterPose[] Poses()
        {
            return new[]
            {
                new CharacterPose(),
                new CharacterPose { Open = 0.55, Speaks = 1, Wide = 0.2, Turn = 0.16, Nod = 0.03, GazeX = 0.5 },
                new CharacterPose { Open = 0.35, Speaks = 1, Wide = -0.9, Turn = -0.14, Tilt = 0.07, GazeX = -0.4, GazeY = 0.3 },
                new CharacterPose { Open = 0.28, Wide = 0.9, Teeth = 1, Tilt = -0.08, GazeX = 0.2, GazeY = -0.4, RightPaw = 0.7 },
                new CharacterPose { Open = 1, Speaks = 1, Wide = 0.5, Wonder = 1, Rise = 0.07, Nod = 0.10, LeftPaw = 0.8, RightPaw = 0.8, Glow = 1 },
                new CharacterPose { LeftLid = 1, RightLid = 1, Smile = 0.4 },
                new CharacterPose { Laugh = 1, LeftLid = 0.1, RightLid = 0.1, Open = 0.6, Wide = 0.8, Smile = 1, Tilt = 0.12, Glow = 0.6 },
                new CharacterPose { LeftLid = 0.45, RightLid = 0.45, GazeX = 0.8, GazeY = -0.7, Turn = 0.2, Nod = -0.12, LeftPaw = 0.5 },
            };
        }

        /// <summary>A card with a character in it, in a canvas of its own.</summary>
        static byte[] Draw(Gpu gpu, CharacterPainter painter, Figure figure, Colouring colours, CharacterPose pose, int width, int height, Area card, double radius)
        {
            using (Surface canvas = gpu.CreateCanvas(width, height))
            {
                Area place = new Area();
                Surface drawn = figure == null ? null : painter.Draw(figure, colours, pose, card, radius, width, height, out place);
                lock (gpu.Sync)
                {
                    Constants c = new Constants();
                    c.SetCanvas(width, height);
                    c.Quad = new Float4(0, 0, width, height);
                    c.C = new Float4(0.045, 0.05, 0.062, 1);
                    gpu.Begin(canvas.Target, width, height);
                    gpu.Draw("Solid", ref c, false);
                    CharacterPainter.DrawCard(gpu, ref c, colours, card, radius);
                    if (drawn != null) CharacterPainter.DrawPicture(gpu, ref c, drawn, place);
                    gpu.End();
                }
                return gpu.ReadPixels(canvas);
            }
        }

        /// <summary>One without a card or with it, in front of something like a game.</summary>
        static byte[] InFront(Gpu gpu, CharacterPainter painter, Figure figure, Colouring colours, CharacterPose pose, int width, int height, Area card, double radius, double backing)
        {
            using (Surface canvas = gpu.CreateCanvas(width, height))
            {
                Area place;
                Surface drawn = painter.Draw(figure, colours, pose, card, radius, width, height, out place, backing);
                lock (gpu.Sync)
                {
                    Constants c = new Constants();
                    c.SetCanvas(width, height);
                    c.Quad = new Float4(0, 0, width, height);
                    gpu.Begin(canvas.Target, width, height);
                    CharacterPainter.DrawCard(gpu, ref c, Cast.Of(CharacterKind.Frog).Looks[0], new Area(-80, -80, width + 80, height + 80), 0);
                    if (backing > 0) CharacterPainter.DrawCard(gpu, ref c, colours, card, radius, backing);
                    if (drawn != null) CharacterPainter.DrawPicture(gpu, ref c, drawn, place);
                    gpu.End();
                }
                return gpu.ReadPixels(canvas);
            }
        }

        /// <summary>One of the user's own, out of the pictures in a folder: with its card, in a corner without one, and in a place of its own.</summary>
        static int ShowOwn(string folder, string pictures)
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("KADRAJ_SETTINGS")))
                Environment.SetEnvironmentVariable("KADRAJ_SETTINGS", Path.Combine(Path.GetFullPath(folder), "settings", "settings.json"));
            Stopwatch clock = Stopwatch.StartNew();
            CharacterStyle who = OwnCharacters.Make(Directory.GetFiles(pictures));
            Console.WriteLine("alındı: " + clock.ElapsedMilliseconds + " ms");
            OwnCharacters.Put(who);
            Console.WriteLine(Json.Write(Json.From(who)));
            OwnFigure f = (OwnFigure)Cast.Of(who, null);
            Console.WriteLine("fotoğraf " + f.IsPhoto + ", altı kesik " + f.IsCutBelow);
            using (Gpu gpu = new Gpu())
            using (CharacterPainter painter = new CharacterPainter(gpu))
            {
                CharacterPose[] poses = Poses();
                const int cw = 460, ch = 520;
                byte[] sheet = new byte[poses.Length * cw * 3 * ch * 4];
                for (int i = 0; i < poses.Length; i++)
                    for (int row = 0; row < 3; row++)
                        Paste(sheet, poses.Length * cw, InFront(gpu, painter, f, f.Looks[i % f.Looks.Length], poses[i], cw, ch,
                            row == 1 ? new Area(30, 120, 430, 520) : new Area(30, 90, 430, 490 - (row == 2 ? 60 : 0)), 56, row == 0 ? 1 : 0), cw, ch, i * cw, row * ch);
                Save(sheet, poses.Length * cw, 3 * ch, Path.Combine(folder, "kendi-pozlar.png"));
                Save(InFront(gpu, painter, f, f.Looks[0], new CharacterPose(), 1000, 1120, new Area(70, 190, 930, 1050), 120, 1), 1000, 1120, Path.Combine(folder, "kendi.png"));
                gpu.Finish();
                clock.Restart();
                const int times = 200;
                Area place;
                for (int i = 0; i < times; i++) painter.Draw(f, f.Looks[0], poses[i % poses.Length], new Area(20, 80, 420, 480), 50, 440, 500, out place);
                gpu.Finish();
                Console.WriteLine("440x500 resim başına {0:0.00} ms", clock.Elapsed.TotalMilliseconds / times);
            }
            return 0;
        }

        /// <param name="only">The name of one of them, or a folder with pictures for one of the user's own; null = all</param>
        public static int Show(string folder, string only)
        {
            Directory.CreateDirectory(folder);
            if (only != null && Directory.Exists(only)) return ShowOwn(folder, only);
            using (Gpu gpu = new Gpu())
            using (CharacterPainter painter = new CharacterPainter(gpu))
            {
                Console.WriteLine(gpu.Name + (gpu.IsSoftware ? " (yazılım)" : ""));
                foreach (Figure f in All)
                {
                    string name = f.GetType().Name.Replace("Figure", "").ToLowerInvariant();
                    if (only != null && name != only) continue;
                    const int w = 1000, h = 1120;
                    Area card = new Area(70, 190, 930, 1050);
                    Stopwatch clock = Stopwatch.StartNew();
                    Save(Draw(gpu, painter, f, f.Looks[0], new CharacterPose(), w, h, card, 120), w, h, Path.Combine(folder, name + ".png"));
                    Console.WriteLine("{0}: {1} üçgen, {2:0} ms hazırlık, ilk resim {3} ms", name, painter.Triangles, painter.BuildTime, clock.ElapsedMilliseconds);

                    CharacterPose[] poses = Poses();
                    const int cw = 460, ch = 520, columns = 4;
                    int rows = (poses.Length + columns - 1) / columns;
                    byte[] sheet = new byte[columns * cw * rows * ch * 4];
                    for (int i = 0; i < poses.Length; i++)
                        Paste(sheet, columns * cw, Draw(gpu, painter, f, f.Looks[i / columns % f.Looks.Length], poses[i], cw, ch, new Area(30, 90, 430, 490), 56), cw, ch, i % columns * cw, i / columns * ch);
                    Save(sheet, columns * cw, rows * ch, Path.Combine(folder, name + "-pozlar.png"));

                    // As small as in the corner of a video
                    const int sw = 240, sh = 270;
                    sheet = new byte[f.Looks.Length * sw * sh * 4];
                    for (int i = 0; i < f.Looks.Length; i++)
                        Paste(sheet, f.Looks.Length * sw, Draw(gpu, painter, f, f.Looks[i], poses[(i + 1) % poses.Length], sw, sh, new Area(20, 50, 220, 250), 28), sw, sh, i * sw, 0);
                    Save(sheet, f.Looks.Length * sw, sh, Path.Combine(folder, name + "-kucuk.png"));

                    gpu.Finish();
                    clock.Restart();
                    const int times = 200;
                    Area place;
                    for (int i = 0; i < times; i++) painter.Draw(f, f.Looks[0], poses[i % poses.Length], new Area(20, 80, 420, 480), 50, 440, 500, out place);
                    gpu.Finish();
                    Console.WriteLine("{0}: 440x500 resim başına {1:0.00} ms", name, clock.Elapsed.TotalMilliseconds / times);
                }
            }
            return 0;
        }

        // ------------------------------------------------------------------ The test

        static int problems;

        static void Check(bool fine, string what)
        {
            if (!fine) problems++;
            Console.WriteLine((fine ? "  tamam  " : "  HATA   ") + what);
        }

        static string Say(string format, params object[] values)
        {
            return string.Format(System.Globalization.CultureInfo.InvariantCulture, format, values);
        }

        const int Rate = 48000;

        /// <summary>Somebody who says a few sounds again and again, made of waves.</summary>
        sealed class Speaker
        {
            struct Tone { public double At, Wide, Much; }

            /// <summary>What the mouth lets through, for each sound</summary>
            static readonly Dictionary<char, Tone[]> Shapes = new Dictionary<char, Tone[]>
            {
                { 'a', Tones(750, 90, 1, 1250, 120, 0.55, 2600, 180, 0.20) },
                { 'e', Tones(480, 80, 1, 1850, 130, 0.40, 2550, 180, 0.20) },
                { 'i', Tones(290, 70, 1, 2250, 140, 0.35, 3000, 200, 0.25) },
                { 'o', Tones(480, 80, 1, 880, 110, 0.50, 2400, 180, 0.03) },
                { 'u', Tones(310, 70, 1, 750, 110, 0.25, 2300, 180, 0.02) },
                { 'm', Tones(250, 70, 0.35, 1000, 200, 0.02, 2200, 200, 0.01) }
            };

            static Tone[] Tones(params double[] x)
            {
                return new[] { new Tone { At = x[0], Wide = x[1], Much = x[2] }, new Tone { At = x[3], Wide = x[4], Much = x[5] }, new Tone { At = x[6], Wide = x[7], Much = x[8] } };
            }

            readonly Random random;
            readonly List<float> samples = new List<float>();
            /// <summary>Every sound and when it is in its middle (seconds); a space is a pause.</summary>
            public readonly List<KeyValuePair<char, double>> Said = new List<KeyValuePair<char, double>>();

            /// <param name="level">How loud (dB)</param>
            public Speaker(int seed, double seconds, double level)
            {
                random = new Random(seed);
                double gain = Math.Pow(10, level / 20);
                Pause(0.6);
                while (samples.Count < seconds * Rate)
                {
                    double pitch = 105 + 40 * random.NextDouble();
                    for (int n = random.Next(3, 7); n > 0; n--)
                    {
                        Sound("sm"[random.Next(2)], 0.10 + 0.04 * random.NextDouble(), pitch, gain);
                        Sound("aeiou"[random.Next(5)], 0.13 + 0.08 * random.NextDouble(), pitch * (0.92 + 0.16 * random.NextDouble()), gain * (0.8 + 0.5 * random.NextDouble()));
                    }
                    Pause(0.4 + 0.7 * random.NextDouble());
                }
                // A room is never quite silent.
                for (int i = 0; i < samples.Count; i++) samples[i] += (float)((random.NextDouble() - 0.5) * gain * 0.004);
            }

            public float[] Samples { get { return samples.ToArray(); } }

            void Note(char sound, double seconds)
            {
                Said.Add(new KeyValuePair<char, double>(sound, (double)samples.Count / Rate + seconds / 2));
            }

            void Pause(double seconds)
            {
                Note(' ', seconds);
                for (int i = (int)(seconds * Rate); i > 0; i--) samples.Add(0);
            }

            void Sound(char sound, double seconds, double pitch, double gain)
            {
                Note(sound, seconds);
                int count = (int)(seconds * Rate);
                double[] waves = new double[0];
                if (sound != 's')
                {
                    waves = new double[(int)(3600 / pitch)];
                    for (int k = 0; k < waves.Length; k++)
                        foreach (Tone t in Shapes[sound]) waves[k] += t.Much * Math.Exp(-Math.Pow(((k + 1) * pitch - t.At) / (t.Wide * 1.6), 2));
                }
                double before = 0, before2 = 0;
                for (int i = 0; i < count; i++)
                {
                    double x = 0, fade = Math.Min(1, Math.Min(i, count - 1 - i) / (0.012 * Rate));
                    for (int k = 0; k < waves.Length; k++) if (waves[k] > 0.003) x += waves[k] * Math.Sin(2 * Math.PI * (k + 1) * pitch * i / Rate + k * k);
                    if (sound == 's')
                    {
                        // Noise without its low tones
                        double noise = random.NextDouble() - 0.5;
                        x = (noise - 2 * before + before2) * 0.35;
                        before2 = before;
                        before = noise;
                    }
                    samples.Add((float)Maths.Clamp(x * gain * fade, -1, 1));
                }
            }
        }

        static VoiceTrack Hear(float[] samples)
        {
            VoiceEar ear = new VoiceEar();
            List<VoiceStep> steps = new List<VoiceStep>();
            VoiceStep step;
            foreach (float x in samples) if (ear.Hear(x, out step)) steps.Add(step);
            return new VoiceTrack(steps.ToArray());
        }

        /// <summary>
        /// The mouth of a stream, one number for every picture: the sound comes in pieces of 10 ms, some of them late, and may
        /// be a little faster than the clock. Nothing is drawn while there is a pause, but the microphone goes on.
        /// </summary>
        static double[] Stream(float[] samples, int fps, double faster, double pauseFrom, double pauseUntil)
        {
            LiveCharacter character = new LiveCharacter(true);
            const int piece = Rate / 100;
            double[] open = new double[(int)((double)samples.Length / Rate / (1 + faster) * fps)];
            float[] some = new float[piece];
            int sent = 0;
            for (int i = 0; i < open.Length; i++)
            {
                double now = (double)i / fps;
                while ((sent + 1) * piece <= samples.Length && (sent + 1) * piece / (Rate * (1 + faster)) + (sent % 7 == 3 ? 0.015 : 0) <= now)
                {
                    Array.Copy(samples, sent * piece, some, 0, piece);
                    character.Hear(some, piece, 1, 0);
                    sent++;
                }
                if (now < pauseFrom || now >= pauseUntil) character.Advance(now, null, 0);
                open[i] = character.At(0).Pose.Open;
            }
            return open;
        }

        /// <summary>How much later than in a recording the mouth of a stream moves (seconds), and how alike they are then (1 = the same)</summary>
        static double Late(double[] open, int fps, CharacterMotion recorded, double from, double until, out double alike)
        {
            double late = 0;
            alike = -1;
            for (double by = -0.2; by < 0.35; by += 0.005)
            {
                double x = 0, y = 0, xx = 0, yy = 0, xy = 0;
                int n = 0;
                for (int i = (int)(from * fps); i < Math.Min(open.Length, until * fps); i++, n++)
                {
                    double a = open[i], b = recorded.At((double)i / fps - by).Pose.Open;
                    x += a;
                    y += b;
                    xx += a * a;
                    yy += b * b;
                    xy += a * b;
                }
                double same = (xy - x * y / n) / Math.Sqrt((xx - x * x / n) * (yy - y * y / n) + 1e-12);
                if (same <= alike) continue;
                alike = same;
                late = by;
            }
            return late;
        }

        static void CheckVoice()
        {
            Console.WriteLine("Ses");
            RecordingEvents nothing = new RecordingEvents();
            Dictionary<char, CharacterPose[]> first = null;
            foreach (double level in new double[] { -12, -36 })
            {
                Speaker speaker = new Speaker(7, 60, level);
                float[] samples = speaker.Samples;
                CharacterMotion motion = new RecordedMotion(Hear(samples), nothing, true, (double)samples.Length / Rate);
                Dictionary<char, CharacterPose[]> seen = speaker.Said.Skip(1).GroupBy(s => s.Key).ToDictionary(g => g.Key, g => g.Select(s => motion.At(s.Value).Pose).ToArray());
                Func<char, double> open = c => seen[c].Average(p => p.Open), wide = c => seen[c].Average(p => p.Wide), teeth = c => seen[c].Average(p => p.Teeth);
                foreach (char c in "aeioums ") Console.WriteLine(Say("         {0}: açık {1:0.00}, geniş {2:0.00}, diş {3:0.00}", c == ' ' ? '-' : c, open(c), wide(c), teeth(c)));
                Check(open('a') > open('i') + 0.15 && open('a') > open('u') + 0.15 && open('a') > open('m') + 0.2, level + " dB: ağız en çok a'da açılıyor");
                Check(wide('i') > 0.25 && wide('u') < -0.25 && wide('i') > wide('o') + 0.4, level + " dB: i'de geniş, u'da yuvarlak");
                Check(teeth('s') > 0.5 && "aeioum".All(c => teeth(c) < 0.25), level + " dB: dişler yalnızca s'de görünüyor");
                Check(seen[' '].Max(p => p.Open) < 0.06, level + " dB: susunca ağız kapanıyor");
                if (first != null)
                    Check("aeioums".All(c => Math.Abs(open(c) - first[c].Average(p => p.Open)) < 0.06), "kısık ve yüksek ses aynı ağzı veriyor");
                first = seen;
            }

            Random random = new Random(3);
            float[] fan = new float[Rate * 20], broken = new Speaker(9, 20, -14).Samples;
            for (int i = 0; i < fan.Length; i++) fan[i] = (float)((random.NextDouble() - 0.5) * 0.02);
            CharacterMotion still = new RecordedMotion(Hear(fan), nothing, true, 20);
            Check(Enumerable.Range(0, 1200).All(i => still.At(i / 60.0).Pose.Open < 0.06), "bir vantilatör ağzı oynatmıyor");
            CharacterMotion fine = new RecordedMotion(Hear(broken), nothing, true, 20);
            broken[Rate * 2] = float.NaN;
            broken[Rate * 2 + 1] = float.PositiveInfinity;
            CharacterMotion hurt = new RecordedMotion(Hear(broken), nothing, true, 20);
            Check(Enumerable.Range(180, 1000).All(i => Math.Abs(fine.At(i / 60.0).Pose.Open - hurt.At(i / 60.0).Pose.Open) < 0.05), "bozuk bir ses örneği sonrasını bozmuyor");
            Check(Enumerable.Range(0, 100).All(i => fine.At(i / 7.0).Pose.Equals(fine.At(i / 7.0).Pose)) && fine.At(double.NaN).Pose.Open >= 0 && fine.At(-5).Pose.Open >= 0 && fine.At(1e9).Pose.Open >= 0,
                "aynı an hep aynı duruş, kaydın dışındaki anlar da bir duruş");
        }

        static void CheckStream()
        {
            Console.WriteLine("Canlı");
            Speaker speaker = new Speaker(11, 70, -20);
            float[] samples = speaker.Samples;
            double length = (double)samples.Length / Rate, alike;
            CharacterMotion recorded = new RecordedMotion(Hear(samples), new RecordingEvents(), true, length);
            foreach (int fps in new[] { 30, 60 })
            {
                double late = Late(Stream(samples, fps, 0, 0, 0), fps, recorded, 8, length, out alike);
                Check(Math.Abs(late - LiveCharacter.Late) <= 0.02 && alike > 0.9, Say("{0} kare: ağız kayıttakinden {1:0} ms geç ({2:0} bekleniyor), benzerlik {3:0.00}", fps, late * 1000, LiveCharacter.Late * 1000, alike));
                late = Late(Stream(samples, fps, 0, 15, 30), fps, recorded, 33, length, out alike);
                Check(Math.Abs(late - LiveCharacter.Late) <= 0.02 && alike > 0.9, Say("{0} kare: 15 sn'lik aradan sonra {1:0} ms, benzerlik {2:0.00}", fps, late * 1000, alike));
            }
            foreach (double faster in new[] { 0.002, -0.002 })
            {
                // The recording is heard at the pace of the sound card here, so what is late at the end is what has added up.
                double[] open = Stream(samples, 30, faster, 0, 0);
                double end = length / (1 + faster), late = Late(open, 30, recorded, end - 12, end, out alike) + (faster > 0 ? 1 : -1) * Math.Abs(faster) * (end - 6);
                Check(Math.Abs(late - LiveCharacter.Late) <= 0.035 && alike > 0.8, Say("ses kartının saati binde {0:+0;-0} başka: bir dakika sonra {1:0} ms, benzerlik {2:0.00}", faster * 1000, late * 1000, alike));
            }
        }

        /// <summary>How often a paw goes up</summary>
        static int Taps(IEnumerable<double> paw)
        {
            int taps = 0;
            bool isUp = false;
            foreach (double x in paw)
            {
                if (!isUp && x > 0.2) taps++;
                isUp = x > 0.2 || isUp && x > 0.1;
            }
            return taps;
        }

        static void CheckPaws()
        {
            Console.WriteLine("Patiler");
            RecordingEvents events = new RecordingEvents();
            foreach (double t in new[] { 2.0, 2.4, 6.0 }) events.Clicks.Add(new ClickEvent { T = t, X = 0.5, Y = 0.5 });
            CharacterMotion motion = new RecordedMotion(null, events, true, 10);
            Check(Taps(Enumerable.Range(0, 600).Select(i => motion.At(i / 60.0).Pose.RightPaw)) == 3 && motion.At(1.95).Pose.RightPaw > 0.2 && motion.At(2.03).Pose.RightPaw < 0.12, "her tıklamada bir vuruş, tam o anda");
            // A stream sees only the last seconds, and their beginning moves on.
            LiveCharacter live = new LiveCharacter(true);
            List<double> paw = new List<double>();
            RecordingEvents lately = null;
            double start = 0;
            for (int i = 0; i < 300; i++)
            {
                double now = i / 30.0;
                if (i % 3 == 0)
                {
                    start = Math.Max(0, now - 4);
                    lately = new RecordingEvents();
                    foreach (ClickEvent c in events.Clicks) if (c.T >= start && c.T <= now) lately.Clicks.Add(new ClickEvent { T = c.T - start, X = c.X, Y = c.Y });
                }
                live.Advance(now, lately, start);
                paw.Add(live.At(0).Pose.RightPaw);
            }
            Check(Taps(paw) == 3, "canlıda da her tıklamada bir vuruş (" + Taps(paw) + ")");
        }

        static void CheckChoice()
        {
            Console.WriteLine("Seçim");
            bool fine = true;
            foreach (CharacterKind kind in Cast.All)
                for (int i = 0; i < Cast.Of(kind).Looks.Length; i++)
                {
                    foreach (bool hasCard in new[] { true, false })
                    {
                        CharacterStyle style = new CharacterStyle { Kind = kind, Look = i, HasCard = hasCard }, read = Cast.Read(Cast.Write(style));
                        fine &= read != null && read.Kind == kind && read.Look == i && read.HasCard == hasCard && Cast.NameOf(kind).Length > 0;
                    }
                }
            Check(fine, "her seçim yazılıp aynen okunuyor");
            Check(new[] { null, "", " ", "ejderha", "cat 0", "cat -1", "cat 99", "cat x", "cat 1 2", "cat cutout 2", "cutout", "3", "\0" }.All(s => Cast.Read(s) == null || Cast.LookOf(Cast.Read(s)) != null), "bozuk bir ayar kimseyi seçmiyor ya da bilinen birini");

            ScreenSource screen = new ScreenSource { PixelWidth = 1920, PixelHeight = 1080, Scale = 1, Kind = "display" };
            CharacterStyle who = new CharacterStyle { Look = 1, HasCard = false };
            Project p = Recorder.RecordingRebuilder.MakeProject(Guid.NewGuid(), Timestamp.Now, 10, screen, null, new RecordingEvents(), who), again = Project.FromText(p.ToText());
            Check(p.Character != who && p.CameraStyle.Visible && p.HasCameraVideo && !p.ShowsCameraFilm && again.Character != null && again.Character.Look == 1 && again.IsCutOut, "kameranın yerinde, dosyada da");
            Project older = Project.FromText(p.ToText().Replace("\"cat\"", "\"ejderha\"").Replace("\"look\" : 1", "\"look\" : 77"));
            Check(older != null && older.Character != null && older.Character.Look == 77 && Cast.LookOf(older.Character) != null, "daha yeni bir Kadraj'ın karakteri bu Kadraj'ı durdurmuyor");
            screen.Kind = ScreenSource.CameraKind;
            Check(Recorder.RecordingRebuilder.MakeProject(Guid.NewGuid(), Timestamp.Now, 10, screen, null, new RecordingEvents(), who).Character == null, "yalnız kamera kaydında kimse yok");
        }

        /// <summary>A recording that was cut off: recording.json says who stood in for the camera.</summary>
        static void CheckRescue()
        {
            Console.WriteLine("Yarım kalan kayıt");
            string folder = Path.Combine(Path.GetTempPath(), "kadraj-character-" + Guid.NewGuid().ToString("N"));
            try
            {
                if (SampleTools.Make(folder) != 0) { Check(false, "örnek kayıt yapılamadı"); return; }
                File.Delete(Path.Combine(folder, Project.FileName));
                File.Move(Path.Combine(folder, "screen.mp4"), Path.Combine(folder, Recorder.RecordingFolder.ScreenFile));
                File.Move(Path.Combine(folder, "camera.mp4"), Path.Combine(folder, Recorder.RecordingFolder.CameraFile));
                Recorder.RecordingMarker marker = new Recorder.RecordingMarker
                {
                    Id = Guid.NewGuid(), CreatedAt = Timestamp.Now, Title = "Örnek", PixelWidth = 1280, PixelHeight = 720, PointWidth = 1280, PointHeight = 720, Camera = true, Microphone = true,
                    Character = new CharacterStyle { Look = 2 }
                };
                Files.WriteSafely(Path.Combine(folder, Recorder.RecordingMarker.FileName), Json.Write(Json.From(marker)));
                Project p = Recorder.RecordingRebuilder.Rebuild(folder, marker.Id, null, null);
                Stopwatch clock = Stopwatch.StartNew();
                VoiceTrack real = VoiceTrack.Of(Path.Combine(folder, p.Camera.File), p.Duration, CancellationToken.None), day = VoiceTrack.Of(Path.Combine(folder, p.Camera.File), 86400, CancellationToken.None);
                Check(clock.ElapsedMilliseconds < 5000 && day.Steps.Length == 86400 * VoiceEar.Rate && day.Steps.Skip((int)(p.Duration + 2) * VoiceEar.Rate).All(s => s.Level < -100)
                    && real.Steps.Take(600).Select((s, i) => Math.Abs(s.Level - day.Steps[i].Level)).Max() < 0.01, Say("bir günlük olduğunu söyleyen bir kayıt kimseyi bekletmiyor ({0} ms)", clock.ElapsedMilliseconds));
                Check(Cast.Write(p.Character) == "cat 3" && p.HasCameraFilm && !p.ShowsCameraFilm && p.CameraStyle.Visible, "kurtarılınca karakter yerinde (" + Cast.Write(p.Character) + "), kameranın filmi de duruyor");
            }
            finally
            {
                Recorder.RecordingFolder.RemoveFolder(folder);
            }
        }

        /// <summary>
        /// Making somebody ready takes a moment the first time. A stream goes on without them meanwhile: the recording uses the
        /// same graphics card and must not stand still. And the threads that did the work are afterwards what they were before.
        /// </summary>
        static void CheckReady()
        {
            Console.WriteLine("İlk kez");
            const int width = 640, height = 360;
            CharacterKind kind = Cast.All.First(k => !Cast.Of(k).IsReady);
            Figure figure = Cast.Of(kind);
            bool isEarly = Gpu.IsPrepared("Halo");
            Project look = RecordingRebuilder.MakeProject(Guid.NewGuid(), Timestamp.Now, 1, new ScreenSource { PixelWidth = width, PixelHeight = height, Scale = 1 }, null, new RecordingEvents(),
                new CharacterStyle { Kind = kind });
            LiveSettings settings = new LiveSettings { Width = width, Height = height, VideoBitRate = 1e6 };
            int drawn = 0;
            using (ManualResetEvent go = new ManualResetEvent(false))
            using (Gpu gpu = new Gpu())
            using (Surface screen = gpu.CreatePicture(new byte[width * height * 4], width, height))
            {
                Figure.Delay = () => go.WaitOne(30000);
                // Nobody is at home at this address. The pictures are made nevertheless.
                using (LiveSession live = new LiveSession(gpu, delegate
                {
                    Interlocked.Increment(ref drawn);
                    return screen;
                }, width, height, null, null, null, look, settings, LiveTarget.Nobody.All))
                {
                    bool goesOn = SpinWait.SpinUntil(() => drawn > 5, 20000);
                    Check(goesOn && !figure.IsReady, "yayın hazırlanan karakteri beklemiyor");
                    bool isFree = Monitor.TryEnter(gpu.Sync, 5000);
                    if (isFree) Monitor.Exit(gpu.Sync);
                    Check(isFree, "ekran kartı kayda açık");
                    go.Set();
                    Check(SpinWait.SpinUntil(() => figure.IsReady, 30000), "sonra hazır oluyor");
                    Check(!isEarly && Gpu.IsPrepared("Halo") && Gpu.IsPrepared("Backdrop"), "arkasındaki kart ve çevresindeki gölge de");
                    int before = drawn;
                    Check(SpinWait.SpinUntil(() => drawn > before + 5, 20000), "yayın onunla sürüyor");
                }
                Figure.Delay = null;
            }
            ThreadPriority own = Thread.CurrentThread.Priority;
            foreach (Figure f in All) f.StartGettingReady();
            foreach (Figure f in All) f.GetReady();
            Task<ThreadPriority>[] others = Enumerable.Range(0, 4 * Environment.ProcessorCount).Select(i => Task.Run(delegate
            {
                Thread.Sleep(5);
                return Thread.CurrentThread.Priority;
            })).ToArray();
            Check(All.All(f => f.IsReady && f.Points.Length > 0 && f.Corners.Length > 0), "hepsi hazır, aynı anda birkaç kişi isterken de");
            Check(Thread.CurrentThread.Priority == own && others.All(t => t.Result == ThreadPriority.Normal), "çalışan iş parçacıkları eski önceliğinde");
        }

        static void CheckPictures()
        {
            Console.WriteLine("Resimler");
            using (Gpu gpu = new Gpu())
            using (CharacterPainter painter = new CharacterPainter(gpu))
            {
                const int w = 300, h = 340;
                Area card = new Area(30, 60, 270, 310);
                foreach (Figure f in All)
                {
                    string name = f.GetType().Name.Replace("Figure", "");
                    List<byte[]> looks = new List<byte[]>();
                    foreach (Colouring colours in f.Looks)
                    {
                        byte[] calm = Draw(gpu, painter, f, colours, new CharacterPose(), w, h, card, 40), empty = Card(gpu, colours, w, h, card, 40);
                        byte[] speaking = Draw(gpu, painter, f, colours, new CharacterPose { Open = 0.9 }, w, h, card, 40);
                        Area place;
                        painter.Draw(f, colours, new CharacterPose(), card, 40, w, h, out place);
                        double drawn = Different(calm, empty, w, new Area(0, 0, w, h)), inside = Different(calm, empty, w, place), mouth = Different(calm, speaking, w, new Area(0, 0, w, h));
                        Check(drawn > 0.25 && Math.Abs(drawn - inside) < 1e-9, Say("{0} {1}: resmin %{2:0}'ini kaplıyor, hepsi kendi yerinde", name, colours.Word, drawn * 100));
                        Check(mouth > 0.002 && mouth < 0.08, Say("{0} {1}: konuşurken resmin %{2:0.0}'i değişiyor", name, colours.Word, mouth * 100));
                        // Where many small triangles share a pixel, some graphics cards are never quite the same twice.
                        Check(Different(calm, Draw(gpu, painter, f, colours, new CharacterPose(), w, h, card, 40), w, new Area(0, 0, w, h)) < 0.001, name + " " + colours.Word + ": aynı duruş, aynı resim");
                        Check(looks.All(l => Different(l, calm, w, new Area(0, 0, w, h)) > 0.05), name + " " + colours.Word + ": öbür renklerden ayırt ediliyor");
                        looks.Add(calm);
                    }
                    // From a dot to all of a large picture, and poses that nobody would take
                    foreach (int width in new[] { 2, 9, 40, 2160 })
                        Draw(gpu, painter, f, f.Looks[0], new CharacterPose { Open = 1 }, width, width * 5 / 4, new Area(0, width / 5, width, width * 5 / 4), width / 8.0);
                    foreach (double x in new[] { double.NaN, double.PositiveInfinity, -1e9, 1e9 })
                        Draw(gpu, painter, f, f.Looks[0], new CharacterPose { Open = x, Wide = x, Turn = x, Nod = x, LeftPaw = x, Rise = x, GazeX = x }, w, h, card, 40);
                    Check(Different(looks[0], Draw(gpu, painter, f, f.Looks[0], new CharacterPose(), w, h, card, 40), w, new Area(0, 0, w, h)) < 0.001, name + ": her boyda, bozuk duruşlardan sonra da çiziliyor");
                }
            }
        }

        /// <summary>Somebody who keeps still</summary>
        sealed class Posing : CharacterMotion
        {
            public override CharacterMoment At(double time)
            {
                return new CharacterMoment();
            }
        }

        /// <summary>How far it is from each pixel to the next one of a kind (pixels), up to a limit</summary>
        static double[] Distances(bool[] kind, int width, int limit)
        {
            double[] all = new double[kind.Length];
            int height = kind.Length / width;
            for (int i = 0; i < all.Length; i++)
            {
                if (kind[i]) continue;
                all[i] = limit + 1;
                for (int y = Math.Max(0, i / width - limit); y <= Math.Min(height - 1, i / width + limit); y++)
                    for (int x = Math.Max(0, i % width - limit); x <= Math.Min(width - 1, i % width + limit); x++)
                        if (kind[y * width + x]) all[i] = Math.Min(all[i], Math.Sqrt((y - i / width) * (y - i / width) + (x - i % width) * (x - i % width)));
            }
            return all;
        }

        /// <summary>
        /// Without a card only the character itself is seen, with its own shadow and its own line around it. It stands on the lower
        /// edge of the video, and gets its card on the way to a place of its own.
        /// </summary>
        static void CheckCutOut()
        {
            Console.WriteLine("Kartsız");
            const int w = 480, h = 270;
            ScreenSource screen = new ScreenSource { PixelWidth = 1280, PixelHeight = 720, Scale = 1, Kind = "display" };
            Func<bool, Project> make = hasCard =>
            {
                Project p = RecordingRebuilder.MakeProject(Guid.NewGuid(), Timestamp.Now, 10, screen, null, new RecordingEvents(), new CharacterStyle { HasCard = hasCard });
                p.CameraStyle.Size = 0.5;
                p.CameraStyle.Shadow = false;
                p.CameraStyle.BorderColor = Rgba.Hex(0xFFFFFF);
                return p;
            };
            Project card = make(true), free = make(false);

            bool stands = true;
            foreach (ScreenCorner corner in Enum.GetValues(typeof(ScreenCorner)))
            {
                card.CameraStyle.Corner = free.CameraStyle.Corner = corner;
                Area a = new Arrangement(card, card.CameraStyle, w, h).Camera.Value, b = new Arrangement(free, free.CameraStyle, w, h).Camera.Value;
                bool isLow = corner == ScreenCorner.BottomLeft || corner == ScreenCorner.BottomRight;
                stands &= a.Left == b.Left && a.Width == b.Width && (isLow ? a.Bottom < h && b.Bottom == h : a.Top == b.Top);
            }
            Check(stands, "aşağıda videonun kenarında, yanlarda ve yukarıda kartlı gibi");
            Vec place = Arrangement.PlaceAt(free, free.CameraStyle, new Vec(w / 2.0 + 3, h - 0.25 * h - 5), w, h, 8);
            bool sticks = place.X == 0.5 && place.Y == 1, follows = true;
            foreach (double x in new[] { 130.0, 200, 333 })
            {
                Arrangement.SetPlace(free.CameraStyle, Arrangement.PlaceAt(free, free.CameraStyle, new Vec(x, 120), w, h, 0));
                Area there = new Arrangement(free, free.CameraStyle, w, h).Camera.Value;
                follows &= Math.Abs(there.CenterX - x) <= 1 && Math.Abs(there.CenterY - 120) <= 1;
            }
            Check(sticks && follows, "sürüklenince fareyi izliyor, aşağıda kenara yapışıyor");

            Arrangement.SetPlace(free.CameraStyle, new Vec(1, 1));
            card.CameraStyle.Corner = ScreenCorner.BottomRight;
            using (Gpu gpu = new Gpu())
            using (FrameRenderer renderer = new FrameRenderer(gpu))
            using (Surface canvas = gpu.CreateCanvas(w, h))
            {
                RecordingEvents events = new RecordingEvents { Motion = new Posing() }, nothing = new RecordingEvents();
                Func<Project, double, byte[]> draw = (p, time) =>
                {
                    renderer.Draw(new Scene(p, events, w, h), null, null, time, canvas);
                    return gpu.ReadPixels(canvas);
                };
                Area all = new Area(0, 0, w, h), room = new Arrangement(free, free.CameraStyle, w, h).Camera.Value;
                Project nobody = Json.Copy(free);
                nobody.CameraStyle.Visible = false;
                byte[] empty = draw(nobody, 1), body = draw(free, 1), backed = draw(card, 1);
                Func<byte[], byte[], int, bool> isNew = (a, b, i) => Math.Abs(a[i * 4] - b[i * 4]) + Math.Abs(a[i * 4 + 1] - b[i * 4 + 1]) + Math.Abs(a[i * 4 + 2] - b[i * 4 + 2]) > 6;
                bool[] own = Enumerable.Range(0, w * h).Select(i => isNew(body, empty, i)).ToArray();
                double part = own.Count(x => x) / (room.Width * room.Height), whole = Enumerable.Range(0, w * h).Count(i => isNew(backed, empty, i)) / (room.Width * room.Height);
                Check(part > 0.35 && part < whole * 0.9, Say("yalnızca kendisi görünüyor: yerinin %{0:0}'i, kartıyla %{1:0}'i", part * 100, whole * 100));
                int feet = Enumerable.Range((h - 1) * w, w).Count(i => own[i]);
                Check(feet > room.Width * 0.4, Say("videonun en alt satırında {0} piksel geniş, kesik durmuyor", feet));
                renderer.Draw(new Scene(free, nothing, w, h), null, null, 1, canvas);
                Check(Different(gpu.ReadPixels(canvas), empty, w, all) == 0, "hazır değilken boş kart da yok");

                // 16 pixels at 1080 lines are 4 here.
                double[] away = Distances(own, w, 40);
                Project lined = Json.Copy(free), shaded = Json.Copy(free);
                lined.CameraStyle.BorderWidth = 16;
                shaded.CameraStyle.Shadow = true;
                byte[] line = draw(lined, 1), shade = draw(shaded, 1);
                bool isClose = true, isSoft = true, isDark = true;
                int darker = 0, beside = 0, white = 0;
                for (int i = 0; i < w * h; i++)
                {
                    int sum = line[i * 4] + line[i * 4 + 1] + line[i * 4 + 2];
                    if (away[i] > 5.6) isClose &= !isNew(line, empty, i);
                    else if (away[i] >= 1.5 && away[i] < 2.6)
                    {
                        beside++;
                        if (sum > 740) white++;
                    }
                    if (own[i]) continue;
                    int less = empty[i * 4] + empty[i * 4 + 1] + empty[i * 4 + 2] - shade[i * 4] - shade[i * 4 + 1] - shade[i * 4 + 2];
                    isDark &= less >= -3;
                    if (less > 6) darker++;
                    if (away[i] > 30) isSoft &= !isNew(shade, empty, i);
                }
                Check(isClose && white > beside * 0.97, "çerçeve kendi çevresini izleyen bir çizgi oluyor: yanındaki " + beside + " pikselin " + white + " tanesi dolu");
                Check(isDark && isSoft && darker > 300, "gölge de öyle: " + darker + " piksel koyulaşıyor");

                // To a place beside the recording, over the whole picture, and to nowhere
                foreach (LayoutKind kind in new[] { LayoutKind.Split, LayoutKind.Camera, LayoutKind.Screen })
                {
                    Project a = Json.Copy(free), b = Json.Copy(card);
                    foreach (Project p in new[] { a, b }) p.Layouts.Add(new LayoutPart { Start = 3, End = 8, Layout = kind });
                    double most = 0, usual = 0;
                    byte[] beforeA = null, beforeB = null, first = null, last = null;
                    for (double t = 2; t < 4.5; t += 0.02)
                    {
                        byte[] nowA = draw(a, t), nowB = draw(b, t);
                        if (beforeA != null)
                        {
                            most = Math.Max(most, Apart(beforeA, nowA));
                            usual = Math.Max(usual, Apart(beforeB, nowB));
                        }
                        first = first ?? nowA;
                        beforeA = nowA;
                        beforeB = nowB;
                        last = nowA;
                    }
                    Check(Different(first, body, w, all) < 0.001 && Different(last, draw(b, 4.5), w, all) < 0.001, kind + ": önce kartsız, sonunda kartlı gibi");
                    Check(most < usual * 1.6 + 0.3, Say(kind + ": arada bir anda belirmiyor, iki kare arası en çok {0:0.0}, kartlıda {1:0.0}", most, usual));
                }
            }
        }

        /// <summary>The line around each of them, alone: as wide as it shall be everywhere, no frays at thin places, nothing around hairs</summary>
        static void CheckLine()
        {
            Console.WriteLine("Çizgi");
            const int w = 420, h = 440, line = 8;
            using (Gpu gpu = new Gpu())
            using (CharacterPainter painter = new CharacterPainter(gpu))
            using (Surface canvas = gpu.CreateCanvas(w, h))
                foreach (Figure f in All)
                {
                    Area place;
                    Surface drawn = painter.Draw(f, f.Looks[0], new CharacterPose(), new Area(30, 65, 390, 425), 0, w, h, out place, 0);
                    Constants c = new Constants();
                    c.SetCanvas(w, h);
                    c.Quad = new Float4(0, 0, w, h);
                    Func<Action, int[]> cover = draw =>
                    {
                        c.C = new Float4();
                        gpu.Begin(canvas.Target, w, h);
                        gpu.Draw("Solid", ref c, false);
                        draw();
                        gpu.End();
                        byte[] pixels = gpu.ReadPixels(canvas);
                        return Enumerable.Range(0, w * h).Select(i => (int)pixels[i * 4 + 3]).ToArray();
                    };
                    int[] whole = cover(() => CharacterPainter.DrawPicture(gpu, ref c, drawn, place)), body = cover(() => CharacterPainter.DrawPicture(gpu, ref c, painter.Outline, place));
                    c.Quad = new Float4(0, 0, w, h);
                    int[] ring = cover(() => CharacterPainter.DrawHalo(gpu, ref c, painter.Outline, place, w, h, line, new Float4(1, 1, 1, 1), 2, 0, 0));
                    // From where there is half of a point, and from where there is a fourth of one: tips end between them.
                    double[] away = Distances(body.Select(a => a >= 128).ToArray(), w, line + 3), least = Distances(body.Select(a => a >= 64).ToArray(), w, line + 3);
                    int inside = 0, holes = 0, outside = 0, frays = 0, hairs = 0;
                    for (int i = 0; i < w * h; i++)
                    {
                        if (whole[i] > body[i] + 40) hairs++;
                        if (body[i] > 250) continue;
                        if (away[i] < line - 1.2)
                        {
                            inside++;
                            if (ring[i] < 250) holes++;
                        }
                        if (least[i] > line + 1.7)
                        {
                            outside++;
                            if (ring[i] > 5) frays++;
                        }
                    }
                    bool isCat = f is CatFigure;
                    Check(inside > 3000 && outside > 3000 && holes == 0 && frays == 0 && (isCat ? hairs > 15 : hairs == 0), f.GetType().Name.Replace("Figure", "") + ": " + inside + " pikselde " + holes + " delik, dışarıda "
                        + frays + " saçak" + (isCat ? ", bıyıklar çizginin önünde (" + hairs + ")" : ""));
                }
        }

        /// <summary>How different two pictures are, on average (0 ... 255)</summary>
        static double Apart(byte[] a, byte[] b)
        {
            long sum = 0;
            for (int i = 0; i < a.Length; i++) sum += Math.Abs(a[i] - b[i]);
            return sum / (a.Length * 0.75);
        }

        /// <summary>The card without anybody</summary>
        static byte[] Card(Gpu gpu, Colouring colours, int width, int height, Area card, double radius)
        {
            return Draw(gpu, null, null, colours, new CharacterPose(), width, height, card, radius);
        }

        /// <summary>How much of a picture is different inside of an area, as a part of the whole picture</summary>
        static double Different(byte[] a, byte[] b, int width, Area area)
        {
            int count = 0, height = a.Length / 4 / width;
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    if (x + 0.5 < area.Left || x + 0.5 > area.Right || y + 0.5 < area.Top || y + 0.5 > area.Bottom) continue;
                    int i = (y * width + x) * 4;
                    if (Math.Abs(a[i] - b[i]) + Math.Abs(a[i + 1] - b[i + 1]) + Math.Abs(a[i + 2] - b[i + 2]) > 12) count++;
                }
            return count / (double)(width * height);
        }

        public static int Run()
        {
            // A look that somebody has saved on this computer must not get into the pictures.
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("KADRAJ_SETTINGS")))
                Environment.SetEnvironmentVariable("KADRAJ_SETTINGS", Path.Combine(Path.GetTempPath(), "kadraj-character-" + Guid.NewGuid().ToString("N"), "settings.json"));
            Stopwatch clock = Stopwatch.StartNew();
            CheckVoice();
            CheckStream();
            CheckPaws();
            CheckChoice();
            CheckRescue();
            CheckReady();
            CheckPictures();
            CheckCutOut();
            CheckLine();
            CheckOwn();
            Console.WriteLine(problems == 0 ? "TÜMÜ GEÇTİ" : problems + " SORUN");
            Console.WriteLine(Say("{0:0.0} sn", clock.Elapsed.TotalSeconds));
            return problems;
        }

        // ------------------------------------------------------------------ The voice

        static readonly string[] Sounds = { "-", "ae", "aa", "ao", "eh", "er", "ih", "uw", "ow", "aw", "oy", "ay", "h", "r", "l", "s z", "sh ch", "th", "f v", "d t n", "k g", "p b m" };

        /// <summary>Kadraj.exe --character-voice &lt;folder&gt; &lt;sound&gt; [mouths.tsv]: how well the mouth follows a voice.</summary>
        /// <param name="mouths">Which mouth belongs to which moment, as SAPI knows it for a voice that it has made: number, begin, length</param>
        public static int Listen(string folder, string sound, string mouths, double from)
        {
            Directory.CreateDirectory(folder);
            VoiceTrack track;
            double duration;
            Stopwatch clock = Stopwatch.StartNew();
            using (Media.AudioReader reader = Media.AudioReader.Open(sound)) duration = reader.Duration;
            track = VoiceTrack.Of(sound, duration, System.Threading.CancellationToken.None);
            Console.WriteLine("{0:0.0} sn ses {1} ms'de dinlendi", duration, clock.ElapsedMilliseconds);
            Console.WriteLine(new VoiceScale(track.Steps));
            clock.Restart();
            CharacterMotion motion = new RecordedMotion(track, new RecordingEvents(), false, duration);
            Console.WriteLine("hareket {0} ms'de", clock.ElapsedMilliseconds);

            // For somebody who only has a picture with an open and one with a closed mouth
            List<double> flaps = new List<double>();
            for (int i = 1; i < duration * CharacterMind.Rate; i++)
                if (motion.At((double)i / CharacterMind.Rate).Pose.Speaks > 0.5 != motion.At((i - 1.0) / CharacterMind.Rate).Pose.Speaks > 0.5) flaps.Add((double)i / CharacterMind.Rate);
            double[] opened = Enumerable.Range(0, flaps.Count / 2).Select(i => flaps[2 * i + 1] - flaps[2 * i]).ToArray();
            double[] closed = Enumerable.Range(0, Math.Max(0, (flaps.Count - 1) / 2)).Select(i => flaps[2 * i + 2] - flaps[2 * i + 1]).Where(c => c < 0.5).ToArray();
            if (opened.Length > 0 && closed.Length > 0)
                Console.WriteLine("resimle ağız: {0} kez açıldı, konuşurken saniyede {1:0.0}; açık {2:0} ms (en az {3:0}, en çok {4:0}), arada kapalı {5:0} ms (en az {6:0})", opened.Length,
                    opened.Length / (opened.Sum() + closed.Sum()), 1000 * opened.Average(), 1000 * opened.Min(), 1000 * opened.Max(), 1000 * closed.Average(), 1000 * closed.Min());

            List<double[]> known = new List<double[]>();
            if (mouths != null)
                foreach (string line in File.ReadAllLines(mouths))
                    known.Add(Array.ConvertAll(line.Split('\t'), x => double.Parse(x, System.Globalization.CultureInfo.InvariantCulture)));
            foreach (var group in known.Where(k => k[2] >= 0.03).GroupBy(k => (int)k[0]).OrderBy(g => g.Key))
            {
                CharacterPose[] seen = group.Select(k => motion.At(k[1] + k[2] / 2 - 2.0 / 60).Pose).ToArray();
                double[] least = group.Select(k => Enumerable.Range(0, 9).Min(i => motion.At(k[1] + k[2] * i / 8 - 2.0 / 60).Pose.Open)).ToArray();
                Console.WriteLine("  {0,-6} {1,3} kez   açık {2:0.00} (en az {3:0.00})   geniş {4,5:0.00}   diş {5:0.00}", Sounds[group.Key], seen.Length,
                    seen.Average(p => p.Open), least.Average(), seen.Average(p => p.Wide), seen.Average(p => p.Teeth));
            }

            using (Gpu gpu = new Gpu())
            using (CharacterPainter painter = new CharacterPainter(gpu))
            {
                const int cw = 170, ch = 196, columns = 12, rows = 6;
                byte[] sheet = new byte[columns * cw * rows * ch * 4];
                for (int i = 0; i < columns * rows; i++)
                {
                    double at = from + i / 12.0;
                    CharacterPose pose = motion.At(at - 2.0 / 60).Pose;
                    byte[] one = Draw(gpu, painter, All[0], All[0].Looks[0], pose, cw, ch, new Area(6, 36, 164, 190), 24);
                    // How loud it is there, as a bar at the left; how it should be as a bar at the right: closed, open, teeth
                    int step = (int)(at * 60);
                    double level = step < track.Steps.Length ? Maths.Clamp((track.Steps[step].Level + 60) / 50, 0, 1) : 0;
                    Bar(one, cw, ch, 0, level, 60, 200, 90);
                    double[] now = known.LastOrDefault(k => k[1] <= at);
                    if (now != null && at < now[1] + now[2])
                    {
                        int sound_ = (int)now[0];
                        bool isOpen = sound_ >= 1 && sound_ <= 4 || sound_ >= 8 && sound_ <= 11, isHiss = sound_ == 15 || sound_ == 16 || sound_ == 18, isShut = sound_ == 21;
                        Bar(one, cw, ch, cw - 5, 1, (byte)(isHiss ? 255 : 40), (byte)(isOpen ? 200 : 40), (byte)(isShut ? 255 : 40));
                    }
                    Paste(sheet, columns * cw, one, cw, ch, i % columns * cw, i / columns * ch);
                }
                Save(sheet, columns * cw, rows * ch, Path.Combine(folder, "konusma.png"));
            }
            return 0;
        }

        static void Bar(byte[] pixels, int width, int height, int x, double level, byte blue, byte green, byte red)
        {
            for (int y = (int)(height * (1 - level)); y < height; y++)
                for (int i = x; i < x + 5; i++)
                {
                    int at = (y * width + i) * 4;
                    pixels[at] = blue;
                    pixels[at + 1] = green;
                    pixels[at + 2] = red;
                }
        }

        static void Paste(byte[] sheet, int sheetWidth, byte[] pixels, int width, int height, int x, int y)
        {
            for (int row = 0; row < height; row++) Buffer.BlockCopy(pixels, row * width * 4, sheet, ((y + row) * sheetWidth + x) * 4, width * 4);
        }

        static void Save(byte[] pixels, int width, int height, string path)
        {
            Pictures.Save(Pictures.FromPixels(pixels, width, height), path);
        }
    }
}
