using System;
using System.Collections.Generic;
using System.IO;
using Kadraj.Media;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.App
{
    /// <summary>
    /// "--make-sample": a recording of twelve seconds that nobody had to make, with a screen, a camera, a voice, clicks,
    /// marks and a text. The numbers in the pictures count them, and the voice hums wherever the text has a word.
    /// </summary>
    static class SampleTools
    {
        const double Length = 12;
        public const int Fps = 30;

        public static int Make(string folder)
        {
            string project = Path.Combine(folder, Project.FileName);
            if (Directory.Exists(folder) && Directory.GetFileSystemEntries(folder).Length > 0)
            {
                Console.WriteLine("Klasör boş değil; üzerine yazılmaz: " + folder);
                return 1;
            }
            Directory.CreateDirectory(folder);
            Transcript text = Text();
            Project p = Project.New("Örnek Kayıt", Length, new ScreenSource { File = "screen.mp4", PixelWidth = 1280, PixelHeight = 720, Scale = 1, Title = "Örnek" },
                new CameraSource { File = "camera.mp4", PixelWidth = 640, PixelHeight = 480 });
            using (Gpu gpu = new Gpu())
            {
                // The computer is quiet, and louder for a moment.
                WriteFilm(gpu, Path.Combine(folder, p.Screen.File), 1280, 720, Length, n => MediaTest.Picture(n, 1280, 720), delegate(double t) { return Math.Sin(t * 1400) * (t > 7.5 && t < 8 ? 0.05 : 0.004); });
                WriteFilm(gpu, Path.Combine(folder, p.Camera.File), 640, 480, Length, n => MediaTest.Picture(n, 640, 480), delegate(double t) { return Voice(text, t); });
            }
            Events().Save(Path.Combine(folder, Project.EventsFileName));
            Files.WriteSafely(Path.Combine(folder, Project.TranscriptFileName), Json.Write(Json.From(text)));
            Files.WriteSafely(project, Json.Write(Json.From(p)));
            Console.WriteLine("Hazır: " + folder);
            return 0;
        }

        static Transcript Text()
        {
            Transcript t = new Transcript { Language = "tr", Engine = "kadraj" };
            t.Covered.Add(new Passage { Start = 0, End = Length });
            Add(t, 0.2, 4.4, "Merhaba, bugün size Kadraj ile ekran kaydı almayı göstereceğim.");
            Add(t, 5.6, 8.4, "Önce ekranı kaydediyoruz, sonra da metinden kesiyoruz.");
            Add(t, 9.7, 11.5, "Hadi başlayalım ve bakalım nasıl oluyor.");
            return t;
        }

        /// <summary>As long words as fit between these moments, with a little air between them.</summary>
        static void Add(Transcript t, double start, double end, string sentence)
        {
            string[] words = sentence.Split(' ');
            double length = (end - start) / words.Length;
            SpokenSentence s = new SpokenSentence();
            for (int i = 0; i < words.Length; i++) s.Words.Add(new SpokenWord { Text = words[i], Start = Math.Round(start + i * length, 2), End = Math.Round(start + (i + 1) * length - 0.05, 2) });
            t.Sentences.Add(s);
        }

        static double Voice(Transcript text, double t)
        {
            foreach (SpokenSentence s in text.Sentences)
                foreach (SpokenWord w in s.Words)
                    if (t >= w.Start && t < w.End) return 0.15 * Math.Sin((t - w.Start) * 900) * Math.Sin((t - w.Start) / (w.End - w.Start) * Math.PI);
            return Math.Sin(t * 7919) * 0.0005;
        }

        static RecordingEvents Events()
        {
            RecordingEvents e = new RecordingEvents { CaptureWidth = 1280, CaptureHeight = 720 };
            // The mouse goes from the left to the right for four seconds and stays there.
            for (double t = 0; t < Length; t += 1 / 60.0) e.Cursor.Add(new CursorSample { T = t, X = 0.3 + Math.Min(t, 4) * 0.1, Y = 0.6 });
            e.Clicks.Add(new ClickEvent { T = 1.4, X = 0.44, Y = 0.6 });
            e.Clicks.Add(new ClickEvent { T = 2.1, X = 0.51, Y = 0.6, Button = 1 });
            e.Keys.Add(new KeyPress { T = 3.6, Keys = new List<string> { "Ctrl", "C" } });
            e.Marks.Add(8);
            return e;
        }

        /// <param name="sound">How far the membrane is out at a moment, -1 ... 1</param>
        public static void WriteFilm(Gpu gpu, string path, int width, int height, double length, Func<int, byte[]> pixels, Func<double, double> sound)
        {
            object gate = new object();
            using (Mp4Writer file = Mp4Writer.Export(path, length, Fps, Fps, true))
            {
                Mp4Writer.Track picture = file.AddVideo(VideoCodec.H264, width, height), voice = null;
                VideoSettings settings = new VideoSettings { Codec = VideoCodec.H264, Width = width, Height = height, BitRate = width * height * 4.0, Quality = 70 };
                using (FrameRenderer renderer = new FrameRenderer(gpu))
                using (VideoEncoder video = new VideoEncoder(gpu, settings, delegate(Packet p) { lock (gate) file.WriteVideo(picture, p); }))
                using (AudioEncoder audio = new AudioEncoder(1, 128000, delegate(byte[] data, long first) { lock (gate) file.WriteAudio(voice, data, first); }))
                {
                    voice = file.AddAudio(AudioEncoder.Rate, 1, audio.Configuration, AudioEncoder.Priming);
                    float[] samples = new float[AudioEncoder.Rate / Fps];
                    for (int n = 0; n < length * Fps; n++)
                    {
                        for (int i = 0; i < samples.Length; i++) samples[i] = (float)sound(n / (double)Fps + i / (double)AudioEncoder.Rate);
                        audio.Write(samples, samples.Length);
                        using (Surface drawn = gpu.CreatePicture(pixels(n), width, height))
                        {
                            EncoderFrame f = video.Rent(true);
                            lock (gpu.Sync) FrameRenderer.ToNv12(gpu, drawn, f.Luma, f.Chroma);
                            video.Encode(f, n * 10000000L / Fps);
                        }
                    }
                    video.Finish();
                    audio.Finish();
                }
                file.Finish(length);
            }
        }
    }
}
