using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Kadraj.Capture;
using Kadraj.Media;
using Kadraj.Rendering;
using Kadraj.Models;
using Kadraj.Recorder;

namespace Kadraj.App
{
    /// <summary>
    /// --replay-test: feeds numbered pictures and a known noise into memory, as a running recording does, makes movies of
    /// the last seconds in between, and looks whether every picture and every sample is where it was. The same for an
    /// ordinary recording whose disk has no time for it. Nothing is seen or heard of it.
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
                t.Growing();
                t.Memory();
                t.Clips();
                t.Scarce();
                t.BusyDisk();
                t.FullDisk();
                t.Footprint();
                t.Behind();
                Console.WriteLine(t.problems == 0 ? "TÜMÜ GEÇTİ" : t.problems + " SORUN");
                return t.problems == 0 ? 0 : 1;
            }
        }

        void Check(bool fine, string what)
        {
            if (!fine) problems++;
            Console.WriteLine((fine ? "  tamam  " : "  HATA   ") + what);
        }

        // ------------------------------------------------------------------ Pressing again

        /// <summary>What becomes of a clip when the shortcut is pressed more than once.</summary>
        void Growing()
        {
            Console.WriteLine("Yine basınca uzayan klip");
            const long much = 32L << 30, little = 8L << 30;
            Check(ClipOrder.Kept(15, much) == 60 && ClipOrder.Kept(30, much) == 120 && ClipOrder.Kept(60, much) == 120 && ClipOrder.Kept(120, much) == 120, "bellekte dört katı, en çok iki dakika");
            Check(ClipOrder.Kept(15, little) == 30 && ClipOrder.Kept(30, little) == 60 && ClipOrder.Kept(120, little) == 120 && ClipOrder.Kept(30, -1) == 60, "belleği az olan bilgisayarda iki katı");

            long start = 500 * Second;
            Func<double, Timestamp> clock = delegate(double after) { return new Timestamp { Seconds = 1000 + after }; };
            ClipOrder o = new ClipOrder(30, 120, start, start, clock(0));
            Check(o.Reach == 30 && o.Length == 30 && o.Until == start && o.IsOpen(start + 2 * Second) && !o.IsOpen(start + ClipOrder.Patience), "bir basış: 30 sn, iki buçuk saniye bekliyor");
            o.Grow(start + Second, start + Second, clock(1));
            Check(o.Reach == 60 && o.Length == 61 && o.Until == start + Second && o.Time.Seconds == 1001 && o.IsOpen(start + 3 * Second) && !o.IsOpen(start + Second + ClipOrder.Patience), "ikincisi: bir dakika ve aradaki saniye, yeniden bekliyor");
            o.Grow(start + 2 * Second, start + 2 * Second, clock(2));
            Check(o.Reach == 120 && o.Length == 122, "üçüncüsü: iki dakika");
            for (int i = 0; i < 100; i++) o.Grow(start + 2 * Second, start + 2 * Second, clock(2));
            Check(o.Reach == 120 && o.Length == 122, "yüz kere daha: saklanandan fazlası yok");
            o = new ClipOrder(120, 120, start, start, clock(0));
            o.Grow(start, start, clock(0));
            Check(o.Reach == 120, "en uzun seçenek uzamıyor");
            // Paused in between: the recording stands still, the patience does not.
            o = new ClipOrder(15, 60, start, 0, clock(0));
            o.Grow(start, 2 * Second, clock(2));
            Check(o.Reach == 30 && o.Length == 30 && !o.IsOpen(5 * Second), "duraklatılmışken de");
            o = new ClipOrder(30, 120, start, start, clock(0)) { Reaction = new Reaction() };
            ClipOrder ofChat = new ClipOrder(30, 120, start, start, clock(0)) { IsOfChat = true };
            Check(!o.IsOpen(start) && !ofChat.IsOpen(start), "bağırınca ve sohbet coşunca alınan klip beklemiyor");
            Check(!ClipOrder.IsNew(false, Second / 2) && ClipOrder.IsNew(false, 2 * Second) && ClipOrder.IsNew(true, 0), "bağırınca alınan klibin hemen ardından basılan tuş yutulmuyor");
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
                List<KeyValuePair<List<Backlog.Piece>, int>> reading = new List<KeyValuePair<List<Backlog.Piece>, int>>();
                int wrong = 0, early = 0, late = 0, large = 0, lost = 0;
                // How many want everything to stay, and the first piece that they want.
                int holders = 0, wanted = 0, holds = 0;
                // The same memory for all of them, and more in it than counts, as from an encoder.
                byte[] shared = new byte[10000];
                long time = 0;
                for (int n = 0; n < 20000; n++)
                {
                    if (n > 100 && holders < 3 && random.Next(400) == 0)
                    {
                        if (holders++ == 0) wanted = all.Count - CountOf(log);
                        log.Hold();
                        holds++;
                    }
                    else if (holders > 0 && random.Next(150) == 0)
                    {
                        log.LetGo();
                        holders--;
                    }
                    time += random.Next(1, 4);
                    // Now and then one that is larger than a block.
                    byte[] data = new byte[random.Next(200) == 0 ? random.Next(5000, 9000) : random.Next(1, 900)];
                    random.NextBytes(data);
                    bool key = n == 5 || n > 5 && random.Next(20) == 0;
                    all.Add(new KeyValuePair<long, byte[]>(time, data));
                    keys.Add(key);
                    Buffer.BlockCopy(data, 0, shared, 0, data.Length);
                    log.Add(shared, data.Length, time, key);
                    if (n % 7 != 0) continue;

                    List<Backlog.Piece> now = log.Take(0, long.MaxValue);
                    if (n >= 5)
                    {
                        // Complete, beginning with a key piece, no shorter than wanted and not longer than necessary.
                        int first = now.Count > 0 ? all.Count - now.Count : -1;
                        if (first < 0 ? most > 1L << 30 : !keys[first] || !Same(now, all, first)) wrong++;
                        if (most > 1L << 30 && first > 5 && all[first].Key > time - length) early++;
                        int next = first + 1;
                        while (next < all.Count && !keys[next]) next++;
                        if (holders == 0 && first >= 0 && next < all.Count && all[next].Key <= time - length) late++;
                        long sum = 0;
                        foreach (Backlog.Piece p in now) sum += p.Length;
                        if (sum > (holders > 0 ? 2 * most : most)) large++;
                        if (holders > 0)
                        {
                            // As long as there is room for it, nothing of what somebody wants may be gone.
                            long needed = 0;
                            for (int i = wanted; i < all.Count; i++) needed += all[i].Value.Length;
                            if (needed <= 2 * most && (first < 0 || first > wanted)) lost++;
                            wanted = Math.Max(wanted, first);
                        }
                        if (first >= 0)
                        {
                            long middle = time - random.Next(length);
                            int at = first;
                            for (int i = first; i < all.Count && all[i].Key <= middle; i++) if (keys[i]) at = i;
                            if (log.KeyBefore(middle) != all[at].Key) wrong++;
                        }
                        if (random.Next(10) == 0 && first >= 0)
                        {
                            reading.Add(new KeyValuePair<List<Backlog.Piece>, int>(now, first));
                            now = null;
                        }
                    }
                    if (now != null) log.Release(now);
                    while (reading.Count > 3)
                    {
                        // What somebody reads stays as it is, however much has come since.
                        if (!Same(reading[0].Key, all, reading[0].Value)) wrong++;
                        log.Release(reading[0].Key);
                        reading.RemoveAt(0);
                    }
                }
                // Also when it is over meanwhile.
                int rest = reading.Count;
                log.Dispose();
                foreach (KeyValuePair<List<Backlog.Piece>, int> r in reading)
                {
                    if (!Same(r.Key, all, r.Value)) wrong++;
                    log.Release(r.Key);
                }
                log.Add(shared, 10, time + 1, true);
                if (CountOf(log) != 0 || log.KeyBefore(time) != -1) wrong++;
                Check(wrong == 0 && early == 0 && late == 0 && large == 0 && lost == 0, "20000 parça" + (most < 1L << 30 ? ", yer dar" : "") + ", " + holds + " kez bekletildi, sonunda " + rest
                    + " okuyan: yanlış " + wrong + ", erken atılan " + early + ", geç atılan " + late + ", sınırı aşan " + large + ", kaybolan " + lost);
            }
        }

        static int CountOf(Backlog log)
        {
            List<Backlog.Piece> all = log.Take(0, long.MaxValue);
            int count = all.Count;
            log.Release(all);
            return count;
        }

        static bool Same(List<Backlog.Piece> pieces, List<KeyValuePair<long, byte[]>> all, int first)
        {
            for (int i = 0; i < pieces.Count; i++)
            {
                Backlog.Piece p = pieces[i];
                byte[] data = all[first + i].Value;
                if (p.Time != all[first + i].Key || p.Length != data.Length) return false;
                byte[] copy = new byte[p.Length];
                p.CopyTo(copy);
                for (int k = 0; k < data.Length; k++) if (copy[k] != data[k]) return false;
            }
            return true;
        }

        static long PrivateBytes
        {
            get { using (Process p = Process.GetCurrentProcess()) return p.PrivateMemorySize64; }
        }

        /// <summary>The last seconds take as much memory as was meant for them, not more: the game needs the rest. It comes back at once.</summary>
        void Footprint()
        {
            Console.WriteLine("Belleğin tamamı");
            const int size = 208000, fps = 60, seconds = 40;
            const long mega = 1 << 20, most = 200 * mega;
            byte[] picture = new byte[size], key = { 0, 0, 0, 1, 0x67, 0x64, 0, 0x28, 0x11, 0x22, 0x33, 0, 0, 0, 1, 0x68, 0xEE, 0x3C, 0x80, 0, 0, 0, 1, 0x65 }, other = new byte[key.Length];
            new Random(3).NextBytes(picture);
            for (int i = 0; i < size; i++) if (picture[i] == 0) picture[i] = 7;
            Buffer.BlockCopy(picture, 0, other, 0, other.Length);
            Buffer.BlockCopy(new byte[] { 0, 0, 0, 1, 0x41 }, 0, other, 0, 5);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            long before = PrivateBytes, peak = 0;
            int collections = GC.CollectionCount(2);
            MovieFile file = Open("bellek", 640, 360, fps, 0, new Keeping { Length = 120 * Second, Most = most }).File;
            for (int n = 0; n < seconds * fps; n++)
            {
                Buffer.BlockCopy(n % fps == 0 ? key : other, 0, picture, 0, key.Length);
                file.Keep(new Packet { Data = picture, Length = size, Time = n * Second / fps, IsKey = n % fps == 0 });
                if (n % 40 == 0) peak = Math.Max(peak, PrivateBytes);
            }
            double kept = file.Kept / (double)Second;
            collections = GC.CollectionCount(2) - collections;
            file.Dispose();
            long after = PrivateBytes;
            Check(kept > 15 && peak - before < most + 64 * mega && collections == 0, kept.ToString("0.0") + " sn saklandı, " + most / mega + " MB yerine en çok " + (peak - before) / mega + " MB, çöp toplama " + collections);
            Check(after - before < 48 * mega, "bitince geri verildi, kalan " + (after - before) / mega + " MB");
        }

        /// <summary>A graphics card that is seconds behind has the end of a clip later. One that has stopped must not hold it up for long.</summary>
        void Behind()
        {
            Console.WriteLine("Ekran kartı geride");
            const int fps = 60;
            byte[] picture = { 0, 0, 0, 1, 0x67, 0x64, 0, 0x28, 0x11, 0x22, 0x33, 0, 0, 0, 1, 0x68, 0xEE, 0x3C, 0x80, 0, 0, 0, 1, 0x65, 7, 7, 7, 7 };
            RecordingClock clock = new RecordingClock();
            clock.Start(RecordingClock.Now);
            long[] took = new long[2];
            bool[] isThere = new bool[2];
            Task[] both = new Task[2];
            for (int k = 0; k < 2; k++)
            {
                bool goesOn = k == 0;
                int which = k;
                MovieFile file = Open(goesOn ? "geride" : "durmus", 640, 360, fps, 0, new Keeping { Length = 10 * Second, Most = 1 << 24 }).File;
                Action<int> give = delegate(int n) { file.Keep(new Packet { Data = picture, Length = picture.Length, Time = n * Second / fps, IsKey = true }); };
                for (int n = 0; n < fps; n++) give(n);
                // The rest of the two seconds takes five.
                Task slow = Task.Factory.StartNew(delegate { for (int n = fps; goesOn && n <= 2 * fps; n += 6) { Thread.Sleep(500); give(n); } }, TaskCreationOptions.LongRunning);
                both[k] = Task.Factory.StartNew(delegate
                {
                    Stopwatch watch = Stopwatch.StartNew();
                    file.WaitFor(2 * Second, clock);
                    took[which] = watch.ElapsedMilliseconds;
                    isThere[which] = file.Newest >= 2 * Second;
                    slow.Wait();
                    file.Dispose();
                }, TaskCreationOptions.LongRunning);
            }
            Task.WaitAll(both);
            Check(isThere[0] && took[0] > 4000, "klip sonunu bekledi: " + took[0] + " ms");
            Check(!isThere[1] && took[1] > 2500 && took[1] < 6000, "hiçbir şey gelmeyince beklemiyor: " + took[1] + " ms");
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
            /// <summary>So much later than those of others its pictures come.</summary>
            public long Late;
            public readonly List<KeyValuePair<long, int>> Shown = new List<KeyValuePair<long, int>>();
            public Exception Failure;
            public int Lost;
            /// <summary>How long a piece of sound had to wait at most, in milliseconds.</summary>
            public long Held;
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

        /// <summary>
        /// Pictures and sound come on two threads, as from a screen and a loudspeaker: a graphics card that is busy with
        /// something else for half a second must not hold up the sound.
        /// </summary>
        void Feed(Film f, RecordingClock clock, List<Task> feeding)
        {
            if (f.Width > 0) feeding.Add(Task.Factory.StartNew(delegate { Attempt(f, delegate { FeedPictures(f, clock); }); }, TaskCreationOptions.LongRunning));
            if (f.Channels > 0) feeding.Add(Task.Factory.StartNew(delegate { Attempt(f, delegate { FeedSound(f, clock); }); }, TaskCreationOptions.LongRunning));
        }

        static void Attempt(Film f, Action action)
        {
            try
            {
                action();
            }
            catch (Exception e)
            {
                f.Failure = e;
            }
        }

        void FeedPictures(Film f, RecordingClock clock)
        {
            long nextPicture = 0;
            int number = 0;
            while (!clock.HasStopped)
            {
                long now = clock.Position(RecordingClock.Now);
                if (now >= nextPicture + f.Late)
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
                        long at = nextPicture + f.Late + number * 7919 % 9000;
                        f.File.WritePicture(e, at);
                        lock (f.Shown) f.Shown.Add(new KeyValuePair<long, int>(f.Shown.Count == 0 ? 0 : at, number));
                    }
                    nextPicture = isStill ? nextPicture + Second / 5 : (long)(Math.Round(t * f.Fps) + 1) * Second / f.Fps;
                }
                Thread.Sleep(1);
            }
        }

        static void FeedSound(Film f, RecordingClock clock)
        {
            // As the thread of a real one.
            Thread.CurrentThread.Priority = ThreadPriority.Highest;
            long nextSound = 0, nextTend = 0;
            const int packet = 480;
            float[] samples = new float[packet * f.Channels];
            while (!clock.HasStopped)
            {
                long now = clock.Position(RecordingClock.Now);
                if (now >= (nextSound + packet) * Second / Rate + Second / 70)
                {
                    double t = nextSound / (double)Rate;
                    if (t < f.QuietFrom || t >= f.QuietTo)
                    {
                        for (int i = 0; i < packet; i++) for (int c = 0; c < f.Channels; c++) samples[i * f.Channels + c] = Noise(nextSound + i);
                        Stopwatch held = Stopwatch.StartNew();
                        f.File.WriteSound(samples, 0, packet, nextSound * Second / Rate, false);
                        f.Held = Math.Max(f.Held, held.ElapsedMilliseconds);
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

        /// <param name="keeping">null = an ordinary recording, with a file</param>
        Film Open(string name, int width, int height, int fps, int channels, Keeping keeping)
        {
            VideoSettings video = width == 0 ? null : new VideoSettings { Codec = VideoCodec.H264, Width = width, Height = height, Fps = fps, Quality = 75, BitRate = 4e6, KeyframeInterval = fps };
            Film f = new Film { Name = name, Width = width, Height = height, Fps = fps, Channels = channels };
            f.File = new MovieFile(keeping == null ? PathOf(f, 0) : null, gpu, video, channels, 192000, keeping);
            return f;
        }

        static void WaitUntil(RecordingClock clock, double seconds)
        {
            while (clock.Position(RecordingClock.Now) < seconds * Second) Thread.Sleep(1);
        }

        /// <summary>
        /// How long a clip may be at most, in seconds. It begins with the whole second in which it has to begin, so there is up to
        /// one more than wanted. If the machine had no picture for the beginning of that second, it rightly begins with the one
        /// before (MovieFile.BeginningFor). The film itself has to prove that: then nothing begins in it just after its first second.
        /// </summary>
        /// <param name="times">When the pictures of the film begin, in seconds</param>
        /// <param name="most">Without such a gap</param>
        internal static double LongestClip(IEnumerable<double> times, double most)
        {
            // The sound comes in blocks: a film begins up to one of them, 21 ms, before its second.
            foreach (double t in times) if (t > 1.022 && t < 1.25) return most;
            return most + 1;
        }

        /// <summary>The same for a film on the disk. Any thread.</summary>
        internal static double LongestClip(string film, double most)
        {
            return Task.Run(delegate
            {
                using (Gpu own = new Gpu())
                using (VideoReader reader = new VideoReader(own, film))
                {
                    if (reader.Duration < 1.25) return most;
                    // If there is any picture in that quarter, the last one that has begun by its end is one of them.
                    return LongestClip(new[] { reader.At(1.249).Time }, most);
                }
            }).Result;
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
            // Beside a screenshot: the same pictures, but not what was said
            Film silent = new Film { Name = "sessiz", Width = screen.Width, Height = screen.Height };
            Check(screen.File.BeginningFor(0) == -1, "ilk kareden önce saklanacak bir şey yok");

            RecordingClock clock = new RecordingClock();
            clock.Start(RecordingClock.Now);
            List<Task> feeding = new List<Task>();
            foreach (Film f in films) Feed(f, clock, feeding);
            double[] moments = { 0.3, 2.2, 6.0, 7.2, 9.4, 12.6, 13.98 };
            List<long[]> clips = new List<long[]>();
            string times = "";
            foreach (double m in moments)
            {
                WaitUntil(clock, m);
                long until = clock.Position(RecordingClock.Now);
                foreach (Film f in films) f.File.Hold();
                // For the last one the disk has to wake up first. Nothing may get lost by that.
                if (m == moments[moments.Length - 1]) Thread.Sleep(4200);
                Stopwatch taken = Stopwatch.StartNew();
                foreach (Film f in films) f.File.WaitFor(until, clock);
                long from = Math.Max(screen.File.BeginningFor(until - keeping.Length), Math.Max(camera.File.EarliestSound, voice.File.EarliestSound));
                clips.Add(new[] { from, until });
                List<Task<bool>> saving = new List<Task<bool>>();
                foreach (Film f in films)
                {
                    Film own = f;
                    string path = PathOf(f, clips.Count);
                    saving.Add(Task.Run(delegate { return own.File.Save(path, from, until); }));
                }
                Task.WaitAll(saving.ToArray());
                if (m == moments[3]) screen.File.Save(PathOf(silent, 1), from, until, true);
                foreach (Film f in films) f.File.LetGo();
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
                double length = (until - from) / (double)Second, least = Math.Min(wanted, until / (double)Second), most = LongestClip(PathOf(screen, i + 1), least + 1.06);
                Check(from >= 0 && length >= least && length < most, (i + 1) + ". klip: " + (from / 1e7).ToString("0.000") + " - " + (until / 1e7).ToString("0.000") + " (" + length.ToString("0.000") + " sn, en çok " + most.ToString("0.00") + ")");
                foreach (Film f in films) Compare(f, PathOf(f, i + 1), from, until);
                if (i != 3) continue;
                silent.Shown.AddRange(screen.Shown);
                Compare(silent, PathOf(silent, 1), from, until);
                Check(FilmFile.Look(gpu, PathOf(silent, 1)).SoundTracks == 0 && FilmFile.Look(gpu, PathOf(screen, i + 1)).SoundTracks == 1, "     sessiz olanda ses izi yok");
            }
        }

        /// <summary>Little memory: the clips get shorter, and are right all the same, with a camera that has more to offer.</summary>
        void Scarce()
        {
            Console.WriteLine("Yer az");
            const long length = 60 * Second;
            Film screen = Open("dar", 640, 360, 60, 2, new Keeping { Length = length, Most = 25000 }), camera = Open("dar-kamera", 320, 240, 24, 1, new Keeping { Length = length, Most = 200000 });
            // What begins with the first picture of the screen begins a little later than the camera then.
            screen.Late = 3 * Second / 100;
            Film[] films = { screen, camera };
            RecordingClock clock = new RecordingClock();
            clock.Start(RecordingClock.Now);
            List<Task> feeding = new List<Task>();
            foreach (Film f in films) Feed(f, clock, feeding);
            double[] moments = { 6.5, 8.2, 9.9 };
            List<long[]> clips = new List<long[]>();
            foreach (double m in moments)
            {
                WaitUntil(clock, m);
                long until = clock.Position(RecordingClock.Now);
                foreach (Film f in films) f.File.Hold();
                long first = screen.File.BeginningFor(until - length);
                if (m == moments[moments.Length - 1]) Thread.Sleep(1300);
                foreach (Film f in films) f.File.WaitFor(until, clock);
                long from = screen.File.BeginningFor(until - length);
                clips.Add(new[] { first, from, until });
                foreach (Film f in films)
                {
                    f.File.Save(PathOf(f, clips.Count), from, until);
                    f.File.LetGo();
                }
            }
            clock.Stop(RecordingClock.Now);
            Task.WaitAll(feeding.ToArray());
            foreach (Film f in films)
            {
                if (f.Failure != null) Check(false, f.Name + ": " + f.Failure);
                f.File.Dispose();
            }
            for (int i = 0; i < clips.Count; i++)
            {
                long first = clips[i][0], from = clips[i][1], until = clips[i][2];
                Check(from > 0 && until - from > Second && from == first, (i + 1) + ". klip: kalan " + ((until - from) / 1e7).ToString("0.000") + " sn, " + new FileInfo(PathOf(screen, i + 1)).Length / 1000 + " KB"
                    + (from == first ? "" : "; basıldığında " + ((until - first) / 1e7).ToString("0.000") + " sn vardı"));
                foreach (Film f in films) Compare(f, PathOf(f, i + 1), from, until);
            }
        }

        /// <summary>
        /// A hard disk while a game loads from it: at first it does not answer for more than two seconds, and then it is slow.
        /// Neither the pictures nor the sound may wait for that.
        /// </summary>
        void BusyDisk()
        {
            Console.WriteLine("Disk meşgul");
            Film screen = Open("mesgul", 640, 360, 60, 2, null), camera = Open("mesgul-kamera", 320, 240, 24, 1, null);
            Film[] films = { screen, camera };
            RecordingClock clock = new RecordingClock();
            DiskQueue.Hindrance = delegate
            {
                double t = clock.Position(RecordingClock.Now) / (double)Second;
                if (t > 1.6 && t < 4.2) Thread.Sleep((int)((4.2 - t) * 1000));
                else if (t > 4.2) Thread.Sleep(150);
            };
            try
            {
                clock.Start(RecordingClock.Now);
                List<Task> feeding = new List<Task>();
                foreach (Film f in films) Feed(f, clock, feeding);
                WaitUntil(clock, 7);
                clock.Stop(RecordingClock.Now);
                Task.WaitAll(feeding.ToArray());
                long length = clock.Position(long.MaxValue);
                Stopwatch ending = Stopwatch.StartNew();
                foreach (Film f in films) f.File.Finish(length);
                Console.WriteLine("  bitmesi " + ending.ElapsedMilliseconds + " ms");
                foreach (Film f in films)
                {
                    if (f.Failure != null) Check(false, f.Name + ": " + f.Failure);
                    f.File.Dispose();
                    Check(f.Lost < 12 && f.Held < 400, f.Name + ": " + f.Shown.Count + " kare, yetişmeyen " + f.Lost + ", ses en çok " + f.Held + " ms bekledi");
                    Compare(f, PathOf(f, 0), 0, length);
                }
            }
            finally
            {
                DiskQueue.Hindrance = delegate { };
            }
        }

        /// <summary>A disk that takes nothing more: the recording hears of it soon, and what is on the disk by then can be rescued.</summary>
        void FullDisk()
        {
            Console.WriteLine("Disk dolu");
            Film film = Open("dolu", 640, 360, 60, 2, null);
            RecordingClock clock = new RecordingClock();
            DiskQueue.Hindrance = delegate
            {
                if (clock.Position(RecordingClock.Now) > 3 * Second) throw new IOException("yer yok", unchecked((int)0x80070070));
            };
            try
            {
                clock.Start(RecordingClock.Now);
                List<Task> feeding = new List<Task>();
                Feed(film, clock, feeding);
                Task all = Task.WhenAll(feeding);
                WaitUntil(clock, 4.5);
                bool isOver = all.Wait(0);
                clock.Stop(RecordingClock.Now);
                all.Wait();
                Exception end = null;
                try
                {
                    film.File.Finish(clock.Position(long.MaxValue));
                }
                catch (IOException e)
                {
                    end = e;
                }
                film.File.Dispose();
                Check(isOver && film.Failure is IOException && film.Failure.Message == "yer yok" && end != null && end.Message == "yer yok",
                    "kayıt bunu hemen öğreniyor, ve neden olduğunu: " + (film.Failure ?? end ?? new Exception("hata yok")).Message);
                double rescued = Mp4Writer.Recover(PathOf(film, 0));
                Check(rescued > 2 && rescued < 3.2, "kurtarılan süre " + rescued.ToString("0.000") + " sn");
            }
            finally
            {
                DiskQueue.Hindrance = delegate { };
            }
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
                // It begins with the first picture of a whole second, and that comes soon.
                int first = 0;
                while (f.Shown[first].Key < from || first > 0 && f.Shown[first].Key / Second == f.Shown[first - 1].Key / Second) first++;
                if (f.Shown[first].Key - from > 3 * Second / 10)
                {
                    fine = false;
                    text += " (ilk kare " + ((f.Shown[first].Key - from) / 1e7).ToString("0.000") + " sn geç)";
                }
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
                        bool isFound = best > 0.7;
                        fine &= isFound && Math.Abs(shift) <= 1;
                        text += " " + (isFound ? shift.ToString() : "YOK (" + t.ToString("0.00") + " sn, benzerlik " + best.ToString("0.00") + ")");
                    }
                }
            }
            Check(fine, text.TrimStart());
        }
    }
}
