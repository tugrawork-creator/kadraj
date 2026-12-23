using System;
using System.IO;
using System.Linq;
using System.Threading;
using Kadraj.Export;
using Kadraj.Interop;
using Kadraj.Media;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.App
{
    /// <summary>
    /// --fit-test: videos that may not be larger than so many megabytes. First the rules alone, with made-up encoders of
    /// every kind, then real videos with the encoder of this computer. Nothing is seen or heard of it. MTA thread.
    /// </summary>
    static class FitTest
    {
        static int problems;

        static void Check(bool fine, string what)
        {
            if (!fine) problems++;
            Console.WriteLine((fine ? "  tamam  " : "  HATA   ") + what);
        }

        // ------------------------------------------------------------------ Made-up encoders

        /// <summary>A film together with an encoder: how many bytes the pictures get.</summary>
        sealed class Film
        {
            public double Seconds, Rate, Growth, Bend, SideGrowth, FpsGrowth, Error, Average;
            /// <summary>So many steps of quality make no difference.</summary>
            public int Grain;
            /// <summary>It does not know what a quality is.</summary>
            public bool IsDeaf;
            public int LongSide, Fps;

            public Film(Random r)
            {
                Seconds = Math.Exp(r.NextDouble() * Math.Log(400));
                // From a desktop on which nothing happens to a game in which nothing stays where it is
                Rate = Math.Exp(Math.Log(3e4) + r.NextDouble() * Math.Log(2000));
                Growth = 0.022 + r.NextDouble() * 0.05;
                // The first steps of quality often cost more than the later ones.
                Bend = r.NextDouble() * 0.8;
                // Snow turns into an even grey when it is made smaller, and that costs nothing.
                SideGrowth = 1.2 + r.NextDouble() + (r.Next(12) == 0 ? 2.5 : 0);
                FpsGrowth = 0.1 + r.NextDouble() * 0.6;
                // The short pieces are not the whole film.
                Error = Math.Exp((r.NextDouble() + r.NextDouble() + r.NextDouble() - 1.5) * 0.7);
                Average = 0.8 + r.NextDouble() * 0.5;
                Grain = r.Next(1, 5);
                IsDeaf = r.Next(10) == 0;
                LongSide = r.Next(3) == 0 ? 1280 : r.Next(6) == 0 ? 854 : 1920;
                Fps = r.Next(4) == 0 ? 30 : 60;
            }

            /// <summary>Bits per second</summary>
            public double Bits(int quality, double side, int fps)
            {
                if (IsDeaf) return 6e6;
                double q = quality / Grain * Grain - Fit.Low;
                return Rate * Math.Exp(Growth * (q - Bend * q * q / 100)) * Math.Pow(side / LongSide, SideGrowth) * Math.Pow(fps / (double)Fps, FpsGrowth);
            }

            public override string ToString()
            {
                return Seconds.ToString("0.0") + " sn, " + (Rate / 1e6).ToString("0.00") + " Mb/sn, " + (IsDeaf ? "sağır" : "artış " + Growth.ToString("0.000") + ", adım " + Grain + ", yanılma " + Error.ToString("0.00"));
            }
        }

        static void Rules()
        {
            Random random = new Random(27);
            int[] attempts = new int[12];
            int films = 0, wrong = 0, small = 0, tooLong = 0, full = 0;
            double filled = 0;
            for (int i = 0; i < 20000; i++)
            {
                Film f = new Film(random);
                long most = new[] { 10, 20, 50, 100 }[random.Next(4)] * Exporter.Megabyte;
                if (Fit.IsTooLong(most, f.Seconds))
                {
                    tooLong++;
                    continue;
                }
                films++;
                string problem = null;
                try
                {
                    Fit fit = new Fit(most, f.Seconds, random.Next(5) > 0, f.LongSide, f.Fps);
                    fit.Begin(f.Bits(Fit.Low, f.LongSide, f.Fps) * f.Error, f.Bits(Fit.High, f.LongSide, f.Fps) * f.Error);
                    for (int n = 1; ; n++)
                    {
                        if (fit.LongSide > f.LongSide || fit.Fps > f.Fps || fit.Quality < 0 || fit.Quality > Fit.Best || fit.Quality == 0 && !(fit.BitRate > 0)) problem = "olmayacak ayar";
                        double pictures = (fit.Quality > 0 ? f.Bits(fit.Quality, fit.LongSide, fit.Fps) : fit.BitRate * f.Average) / 8 * f.Seconds;
                        long file = (long)(pictures + f.Seconds * (fit.SoundRate / 8 + 500) + 2000);
                        bool wasGivenUp = pictures > most * 1.3;
                        // What was written until then says more or less what the whole would have been.
                        if (!fit.IsDone(wasGivenUp ? 0 : file, wasGivenUp ? pictures * (0.7 + random.NextDouble() * 0.8) : pictures, wasGivenUp)) continue;
                        attempts[n]++;
                        if (fit.Quality > 0 && fit.Quality < Fit.Best)
                        {
                            filled += file / (double)most;
                            full++;
                        }
                        if (file > most || wasGivenUp) problem = "sınırı aşıyor";
                        else if (file < most * 0.5 && fit.Quality > 0 && fit.Quality < Fit.Best) small++;
                        break;
                    }
                }
                catch (UserException e)
                {
                    problem = e.Message;
                }
                if (problem == null) continue;
                wrong++;
                if (wrong <= 5) Console.WriteLine("         " + problem + ": " + f + ", " + most / Exporter.Megabyte + " MB");
            }
            Check(wrong == 0, films + " uydurma videodan " + wrong + " tanesi sığmadı");
            Check(attempts[1] > films * 0.6 && attempts[1] + attempts[2] > films * 0.88, "ilk denemede " + attempts[1] * 100 / films + "%, ikincide " + attempts[2] * 100 / films + "%, üçüncüde " + attempts[3] * 100 / films
                + "%, daha sonra " + (attempts.Skip(4).Sum() * 100.0 / films).ToString("0.0") + "%");
            Check(small < films * 0.02 && filled > full * 0.8, "sınırın yarısını bile doldurmayan: " + small + ", ortalama doluluk " + (filled * 100 / full).ToString("0") + "%");
            Check(tooLong > 0 && Fit.IsTooLong(20 * Exporter.Megabyte, 400) && !Fit.IsTooLong(20 * Exporter.Megabyte, 300), "çok uzun olan söyleniyor: " + Fit.WhyTooLong(20 * Exporter.Megabyte));
        }

        // ------------------------------------------------------------------ Real videos

        const double Length = 4;

        /// <summary>Snow as on an old television: nothing is harder for an encoder. With "calm" the picture stands still.</summary>
        static Project Make(string folder, bool calm)
        {
            Directory.CreateDirectory(folder);
            const int width = 640, height = 360;
            Project p = Project.New("Deneme", Length, new ScreenSource { File = "screen.mp4", PixelWidth = width, PixelHeight = height, Scale = 1, HasSystemAudio = true }, null);
            using (Gpu gpu = new Gpu())
            {
                SampleTools.WriteFilm(gpu, Path.Combine(folder, p.Screen.File), width, height, Length, delegate(int n)
                {
                    byte[] pixels = new byte[width * height * 4];
                    new Random(calm ? 0 : n).NextBytes(pixels);
                    for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
                    return pixels;
                }, t => Math.Sin(t * 1400) * 0.1);
            }
            return p;
        }

        static void Write(Project p, string folder, string output, int limit, ExportFormat format, double least)
        {
            p.Export = new ExportSettings { Format = format, SizeLimit = limit };
            string path = Path.Combine(output, Path.GetFileName(folder) + "-" + format + ".mp4"), size = "";
            double before = 0;
            bool isBack = false;
            int attempts = 0;
            Exporter.Run(p, new RecordingEvents(), folder, path, delegate(double done)
            {
                isBack |= done < before - 1e-9 || done > 1;
                before = done;
            }, CancellationToken.None, true, delegate(int width, int height, int fps)
            {
                size = width + "x" + height + ", " + fps + " fps";
                attempts++;
            });
            long bytes = new FileInfo(path).Length;
            Check(bytes <= limit * Exporter.Megabyte && bytes > limit * Exporter.Megabyte * least, format + ": " + limit + " MB için " + Format.FileSize(bytes) + ", " + size + ", " + attempts + " denemede");
            Check(!isBack && before > 0.5, "ilerleme hiç geri gitmiyor");
            using (Gpu gpu = new Gpu())
            {
                int order;
                Check(gpu.Yield() && ((IDXGIDevice)gpu.Device).GetGPUThreadPriority(out order) >= 0 && order < 0, "ekran kartında oyuna öncelik verilebiliyor");
            }
            using (Gpu gpu = new Gpu())
            using (VideoReader video = new VideoReader(gpu, path))
            using (AudioReader sound = AudioReader.Open(path))
            {
                Check(size.StartsWith(video.Width + "x" + video.Height + ",") && Math.Abs(video.Duration - Length) < 0.05 && video.At(Length * 0.9) != null && sound != null,
                    "dosya okunuyor: " + video.Width + "x" + video.Height + ", " + video.Duration.ToString("0.00") + " sn");
            }
        }

        public static int Run(string output)
        {
            Console.WriteLine("Kurallar");
            Rules();
            output = Path.GetFullPath(output);
            string snow = Path.Combine(output, "kar"), calm = Path.Combine(output, "durgun");
            Console.WriteLine("Her karesi bambaşka bir video");
            Project p = Make(snow, false);
            Write(p, snow, output, 1, ExportFormat.Mp4H264, 0.5);
            Write(p, snow, output, 2, ExportFormat.Mp4HEVC, 0.5);
            Console.WriteLine("Hiçbir şeyin kıpırdamadığı bir video");
            Write(Make(calm, true), calm, output, 10, ExportFormat.Mp4H264, 0);
            Check(Directory.GetFiles(output, "*.kadraj-tmp").Length == 0 && Directory.GetFiles(snow).Length == 1, "geride bir şey kalmadı");
            Console.WriteLine(problems == 0 ? "TÜMÜ GEÇTİ" : problems + " SORUN");
            return problems == 0 ? 0 : 1;
        }
    }
}
