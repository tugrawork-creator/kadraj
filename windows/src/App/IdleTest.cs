using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Kadraj.Editor;
using Kadraj.Media;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.App
{
    /// <summary>The search for parts in which nothing happens, with a recording made for it.</summary>
    static partial class UiTest
    {
        /// <summary>"--idle-test"</summary>
        public static int Idle(string output)
        {
            Start(output);
            const double length = 14;
            string screen = Path.Combine(folder, "bos-ekran.mp4"), camera = Path.Combine(folder, "bos-ses.mp4");
            Task.Run(delegate
            {
                using (Gpu gpu = new Gpu()) WriteQuietScreen(gpu, screen, length);
                WriteQuietRoom(camera, length);
            }).Wait();
            RecordingEvents events = new RecordingEvents { CaptureWidth = 1280, CaptureHeight = 720 };
            // The mouse moves for three seconds; later it only trembles.
            for (double t = 0; t < length; t += 1 / 60.0)
                events.Cursor.Add(new CursorSample { T = t, X = 0.2 + Math.Min(t, 3) * 0.1 + (t > 4 ? Math.Sin(t * 40) * 0.0008 : 0), Y = 0.5 });
            events.Clicks.Add(new ClickEvent { T = 12.5, X = 0.5, Y = 0.5 });
            Project p = Project.New("Boş", length, new ScreenSource { File = Path.GetFileName(screen), PixelWidth = 1280, PixelHeight = 720 },
                new CameraSource { File = Path.GetFileName(camera), HasAudio = true });

            Console.WriteLine("Arama");
            using (IdleParts parts = new IdleParts(folder, events))
            {
                long begin = Capture.RecordingClock.Now;
                parts.Look(p);
                Check(parts.Parts == null, "aranıyor");
                Check(WaitFor(() => parts.Parts != null, 20000), "bulundu, " + (Capture.RecordingClock.Now - begin) / 10000 + " ms");
                Expect(parts.Parts, 3.35, 5.2, 9.8, 12.2);
                p.Audio.MicMuted = true;
                parts.Look(p);
                WaitFor(() => parts.Parts != null, 20000);
                Expect(parts.Parts, 3.35, 6.9, 9.8, 12.2);
                p.Audio.MicMuted = false;
                parts.Look(p);
                Check(parts.Parts != null && parts.Parts.Count == 2 && Near(parts.Parts[0].End, 5.2, 0.11), "ilk sonuç hatırlanıyor");

                Console.WriteLine("Uygulama");
                List<Clip> clips = IdleRules.Apply(p.Clips, parts.Parts, 4);
                Check(clips.Count == 5 && clips[0].Id == p.Clips[0].Id && clips.Select(c => c.Id).Distinct().Count() == 5, "beş klip");
                Check(clips.Select(c => c.Speed).SequenceEqual(new double[] { 1, 4, 1, 4, 1 }), "hızlar " + string.Join(" ", clips.Select(c => c.Speed)));
                bool isWhole = clips[0].SourceStart == 0 && Near(clips[4].SourceEnd, length);
                for (int i = 1; i < clips.Count; i++) isWhole &= clips[i].SourceStart == clips[i - 1].SourceEnd;
                Check(isWhole, "boşluk yok");
                Check(IdleRules.Within(clips, parts.Parts, 4).Count == 0 && IdleRules.Within(clips, parts.Parts, 5).Count == 2, "hızlananlar bir daha sayılmıyor");
                Check(IdleRules.Apply(clips, parts.Parts, 4).Count == 5, "ikinci kez bir şey değişmiyor");
                clips = IdleRules.Apply(clips, parts.Parts, 0);
                double left = clips.Sum(c => c.OutputDuration), idle = parts.Parts.Sum(x => x.Length);
                Check(clips.Count == 3 && Near(left, length - idle, 0.001), "kesildi, kalan " + left.ToString("0.00"));
                clips = IdleRules.Apply(new List<Clip> { new Clip { SourceStart = 3.35, SourceEnd = 5 } }, parts.Parts, 0);
                Check(clips.Count == 0, "yalnızca boşluktan geriye bir şey kalmıyor");
            }
            Console.WriteLine(problems == 0 ? "TÜMÜ GEÇTİ" : problems + " SORUN");
            return problems == 0 ? 0 : 1;
        }

        static void Expect(List<IdlePart> parts, params double[] edges)
        {
            // Pictures are compared every half second only, and slow writing is noticed after the second letter.
            const double tolerance = 0.55;
            bool fine = parts.Count == edges.Length / 2;
            for (int i = 0; i < parts.Count && fine; i++) fine = Near(parts[i].Start, edges[i * 2], tolerance) && Near(parts[i].End, edges[i * 2 + 1], tolerance);
            Check(fine, "bölümler: " + string.Join(", ", parts.Select(x => x.Start.ToString("0.00") + "–" + x.End.ToString("0.00"))));
        }

        /// <summary>
        /// Like a recording: pictures only when something changes. Until 3 s a window moves, from 7 s to 9.5 s somebody types,
        /// and from then on only the cursor in the text blinks.
        /// </summary>
        static void WriteQuietScreen(Gpu gpu, string path, double length)
        {
            const int w = 1280, h = 720;
            byte[] page = new byte[w * h * 4];
            for (int i = 0; i < page.Length; i++) page[i] = 245;
            using (Mp4Writer file = Mp4Writer.Export(path, length, 60, 60, false))
            {
                Mp4Writer.Track track = file.AddVideo(VideoCodec.H264, w, h);
                object gate = new object();
                VideoSettings s = new VideoSettings { Codec = VideoCodec.H264, Width = w, Height = h, BitRate = w * h * 8.0, Quality = 75 };
                using (FrameRenderer renderer = new FrameRenderer(gpu))
                using (VideoEncoder encoder = new VideoEncoder(gpu, s, delegate(Packet p) { lock (gate) file.WriteVideo(track, p); }))
                {
                    for (int n = 0; n < length * 20; n++)
                    {
                        double t = n / 20.0;
                        bool moves = t < 3, types = t > 7.01 && t < 9.5 && n % 12 == 0, blinks = t >= 9.5 && n % 10 == 0;
                        if (moves) Block(page, w, 100 + n * 8, 100, 200, 150, (byte)(60 + n));
                        if (types) Block(page, w, 300 + (n - 140) * 3 / 4, 500, 7, 15, 30);
                        if (blinks) Block(page, w, 420, 498, 2, 20, (byte)(n % 20 == 0 ? 20 : 245));
                        if (!moves && !types && !blinks && n % 20 != 0) continue;
                        using (Surface picture = gpu.CreatePicture(page, w, h))
                        {
                            EncoderFrame f = encoder.Rent(true);
                            lock (gpu.Sync) FrameRenderer.ToNv12(gpu, picture, f.Luma, f.Chroma);
                            encoder.Encode(f, (long)(t * 1e7));
                        }
                    }
                    encoder.Finish();
                }
                file.Finish(length);
            }
        }

        static void Block(byte[] page, int width, int x, int y, int w, int h, byte value)
        {
            for (int row = y; row < y + h; row++)
                for (int i = (row * width + x) * 4; i < (row * width + x + w) * 4; i++) page[i] = value;
        }

        /// <summary>A little noise all the time, and one word at 5.5 s.</summary>
        static void WriteQuietRoom(string path, double length)
        {
            int frames = (int)(length * 48000);
            float[] samples = new float[frames];
            Random random = new Random(3);
            for (int i = 0; i < frames; i++)
            {
                double t = i / 48000.0;
                samples[i] = (float)((random.NextDouble() - 0.5) * 0.004 + (t >= 5.5 && t < 5.7 ? Math.Sin(i * 0.03) * 0.15 : 0));
            }
            using (Mp4Writer file = Mp4Writer.Export(path, length, 60, 60, true))
            {
                Mp4Writer.Track track = null;
                using (AudioEncoder encoder = new AudioEncoder(1, 128000, delegate(byte[] data, long first) { file.WriteAudio(track, data, first); }))
                {
                    track = file.AddAudio(AudioEncoder.Rate, 1, encoder.Configuration, AudioEncoder.Priming);
                    encoder.Write(samples, frames);
                    encoder.Finish();
                }
                file.Finish(length);
            }
        }
    }
}
