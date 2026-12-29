using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kadraj.Capture;
using Kadraj.Live;
using Kadraj.Models;
using Kadraj.Rendering;
using Kadraj.Shield;

namespace Kadraj.App
{
    /// <summary>
    /// --live-replay: a whole stream to nobody whose screen gets brighter from second to second, so that every picture says from
    /// when it is. Nothing is seen or heard of it.
    /// </summary>
    static class LiveReplayTest
    {
        const int Width = 640, Height = 360, Across = 128, Down = 72;
        /// <summary>A stream to nobody is given up after 20 seconds.</summary>
        const double Lasts = 17.5, Pressed = 5, Stopped = 8;
        static int problems;

        struct Sent { public double Time; public int Level; }

        static bool Check(bool ok, string text)
        {
            Console.WriteLine((ok ? "  tamam: " : "  HATA: ") + text);
            if (!ok) problems++;
            return ok;
        }

        static string Say(double number) { return number.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture); }

        /// <param name="folder">Gets a picture of the replay; null: none</param>
        public static int Run(string folder)
        {
            problems = 0;
            Stream(0, false, folder);
            Stream(1, false, null);
            Stream(1, true, null);
            Console.WriteLine(problems == 0 ? "TÜMÜ GEÇTİ" : problems + " SORUN");
            return problems == 0 ? 0 : 1;
        }

        /// <summary>How bright the screen is at a second: 40 ... 220</summary>
        static double LevelAt(double t) { return 40 + 180 * t / Lasts; }

        static Surface Grey(Gpu gpu, double t)
        {
            byte level = (byte)Math.Round(LevelAt(t));
            byte[] all = new byte[Across * Down * 4];
            for (int i = 0; i < all.Length; i++) all[i] = i % 4 == 3 ? (byte)255 : level;
            return gpu.CreatePicture(all, Across, Down);
        }

        /// <param name="pauses">Something comes up while the replay runs, and nobody shall see any of it.</param>
        static void Stream(double delay, bool pauses, string folder)
        {
            Console.WriteLine("Yayın, " + delay + " saniye geriden" + (pauses ? ", tekrar sürerken duraklatılıyor" : ""));
            Project look = Project.New("Deneme", 1, new ScreenSource { PixelWidth = Across, PixelHeight = Down, Scale = 1 }, null);
            using (Gpu gpu = new Gpu())
            {
                RecordingClock clock = new RecordingClock();
                LiveTarget target = LiveTarget.Nobody;
                target.Settings.Width = Width;
                target.Settings.Height = Height;
                target.Settings.Delay = delay;
                Surface[] screens = Enumerable.Range(0, (int)(Lasts * 10)).Select(i => Grey(gpu, i / 10.0)).ToArray();
                Surface screen = screens[0];
                List<Sent> sent = new List<Sent>();
                List<KeyValuePair<long, float[]>> sound = new List<KeyValuePair<long, float[]>>();
                byte[] shot = null;
                // Getting ready takes a while the first time.
                long began = long.MaxValue / 2;
                using (LiveSession live = new LiveSession(gpu, () => screen, Across, Down, null, null, clock, look, target.Settings, target.All))
                {
                    began = RecordingClock.Now;
                    clock.Start(began);
                    live.Drawn = delegate(Surface canvas, long now, long moment)
                    {
                        byte[] pixels = gpu.ReadPixels(canvas);
                        double t = (moment - began) / (double)RecordingClock.Second;
                        lock (sent) sent.Add(new Sent { Time = t, Level = pixels[(Height / 2 * Width + Width / 2) * 4] });
                        if (shot == null && t > Pressed + 3) shot = pixels;
                    };
                    live.Mixed = (samples, frames, first) => { lock (sound) sound.Add(new KeyValuePair<long, float[]>(first, samples.Take(frames * 2).ToArray())); };
                    float[] tone = new float[960], voice = new float[480];
                    int step = 0;
                    double latest = 0;
                    bool early = live.PressReplay(), isShown = false, tooSoon = true;
                    for (long said = 0; said < 48000 * Lasts; said += 480)
                    {
                        double t = said / 48000.0;
                        while ((RecordingClock.Now - began) / (double)RecordingClock.Second < t) Thread.Sleep(2);
                        latest = Math.Max(latest, (RecordingClock.Now - began) / (double)RecordingClock.Second - t);
                        for (int i = 0; i < 480; i++)
                        {
                            tone[2 * i] = tone[2 * i + 1] = (float)(0.2 * Math.Sin(2 * Math.PI * 1000 * (said + i) / 48000));
                            voice[i] = (float)(0.2 * Math.Sin(2 * Math.PI * 3000 * (said + i) / 48000));
                        }
                        long position = clock.Position(began + said * 625 / 3);
                        live.Mixer.Computer(tone, 480, 2, position);
                        live.Mixer.Microphone(voice, 480, 1, position);
                        screen = screens[said / 4800];
                        if (step == 0 && t >= Pressed) { isShown = live.PressReplay(); step++; }
                        if (pauses && step == 1 && t >= Stopped + delay) { clock.Pause(RecordingClock.Now); step++; }
                        if (pauses && step == 2 && t >= Stopped + delay + 1) { clock.Resume(RecordingClock.Now); step++; }
                        if (pauses && step == 3 && t >= Stopped + delay + 1.3) { tooSoon = live.PressReplay(); step++; }
                    }
                    Console.WriteLine("  bu denemenin en geç kaldığı an: " + Say(latest) + " s");
                    Check(!early && isShown, "başta gösterecek bir şey yok, sonra var");
                    Console.WriteLine("  hazır olana kadar (yazı, dosya, açılış, ilk resim): " + string.Join(", ", live.Replay.Took.Select(x => x.ToString("0"))) + " ms");
                    if (pauses) Check(!tooSoon, "duraklatmanın hemen ardından eskisi gösterilmiyor");
                }
                foreach (Surface s in screens) s.Dispose();
                if (pauses) LookAtPause(sent, delay);
                else Look(sent, sound);
                if (folder == null || shot == null) return;
                Directory.CreateDirectory(folder);
                PngBitmapEncoder png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(BitmapSource.Create(Width, Height, 96, 96, PixelFormats.Bgr32, null, shot, Width * 4)));
                using (FileStream f = File.Create(Path.Combine(folder, "tekrar.png"))) png.Save(f);
            }
        }

        /// <summary>From when a picture is, by how bright it is</summary>
        static double From(Sent s) { return (s.Level - 40) * Lasts / 180; }

        /// <summary>A computer that stops for a moment sends one old picture; that is no replay.</summary>
        static bool IsLive(List<Sent> all, string what)
        {
            List<Sent> far = all.Where(s => Math.Abs(From(s) - s.Time) >= 0.6).ToList();
            return Check(all.Count > 10 && far.Count <= all.Count / 20, what + " (" + all.Count + " resim, " + far.Count + " tanesi gecikti" + string.Concat(far.Take(6).Select(s => " " + Say(s.Time) + ":" + Say(From(s)))) + ")");
        }

        static void LookAtPause(List<Sent> sent, double delay)
        {
            Func<double, double, List<Sent>> between = (a, b) => sent.Where(s => s.Time > a && s.Time < b).ToList();
            // What is sent while the user pauses is a card, and after it there is only what happens now.
            List<Sent> cards = between(Stopped + 0.1, Stopped + delay + 0.9);
            Check(between(Stopped - 1, Stopped - 0.1).All(s => s.Time - From(s) > 1) && cards.Count > 5 && cards.All(s => s.Level < 40 || s.Level > 250), "duraklatınca tekrar da hemen bitiyor");
            List<Sent> after = between(Stopped + delay + 1.2, Lasts - delay - 0.2);
            // Of what was there before, not one picture.
            Check(after.All(s => From(s) > Stopped), "devam edince eskiden hiçbir şey yok");
            IsLive(after, "devam edince canlı");
        }

        static void Look(List<Sent> sent, List<KeyValuePair<long, float[]>> sound)
        {
            Func<Sent, double> from = From;
            Func<double, double, List<Sent>> between = (a, b) => sent.Where(s => s.Time > a && s.Time < b).ToList();
            IsLive(between(1, Pressed), "önce canlı");
            List<Sent> back = between(Pressed, Lasts).Where(s => s.Time - from(s) > 1).ToList();
            if (back.Count == 0)
            {
                Check(false, "tekrar hiç görünmedi");
                return;
            }
            double begins = back[0].Time, ends = back[back.Count - 1].Time;
            Check(begins - Pressed > 0.15 && begins - Pressed < 3, "tekrar tuştan " + Say(begins - Pressed) + " s sonra başlıyor");
            Check(Math.Abs(ends - begins - 8) < 0.7, "tekrar " + Say(ends - begins) + " s sürüyor");
            List<Sent> middle = between(begins + 0.5, begins + 7);
            Sent a0 = middle[0], a1 = middle[middle.Count - 1];
            double pace = (from(a1) - from(a0)) / (a1.Time - a0.Time);
            Check(Math.Abs(pace - 0.5) < 0.05, "yarı hızda: " + Say(pace));
            double starts = from(a0) - (a0.Time - begins) / 2;
            Check(Math.Abs(starts - (Pressed + 0.2 - 4)) < 0.4, "tuştan önceki dört saniye: " + Say(starts) + ". saniyeden başlıyor");
            Check(middle.Zip(middle.Skip(1), (x, y) => y.Level - x.Level).All(d => d >= -1), "hiç geri sıçramıyor (" + middle.Count + " resim)");
            IsLive(between(ends + 0.6, Lasts), "sonra yine canlı");

            float[] whole = new float[sound.Max(p => p.Key * 2 + p.Value.Length)];
            foreach (KeyValuePair<long, float[]> p in sound) p.Value.CopyTo(whole, p.Key * 2);
            Func<double, double, double, double> strength = delegate(double x, double y, double pitch)
            {
                // In pieces: a computer that stops for a moment shifts the tone, and both halves would cancel each other out. So
                // would those of a tone that is a little higher or lower while it finds its place again, hence fiftieths.
                List<double> parts = new List<double>();
                for (double a = x; a + 0.24 <= y + 0.001; a += 0.24)
                    parts.Add(Enumerable.Range(0, 12).Average(i => MediaTest.Strength(whole.Skip(((int)(a * 48000) + i * 960) * 2).Take(1920).ToArray(), pitch)));
                parts.Sort();
                return parts[parts.Count / 2];
            };
            Func<double, double, string> hear = (x, y) => "1000 Hz " + Say(strength(x, y, 1000)) + ", 500 Hz " + Say(strength(x, y, 500)) + ", ses 3000 Hz " + Say(strength(x, y, 3000));
            Console.WriteLine("  canlı: " + hear(2, 4) + "; tekrarda: " + hear(begins + 1, begins + 7) + "; sonra: " + hear(ends + 0.6, ends + 1.6));
            double loud = strength(2, 4, 1000);
            Check(loud > 0.1 && strength(2, 4, 500) < 0.02 * loud, "canlıda bilgisayarın sesi olduğu gibi");
            Check(strength(begins + 1, begins + 7, 500) > 0.8 * loud && strength(begins + 1, begins + 7, 1000) < 0.05 * loud, "tekrarda bir oktav kalın");
            Check(strength(begins + 1, begins + 7, 3000) > 0.9 * strength(2, 4, 3000), "mikrofon hep canlı");
            Check(strength(ends + 0.6, ends + 1.6, 1000) > 0.9 * loud && strength(ends + 0.6, ends + 1.6, 500) < 0.05 * loud, "sonra yine canlı ses");
        }
    }
}
