using System;
using System.Diagnostics;
using System.Threading;
using Kadraj.Live;
using Kadraj.Media;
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
