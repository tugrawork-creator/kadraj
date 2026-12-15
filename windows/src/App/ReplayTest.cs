using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Kadraj.Capture;
using Kadraj.Media;
using Kadraj.Rendering;

namespace Kadraj.App
{
    /// <summary>
    /// --replay-test: feeds numbered pictures and a known noise into memory, as a running recording does, makes movies of
    /// the last seconds in between, and looks whether every picture and every sample is where it was. Nothing is seen
    /// or heard of it.
    /// </summary>
    sealed class ReplayTest
    {
        const long Second = RecordingClock.Second;
        const int Rate = AudioEncoder.Rate;

        readonly string folder;
        readonly Gpu gpu;
        int problems;

        ReplayTest(string folder, Gpu gpu)
        {
            this.folder = folder;
            this.gpu = gpu;
        }

        public static int Run(string folder)
        {
            Directory.CreateDirectory(folder);
            using (Gpu gpu = new Gpu())
            {
                Console.WriteLine(gpu.Name + (gpu.IsSoftware ? " (yazılım)" : ""));
                ReplayTest t = new ReplayTest(folder, gpu);
                t.Memory();
                t.Clips();
                t.Scarce();
                Console.WriteLine(t.problems == 0 ? "TÜMÜ GEÇTİ" : t.problems + " SORUN");
                return t.problems == 0 ? 0 : 1;
            }
        }

        void Check(bool fine, string what)
        {
            if (!fine) problems++;
            Console.WriteLine((fine ? "  tamam  " : "  HATA   ") + what);
        }

        // ------------------------------------------------------------------ The memory alone

        /// <summary>Compares the backlog with a plain list, while others are reading from it.</summary>
        void Memory()
        {
            Console.WriteLine("Bellek");
            Random random = new Random(11);
            foreach (long most in new[] { 1L << 40, 60000L })
            {
                const int length = 500, size = 4096;
                Backlog log = new Backlog(length, most, size);
                List<KeyValuePair<long, byte[]>> all = new List<KeyValuePair<long, byte[]>>();
                List<bool> keys = new List<bool>();
                List<KeyValuePair<List<Backlog.Piece>, int>> held = new List<KeyValuePair<List<Backlog.Piece>, int>>();
                int wrong = 0, early = 0, large = 0;
                long time = 0;
                for (int n = 0; n < 20000; n++)
                {
                    time += random.Next(1, 4);
                    // Now and then one that is larger than a block.
                    byte[] data = new byte[random.Next(200) == 0 ? random.Next(5000, 9000) : random.Next(1, 900)];
                    random.NextBytes(data);
                    bool key = n == 5 || n > 5 && random.Next(20) == 0;
                    all.Add(new KeyValuePair<long, byte[]>(time, data));
                    keys.Add(key);
                    log.Add(data, time, key);
                    if (n % 7 != 0) continue;

                    List<Backlog.Piece> now = log.Take(0, long.MaxValue);
                    if (n >= 5)
                    {
                        // Complete, beginning with a key piece, and no shorter than wanted.
                        int first = now.Count > 0 ? all.Count - now.Count : -1;
                        if (first < 0 ? most > 1L << 30 : !keys[first] || !Same(now, all, first)) wrong++;
                        if (most > 1L << 30 && first > 5 && all[first].Key > time - length) early++;
                        long sum = 0;
                        foreach (Backlog.Piece p in now) sum += p.Length;
                        if (sum > most) large++;
                        if (first >= 0)
                        {
                            long middle = time - random.Next(length);
                            int at = first;
                            for (int i = first; i < all.Count && all[i].Key <= middle; i++) if (keys[i]) at = i;
                            if (log.KeyBefore(middle) != all[at].Key) wrong++;
                        }
                        if (random.Next(10) == 0 && first >= 0)
                        {
                            held.Add(new KeyValuePair<List<Backlog.Piece>, int>(now, first));
                            now = null;
                        }
                    }
                    if (now != null) log.Release(now);
                    while (held.Count > 3)
                    {
                        // What somebody reads stays as it is, however much has come since.
                        if (!Same(held[0].Key, all, held[0].Value)) wrong++;
                        log.Release(held[0].Key);
                        held.RemoveAt(0);
                    }
                }
                Check(wrong == 0 && early == 0 && large == 0, "20000 parça" + (most < 1L << 30 ? ", yer dar" : "") + ": yanlış " + wrong + ", erken atılan " + early + ", sınırı aşan " + large);
            }
        }

        static bool Same(List<Backlog.Piece> pieces, List<KeyValuePair<long, byte[]>> all, int first)
        {
            for (int i = 0; i < pieces.Count; i++)
            {
                Backlog.Piece p = pieces[i];
                byte[] data = all[first + i].Value;
                if (p.Time != all[first + i].Key || p.Length != data.Length) return false;
                for (int k = 0; k < data.Length; k++) if (p.Bytes[p.Offset + k] != data[k]) return false;
            }
            return true;
        }

        // ------------------------------------------------------------------ Movies

        /// <summary>One film of a recording, and what went into it.</summary>
        sealed class Film
        {
            public string Name;
            public MovieFile File;
            public int Width, Height, Fps, Channels;
            /// <summary>Seconds in which nothing changes on the screen, and in which no sound comes.</summary>
            public double StillFrom = -1, StillTo = -1, QuietFrom = -1, QuietTo = -1;
            public readonly List<KeyValuePair<long, int>> Shown = new List<KeyValuePair<long, int>>();
            public Exception Failure;
            public int Lost;
        }

        /// <summary>The same for the same sample, and like no other part of itself.</summary>
        static float Noise(long i)
        {
            if (i < 0) return 0;
            return (Random(i - 1) + 2 * Random(i) + Random(i + 1)) * 0.12f;
        }

        static float Random(long i)
        {
            ulong x = (ulong)i * 0x9E3779B97F4A7C15UL;
            x ^= x >> 29;
            x *= 0xBF58476D1CE4E5B9UL;
            x ^= x >> 32;
            return (x & 0xFFFF) / 32768f - 1;
        }

        void Feed(Film f, RecordingClock clock)
        {
            try
            {
                long nextPicture = 0, nextSound = 0, nextTend = 0;
                int number = 0;
                const int packet = 480;
                float[] samples = new float[packet * Math.Max(1, f.Channels)];
                while (!clock.HasStopped)
                {
                    long now = clock.Position(RecordingClock.Now);
                    if (f.Width > 0 && now >= nextPicture)
                    {
                        double t = nextPicture / (double)Second;
                        bool isStill = t >= f.StillFrom && t < f.StillTo;
                        if (!isStill) number = (int)Math.Round(t * f.Fps);
                        EncoderFrame e = f.File.Rent();
                        if (e == null) f.Lost++;
                        else
                        {
                            using (Surface picture = gpu.CreatePicture(MediaTest.Picture(number, f.Width, f.Height), f.Width, f.Height))
                                lock (gpu.Sync) FrameRenderer.ToNv12(gpu, picture, e.Luma, e.Chroma);
                            // Not quite even, as on a real screen.
                            long at = nextPicture + number * 7919 % 9000;
                            f.File.WritePicture(e, at);
                            lock (f.Shown) f.Shown.Add(new KeyValuePair<long, int>(f.Shown.Count == 0 ? 0 : at, number));
                        }
                        nextPicture = isStill ? nextPicture + Second / 5 : (long)(Math.Round(t * f.Fps) + 1) * Second / f.Fps;
                    }
                    if (f.Channels > 0 && now >= (nextSound + packet) * Second / Rate + Second / 70)
                    {
                        double t = nextSound / (double)Rate;
                        if (t < f.QuietFrom || t >= f.QuietTo)
                        {
                            for (int i = 0; i < packet; i++) for (int c = 0; c < f.Channels; c++) samples[i * f.Channels + c] = Noise(nextSound + i);
                            f.File.WriteSound(samples, 0, packet, nextSound * Second / Rate, false);
                        }
                        nextSound += packet;
                        continue;
                    }
                    if (now >= nextTend)
                    {
                        f.File.FillSilence(now);
                        nextTend = now + Second / 10;
                    }
                    Thread.Sleep(1);
                }
            }
            catch (Exception e)
            {
                f.Failure = e;
            }
        }

        Film Open(string name, int width, int height, int fps, int channels, Keeping keeping)
        {
            VideoSettings video = width == 0 ? null : new VideoSettings { Codec = VideoCodec.H264, Width = width, Height = height, Fps = fps, Quality = 75, BitRate = 4e6, KeyframeInterval = fps };
            return new Film { Name = name, Width = width, Height = height, Fps = fps, Channels = channels, File = new MovieFile(null, gpu, video, channels, 192000, keeping) };
        }

        static void WaitUntil(RecordingClock clock, double seconds)
        {
            while (clock.Position(RecordingClock.Now) < seconds * Second) Thread.Sleep(1);
        }

        void Clips()
        {
            Console.WriteLine("Son saniyeler");
            const double wanted = 4;
            Keeping keeping = new Keeping { Length = (long)(wanted * Second), Most = 1L << 30 };
            Film screen = Open("ekran", 640, 360, 60, 2, keeping), camera = Open("kamera", 320, 240, 24, 1, keeping), voice = Open("ses", 0, 0, 0, 1, keeping);
            screen.StillFrom = 6.05;
            screen.StillTo = 7.4;
            camera.QuietFrom = 4;
            camera.QuietTo = 7.5;
            screen.QuietFrom = 10;
            screen.QuietTo = 99;
            Film[] films = { screen, camera, voice };
            Check(screen.File.BeginningFor(0) == -1, "ilk kareden önce saklanacak bir şey yok");

            RecordingClock clock = new RecordingClock();
            clock.Start(RecordingClock.Now);
            List<Task> feeding = new List<Task>();
            foreach (Film f in films)
            {
                Film own = f;
                feeding.Add(Task.Factory.StartNew(delegate { Feed(own, clock); }, TaskCreationOptions.LongRunning));
            }
            double[] moments = { 0.3, 2.2, 6.0, 7.2, 9.4, 12.6 };
            List<long[]> clips = new List<long[]>();
            string times = "";
            foreach (double m in moments)
            {
                WaitUntil(clock, m);
                long until = clock.Position(RecordingClock.Now), from = Math.Max(screen.File.BeginningFor(until - keeping.Length), Math.Max(camera.File.EarliestSound, voice.File.EarliestSound));
                clips.Add(new[] { from, until });
                Stopwatch taken = Stopwatch.StartNew();
                List<Task<bool>> saving = new List<Task<bool>>();
                foreach (Film f in films)
                {
                    Film own = f;
                    string path = PathOf(f, clips.Count);
                    saving.Add(Task.Run(delegate { return own.File.Save(path, from, until, clock); }));
                }
                Task.WaitAll(saving.ToArray());
                times += " " + taken.ElapsedMilliseconds;
                if (!saving[0].Result || !saving[1].Result || saving[2].Result) Check(false, "görüntü var mı: " + saving[0].Result + " " + saving[1].Result + " " + saving[2].Result);
            }
            clock.Stop(RecordingClock.Now);
            Task.WaitAll(feeding.ToArray());
            Console.WriteLine("  " + screen.File.EncoderName + "; kaydetme süreleri (ms):" + times);
            foreach (Film f in films)
            {
                if (f.Failure != null) Check(false, f.Name + ": " + f.Failure);
                f.File.Dispose();
                if (f.Width > 0) Console.WriteLine("  " + f.Name + ": " + f.Shown.Count + " kare, yetişmeyen " + f.Lost);
            }
            for (int i = 0; i < clips.Count; i++)
            {
                long from = clips[i][0], until = clips[i][1];
                double length = (until - from) / (double)Second, most = Math.Min(wanted, until / (double)Second);
                Check(from >= 0 && length >= most && length < most + 1.06, (i + 1) + ". klip: " + (from / 1e7).ToString("0.000") + " - " + (until / 1e7).ToString("0.000") + " (" + length.ToString("0.000") + " sn)");
                foreach (Film f in films) Compare(f, PathOf(f, i + 1), from, until);
            }
        }

        /// <summary>Little memory: the clip gets shorter, and is right all the same.</summary>
        void Scarce()
        {
            Console.WriteLine("Yer az");
            Keeping keeping = new Keeping { Length = 60 * Second, Most = 25000 };
            Film f = Open("dar", 640, 360, 60, 2, keeping);
            RecordingClock clock = new RecordingClock();
            clock.Start(RecordingClock.Now);
            Task feeding = Task.Factory.StartNew(delegate { Feed(f, clock); }, TaskCreationOptions.LongRunning);
            WaitUntil(clock, 6.5);
            long until = clock.Position(RecordingClock.Now), from = f.File.BeginningFor(until - keeping.Length), size;
            f.File.Save(PathOf(f, 1), from, until, clock);
            clock.Stop(RecordingClock.Now);
            feeding.Wait();
            if (f.Failure != null) Check(false, f.Failure.ToString());
            f.File.Dispose();
            size = new FileInfo(PathOf(f, 1)).Length;
            Check(from > 0 && until - from > Second, "kalan " + ((until - from) / 1e7).ToString("0.000") + " sn, " + size / 1000 + " KB");
            Compare(f, PathOf(f, 1), from, until);
        }

        string PathOf(Film f, int number)
        {
            return Path.Combine(folder, f.Name + "-" + number + ".mov");
        }

        void Compare(Film f, string path, long from, long until)
        {
            double length = (until - from) / (double)Second;
            string text = "     " + f.Name;
            bool fine = !File.Exists(Mp4Writer.IndexPath(path));
            if (f.Width > 0)
            {
                // It begins with the first picture of a whole second.
                int first = 0;
                while (f.Shown[first].Key < from || first > 0 && f.Shown[first].Key / Second == f.Shown[first - 1].Key / Second) first++;
                int wrong = 0, count = 0;
                string examples = "";
                using (VideoReader reader = new VideoReader(gpu, path))
                using (Surface canvas = gpu.CreateCanvas(f.Width, f.Height))
                using (Resampler resampler = new Resampler(gpu))
                {
                    fine &= Math.Abs(reader.Duration - length) < 0.02 && reader.Width == f.Width && reader.Height == f.Height;
                    text += ": " + reader.Duration.ToString("0.000") + " sn";
                    for (int i = first; i < f.Shown.Count && f.Shown[i].Key < until; i++, count++)
                    {
                        long begins = i == first ? from : f.Shown[i].Key, ends = i + 1 < f.Shown.Count ? Math.Min(until, f.Shown[i + 1].Key) : until;
                        if (ends - begins < Second / 1000) continue;
                        double t = ((begins + ends) / 2 - from) / (double)Second;
                        VideoPicture picture = reader.At(t);
                        int number = -1;
                        if (picture != null)
                        {
                            resampler.Draw(picture, canvas);
                            number = MediaTest.NumberIn(gpu.ReadPixels(canvas), f.Width, f.Height);
                        }
                        if (number == f.Shown[i].Value) continue;
                        if (wrong++ < 4) examples += " " + t.ToString("0.000") + ": " + number + " yerine " + f.Shown[i].Value;
                    }
                }
                fine &= wrong == 0 && count > 0;
                text += ", " + count + " kare, yanlış " + wrong + examples;
            }
            if (f.Channels > 0)
            {
                using (AudioReader reader = AudioReader.Open(path))
                {
                    fine &= reader != null && reader.SourceChannels == f.Channels;
                    text += "; ses";
                    const int window = 4096, around = 300;
                    for (double at = 0.06; reader != null && at + 0.12 < length; at += Math.Max(0.2, length / 7))
                    {
                        long begin = (long)(at * Rate), absolute = (long)Math.Round(from / 1e7 * Rate) + begin;
                        double t = absolute / (double)Rate;
                        float[] heard = new float[(window + 2 * around) * 2];
                        reader.Read(begin - around, heard, 0, window + 2 * around);
                        if (t > f.QuietFrom - 0.02 && t < f.QuietTo + 0.02)
                        {
                            if (t < f.QuietFrom + 0.05 || t + 0.15 > f.QuietTo) continue;
                            double loudest = 0;
                            foreach (float v in heard) loudest = Math.Max(loudest, Math.Abs(v));
                            fine &= loudest < 0.002;
                            text += loudest < 0.002 ? " sessiz" : " SES VAR " + loudest.ToString("0.000");
                            continue;
                        }
                        double best = 0;
                        int shift = int.MinValue;
                        for (int s = -around; s <= around; s++)
                        {
                            double both = 0, own = 0, given = 0;
                            for (int i = 0; i < window; i++)
                            {
                                double a = heard[(around + s + i) * 2], b = Noise(absolute + i);
                                both += a * b;
                                own += a * a;
                                given += b * b;
                            }
                            double likeness = own > 0 ? both / Math.Sqrt(own * given) : 0;
                            if (likeness > best)
                            {
                                best = likeness;
                                shift = s;
                            }
                        }
                        fine &= Math.Abs(shift) <= 1 && best > 0.7;
                        text += " " + shift + (best > 0.7 ? "" : " (benzerlik " + best.ToString("0.00") + ")");
                    }
                }
            }
            Check(fine, text.TrimStart());
        }
    }
}
