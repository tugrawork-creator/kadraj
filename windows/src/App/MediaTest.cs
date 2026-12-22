using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Kadraj.Capture;
using Kadraj.Media;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.App
{
    /// <summary>
    /// --media-test: writes numbered pictures and clicks with every encoder that there is, reads them again and compares.
    /// </summary>
    sealed class MediaTest
    {
        const int Bars = 12;
        readonly string folder;
        readonly Gpu gpu;
        readonly FrameRenderer renderer;
        /// <summary>Pictures per second; 0 = with gaps, as a recording has them.</summary>
        int even;
        int problems;

        MediaTest(string folder, Gpu gpu)
        {
            this.folder = folder;
            this.gpu = gpu;
            renderer = new FrameRenderer(gpu);
        }

        public static int Run(string folder)
        {
            Directory.CreateDirectory(folder);
            using (Gpu gpu = new Gpu())
            {
                Console.WriteLine(gpu.Name + (gpu.IsSoftware ? " (yazılım)" : ""));
                MediaTest t = new MediaTest(folder, gpu);
                t.Sound();
                t.Levels();
                t.Channels();
                t.Pictures(VideoCodec.H264, 1280, 720, 150);
                t.Pictures(VideoCodec.H264, 1920, 1080, 150);
                t.Pictures(VideoCodec.H264, 3840, 2160, 90);
                t.Pictures(VideoCodec.Hevc, 1920, 1080, 150);
                t.Interrupted();
                t.Endings(gpu.IsSoftware ? 16 : 48);
                t.renderer.Dispose();
                Console.WriteLine(t.problems == 0 ? "TÜMÜ GEÇTİ" : t.problems + " SORUN");
                return t.problems == 0 ? 0 : 1;
            }
        }

        /// <summary>--encoder-test: many encoders that are ended at every possible moment.</summary>
        public static int RunEndings(int rounds)
        {
            using (Gpu gpu = new Gpu())
            {
                Console.WriteLine(gpu.Name + (gpu.IsSoftware ? " (yazılım)" : ""));
                MediaTest t = new MediaTest("", gpu);
                t.Endings(rounds);
                t.renderer.Dispose();
                Console.WriteLine(t.problems == 0 ? "TÜMÜ GEÇTİ" : t.problems + " SORUN");
                return t.problems == 0 ? 0 : 1;
            }
        }

        /// <summary>--media-info: what our readers make of a file.</summary>
        public static int Inspect(string path)
        {
            Mp4Info info = Mp4Info.Read(path);
            Func<System.Collections.Generic.List<FilmPart>, string> parts = list => string.Join(", ", list.ConvertAll(p => p.Begin.ToString("0.0000") + " (dosyada " + (p.Begin + p.Skip).ToString("0.0000") + ")"));
            Console.WriteLine("Dosya: " + info.Width + "x" + info.Height + ", görüntünün bölümleri: " + parts(info.VideoParts) + "; sesin: " + parts(info.AudioParts));
            using (Gpu gpu = new Gpu())
            {
                try
                {
                    using (VideoReader reader = new VideoReader(gpu, path))
                    {
                        Console.WriteLine("Görüntü: " + reader.Width + "x" + reader.Height + ", " + reader.Duration.ToString("0.0000") + " sn");
                        string times = "";
                        for (double t = 0, last = -1; t < 1 && times.Length < 80; t += 0.004)
                        {
                            VideoPicture p = reader.At(t);
                            if (p == null || p.Time == last) continue;
                            last = p.Time;
                            times += " " + last.ToString("0.0000");
                        }
                        Console.WriteLine("İlk kareler:" + times);
                    }
                }
                catch (System.Runtime.InteropServices.COMException e)
                {
                    Console.WriteLine("Görüntü yok: " + e.Message);
                }
            }
            using (AudioReader reader = AudioReader.Open(path))
            {
                if (reader == null)
                {
                    Console.WriteLine("Ses yok");
                    return 0;
                }
                float[] second = new float[AudioReader.Rate * 2];
                string peaks = "";
                for (int s = 0; s < 5; s++)
                {
                    reader.Read(s * AudioReader.Rate, second, 0, AudioReader.Rate);
                    int at = 0;
                    for (int i = 0; i < AudioReader.Rate; i++) if (Math.Abs(second[i * 2]) > Math.Abs(second[at * 2])) at = i;
                    peaks += " " + (s * AudioReader.Rate + at) + " (" + second[at * 2].ToString("0.00") + ")";
                }
                Console.WriteLine("Ses: " + reader.SourceChannels + " kanal, en yüksek örnekler:" + peaks);
            }
            return 0;
        }

        void Check(bool fine, string what)
        {
            if (!fine) problems++;
            Console.WriteLine((fine ? "  tamam  " : "  HATA   ") + what);
        }

        // ------------------------------------------------------------------ Pictures

        /// <summary>Bars at the top say the number, colours below can be compared.</summary>
        public static byte[] Picture(int number, int w, int h)
        {
            byte[] p = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
            {
                bool top = y < h / 4;
                for (int x = 0; x < w; x++)
                {
                    int i = (y * w + x) * 4;
                    if (top)
                    {
                        byte v = (number >> x * Bars / w & 1) != 0 ? (byte)235 : (byte)20;
                        p[i] = p[i + 1] = p[i + 2] = v;
                    }
                    else
                    {
                        p[i] = (byte)(x * 255 / w);
                        p[i + 1] = (byte)((y - h / 4) * 255 / (h - h / 4));
                        p[i + 2] = (byte)(255 - x * 255 / w);
                    }
                    p[i + 3] = 255;
                }
            }
            return p;
        }

        /// <summary>Irregular times like in a screen recording: after every tenth picture nothing changes for a while.</summary>
        static long TimeOf(int n)
        {
            return (long)((n + n / 10 * 7) / 60.0 * 10000000);
        }

        int Encode(Mp4Writer file, VideoCodec codec, int w, int h, int count, bool recording, out string name, out double seconds)
        {
            Mp4Writer.Track track = file.AddVideo(codec, w, h);
            object gate = new object();
            int packets = 0;
            VideoSettings s = new VideoSettings { Codec = codec, Width = w, Height = h, BitRate = w * h * 8.0, Quality = recording ? 75 : 0 };
            Surface[] pictures = new Surface[8];
            for (int i = 0; i < pictures.Length; i++) pictures[i] = null;
            using (VideoEncoder encoder = new VideoEncoder(gpu, s, delegate(Packet p)
            {
                lock (gate)
                {
                    file.WriteVideo(track, p);
                    packets++;
                }
            }))
            {
                name = encoder.Name;
                Stopwatch clock = new Stopwatch();
                for (int n = 0; n < count; n++)
                {
                    using (Surface picture = gpu.CreatePicture(Picture(n, w, h), w, h))
                    {
                        clock.Start();
                        EncoderFrame f = encoder.Rent(true);
                        lock (gpu.Sync) FrameRenderer.ToNv12(gpu, picture, f.Luma, f.Chroma);
                        encoder.Encode(f, even > 0 ? n * 10000000L / even : TimeOf(n));
                        clock.Stop();
                    }
                }
                clock.Start();
                encoder.Finish();
                seconds = clock.Elapsed.TotalSeconds;
            }
            return packets;
        }

        /// <summary>
        /// Ends encoders when they are done and in the middle of their work, busy and waiting. Drivers wait for themselves
        /// or take the whole process along if they are asked for it in the wrong moment.
        /// </summary>
        void Endings(int rounds)
        {
            Console.WriteLine("Bitirme ve durdurma");
            Random random = new Random(7);
            bool hasHevc = VideoEncoder.MostRows(gpu, VideoCodec.Hevc) > 0;
            long[] longest = new long[2];
            int missing = 0, slow = 0;
            Surface[] pictures = { gpu.CreatePicture(Picture(5, 1280, 720), 1280, 720), gpu.CreatePicture(Picture(6, 3840, 2160), 3840, 2160) };
            for (int i = 0; i < rounds; i++)
            {
                Surface picture = pictures[i / 2 % 2];
                bool isStopped = i / 4 % 2 == 1;
                int count = random.Next(0, 24), pause = random.Next(3) == 0 ? random.Next(1, 20) : 0, packets = 0;
                int load = gpu.IsSoftware || random.Next(2) == 0 ? 1 : random.Next(2, 60);
                bool isHardware;
                VideoSettings s = new VideoSettings { Codec = i % 2 == 1 && hasHevc ? VideoCodec.Hevc : VideoCodec.H264, Width = picture.Width, Height = picture.Height, BitRate = 2e7 };
                Stopwatch clock = new Stopwatch();
                using (VideoEncoder encoder = new VideoEncoder(gpu, s, delegate { packets++; }))
                {
                    isHardware = encoder.IsHardware;
                    for (int n = 0; n < count; n++)
                    {
                        EncoderFrame f = encoder.Rent(true);
                        // Pictures of an export keep the graphics card busy for a while, too.
                        lock (gpu.Sync) for (int k = 0; k < load; k++) FrameRenderer.ToNv12(gpu, picture, f.Luma, f.Chroma);
                        encoder.Encode(f, n * 10000000L / 60);
                        if (pause > 0) Thread.Sleep(pause);
                    }
                    clock.Start();
                    if (!isStopped)
                    {
                        encoder.Finish();
                        if (packets != count) missing++;
                    }
                }
                long time = clock.ElapsedMilliseconds;
                longest[isStopped ? 1 : 0] = Math.Max(longest[isStopped ? 1 : 0], time);
                // The processor may need a while for the last pictures.
                if (time < (isHardware ? 1500 : 10000)) continue;
                slow++;
                Console.WriteLine("  " + time + " ms: " + (isStopped ? "durdurma" : "bitirme") + ", " + s.Codec + " " + s.Width + "x" + s.Height + ", " + count + " kare, ara " + pause + " ms, yük " + load);
            }
            foreach (Surface p in pictures) p.Dispose();
            Check(missing == 0, rounds + " kez, kare eksik kalan " + missing);
            Check(slow == 0, "en uzun bitirme " + longest[0] + " ms, durdurma " + longest[1] + " ms");
        }

        /// <summary>A video whose pictures say their number, with the same distance between all of them.</summary>
        public static void WriteNumbered(Gpu gpu, string path, int w, int h, int fps, int count)
        {
            using (Mp4Writer file = Mp4Writer.Export(path, count / (double)fps, fps, fps, false))
            {
                string name;
                double seconds;
                MediaTest t = new MediaTest("", gpu);
                t.even = fps;
                t.Encode(file, VideoCodec.H264, w, h, count, false, out name, out seconds);
                file.Finish(count / (double)fps);
                t.renderer.Dispose();
            }
        }

        /// <summary>The number in a drawn picture (BGRA).</summary>
        public static int NumberIn(byte[] p, int w, int h)
        {
            int number = 0;
            for (int b = 0; b < Bars; b++)
                if (p[(h / 8 * w + (2 * b + 1) * w / Bars / 2) * 4] > 128) number |= 1 << b;
            return number;
        }

        void Pictures(VideoCodec codec, int w, int h, int count)
        {
            if (VideoEncoder.MostRows(gpu, codec) < h)
            {
                Console.WriteLine(codec + ": bu bilgisayarda kodlayıcı yok");
                return;
            }
            string path = Path.Combine(folder, codec + "-" + h + ".mp4"), name;
            double seconds, end = TimeOf(count) / 1e7;
            int packets;
            using (Mp4Writer file = Mp4Writer.Export(path, end, 60, 60, false))
            {
                packets = Encode(file, codec, w, h, count, false, out name, out seconds);
                file.Finish(end);
            }
            Console.WriteLine(codec + " " + w + "x" + h + ": " + name + ", " + (count / seconds).ToString("0") + " kare/sn, " + (new FileInfo(path).Length / 1e6).ToString("0.0") + " MB");
            Check(packets == count, packets + " / " + count + " kare");
            Read(path, w, h, count, end);
        }

        void Read(string path, int w, int h, int count, double end)
        {
            Project p = Project.New("Deneme", end, new ScreenSource { PixelWidth = w, PixelHeight = h }, null);
            p.Style.Padding = 0;
            p.Style.CornerRadius = 0;
            p.Style.ShadowOpacity = 0;
            p.CursorStyle.Visible = false;
            Scene scene = new Scene(p, new RecordingEvents(), w, h, null);
            using (VideoReader reader = new VideoReader(gpu, path))
            using (Surface canvas = gpu.CreateCanvas(w, h))
            {
                Check(reader.Width == w && reader.Height == h, "boyut " + reader.Width + "x" + reader.Height);
                Check(Math.Abs(reader.Duration - end) < 0.02, "süre " + reader.Duration.ToString("0.000") + " / " + end.ToString("0.000"));
                int wrong = 0, worst = 0;
                Stopwatch clock = Stopwatch.StartNew();
                for (int n = 0; n < count; n++)
                {
                    int difference;
                    if (NumberAt(reader, scene, canvas, TimeOf(n) / 1e7, n, out difference) != n) wrong++;
                    worst = Math.Max(worst, difference);
                }
                Check(wrong == 0, "sırayla okuma: " + wrong + " yanlış kare, " + (clock.ElapsedMilliseconds / count) + " ms/kare");
                Check(worst <= 6, "en büyük renk farkı " + worst);
                Random random = new Random(1);
                wrong = 0;
                for (int i = 0; i < 25; i++)
                {
                    // Also in the middle of the time that a picture stays.
                    int n = random.Next(count), difference;
                    double from = TimeOf(n) / 1e7, to = TimeOf(n + 1) / 1e7;
                    if (NumberAt(reader, scene, canvas, from + (to - from) * random.NextDouble() * 0.9, n, out difference) != n) wrong++;
                }
                Check(wrong == 0, "atlayarak okuma: " + wrong + " yanlış kare");
                NumberAt(reader, scene, canvas, end + 5, count - 1, out worst);
                Check(reader.At(end + 5) != null && NumberAt(reader, scene, canvas, end + 5, count - 1, out worst) == count - 1, "sondan sonrası");
                Check(NumberAt(reader, scene, canvas, 0, 0, out worst) == 0, "başa dönüş");
            }
        }

        int NumberAt(VideoReader reader, Scene scene, Surface canvas, double time, int expected, out int difference)
        {
            difference = 0;
            VideoPicture picture = reader.At(time);
            if (picture == null) return -1;
            renderer.Draw(scene, picture, null, time, canvas);
            byte[] p = gpu.ReadPixels(canvas);
            int w = canvas.Width, h = canvas.Height, number = NumberIn(p, w, h);
            byte[] original = Picture(expected, w, h);
            for (int y = h * 3 / 8; y < h; y += h / 9)
                for (int x = w / 20; x < w; x += w / 11)
                    for (int c = 0; c < 3; c++)
                        difference = Math.Max(difference, Math.Abs(p[(y * w + x) * 4 + c] - original[(y * w + x) * 4 + c]));
            return number;
        }

        /// <summary>A recording that stops in the middle, as after a crash.</summary>
        void Interrupted()
        {
            string path = Path.Combine(folder, "yarim.mp4"), name;
            double seconds;
            const int count = 130;
            using (Mp4Writer file = Mp4Writer.Recording(path, true)) Encode(file, VideoCodec.H264, 1280, 720, count, true, out name, out seconds);
            Console.WriteLine("Yarım kalan kayıt");
            using (FileStream s = new FileStream(Mp4Writer.IndexPath(path), FileMode.Open)) s.SetLength(s.Length - 700);
            double length = Mp4Writer.Recover(path);
            Check(length > 2, "kurtarılan süre " + length.ToString("0.000"));
            int rescued = 0;
            while (TimeOf(rescued) / 1e7 < length - 0.001) rescued++;
            Read(path, 1280, 720, rescued, length);
            Check(!File.Exists(Mp4Writer.IndexPath(path)), "dizin dosyası silindi");
        }

        // ------------------------------------------------------------------ Sound

        void Sound()
        {
            Console.WriteLine("AAC");
            foreach (int channels in new[] { 2, 1 })
            {
                string path = Path.Combine(folder, "ses-" + channels + ".mp4");
                const int frames = 48000 * 4 + 333;
                int[] clicks = { 5000, 48000, 100000, 150001, 190000 };
                using (Mp4Writer file = Mp4Writer.Export(path, frames / 48000.0, 60, 60, true))
                {
                    Mp4Writer.Track track = null;
                    using (AudioEncoder encoder = new AudioEncoder(channels, 192000, delegate(byte[] data, long first) { file.WriteAudio(track, data, first); }))
                    {
                        track = file.AddAudio(AudioEncoder.Rate, channels, encoder.Configuration, AudioEncoder.Priming);
                        float[] samples = new float[frames * channels];
                        foreach (int c in clicks)
                            for (int i = 0; i < 400; i++)
                                for (int k = 0; k < channels; k++) samples[(c + i) * channels + k] = (float)(0.8 * Math.Sin(i * 0.13) * Math.Exp(-i / 90.0));
                        encoder.Write(samples, frames);
                        encoder.Finish();
                    }
                    file.Finish(frames / 48000.0);
                }
                using (AudioReader reader = AudioReader.Open(path))
                {
                    Check(reader != null && reader.SourceChannels == channels, channels + " kanal");
                    if (reader == null) continue;
                    float[] all = new float[(frames + 48000) * 2];
                    reader.Read(0, all, 0, frames + 48000);
                    string places = "";
                    int worst = 0;
                    foreach (int c in clicks)
                    {
                        int shift = Shift(all, c);
                        places += " " + shift;
                        worst = Math.Max(worst, Math.Abs(shift));
                    }
                    Check(worst <= 2, "kaymalar (örnek):" + places);
                    // The same again, but jumping there.
                    places = "";
                    worst = 0;
                    foreach (int i in new[] { 3, 0, 4, 2, 1 })
                    {
                        float[] part = new float[6000 * 2];
                        reader.Read(clicks[i] - 2000, part, 0, 6000);
                        int shift = Shift(part, 2000);
                        places += " " + shift;
                        worst = Math.Max(worst, Math.Abs(shift));
                    }
                    Check(worst <= 2, "atlayarak:" + places);
                    // Wherever in a block of the encoder a jump ends, the sound is the one of the first reading, to the sample.
                    double difference = 0;
                    for (int i = 0; i < 60; i++)
                    {
                        float[] part = new float[2500 * 2];
                        int from = clicks[i % 2 == 0 ? 1 : 3] - 100 - i * 19;
                        reader.Read(from, part, 0, 2500);
                        for (int k = 0; k < part.Length; k++) difference = Math.Max(difference, Math.Abs(part[k] - all[from * 2 + k]));
                    }
                    Check(difference < 0.01, "60 atlamada aynı ses, en büyük fark " + difference.ToString("0.0000"));
                }
            }
        }

        /// <summary>The two sounds of a recording together: a quiet game that is raised beside a voice, and a voice raised too far.</summary>
        void Levels()
        {
            Console.WriteLine("Ses düzeyleri");
            Project p = Project.New("Ses", 3, new ScreenSource { File = Tone("oyun.mp4", 440, 0.03), PixelWidth = 1280, PixelHeight = 720, HasSystemAudio = true },
                new CameraSource { File = Tone("konusma.mp4", 880, 0.4), HasVideo = false, HasAudio = true });
            Mixed(p, 0.03, 0.4);
            p.Audio.SystemVolume = AudioSettings.Loudest;
            Mixed(p, 0.12, 0.4);
            // From a damaged project.
            p.Audio.SystemVolume = 900;
            Mixed(p, 0.12, 0.4);
            p.Audio.SystemMuted = true;
            Mixed(p, 0, 0.4);
            // 1.6 would be over the top: what comes out is bent, and nowhere cut off.
            p.Audio.MicVolume = AudioSettings.Loudest;
            float[] loud = Mix(p);
            double top = loud.Max(v => Math.Abs((double)v));
            Check(top > 0.95 && top < 1, "çok yükseltilen ses sınırın altında kalıyor: en yüksek " + top.ToString("0.000"));
        }

        /// <summary>A device with more than two channels: what is in front stays as loud as it is, and nothing gets over the top.</summary>
        void Channels()
        {
            Console.WriteLine("Çok kanallı aygıtlar");
            Check(Surround.Of(2, 3) == null && Surround.Of(1, 4) == null && Surround.Of(8, 0) == null && Surround.Of(8, 0x3F) == null && Surround.Of(6, 0x3C) == null && Surround.Of(18, 0xFFFFFFFF) == null, "iki kanal ve bilinmeyen düzen Windows'a kalıyor");
            foreach (uint mask in new uint[] { 0x33, 0x3F, 0x60F, 0x63F, 0xFF, 0x2D63F })
            {
                int n = 0;
                for (uint m = mask; m != 0; m >>= 1) n += (int)(m & 1);
                const int frames = 480;
                float[] all = new float[frames * n], stereo = new float[frames * 2];
                for (int i = 0; i < frames; i++)
                {
                    all[i * n] = (float)Math.Sin(i * 0.1);
                    all[i * n + 1] = (float)Math.Cos(i * 0.1);
                }
                Surround s = Surround.Of(n, mask);
                s.Fold(all, frames, stereo);
                bool isSame = true;
                for (int i = 0; i < frames; i++) isSame &= stereo[i * 2] == all[i * n] && stereo[i * 2 + 1] == all[i * n + 1];
                // All of them as loud as possible, then only quiet stereo again.
                for (int i = 0; i < all.Length; i++) all[i] = 1;
                s.Fold(all, frames, stereo);
                float top = stereo.Max();
                s.Fold(all, frames, stereo);
                float bottom = stereo.Min();
                for (int i = 0; i < all.Length; i++) all[i] = i % n < 2 ? 0.1f : 0;
                int blocks = 0;
                do s.Fold(all, frames, stereo);
                while (++blocks < 1000 && stereo[frames * 2 - 1] < 0.0999f);
                Check(isSame && top <= 1 && bottom > 0.99 && blocks > 50 && blocks < 700, n + " kanal: stereo olduğu gibi, en yüksek " + top.ToString("0.000") + ", eski düzeyine " + blocks / 100.0 + " saniyede dönüyor");
            }
        }

        void Mixed(Project p, double game, double voice)
        {
            float[] sound = Mix(p);
            double g = Strength(sound, 440), v = Strength(sound, 880);
            Check(Math.Abs(g - game) < 0.004 && Math.Abs(v - voice) < 0.02, "oyun " + g.ToString("0.000") + " (beklenen " + game.ToString("0.000") + "), mikrofon " + v.ToString("0.000"));
        }

        /// <summary>Two seconds out of the middle.</summary>
        float[] Mix(Project p)
        {
            using (AudioMix mix = new AudioMix(p, folder))
            {
                float[] sound = new float[96000 * 2];
                mix.Seek(24000);
                for (int at = 0; at < 96000; at += 960)
                {
                    float[] part = new float[960 * 2];
                    mix.Read(part, 960);
                    Array.Copy(part, 0, sound, at * 2, part.Length);
                }
                return sound;
            }
        }

        /// <summary>The amplitude of a tone in the left channel.</summary>
        internal static double Strength(float[] stereo, double pitch)
        {
            double sine = 0, cosine = 0;
            int count = stereo.Length / 2;
            for (int i = 0; i < count; i++)
            {
                double angle = 2 * Math.PI * pitch * i / 48000;
                sine += stereo[i * 2] * Math.Sin(angle);
                cosine += stereo[i * 2] * Math.Cos(angle);
            }
            return 2 * Math.Sqrt(sine * sine + cosine * cosine) / count;
        }

        /// <summary>A file of three seconds with nothing but one tone in it.</summary>
        string Tone(string name, double pitch, double amplitude)
        {
            const int frames = 48000 * 3;
            float[] samples = new float[frames];
            for (int i = 0; i < frames; i++) samples[i] = (float)(amplitude * Math.Sin(2 * Math.PI * pitch * i / 48000));
            using (Mp4Writer file = Mp4Writer.Export(Path.Combine(folder, name), 3, 60, 60, true))
            {
                Mp4Writer.Track track = null;
                using (AudioEncoder encoder = new AudioEncoder(1, 128000, delegate(byte[] data, long first) { file.WriteAudio(track, data, first); }))
                {
                    track = file.AddAudio(AudioEncoder.Rate, 1, encoder.Configuration, AudioEncoder.Priming);
                    encoder.Write(samples, frames);
                    encoder.Finish();
                }
                file.Finish(3);
            }
            return name;
        }

        /// <summary>How far the click that should begin at this frame has moved.</summary>
        static int Shift(float[] stereo, int expected)
        {
            double best = 0;
            int at = int.MinValue;
            for (int s = -1900; s <= 3000; s++)
            {
                double sum = 0;
                for (int i = 0; i < 400; i += 3)
                {
                    int k = (expected + s + i) * 2;
                    if (k >= 0 && k < stereo.Length) sum += stereo[k] * Math.Sin(i * 0.13) * Math.Exp(-i / 90.0);
                }
                if (sum > best)
                {
                    best = sum;
                    at = s;
                }
            }
            return at;
        }
    }
}
