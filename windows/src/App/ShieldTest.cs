using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;
using Kadraj.Capture;
using Kadraj.Interop;
using Kadraj.Library;
using Kadraj.Live;
using Kadraj.Media;
using Kadraj.Models;
using Kadraj.Recorder;
using Kadraj.Rendering;
using Kadraj.Shield;

namespace Kadraj.App
{
    /// <summary>
    /// --shield-test: whether a stream shows only what it may. Everything in it is made up; no display, no camera and no
    /// microphone is looked at, and nothing leaves this computer.
    /// </summary>
    static partial class ShieldTest
    {
        static int problems;

        /// <param name="pictures">A folder for some of what the viewers of "texts" see; may be null</param>
        public static int Run(string part, string pictures = null)
        {
            Stopwatch watch = Stopwatch.StartNew();
            if (part == null || part == "rules") CheckRules();
            if (part == null || part == "reading") CheckReading();
            if (part == null || part == "windows") CheckWindows();
            if (part == null || part == "moments") CheckMoments();
            if (part == null || part == "moments") CheckBlind();
            if (part == null || part == "moments") CheckGame();
            if (part == null || part == "cover") CheckCover();
            if (part == null || part == "delay") CheckDelay();
            if (part == null || part == "stream") CheckStream();
            if (part == null || part == "texts") CheckTexts(pictures);
            if (part == null || part == "texts" || part == "leaving") CheckLeaving();
            if (part == null || part == "scroll") CheckScrolling();
            if (part == null || part == "notes") CheckNotes();
            if (part == null || part == "recording")
            {
                CheckRecording();
                CheckRecording(true);
                CheckClip();
            }
            if (part == null || part == "film") CheckFilm(pictures);
            if (part == "time") TimeCover();
            if (part == "time" || part == "texttime") TimeTexts();
            Console.WriteLine((problems == 0 ? "TÜMÜ GEÇTİ" : problems + " SORUN") + ", " + watch.ElapsedMilliseconds / 1000 + " s");
            return problems;
        }

        static bool Check(bool ok, string what)
        {
            if (!ok) problems++;
            Console.WriteLine((ok ? "  tamam: " : "  HATA: ") + what);
            return ok;
        }

        static string Say(string text, params object[] values)
        {
            return string.Format(CultureInfo.InvariantCulture, text, values);
        }

        // ------------------------------------------------------------------ A stream that is a moment behind

        /// <summary>One picture as it was sent.</summary>
        struct Sent
        {
            /// <summary>Seconds: its time in the stream, and since the recording began: when it was sent, and what it shows (-1: no picture of the screen).</summary>
            public double InStream, At, Shows;
            /// <summary>So many of its points have the colour of what nobody may see.</summary>
            public int Secrets;
        }

        /// <summary>What there is on the made-up screen besides the time, and who may be seen.</summary>
        sealed class Desk
        {
            public ShieldRules Rules;
            /// <summary>The windows at a second, the top one first</summary>
            public Func<double, List<SeenWindow>> Windows;
            /// <summary>Paints more into the picture of a second.</summary>
            public Action<byte[], double> Paints;
            /// <summary>What the user does at a second</summary>
            public Action<double> Acts;
        }

        /// <summary>A made-up recording whose screen tells the time in stripes, with two short tones, streamed to nobody.</summary>
        sealed class Broadcast
        {
            public const int Width = 768, Height = 432, Stripes = 12;
            public const double Tone = 1.5, Secret = 2.6, Pause = 3, Resume = 3.5;
            public readonly List<Sent> Pictures = new List<Sent>();
            public readonly List<float> Sound = new List<float>();
            public int Skipped;
            /// <summary>The recording began so much after the stream (seconds), and the stream is so much behind.</summary>
            public double Began;
            /// <summary>When it really paused and went on: a slow computer does so later than it should.</summary>
            public double Paused, Resumed;
            readonly double delay;
            readonly Stopwatch time = new Stopwatch();
            readonly RecordingClock clock = new RecordingClock();
            Surface current;

            public Broadcast(double delay, double seconds, bool pauses, Desk desk = null)
            {
                this.delay = delay;
                Project look = RecordingRebuilder.MakeProject(Guid.NewGuid(), Timestamp.Now, 1, new ScreenSource { PixelWidth = Width, PixelHeight = Height, Scale = 1 }, null, new RecordingEvents());
                look.Style.Padding = look.Style.CornerRadius = look.Style.ShadowOpacity = 0;
                LiveSettings settings = new LiveSettings { Width = Width, Height = Height, VideoBitRate = 2e6, Delay = delay };
                using (Gpu gpu = new Gpu())
                {
                    IntPtr staging = gpu.CreateStaging(Width, Height);
                    byte[] pixels = new byte[Width * Height * 4];
                    Paint(pixels, 0);
                    current = gpu.CreatePicture(pixels, Width, Height);
                    StreamShield shield = desk == null ? null : new StreamShield(gpu, () => new RectI(0, 0, Width, Height), () => Area.Unit, desk.Rules, () => desk.Windows(time.Elapsed.TotalSeconds));
                    // Nobody is at home at this address. The pictures are made nevertheless.
                    using (LiveSession live = new LiveSession(gpu, () => current, Width, Height, null, null, clock, look, settings, LiveTarget.Nobody.All, shield))
                    {
                        live.Drawn = delegate(Surface canvas, long inStream, long moment)
                        {
                            double at = time.Elapsed.TotalSeconds;
                            byte[] sent = gpu.ReadPixels(canvas, staging);
                            Pictures.Add(new Sent { InStream = inStream / (double)RecordingClock.Second, At = at, Shows = Read(sent), Secrets = desk == null ? 0 : Secrets(sent) });
                        };
                        live.Mixed = delegate(float[] samples, int frames, long first)
                        {
                            while (Sound.Count < first) Sound.Add(0);
                            for (int i = 0; i < frames; i++) Sound.Add(samples[2 * i]);
                        };
                        clock.Start(RecordingClock.Now);
                        time.Start();
                        // The sound comes on a thread of its own, as in a recording: whoever waits for the graphics card does not hold it up.
                        Thread player = new Thread(delegate() { Play(live, seconds); }) { IsBackground = true };
                        player.Start();
                        int shown = 0;
                        while (time.Elapsed.TotalSeconds < seconds)
                        {
                            double now = time.Elapsed.TotalSeconds;
                            if (pauses && Paused == 0 && now >= Pause)
                            {
                                clock.Pause(RecordingClock.Now);
                                Paused = time.Elapsed.TotalSeconds;
                            }
                            if (clock.IsPaused && now >= Paused + Resume - Pause)
                            {
                                clock.Resume(RecordingClock.Now);
                                Resumed = time.Elapsed.TotalSeconds;
                            }
                            if ((int)(now * 100) != shown)
                            {
                                shown = (int)(now * 100);
                                Paint(pixels, shown);
                                if (desk != null) desk.Acts(now);
                                if (desk != null) desk.Paints(pixels, now);
                                Surface next = gpu.CreatePicture(pixels, Width, Height);
                                lock (gpu.Sync)
                                {
                                    current.Dispose();
                                    current = next;
                                }
                            }
                            Thread.Sleep(4);
                        }
                        player.Join();
                        Skipped = live.Skipped;
                    }
                    // From many pictures: the one or other is sent late. Only now does nobody add to them any more.
                    List<double> all = Pictures.Select(s => s.InStream - (s.At - delay)).OrderBy(s => s).ToList();
                    Began = all.Count == 0 ? 0 : all[all.Count / 2];
                    current.Dispose();
                    System.Runtime.InteropServices.Marshal.Release(staging);
                }
            }

            void Play(LiveSession live, double seconds)
            {
                float[] piece = new float[480];
                for (long played = 0; time.Elapsed.TotalSeconds < seconds; Thread.Sleep(4))
                    for (; played + piece.Length <= time.Elapsed.TotalSeconds * AudioEncoder.Rate; played += piece.Length)
                    {
                        for (int i = 0; i < piece.Length; i++)
                        {
                            double t = (played + i) / (double)AudioEncoder.Rate;
                            piece[i] = t >= Tone && t < Tone + 0.1 || t >= Secret && t < Secret + 0.1 ? (float)(0.5 * Math.Sin(2 * Math.PI * 1000 * t)) : 0;
                        }
                        if (!clock.IsPaused) live.Mixer.Computer(piece, piece.Length, 1, 0);
                    }
            }

            /// <summary>Stripes: one that is always white, ten for the bits of the number, one that makes the white ones even.</summary>
            static void Paint(byte[] pixels, int number)
            {
                bool[] white = new bool[Stripes];
                white[0] = true;
                for (int i = 0; i < 10; i++) white[i + 1] = (number >> i & 1) != 0;
                white[Stripes - 1] = white.Count(w => w) % 2 != 0;
                for (int at = 0, x = 0; at < pixels.Length; at += 4, x = (x + 1) % Width)
                {
                    pixels[at] = pixels[at + 1] = pixels[at + 2] = (byte)(white[x * Stripes / Width] ? 255 : 0);
                    pixels[at + 3] = 255;
                }
            }

            /// <summary>The time that a picture shows, seconds; -1: that is no picture of the screen.</summary>
            static double Read(byte[] pixels)
            {
                int number = 0, whites = 0;
                for (int i = 0; i < Stripes; i++)
                {
                    int value = pixels[(Height / 2 * Width + (2 * i + 1) * Width / Stripes / 2) * 4 + 1];
                    if (value > 60 && value < 200) return -1;
                    if (value < 128) continue;
                    whites++;
                    if (i > 0 && i < Stripes - 1) number |= 1 << (i - 1);
                    if (i == 0) number |= 1 << 20;
                }
                return number >> 20 == 1 && whites % 2 == 0 ? (number & 1023) / 100.0 : -1;
            }

            /// <summary>Mixes a colour that nothing else on this screen has into a part of the picture.</summary>
            public static void Mark(byte[] pixels, RectI place, double strength)
            {
                for (int y = place.Top; y < place.Bottom; y++)
                    for (int x = place.Left; x < place.Right; x++)
                    {
                        int i = (y * Width + x) * 4;
                        pixels[i] += (byte)((255 - pixels[i]) * strength);
                        pixels[i + 1] -= (byte)(pixels[i + 1] * strength);
                        pixels[i + 2] += (byte)((255 - pixels[i + 2]) * strength);
                    }
            }

            static int Secrets(byte[] pixels)
            {
                int count = 0;
                for (int i = 0; i < pixels.Length; i += 4) if ((pixels[i] + pixels[i + 2]) / 2 - pixels[i + 1] > 24) count++;
                return count;
            }

            /// <summary>Where a sound begins after silence, seconds of the recording.</summary>
            public List<double> Beginnings()
            {
                List<double> all = new List<double>();
                int last = int.MinValue / 2;
                for (int i = 0; i < Sound.Count; i++)
                {
                    if (Math.Abs(Sound[i]) < 0.05) continue;
                    if (i - last > AudioEncoder.Rate / 20) all.Add(i / (double)AudioEncoder.Rate - Began);
                    last = i;
                }
                return all;
            }
        }

        /// <summary>
        /// A computer that is busy with something else paints a picture late now and then, and that is no fault of the stream: one
        /// in twenty may be a little later than the others. Too early is never allowed, that would show what nobody may see yet.
        /// </summary>
        static bool IsInTime(List<double> late, double least, double most)
        {
            return late.Count > 0 && late.All(l => l > least && l < most + 0.15) && late.Count(l => l >= most) <= late.Count / 20;
        }

        static void CheckDelay()
        {
            Console.WriteLine("Yayın bir an geriden");
            Broadcast now = new Broadcast(0, 2.2, false);
            List<Sent> pictures = now.Pictures.Where(p => p.At > 0.5 && p.Shows >= 0).ToList();
            Check(pictures.Count > 30 && IsInTime(pictures.Select(p => p.At - p.Shows).ToList(), -0.05, 0.12), Say("gecikmesiz: {0} resim, ekrandan en çok {1:0} ms geride", pictures.Count, 1000 * Longest(pictures.Select(p => p.At - p.Shows))));
            List<double> tones = now.Beginnings();
            Check(tones.Count == 1 && Math.Abs(tones[0] - Broadcast.Tone) < 0.03, "ses kendi yerinde: " + string.Join(", ", tones.Select(t => Say("{0:0.000}", t))));

            const double delay = 1;
            Broadcast late = new Broadcast(delay, 6, true);
            pictures = late.Pictures.Where(p => p.Shows >= 0).ToList();
            List<double> ages = pictures.Select(p => p.At - p.Shows).ToList();
            Check(pictures.Count > 60 && IsInTime(ages, delay - 0.05, delay + 0.12), Say("{0:0} s geriden: {1} resim, hepsi {2:0}-{3:0} ms önceki ekran", delay, pictures.Count, 1000 * ages.Min(), 1000 * ages.Max()));
            Check(late.Pictures.Count > 0 && late.Pictures[0].InStream < 0.1 && late.Pictures[0].At > delay - 0.05, "ilk resim o kadar sonra, yayının başında");
            // What is on the screen when it goes on may have been painted a moment before.
            List<Sent> waited = pictures.Where(p => p.Shows >= late.Paused - delay + 0.06 && p.Shows < late.Resumed - 0.15).ToList();
            Check(late.Resumed > late.Paused && waited.Count == 0, "duraklatırken bekleyenler hiç gönderilmedi" + (waited.Count == 0 ? "" : Say(": {0} resim, ilki {1:0.00} s, {2:0.00} s'de gönderildi (ara {3:0.00}-{4:0.00})", waited.Count, waited[0].Shows, waited[0].At, late.Paused, late.Resumed)));
            List<Sent> cards = late.Pictures.Where(p => p.At > late.Paused + 0.1 && p.At < late.Resumed + delay - 0.1).ToList();
            Check(cards.Count > 20 && cards.All(p => p.Shows < 0), "o sırada ve devam ederken bekleyen resimler gelene kadar kart");
            Check(pictures.Any(p => p.At < late.Resumed + delay + 0.25 && p.At > late.Resumed), "sonra yine ekran");
            tones = late.Beginnings();
            Check(tones.Count == 1 && Math.Abs(tones[0] - Broadcast.Tone) < 0.03, "ses de geriden, duraklatmadan hemen önceki ses yok: " + string.Join(", ", tones.Select(t => Say("{0:0.000}", t))));
            List<double> off = pictures.Select(p => p.InStream - late.Began - p.Shows).ToList();
            Check(IsInTime(off, -0.02, 0.12), Say("ses ile resim birbirine uyuyor: resimler {0:0} ile {1:0} ms arası geride", 1000 * off.Min(), 1000 * off.Max()));
            Check(late.Skipped == 0, "atlanan resim yok: " + late.Skipped);
        }

        // ------------------------------------------------------------------ A whole stream with a shield

        static void CheckStream()
        {
            Console.WriteLine("Kalkanlı yayın");
            const double opens = 1.2, closes = 1.7, fades = 0.2, leaves = 2.3, returns = 2.7, allowed = 3.3, again = 3.5, delay = StreamShield.Behind;
            RectI display = new RectI(0, 0, Broadcast.Width, Broadcast.Height), news = new RectI(400, 280, 740, 420);
            ShieldRules rules = new ShieldRules(new[] { "game" });
            Broadcast stream = new Broadcast(0, 5.2, false, new Desk
            {
                Rules = rules,
                Windows = delegate(double t)
                {
                    List<SeenWindow> all = new List<SeenWindow>();
                    if (t >= opens && t < closes || t >= again) all.Add(new SeenWindow { Place = news, Program = "news" });
                    if (t < leaves || t >= returns) all.Add(new SeenWindow { Place = display, Program = "game" });
                    all.Add(new SeenWindow { Place = display, Program = "desktop" });
                    return all;
                },
                Paints = delegate(byte[] pixels, double t)
                {
                    // It is in the picture as soon as it opens, and still a while after it has closed.
                    if (t >= opens && t < closes || t >= again) Broadcast.Mark(pixels, news, 1);
                    else if (t >= closes && t < closes + fades) Broadcast.Mark(pixels, news, 0.5);
                    if (t >= leaves && t < returns) Broadcast.Mark(pixels, display, 0.9);
                },
                Acts = delegate(double t) { if (t >= allowed) rules.Set("news", true); }
            });
            // What the screen showed when a picture was taken
            List<Sent> before = stream.Pictures.Where(p => p.At - delay < again).ToList();
            Check(before.Count > 80 && before.All(p => p.Secrets == 0), Say("{0} resmin hiçbirinde ne bildirimden ne masaüstünden tek nokta var (en çok {1})", before.Count, before.Select(p => p.Secrets).DefaultIfEmpty(0).Max()));
            List<Sent> beside = stream.Pictures.Where(p => p.At - delay > opens + 0.05 && p.At - delay < closes - 0.05).ToList();
            Check(beside.Count > 8 && beside.All(p => p.Shows >= 0 && p.At - p.Shows < delay + 0.12), Say("o sırada oyunun kalanı görünmeye devam ediyor ({0} resim)", beside.Count));
            List<Sent> away = stream.Pictures.Where(p => p.At - delay > leaves + 0.05 && p.At - delay < returns - 0.05).ToList();
            Check(away.Count > 6 && away.All(p => p.Shows < 0), Say("oyundan çıkınca kart geliyor ({0} resim)", away.Count));
            Check(stream.Pictures.Any(p => p.At - delay > returns && p.At - delay < again && p.Shows >= returns), "oyuna dönünce ekran da geliyor");
            List<Sent> after = stream.Pictures.Where(p => p.At - delay > again + 0.1).ToList();
            Check(after.Count > 8 && after.All(p => p.Secrets > 30000), Say("izin verilince o pencere de görünüyor ({0} resim)", after.Count));
            Check(stream.Skipped == 0, "atlanan resim yok: " + stream.Skipped);

            LiveZooms zooms = new LiveZooms(new ZoomSettings(), delay);
            RecordingEvents clicks = new RecordingEvents();
            clicks.Clicks.Add(new ClickEvent { T = 1, X = 0.8, Y = 0.8 });
            zooms.Follow(clicks, 0, c => c.X > 0.5);
            Check(zooms.Count == 0, "kapalı yerdeki tık yakınlaştırmıyor");
        }

        static double Longest(IEnumerable<double> values)
        {
            return values.DefaultIfEmpty(0).Max();
        }
    }
}
