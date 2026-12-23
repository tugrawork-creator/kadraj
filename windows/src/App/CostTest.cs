using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Kadraj.Capture;
using Kadraj.Library;
using Kadraj.Live;
using Kadraj.Recorder;
using Kadraj.Rendering;
using Kadraj.Shield;

namespace Kadraj.App
{
    /// <summary>
    /// What Kadraj costs a game: a second program draws pictures as fast as the graphics card can (Play), and Kadraj does
    /// nothing, records, streams in turn. Between two of them there is always a while without Kadraj, because other programs
    /// want the graphics card as well, now more and now less. The pictures are no game; they only keep the card as busy.
    /// </summary>
    static class CostTest
    {
        /// <summary>Seconds of every part, and what is left out at its beginning</summary>
        const double Lasts = 3.5, Settles = 1.2;

        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        static extern int DwmFlush();

        /// <summary>How often Windows puts the picture of the screen together. While the displays sleep that is a few times a second, and there is nothing to measure.</summary>
        static double Drawn()
        {
            long from = RecordingClock.Now;
            int n = 0;
            for (; RecordingClock.Now - from < RecordingClock.Second; n++) DwmFlush();
            return n;
        }

        sealed class Part
        {
            public string Name;
            public Func<RecordingOptions> Options;
            /// <summary>Of each round: milliseconds per picture without Kadraj right before and after it, and with it</summary>
            public readonly List<double[]> Without = new List<double[]>(), With = new List<double[]>();
            /// <summary>Percent of one core</summary>
            public readonly List<double> Processor = new List<double>();
            public readonly List<string> Films = new List<string>();
        }

        static string Say(string format, params object[] a) { return string.Format(CultureInfo.InvariantCulture, format, a); }

        /// <summary>The other program: a window that nobody sees, and work for the graphics card. Writes how long each picture took.</summary>
        public static int Play(double aim)
        {
            RectangleOf place = new RectangleOf();
            TestWindow window = TestWindow.Open(place.Display, false, true, place.Size);
            using (Gpu gpu = new Gpu())
            using (Surface from = gpu.CreateCanvas(1920, 1080))
            using (Surface to = gpu.CreateCanvas(1920, 1080))
            using (Surface tiny = gpu.CreateCanvas(4, 4))
            {
                IntPtr staging = gpu.CreateStaging(4, 4);
                Constants small = new Constants();
                small.SetCanvas(4, 4);
                small.Quad = new Float4(0, 0, 4, 4);
                small.A = new Float4(0.25, 0, 1, 1);
                int often = 1;
                Constants c = new Constants();
                c.SetCanvas(1920, 1080);
                c.Quad = new Float4(0, 0, 1920, 1080);
                c.A = new Float4(1 / 1920.0, 0, 12, 24);
                Action<int> draw = delegate(int times)
                {
                    lock (gpu.Sync)
                    {
                        gpu.Begin(to.Target, 1920, 1080);
                        for (int i = 0; i < times; i++) gpu.Draw("Blur", ref c, false, from.View);
                        gpu.Begin(tiny.Target, 4, 4);
                        gpu.Draw("Blur", ref small, false, to.View);
                        gpu.End();
                    }
                    // Waits for the card without sleeping: a pause of Windows is as long as a picture.
                    gpu.ReadPixels(tiny, staging);
                };
                for (int i = 0; i < 20; i++) draw(1);
                // The best of a few: whatever else runs must not make the work smaller.
                double best = double.MaxValue;
                for (int i = 0; i < 40; i++)
                {
                    long b = RecordingClock.Now;
                    draw(10);
                    best = Math.Min(best, (RecordingClock.Now - b) / 1e4 / 10);
                }
                often = Math.Max(1, (int)(aim / best));
                // Only the window, to see what the measuring itself can do
                bool rests = aim <= 0;
                Console.WriteLine(Say("ready {0} {1} {2} {3} {4}", window.Window.ToInt64(), often, place.Size.Width, place.Size.Height, gpu.Name.Replace(' ', '_')));
                bool isOver = false;
                Thread end = new Thread(delegate() { Console.In.ReadLine(); Volatile.Write(ref isOver, true); }) { IsBackground = true };
                end.Start();
                StringBuilder lines = new StringBuilder();
                long before = RecordingClock.Now, limit = before + 150 * RecordingClock.Second;
                int n = 0;
                while (!Volatile.Read(ref isOver) && before < limit)
                {
                    if (rests) Thread.Sleep(5);
                    else draw(often);
                    long now = RecordingClock.Now;
                    lines.Append(now).Append(' ').Append(now - before).Append('\n');
                    before = now;
                    if (++n % 50 != 0) continue;
                    Console.Write(lines);
                    lines.Clear();
                }
                Console.Write(lines);
                Console.WriteLine(Say("painted {0} {1:0.0}", window.Painted, (RecordingClock.Now - window.Origin) / 1e7));
                System.Runtime.InteropServices.Marshal.Release(staging);
            }
            window.End();
            return 0;
        }

        /// <summary>Another display than the main one, if there is one: whoever plays does it on the main one.</summary>
        sealed class RectangleOf
        {
            public readonly int Display;
            public readonly Size Size;

            public RectangleOf()
            {
                CaptureSource[] all = CaptureSource.Displays().ToArray();
                Display = Math.Max(0, Array.FindIndex(all, d => !d.IsPrimary));
                Size = new Size(all[Display].Bounds.Width, all[Display].Bounds.Height);
            }
        }

        public static int Run(int rounds, double aim)
        {
            double drawn = Drawn();
            if (drawn < 50)
            {
                Console.WriteLine(Say("Ekranlar uykuda: Windows saniyede {0:0} kez çiziyor, ölçülemez", drawn));
                return 2;
            }
            string folder = Path.Combine(Path.GetTempPath(), "kadraj-cost-" + Guid.NewGuid().ToString("N")), settings = Environment.GetEnvironmentVariable("KADRAJ_SETTINGS");
            if (string.IsNullOrEmpty(settings)) Environment.SetEnvironmentVariable("KADRAJ_SETTINGS", Path.Combine(folder, "settings", "settings.json"));
            List<long[]> pictures = new List<long[]>();
            string ready = null;
            ManualResetEvent isReady = new ManualResetEvent(false);
            Process game = new Process { StartInfo = new ProcessStartInfo(typeof(CostTest).Assembly.Location, "--cost-game " + aim.ToString(CultureInfo.InvariantCulture)) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true } };
            game.OutputDataReceived += delegate(object sender, DataReceivedEventArgs e)
            {
                if (e.Data == null) return;
                string[] words = e.Data.Split(' ');
                if (words[0] == "ready") { ready = e.Data; isReady.Set(); }
                else if (words[0] == "painted") Console.WriteLine(Say("pencere saniyede {0:0.0} kez çizildi", double.Parse(words[1], CultureInfo.InvariantCulture) / double.Parse(words[2], CultureInfo.InvariantCulture)));
                else if (words.Length == 2) lock (pictures) pictures.Add(new[] { long.Parse(words[0]), long.Parse(words[1]) });
            };
            game.Start();
            game.BeginOutputReadLine();
            ProjectStore store = new ProjectStore(Path.Combine(folder, "library"));
            try
            {
                if (!isReady.WaitOne(20000)) { Console.WriteLine("öteki program başlamadı"); return 1; }
                string[] told = ready.Split(' ');
                CaptureSource source = CaptureSource.Window(new IntPtr(long.Parse(told[1])));
                Console.WriteLine(Say("{0}; ekran {1}x{2}, her resimde {3} adım", told[5].Replace('_', ' '), told[3], told[4], told[2]));
                Func<bool, bool, RecordingOptions> stream = delegate(bool shield, bool alsoRecords)
                {
                    LiveTarget target = LiveTarget.Nobody;
                    if (shield)
                    {
                        target.Settings.Shield = new ShieldRules(null) { ReadsTexts = true };
                        target.Settings.Directs = true;
                    }
                    return new RecordingOptions { Source = source, SystemAudio = false, Countdown = false, Game = true, Fps = 60, Live = target };
                };
                Part[] parts =
                {
                    new Part { Name = "son 30 saniyeyi saklamak", Options = () => new RecordingOptions { Source = source, SystemAudio = false, Countdown = false, Game = true, Fps = 60, Replay = 30 } },
                    new Part { Name = "kaydetmek", Options = () => new RecordingOptions { Source = source, SystemAudio = false, Countdown = false, Game = true, Fps = 60 } },
                    new Part { Name = "kayıt ve yayın", Options = () => stream(false, true) },
                    new Part { Name = "kayıt, yayın, kalkan, yönetmen", Options = () => stream(true, true) },
                };
                Func<double[]> free = delegate
                {
                    Thread.Sleep(400);
                    long from = RecordingClock.Now;
                    Thread.Sleep((int)(Lasts * 500));
                    return Times(pictures, from, RecordingClock.Now);
                };
                for (int round = 0; round < rounds; round++)
                {
                    double[] before = free();
                    foreach (Part part in parts)
                    {
                        RecordingOptions o = part.Options();
                        Guid id = Guid.NewGuid();
                        RecordingSession s = new RecordingSession(id, o, o.Replay > 0 ? null : store.MakeFolder(id), null);
                        s.WaitForDevices(3000);
                        s.Begin();
                        Thread.Sleep((int)(Settles * 1000));
                        long from = RecordingClock.Now;
                        TimeSpan worked = Process.GetCurrentProcess().TotalProcessorTime;
                        while (RecordingClock.Now - from < Lasts * RecordingClock.Second) { Thread.Sleep(100); s.Poll(); }
                        long until = RecordingClock.Now;
                        part.Processor.Add((Process.GetCurrentProcess().TotalProcessorTime - worked).TotalSeconds * RecordingClock.Second / (until - from) * 100);
                        part.With.Add(Times(pictures, from, until));
                        if (o.Replay == 0)
                        {
                            RecordingResult r = s.Finish();
                            s.Close(true);
                            string film = r.Project == null ? null : Path.Combine(store.FolderOf(r.Project), r.Project.Screen.File);
                            part.Films.Add(film == null ? r.Reason : Say("{0:0.0} sn {1:0.0} MB", r.Project.Duration, new FileInfo(film).Length / 1e6));
                        }
                        else s.Discard();
                        double[] after = free();
                        part.Without.Add(before.Concat(after).ToArray());
                        before = after;
                    }
                }
                Console.WriteLine("                                    kare/sn olmadan   ile     fark    en yavaş %1 (ms) olmadan  ile    işlemci (bir çekirdeğin %'si)");
                foreach (Part part in parts)
                {
                    double[] change = part.With.Select((w, i) => (Rate(w) / Rate(part.Without[i]) - 1) * 100).OrderBy(x => x).ToArray();
                    double[] without = part.Without.SelectMany(x => x).ToArray(), with = part.With.SelectMany(x => x).ToArray();
                    Console.WriteLine(Say("{0,-36}{1,8:0.0}{2,12:0.0}{3,8:0.0}%  {4,16:0.0}{5,10:0.0}{6,16:0}      turlar: {7}", part.Name, Rate(without), Rate(with), change.Average(), Slow(without), Slow(with), part.Processor.Average(),
                        string.Join(" ", change.Select(x => Say("{0:0.0}%", x))) + "  " + string.Join(", ", part.Films)));
                }
                return 0;
            }
            finally
            {
                try
                {
                    game.StandardInput.WriteLine();
                    if (!game.WaitForExit(5000)) game.Kill();
                }
                catch (Exception x) { Console.WriteLine(x.Message); }
                if (string.IsNullOrEmpty(settings)) Environment.SetEnvironmentVariable("KADRAJ_SETTINGS", null);
                if (Environment.GetEnvironmentVariable("KADRAJ_KEEP") == "1") Console.WriteLine(folder);
                else try { Directory.Delete(folder, true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        static double[] Times(List<long[]> pictures, long from, long until)
        {
            // They come fifty at a time.
            Thread.Sleep(600);
            lock (pictures) return pictures.Where(p => p[0] - p[1] >= from && p[0] < until).Select(p => p[1] / 1e4).ToArray();
        }

        static double Rate(double[] times) { return times.Length == 0 ? 0 : 1000 * times.Length / times.Sum(); }

        static double Slow(double[] times) { return times.Length == 0 ? 0 : times.OrderBy(x => x).ElementAt(times.Length * 99 / 100); }
    }
}
