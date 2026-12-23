using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using Kadraj.Attempts;
using Kadraj.Library;
using Kadraj.Media;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.App
{
    /// <summary>--attempts and --attempts-test: finding the attempts in a recording, and the film of them.</summary>
    static class AttemptTest
    {
        static string Say(double seconds)
        {
            return seconds.ToString("0.00", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// --attempts: from a film or the folder of a recording to a film of all attempts. The recording is only read; the
        /// result lands in a library of its own.
        /// </summary>
        /// <param name="example">About where one of them begins (seconds)</param>
        /// <param name="speed">0: only find them</param>
        public static int Try(string source, double example, string output, double speed)
        {
            Directory.CreateDirectory(output);
            Stopwatch clock = Stopwatch.StartNew();
            string folder = source;
            Project p;
            if (Directory.Exists(source)) p = Project.FromText(File.ReadAllText(Path.Combine(source, Project.FileName)));
            else
            {
                p = FilmImport.Run(source, output, CancellationToken.None, done => { }).Project;
                folder = Path.Combine(output, p.Id.ToString().ToUpperInvariant() + ProjectStore.Extension);
            }
            double looked = 0;
            List<Beginning> found = AttemptFinder.Find(Path.Combine(folder, p.Screen.File), p.Duration, example, delegate(double done)
            {
                if (done >= AttemptFinder.Looked && looked == 0) looked = clock.Elapsed.TotalSeconds;
            }, CancellationToken.None);
            Console.WriteLine("  bakmak " + Say(looked) + ", başlangıçlar " + Say(clock.Elapsed.TotalSeconds - looked) + " sn");
            List<double> starts = found.Select(b => b.At).ToList();
            Console.WriteLine(starts.Count + " deneme, " + Say(clock.Elapsed.TotalSeconds) + " sn'de bulundu (" + Say(p.Duration) + " sn'lik kayıt):");
            Console.WriteLine("  " + string.Join(" ", starts.Select(Say).ToArray()));
            Console.WriteLine("  bitiş: " + string.Join(" ", found.Select((b, i) => IsOverBefore(found, i) ? Say(Attempt.UntilOf(p, found, i)) : "-").ToArray()));
            if (speed <= 0) return 0;
            List<Attempt> attempts = Attempt.Of(p, found, speed);
            if (attempts.Count > AttemptPlan.Most) attempts.RemoveRange(0, attempts.Count - AttemptPlan.Most);
            if (attempts.Count < AttemptPlan.Fewest) return 1;
            clock.Restart();
            string place = Path.Combine(output, "ara"), film = Path.Combine(output, "film.mp4");
            Directory.CreateDirectory(place);
            AttemptPlan plan = AttemptFilm.Write(p, RecordingEvents.Load(folder), folder, attempts, place, film, done => { }, CancellationToken.None);
            Console.WriteLine("Film: " + plan.Count + " karo, " + plan.Columns + "x" + plan.Rows + ", " + plan.Width + "x" + plan.Height + ", " + Say(plan.End) + " sn; " + Say(clock.Elapsed.TotalSeconds) + " sn'de yazıldı");
            Console.WriteLine("  küçülme " + Say(plan.Reveal) + ", büyüme " + Say(plan.Grow));
            return 0;
        }

        /// <summary>Something else comes before the next one.</summary>
        static bool IsOverBefore(IList<Beginning> all, int i)
        {
            return i + 1 < all.Count && all[i + 1].Waiting - all[i].At >= Attempt.Least;
        }

        // ------------------------------------------------------------------ --attempts-test

        /// <summary>
        /// The made-up game. In it somebody walks over the same hills again and again, and jumps differently every time. A white
        /// flash is the end. Between two of the tries there is a menu, and before others it is dark for a while.
        /// </summary>
        public const int Width = 640, Height = 360, Fps = 30;
        public static readonly double[] Starts = { 3, 5.2, 6.4, 10.5, 13.5, 20, 25.2, 27.8 };
        /// <summary>Where each of them is over: what comes then is the menu, the dark or the next one.</summary>
        public static readonly double[] Ends = { 5.2, 6.4, 10, 13.5, 16, 25.2, 27.2, 34 };
        public const double Length = 34;
        /// <summary>The game is quiet but for a tone in every try, each time another one (Hz).</summary>
        static double Tone(int attempt)
        {
            return 300 + 130 * attempt;
        }

        static int AttemptAt(double t)
        {
            // The last sum of a time is a little less than the time.
            for (int i = 0; i < Starts.Length; i++) if (t >= Starts[i] - 0.001 && t < Ends[i] - 0.001) return i;
            return -1;
        }

        static double Hill(double x)
        {
            return 210 + 50 * Math.Sin(x / 57) + 34 * Math.Sin(x / 23 + 1) + 14 * Math.Sin(x / 9 + 2);
        }

        static byte[] Draw(double t)
        {
            byte[] p = new byte[Width * Height * 4];
            int attempt = AttemptAt(t);
            bool isMenu = t < Starts[0] - 0.001 || t >= Ends[4] - 0.001 && t < Starts[5] - 0.001;
            double since = attempt < 0 ? 0 : t - Starts[attempt], jump = attempt < 0 ? 0 : Math.Abs(Math.Sin(since * (2 + attempt * 0.35))) * 90;
            double flash = attempt < 0 || attempt == Starts.Length - 1 ? 0 : Math.Max(0, 1 - (Ends[attempt] - t) / 0.1);
            for (int x = 0; x < Width; x++)
            {
                double at = x + since * 150, top = Hill(at), ground = 310, block = (int)(at / 90) % 3 == 1 ? 40 : 0;
                for (int y = 0; y < Height; y++)
                {
                    double b, g, r;
                    if (isMenu) { b = 60 + y / 6; g = x / 90 % 2 == 0 ? 50 : 120; r = 40; }
                    else if (attempt < 0) b = g = r = 4;
                    else if (Math.Abs(x - 160) < 16 && y < ground - jump && y > ground - jump - 34) { b = 40; g = 120; r = 255; }
                    else if (y > ground - (x > 220 ? block : 0)) { b = 60; g = 190; r = 90; }
                    else if (y > top) { b = 120; g = 70; r = 60; }
                    else { b = 200 - y / 3; g = 90 + y / 4; r = 70 + y / 2; }
                    int i = (y * Width + x) * 4;
                    p[i] = (byte)(b + (255 - b) * flash);
                    p[i + 1] = (byte)(g + (255 - g) * flash);
                    p[i + 2] = (byte)(r + (255 - r) * flash);
                    p[i + 3] = 255;
                }
            }
            return p;
        }

        public static void WriteGame(Gpu gpu, string path)
        {
            SampleTools.WriteFilm(gpu, path, Width, Height, Length, n => Draw(n / (double)Fps), delegate(double t)
            {
                int i = AttemptAt(t);
                return i < 0 ? 0 : 0.1 * Math.Sin(2 * Math.PI * Tone(i) * t);
            });
        }

        static int problems;

        static void Check(bool ok, string what)
        {
            if (!ok) problems++;
            Console.WriteLine((ok ? "  geçti  " : "  HATA   ") + what);
        }

        /// <summary>--attempts-test: the rules, then from the made-up game to the film. Nothing can be seen or heard.</summary>
        public static int Run(string output)
        {
            Directory.CreateDirectory(output);
            problems = 0;
            CheckPlan();
            CheckModel();
            CheckGame(output);
            Console.WriteLine(problems == 0 ? "TÜMÜ GEÇTİ" : problems + " SORUN");
            return problems == 0 ? 0 : 1;
        }

        static void CheckPlan()
        {
            Console.WriteLine("Filmin planı");
            Random random = new Random(3);
            int wrong = 0;
            string first = "";
            for (int round = 0; round < 3000; round++)
            {
                int n = random.Next(AttemptPlan.Fewest, AttemptPlan.Most + 1);
                double most = Math.Pow(10, random.NextDouble() * 2.3);
                int[][] shapes = { new[] { 1920, 1080 }, new[] { 608, 1080 }, new[] { 1080, 1080 }, new[] { 1920, 804 }, new[] { 640, 360 } };
                int[] shape = shapes[random.Next(shapes.Length)];
                AttemptPlan p = new AttemptPlan(Enumerable.Range(0, n).Select(i => Attempt.Least + random.NextDouble() * most), shape[0], shape[1]);
                string what = null;
                for (int i = 0; i < n && what == null; i++)
                {
                    Area a = p.Tile(i);
                    if (a.Left < 0 || a.Top < 0 || a.Right > p.Width || a.Bottom > p.Height || a.Left != Math.Floor(a.Left) || a.Top != Math.Floor(a.Top)) what = "karo dışarıda";
                    for (int k = 0; k < i; k++)
                    {
                        Area b = p.Tile(k);
                        if (a.Left < b.Right && b.Left < a.Right && a.Top < b.Bottom && b.Top < a.Bottom) what = "karolar üst üste";
                    }
                }
                if (p.TileWidth % 2 != 0 || p.TileHeight % 2 != 0) what = "tek sayı";
                // What is seen of the game keeps its shape, but for a pixel or two.
                if (Math.Abs(p.TileWidth * (double)p.Height / p.Width - p.TileHeight) > 2 && p.TileHeight * p.Rows < p.Height - 2 * p.Rows) what = "karo ezik";
                if (!(p.Reveal > 0 && p.Reveal < p.Tiled && p.Tiled <= p.Grow && p.Grow < p.Grown && p.Grown < p.End && p.End == p.Lengths[p.Last])) what = "zamanlar karışık";
                if (p.Left(0) != n || p.Left(p.End) != p.Lengths.Count(l => l > p.End) + (p.Lengths.Take(p.Last).Any(l => l == p.End) ? 0 : 1)) what = "kalan sayısı";
                if (p.Shrunk(p.Reveal) != 0 || p.Shrunk(p.Tiled) != 1 || p.Grew(p.Grow) != 0 || p.Grew(p.Grown) != 1 || p.Grew(p.End) != 1) what = "büyüme bitmiyor";
                if (what == null) continue;
                wrong++;
                if (first == "") first = what + ": " + n + " deneme, " + p.Width + "x" + p.Height + ", son " + Say(p.End);
            }
            Check(wrong == 0, "3000 rastgele film: karolar içeride ve ayrı, zamanlar sırayla " + first);
            AttemptPlan usual = new AttemptPlan(new double[] { 4, 3, 5, 2, 12 }, 1920, 1080, new[] { 7, 8, 10, 11, 12 });
            Check(usual.Columns == 3 && usual.Rows == 2 && usual.Numbers[2] == 10 && usual.Tile(3).Left == 320 && usual.Tile(4).Right == 1600, "beş deneme 3x2, son sıra ortada");
            Check(Math.Abs(usual.Grow - 5.35) < 0.001 && usual.Left(3.5) == 3 && Math.Abs(usual.SinceLoss(3.5) - 0.5) < 0.001, "herkes düşünce sonuncusu büyüyor: " + Say(usual.Grow));
        }

        static Beginning[] Found(params double[] times)
        {
            return times.Select(t => new Beginning { At = t }).ToArray();
        }

        static void CheckModel()
        {
            Console.WriteLine("Liste");
            Project p = Project.New("Oyun", 100, new ScreenSource { File = "screen.mp4", PixelWidth = Width, PixelHeight = Height, Game = true }, null);
            AttemptModel m = new AttemptModel(p);
            int calls = 0;
            m.Changed += delegate { calls++; };
            Check(!m.CanMake && m.Length == 0 && m.At(5) == null && !m.End(5) && !m.HasLongEnd, "boşken film yok");
            Check(m.Add(Found(30, 10, 20, 20.3)) == 3 && calls == 1 && string.Join(" ", m.Beginnings.Select(b => b.At)) == "10 20 30", "bulunanlar sırayla, aynısı iki kez girmiyor");
            Check(m.Attempts.Count == 3 && m.Attempts[0].Length == 10 && m.Length == 70 && m.HasLongEnd, "her biri ötekine kadar, sonuncusu kaydın sonuna kadar");
            Check(m.End(45) && m.Length == 15 && !m.HasLongEnd && m.At(50) == null && m.At(44).At == 30, "burada bitsin");
            Check(m.End(48) && m.Length == 18 && !m.End(30.2), "bitişi ileri alınabiliyor, başında bitirilemiyor");
            m.Leave(m.Beginnings[1], true);
            Check(m.Attempts.Count == 2 && m.Attempts[1].Number == 2 && m.Attempts[1].From == 30 && m.Attempts[0].Until == 20 && m.Of(m.Beginnings[1]) == null, "çıkarılan sayılmıyor, bir önceki uzamıyor");
            m.Remove(m.Beginnings[1]);
            Check(m.Attempts.Count == 2 && m.Attempts[0].Until == 30, "başlangıç değilse bir öncekinin parçası");
            Beginning moved = m.Begin(10.4);
            Check(m.Beginnings.Count == 2 && moved == m.Beginnings[0] && m.Attempts[0].From == 10.4, "yakına koyunca var olan kayıyor");
            Beginning wrong = m.Begin(40);
            Check(m.Attempts[1].Until == 40 && m.Attempts[2].Until == 48, "bitişten önce eklenen de orada bitiyor");
            m.Remove(wrong);
            Check(m.Attempts.Count == 2 && m.Attempts[1].Until == 48, "yanlışlıkla eklenen silinince verilen bitiş duruyor");
            wrong = m.Begin(40);
            Check(m.End(45) && m.Attempts[2].Until == 45, "onun bitişi değişebiliyor");
            m.Remove(wrong);
            Check(m.Attempts[1].Until == 45 && m.End(48), "silinince bitişi bir öncekine geçiyor");
            wrong = m.Begin(48.3);
            m.Begin(47.9);
            Check(m.Attempts[1].Until == 47.9 && m.Attempts[2].Until == 100, "bitişin önüne çekilen orada bitmiyor");
            m.Remove(wrong);
            m.End(48);
            Check(m.Begin(60).End == null && m.Attempts.Count == 3 && m.Attempts[1].Until == 48, "yenisi ekleniyor, verilen bitiş duruyor");
            m.Add(Found(10.2, 80));
            Check(m.Beginnings.Count == 4 && m.Beginnings[0].At == 10.4, "yeniden aramak elle yapılanı bozmuyor");
            AttemptModel own = new AttemptModel(p);
            own.Add(new[] { new Beginning { At = 10 }, new Beginning { At = 20, Waiting = 15 }, new Beginning { At = 30, Waiting = 24 } });
            Check(own.Attempts[0].Length == 5 && own.Attempts[1].Until == 24 && own.At(17) == null, "bulunan bitişler geçerli");
            own.Remove(own.Beginnings[1]);
            Check(own.Attempts[0].Until == 24, "yanlış bulunan silinince önceki onun bittiği yere kadar sürüyor");
            own.Begin(26);
            own.Remove(own.Beginnings[1]);
            Check(own.Beginnings.Count == 2 && own.Attempts[0].Until == 24, "elle eklenip silinen hiçbir şeyi değiştirmiyor");
            own.Begin(14);
            Check(own.Attempts[0].Until == 14 && own.Attempts[1].Until == 24, "elle eklenen, beklenen ekrana kadar sürüyor");
            own.Add(new[] { new Beginning { At = 10.1 }, new Beginning { At = 30.1, Waiting = 24.1 } });
            Check(own.Attempts[0].Until == 14 && own.Attempts[1].Until == 24.1, "yeniden aramada bulunmayanın da bitişi doğru");
            own.Remove(own.Beginnings[1]);
            own.End(12);
            string key = own.Key;
            own.Add(new[] { new Beginning { At = 10.1 }, new Beginning { At = 30, Waiting = 24 } });
            Check(own.Attempts[0].Until == 12 && own.Key == key, "elle verilen bitiş yeniden aramada kalıyor");
            m.Speed = 4;
            Check(Math.Abs(m.Length - 5) < 0.001 && p.Clips[0].Speed == 1, "dört kat hızlı film dörtte bir, kayıt olduğu gibi");
            m.Speed = 1;
            // What the user has cut out in the editor is not in the film either.
            Project cut = Json.Copy(p);
            cut.Clips = new List<Clip> { new Clip { SourceStart = 0, SourceEnd = 62 }, new Clip { SourceStart = 70, SourceEnd = 100 } };
            m.Recording = cut;
            Check(Math.Abs(m.Attempts[2].Length - 12) < 0.001 && m.Attempts[2].Parts.Count == 2, "kaydından kestiğin yer filmde de yok");
            cut.Clips = new List<Clip> { new Clip { SourceStart = 0, SourceEnd = 25 }, new Clip { SourceStart = 58, SourceEnd = 100 } };
            m.Recording = cut;
            Check(string.Join(" ", m.Attempts.Select(x => x.Number)) == "1 3 4", "tamamı kesilenin numarası başkasına geçmiyor");
            m.Recording = p;
            m.Clear();
            m.Add(Found(Enumerable.Range(0, 90).Select(i => (double)i).ToArray()));
            Check(m.Attempts.Count == 90 && m.InFilm.Count == AttemptPlan.Most && m.InFilm[0].Number == 27 && m.InFilm.Last().Number == 90, "sığmayınca son " + AttemptPlan.Most + " deneme, numaralar gerçek");
            Attempt a = Attempt.Of(p, new List<Beginning> { new Beginning { At = 10 }, new Beginning { At = 20 } }, 2)[0];
            Project piece = a.PieceOf(p, 1, 3);
            Check(piece.Clips.Count == 1 && piece.Clips[0].SourceStart == 12 && piece.Clips[0].SourceEnd == 16 && piece.Clips[0].Speed == 2 && Math.Abs(piece.OutputDuration - 2) < 0.001, "parça doğru yerden, doğru hızda");
        }

        /// <summary>Pictures of a film at any moment</summary>
        sealed class Frames : IDisposable
        {
            readonly Gpu gpu = new Gpu();
            readonly VideoReader film;
            readonly Resampler resampler;
            readonly Surface canvas;

            public Frames(string path)
            {
                film = new VideoReader(gpu, path);
                resampler = new Resampler(gpu);
                canvas = gpu.CreateCanvas(Width, Height);
            }

            /// <summary>Always as large as the made-up game</summary>
            public byte[] At(double time)
            {
                resampler.Draw(film.At(time + 0.002), canvas);
                return gpu.ReadPixels(canvas);
            }

            public void Dispose()
            {
                canvas.Dispose();
                resampler.Dispose();
                film.Dispose();
                gpu.Dispose();
            }
        }

        /// <summary>How different a part of a picture is from a whole other one, on average over all three colours (0 ... 255)</summary>
        static double Apart(byte[] a, Area part, byte[] whole)
        {
            const int n = 24;
            double sum = 0;
            for (int y = 1; y < n - 1; y++)
                for (int x = 1; x < n - 1; x++)
                {
                    double u = (x + 0.5) / n, v = (y + 0.5) / n;
                    int i = ((int)(part.Top + v * (part.Bottom - part.Top)) * Width + (int)(part.Left + u * (part.Right - part.Left))) * 4, k = ((int)(v * Height) * Width + (int)(u * Width)) * 4;
                    for (int c = 0; c < 3; c++) sum += Math.Abs(a[i + c] - whole[k + c]);
                }
            return sum / ((n - 2) * (n - 2) * 3);
        }

        static double Light(byte[] a, Area part)
        {
            double sum = 0;
            int n = 0;
            for (int y = (int)part.Top + 3; y < part.Bottom - 3; y += 3)
                for (int x = (int)part.Left + 3; x < part.Right - 3; x += 3, n++) sum += a[(y * Width + x) * 4] + a[(y * Width + x) * 4 + 1] + a[(y * Width + x) * 4 + 2];
            return sum / n / 3;
        }

        /// <summary>How loud a tone is in a piece of sound: its amplitude, left and right</summary>
        static double[] Loud(float[] sound, double from, double length, double tone)
        {
            double[] loud = new double[2];
            int first = (int)(from * 48000), n = (int)(length * 48000);
            for (int c = 0; c < 2; c++)
            {
                double s = 0, k = 0;
                for (int i = 0; i < n && (first + i) * 2 + c < sound.Length; i++)
                {
                    double w = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / n), v = sound[(first + i) * 2 + c] * w, angle = 2 * Math.PI * tone * i / 48000;
                    s += v * Math.Sin(angle);
                    k += v * Math.Cos(angle);
                }
                loud[c] = 4 * Math.Sqrt(s * s + k * k) / n;
            }
            return loud;
        }

        static void CheckGame(string output)
        {
            string folder = Path.Combine(output, "oyun"), film = Path.Combine(folder, "screen.mp4"), library = Path.Combine(output, "kutuphane");
            Directory.CreateDirectory(folder);
            Directory.CreateDirectory(library);
            Stopwatch clock = Stopwatch.StartNew();
            using (Gpu gpu = new Gpu()) WriteGame(gpu, film);
            // Measured where an attempt begins calmly after a busy second, and where a picture comes slowly out of the dark.
            double[] calm = { 0, 3.1, 3.3, 3.2, 3.3, 2.7, 2.5, 2.2, 2.1, 2.0, 1.8, 1.8, 1.7, 8.2, 1.1, 1.1, 1.2, 1.1, 1.1, 1.2, 1.1 }, slow = { 0, 0.1, 0, 0, 0.1, 0, 0, 2.8, 8.0, 8.4, 8.5, 8.6, 8.4, 8.7, 8.9, 8.6, 4.9, 1.1, 1.1, 1.0, 1.1 };
            Check(string.Join(" ", Enumerable.Range(0, calm.Length).Where(i => AttemptFinder.IsAlone(calm, i))) == "13" && !Enumerable.Range(0, slow.Length).Any(i => AttemptFinder.IsAlone(slow, i)), "tek başına duran sıçrama görülüyor, yavaş açılan karanlık sıçrama sayılmıyor");
            Console.WriteLine("Aramak (uydurma oyun " + Say(clock.Elapsed.TotalSeconds) + " sn'de yazıldı)");
            Project p = Project.New("Oyun", Length, new ScreenSource { File = "screen.mp4", PixelWidth = Width, PixelHeight = Height, HasSystemAudio = true, Game = true }, null);
            List<Beginning> found = null;
            // The user points to it a little later than it begins, or a little earlier.
            foreach (double example in new[] { Starts[3] + 0.3, Starts[7], Starts[1] + 0.1 })
            {
                clock.Restart();
                double most = 0;
                bool isBack = false;
                found = AttemptFinder.Find(film, Length, example, delegate(double part) { isBack |= part < most; most = part; }, CancellationToken.None);
                bool isRight = found.Count == Starts.Length && found.Select((b, i) => Math.Abs(b.At - Starts[i])).All(d => d < 0.07);
                bool isOver = isRight && found.Select((b, i) => i == Starts.Length - 1 || Ends[i] == Starts[i + 1] ? !IsOverBefore(found, i) : IsOverBefore(found, i) && Math.Abs(Attempt.UntilOf(p, found, i) - Ends[i]) < 0.15).All(x => x);
                Check(isRight && isOver && !isBack && most > 0.99, Say(example) + " gösterilince: " + string.Join(" ", found.Select((b, i) => Say(b.At) + (IsOverBefore(found, i) ? "–" + Say(Attempt.UntilOf(p, found, i)) : ""))) + " (" + Say(clock.Elapsed.TotalSeconds) + " sn)");
            }
            bool hasStopped = false;
            using (CancellationTokenSource stop = new CancellationTokenSource())
                try
                {
                    AttemptFinder.Find(film, Length, Starts[3], delegate(double part) { if (part > 0.2) stop.Cancel(); }, stop.Token);
                }
                catch (OperationCanceledException)
                {
                    hasStopped = true;
                }
            Check(hasStopped, "vazgeçilince duruyor");
            List<Beginning> none = AttemptFinder.Find(film, Length, 1.5, delegate { }, CancellationToken.None);
            Check(none.All(b => Starts.All(s => Math.Abs(s - b.At) > 0.1)), "menü gösterilince oyunun başlangıçları çıkmıyor: " + string.Join(" ", none.Select(b => Say(b.At))));

            List<Beginning> last = AttemptFinder.Find(film, Length, Length, delegate { }, CancellationToken.None);
            Check(last.Count > 0, "kaydın sonu gösterilince de arıyor: " + last.Count);

            Console.WriteLine("Film");
            AttemptModel m = new AttemptModel(p);
            m.Add(Found(Starts));
            // Before the menu and the dark the user says where it was over.
            for (int i = 0; i < Starts.Length; i++) m.End(Ends[i]);
            List<Attempt> attempts = m.InFilm;
            clock.Restart();
            double done = 0;
            bool goesBack = false;
            Project made = AttemptFilm.Make(p, new RecordingEvents(), folder, attempts, library, delegate(double part) { goesBack |= part < done - 1e-9; done = part; }, CancellationToken.None);
            string place = Path.Combine(library, made.Id.ToString().ToUpperInvariant() + ProjectStore.Extension), path = Path.Combine(place, made.Screen.File);
            Console.WriteLine("  " + Say(clock.Elapsed.TotalSeconds) + " sn'de yazıldı");
            AttemptPlan plan = new AttemptPlan(attempts.Select(a => a.Length), Width, Height);
            Check(Directory.GetFileSystemEntries(library).Length == 1 && !goesBack && done > 0.99 && Math.Abs(made.Duration - plan.End) < 0.1, "kütüphanede yalnızca film var: " + made.Name + ", " + Say(made.Duration) + " sn");
            using (Frames game = new Frames(film))
            using (Frames seen = new Frames(path))
            {
                Area whole = new Area(0, 0, Width, Height);
                double worst = 0;
                foreach (double t in new[] { 0.1, 0.3 }) worst = Math.Max(worst, Apart(seen.At(t), whole, game.At(Starts[0] + t)));
                Check(worst < 14, "başta yalnızca ilk deneme var, bütün ekranda: fark " + Say(worst));
                worst = 0;
                double least = 255, dark = 0, tiled = plan.Tiled;
                foreach (double t in new[] { 0.02, 0.4, 1, plan.Grow - tiled - 0.05 }.Select(d => tiled + d))
                {
                    byte[] now = seen.At(t);
                    for (int i = 0; i < plan.Count; i++)
                    {
                        // The counter lies over the one in the middle.
                        if (i == 4) continue;
                        double over = plan.Over(i, t);
                        if (over > AttemptPlan.Fading) dark = Math.Max(dark, Light(now, plan.Tile(i)));
                        if (over > -0.15) continue;
                        double d = Apart(now, plan.Tile(i), game.At(Starts[i] + t));
                        worst = Math.Max(worst, d);
                        // The same tile compared with another moment of the game
                        least = Math.Min(least, Apart(now, plan.Tile(i), game.At(Starts[i] + t + 0.5)));
                    }
                }
                Check(worst < 26 && least > worst, "her karoda kendi denemesi, aynı anda başlamış: fark en çok " + Say(worst) + ", yarım saniye kaysa en az " + Say(least) + " (" + Say(tiled) + " … " + Say(plan.Grow) + ")");
                Check(dark < 70, "ölen karolar karardı: en çok " + Say(dark));
                worst = 0;
                foreach (double t in new[] { plan.Grown + 0.1, plan.End - 0.3 }) worst = Math.Max(worst, Apart(seen.At(t), whole, game.At(Starts[7] + t)));
                Check(worst < 14, "sonda yalnızca son deneme var, bütün ekranda: fark " + Say(worst));
            }
            float[] sound = Sound(path);
            double peak = sound.Max(v => Math.Abs(v));
            double[] alone = Loud(sound, 5.3, 0.4, Tone(7)), first = Loud(sound, 1.75, 0.3, Tone(0)), eighth = Loud(sound, 1.75, 0.3, Tone(7)), gone = Loud(sound, 3.2, 0.3, Tone(0));
            Check(alone.Min() > 0.05 && peak > 0.05 && peak <= 1, "sonda yalnızca onun sesi duyuluyor: " + Say(alone[0]) + ", en yüksek " + Say(peak));
            Check(first.Max() > 0.015 && eighth.Max() > 0.015 && gone.Max() < 0.004, "hepsi birlikte duyuluyor, ölen susuyor: " + Say(first.Max()) + " ve " + Say(eighth.Max()) + ", sonra " + gone.Max().ToString("0.0000", CultureInfo.InvariantCulture));
            Check(first[0] > first[1] * 1.15, "soldaki karonun sesi soldan geliyor: " + Say(first[0]) + " / " + Say(first[1]));

            using (CancellationTokenSource stop = new CancellationTokenSource())
            {
                hasStopped = false;
                try
                {
                    AttemptFilm.Make(p, new RecordingEvents(), folder, attempts, library, delegate(double part) { if (part > 0.4) stop.Cancel(); }, stop.Token);
                }
                catch (OperationCanceledException)
                {
                    hasStopped = true;
                }
                Check(hasStopped && Directory.GetFileSystemEntries(library).Length == 1, "yarıda kalınca geriye bir şey kalmıyor");
            }
            string problem = null;
            try
            {
                AttemptFilm.Make(p, new RecordingEvents(), Path.Combine(output, "yok"), attempts, library, delegate { }, CancellationToken.None);
            }
            catch (UserException e)
            {
                problem = e.Message;
            }
            Check(problem != null && Directory.GetFileSystemEntries(library).Length == 1, "kaydın filmi yoksa söylüyor: " + problem);
        }

        /// <summary>All of a film's sound, two channels at 48 kHz</summary>
        static float[] Sound(string path)
        {
            using (AudioReader reader = AudioReader.Open(path))
            {
                float[] all = new float[(int)(reader.Duration * AudioReader.Rate) * 2];
                // Not more at once than it keeps
                const int piece = 4800;
                for (int at = 0; (at + piece) * 2 <= all.Length; at += piece) reader.Read(at, all, at, piece);
                return all;
            }
        }
    }
}
