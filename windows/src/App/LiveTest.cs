using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using Kadraj.Capture;
using Kadraj.Live;
using Kadraj.Library;
using Kadraj.Media;
using Kadraj.Models;
using Kadraj.Recorder;
using Kadraj.Rendering;

namespace Kadraj.App
{
    /// <summary>
    /// --live-test: sends a stream of moving colours and a tone in real time, as a recording would, to an RTMP address.
    /// With a server on this computer (for example "ffmpeg -listen 1 -i rtmp://127.0.0.1/live/test -c copy out.flv") it
    /// shows that the stream arrives whole, without anybody's account. The key is never printed.
    /// </summary>
    static class LiveTest
    {
        public static int Run(string url, int seconds, string key)
        {
            const int width = 1280, height = 720, fps = 30;
            RtmpAddress address = RtmpAddress.Parse(url);
            Console.WriteLine("Yayın: " + address.TcUrl + ", " + seconds + " s");
            LiveSettings settings = new LiveSettings { Width = width, Height = height, Fps = fps, VideoBitRate = 4.5e6 };
            int failures = 0;
            using (Gpu gpu = new Gpu())
            using (AudioEncoder audioEncoderForConfig = new AudioEncoder(2, settings.AudioBitRate, delegate(byte[] d, long f) { }))
            using (LiveOutput live = new LiveOutput(address, key, settings, audioEncoderForConfig.Configuration))
            using (AudioEncoder audio = new AudioEncoder(2, settings.AudioBitRate, live.AddAudio))
            using (VideoEncoder video = new VideoEncoder(gpu, new VideoSettings { Codec = VideoCodec.H264, Width = width, Height = height, Fps = fps, BitRate = settings.VideoBitRate, Constant = true, KeyframeInterval = 2 * fps }, live.AddVideo))
            {
                Console.WriteLine("Kodlayıcı: " + video.Name);
                byte[] pixels = new byte[width * height * 4];
                float[] tone = new float[AudioEncoder.Rate / fps * 2];
                long sample = 0;
                Stopwatch clock = Stopwatch.StartNew();
                int count = seconds * fps;
                for (int n = 0; n < count; n++)
                {
                    Paint(pixels, width, height, n);
                    using (Surface picture = gpu.CreatePicture(pixels, width, height))
                    {
                        EncoderFrame f = video.Rent(true);
                        lock (gpu.Sync) FrameRenderer.ToNv12(gpu, picture, f.Luma, f.Chroma);
                        video.Encode(f, n * 10000000L / fps, live.WantsKey && n % fps == 0);
                    }
                    for (int i = 0; i < tone.Length / 2; i++, sample++)
                    {
                        float v = (float)(0.2 * Math.Sin(2 * Math.PI * (n / fps % 2 == 0 ? 440 : 660) * sample / AudioEncoder.Rate));
                        tone[2 * i] = v;
                        tone[2 * i + 1] = v;
                    }
                    audio.Write(tone, tone.Length / 2);
                    if (n % fps == 0)
                        Console.WriteLine(n / fps + " s: " + live.State + ", " + live.BytesSent / 1024 + " KB, " + live.Behind + " ms geride, " + live.DroppedPictures + " kare düştü" +
                            (live.Problem != null ? " (" + live.Problem + ")" : ""));
                    if (live.State == LiveState.Failed) break;
                    long due = (n + 1) * 1000L / fps;
                    long wait = due - clock.ElapsedMilliseconds;
                    if (wait > 0) Thread.Sleep((int)wait);
                }
                video.Finish();
                audio.Finish();
                live.Finish();
                Console.WriteLine("Bitti: " + live.State + ", " + live.BytesSent / 1024 + " KB, " + live.DroppedPictures + " kare düştü, " + live.Reconnects + " kez yeniden bağlandı" +
                    (live.Problem != null ? " (" + live.Problem + ")" : ""));
                if (live.State != LiveState.Ended) failures++;
            }
            return failures;
        }

        /// <summary>
        /// A whole recording of a window that nobody sees, with a "camera" that is a video file, streamed while it is saved.
        /// No microphone and no sound of the computer are heard.
        /// </summary>
        public static int RunSession(string url, int seconds, string key, string folder)
        {
            Directory.CreateDirectory(folder);
            string cameraFile = Path.Combine(folder, "kamera.mp4");
            using (Gpu gpu = new Gpu()) MediaTest.WriteNumbered(gpu, cameraFile, 1280, 720, 30, (seconds + 8) * 30);
            ProjectStore store = new ProjectStore(Path.Combine(folder, "Kadraj"));
            TestWindow window = TestWindow.Open(0, false, true);
            RecordingOptions o = new RecordingOptions { Source = CaptureSource.Window(window.Window), SystemAudio = false, Fps = 30, Countdown = false };
            o.Live = new LiveTarget { Url = url, Key = key, Name = "Deneme" };
            o.Live.Settings.Fps = 30;
            Guid id = Guid.NewGuid();
            int failures = 0;
            bool wasLive = false;
            Console.WriteLine("Kayıt ve yayın: " + RtmpAddress.Parse(url).TcUrl + ", " + seconds + " s");
            RecordingSession s = new RecordingSession(id, o, store.MakeFolder(id), new CameraCapture("file:" + cameraFile, 30));
            try
            {
                s.WaitForDevices(3000);
                s.Begin();
                if (s.LiveFailure != null) Console.WriteLine("Yayın başlamadı: " + s.LiveFailure);
                for (int n = 0; n < seconds * 10; n++)
                {
                    RecordingStatus st = s.Poll();
                    if (st.Live == LiveState.Live) wasLive = true;
                    if (n % 10 == 0)
                        Console.WriteLine(n / 10 + " s: " + st.Live + ", " + st.LiveRate.ToString("0.0") + " Mb/sn, " + st.LiveDropped + " kare gitmedi" +
                            (st.Warning != null ? ", uyarı: " + st.Warning : "") + (st.LiveProblem != null ? " (" + st.LiveProblem + ")" : ""));
                    Thread.Sleep(100);
                }
                Stopwatch ending = Stopwatch.StartNew();
                double length = s.Clock.Length / (double)RecordingClock.Second;
                RecordingResult r = s.Finish();
                Exception problem = r.Project == null ? null : store.Save(r.Project);
                s.Close(r.Project != null && problem == null);
                Console.WriteLine("Kayıt bitti: " + ending.ElapsedMilliseconds + " ms, " + (r.Project != null ? r.Project.Duration.ToString("0.00") + " s, kamera " + r.Project.HasCameraVideo : "proje yok " + r.Reason));
                if (!wasLive) { failures++; Console.WriteLine("HATA: yayın hiç başlamadı"); }
                if (r.Project == null || problem != null || Math.Abs(r.Project.Duration - length) > 0.3) { failures++; Console.WriteLine("HATA: kayıt " + problem + ", süre " + length.ToString("0.00")); }
                if (s.Live != null) { failures++; Console.WriteLine("HATA: yayın kayıtla bitmedi"); }
            }
            finally
            {
                window.End();
            }
            Console.WriteLine(failures == 0 ? "TÜMÜ GEÇTİ" : failures + " SORUN");
            return failures;
        }

        /// <summary>
        /// The whole way of a stream without screen, camera or microphone: a painted "screen" goes through LiveSession,
        /// which draws it with the style of a fresh recording (background, corners, shadow) and mixes a tone in.
        /// </summary>
        public static int RunScene(string url, int seconds, string key)
        {
            const int width = 1280, height = 800, fps = 30;
            RtmpAddress address = RtmpAddress.Parse(url);
            LiveSettings settings = new LiveSettings { Width = 1920, Height = 1080, Fps = fps, VideoBitRate = 6e6 };
            Project look = RecordingRebuilder.MakeProject(Guid.NewGuid(), Timestamp.Now, seconds,
                new ScreenSource { PixelWidth = width, PixelHeight = height, Scale = 1, Kind = "display", Title = "Deneme" }, null, new RecordingEvents());
            Console.WriteLine("Sahneli yayın: " + address.TcUrl + ", " + seconds + " s, " + settings.Width + "x" + settings.Height);
            int failures = 0;
            using (Gpu gpu = new Gpu())
            {
                byte[] pixels = new byte[width * height * 4];
                Paint(pixels, width, height, 0);
                Surface current;
                lock (gpu.Sync) current = gpu.CreatePicture(pixels, width, height);
                using (LiveSession live = new LiveSession(gpu, delegate { return current; }, width, height, null, null, null, look, settings, address, key))
                {
                    float[] tone = new float[AudioEncoder.Rate / fps * 2];
                    long sample = 0;
                    Stopwatch clock = Stopwatch.StartNew();
                    for (int n = 0; n < seconds * fps; n++)
                    {
                        Paint(pixels, width, height, n);
                        Surface next = gpu.CreatePicture(pixels, width, height);
                        lock (gpu.Sync)
                        {
                            current.Dispose();
                            current = next;
                        }
                        for (int i = 0; i < tone.Length / 2; i++, sample++)
                            tone[2 * i] = tone[2 * i + 1] = (float)(0.2 * Math.Sin(2 * Math.PI * 440 * sample / AudioEncoder.Rate));
                        live.Mixer.Computer(tone, tone.Length / 2, 2, 0);
                        LiveOutput o = live.Output;
                        if (n % fps == 0)
                            Console.WriteLine(n / fps + " s: " + o.State + ", " + o.BytesSent / 1024 + " KB, " + o.Behind + " ms geride, " + o.DroppedPictures + " kare düştü, " + live.Skipped + " atlandı" +
                                (o.Problem != null ? " (" + o.Problem + ")" : ""));
                        if (o.State == LiveState.Failed) break;
                        long wait = (n + 1) * 1000L / fps - clock.ElapsedMilliseconds;
                        if (wait > 0) Thread.Sleep((int)wait);
                    }
                    live.Finish();
                    LiveOutput end = live.Output;
                    Console.WriteLine("Bitti: " + end.State + ", " + end.BytesSent / 1024 + " KB, " + end.DroppedPictures + " kare düştü, " + live.Skipped + " atlandı");
                    if (end.State != LiveState.Ended) failures++;
                }
                lock (gpu.Sync) current.Dispose();
            }
            return failures;
        }

        /// <summary>Bars that move, and a square that runs across: dropped or doubled pictures are easy to see.</summary>
        static void Paint(byte[] p, int width, int height, int n)
        {
            int shift = n * 8;
            for (int y = 0; y < height; y++)
            {
                int row = y * width * 4;
                for (int x = 0; x < width; x++)
                {
                    int band = ((x + shift) / 160) % 6;
                    int at = row + x * 4;
                    p[at] = (byte)(band == 0 || band == 3 ? 230 : 40);
                    p[at + 1] = (byte)(band == 1 || band == 4 ? 220 : 60);
                    p[at + 2] = (byte)(band == 2 || band == 5 ? 240 : 80);
                    p[at + 3] = 255;
                }
            }
            int sx = (n * 12) % (width - 120), sy = height / 2 - 60;
            for (int y = sy; y < sy + 120; y++)
                for (int x = sx; x < sx + 120; x++)
                {
                    int at = (y * width + x) * 4;
                    p[at] = p[at + 1] = p[at + 2] = 255;
                }
        }
    }
}
