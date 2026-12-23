using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using Kadraj.Capture;
using Kadraj.Claude;
using Kadraj.Interop;
using Kadraj.Library;
using Kadraj.Live;
using Kadraj.Models;
using Kadraj.Recorder;
using Kadraj.Rendering;
using Kadraj.Shield;

namespace Kadraj.App
{
    /// <summary>
    /// The shield with real windows of real programs: a game that fills the display, and somebody else who opens a window over it,
    /// drags it around, puts it into the taskbar and sends a notification. The display is recorded and streamed to nobody, and
    /// every picture of the stream is looked at. Opens windows, so only on GitHub's machines.
    /// </summary>
    static class ShieldDeskTest
    {
        const int Width = 1024, Height = 576;
        static int problems;

        static void Check(bool condition, string what)
        {
            Console.WriteLine((condition ? "  tamam: " : "  HATA: ") + what);
            if (!condition) problems++;
        }

        static string Say(string format, params object[] values)
        {
            return string.Format(System.Globalization.CultureInfo.InvariantCulture, format, values);
        }

        // ------------------------------------------------------------------ The other programs

        /// <summary>A window that does what it is told, line by line. Everything of the game is green, and of the other one nothing is.</summary>
        sealed class Actor : Form
        {
            readonly bool isGame;
            int count;

            public Actor(bool isGame)
            {
                this.isGame = isGame;
                Rectangle display = Screen.PrimaryScreen.Bounds;
                FormBorderStyle = isGame ? FormBorderStyle.None : FormBorderStyle.Sizable;
                StartPosition = FormStartPosition.Manual;
                Bounds = isGame ? display : new Rectangle(display.Width / 4, display.Height / 4, 420, 260);
                Text = isGame ? "Oyun" : "Gizli";
                TopMost = true;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
                System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 33 };
                timer.Tick += delegate
                {
                    count++;
                    Invalidate();
                };
                timer.Start();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                e.Graphics.Clear(isGame ? Color.FromArgb(0, 150, 0) : Color.Magenta);
                using (Brush b = new SolidBrush(isGame ? Color.FromArgb(0, 230, 0) : Color.FromArgb(255, 80, 255)))
                    e.Graphics.FillRectangle(b, count * 9 % Math.Max(1, ClientSize.Width), ClientSize.Height / 3, 60, ClientSize.Height / 3);
            }

            public void Do(string what)
            {
                switch (what)
                {
                    case "show":
                        Show();
                        WindowState = FormWindowState.Normal;
                        BringToFront();
                        break;
                    case "hide": Hide(); break;
                    case "minimize": WindowState = FormWindowState.Minimized; break;
                    case "drag":
                        for (int i = 0; i < 40; i++)
                        {
                            Location = new Point(Location.X + (i < 20 ? 14 : -14), Location.Y + (i % 20 < 10 ? 9 : -9));
                            Update();
                            Thread.Sleep(16);
                        }
                        break;
                    case "notify":
                        NotifyIcon icon = new NotifyIcon { Icon = SystemIcons.Warning, Visible = true, Text = "Gizli" };
                        icon.ShowBalloonTip(5000, "Gizli mesaj", "Bunu kimse görmemeli", ToolTipIcon.Warning);
                        break;
                    case "quit": Close(); break;
                }
            }
        }

        /// <summary>"--shield-actor game|other": one of the programs of this test. It ends when nobody tells it anything any more.</summary>
        public static int Act(string who)
        {
            if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") return 0;
            Thread thread = new Thread(delegate()
            {
                using (Actor actor = new Actor(who == "game"))
                {
                    IntPtr handle = actor.Handle;
                    Thread listener = new Thread(delegate()
                    {
                        string line;
                        while ((line = Console.In.ReadLine()) != null && line != "quit")
                        {
                            string what = line;
                            actor.Invoke((Action)delegate { actor.Do(what); });
                            Console.Out.WriteLine("ok");
                            Console.Out.Flush();
                        }
                        actor.BeginInvoke((Action)Application.ExitThread);
                    });
                    listener.IsBackground = true;
                    listener.Start();
                    Application.Run();
                }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            return 0;
        }

        /// <summary>A program of its own: a copy of this one under another name.</summary>
        sealed class Player : IDisposable
        {
            readonly Process process;
            public readonly string Key;

            public Player(string folder, string name, string who)
            {
                string path = Path.Combine(folder, name);
                File.Copy(typeof(ShieldDeskTest).Assembly.Location, path);
                Key = Programs.KeyOf(path);
                process = Process.Start(new ProcessStartInfo(path, "--shield-actor " + who) { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true });
            }

            /// <returns>When it was told (RecordingClock)</returns>
            public long Do(string what)
            {
                long now = RecordingClock.Now;
                process.StandardInput.WriteLine(what);
                process.StandardInput.Flush();
                if (process.StandardOutput.ReadLine() != "ok") throw new InvalidOperationException("Deneme programı cevap vermedi: " + what);
                return now;
            }

            public void Dispose()
            {
                try
                {
                    process.StandardInput.Close();
                    if (!process.WaitForExit(3000)) process.Kill();
                }
                catch (Exception e)
                {
                    Console.WriteLine("  (deneme programı kapanmadı: " + e.Message + ")");
                }
                process.Dispose();
            }
        }

        // ------------------------------------------------------------------ What the viewers get

        sealed class Sent
        {
            /// <summary>RecordingClock</summary>
            public long Moment;
            /// <summary>How much of it is the game, 0 … 1</summary>
            public double Game;
            /// <summary>Points that are neither the game nor what stood there before anybody came; points of the other program</summary>
            public int Strange, Other;
            /// <summary>Where they are, in parts of the picture</summary>
            public string Where;
        }

        /// <summary>Around points</summary>
        sealed class Box
        {
            readonly int width, height;
            int left = int.MaxValue, top = int.MaxValue, right = -1, bottom = -1;

            public Box(int width, int height)
            {
                this.width = width;
                this.height = height;
            }

            public void Add(int n)
            {
                left = Math.Min(left, n % width);
                right = Math.Max(right, n % width);
                top = Math.Min(top, n / width);
                bottom = Math.Max(bottom, n / width);
            }

            public override string ToString()
            {
                return right < 0 ? "-" : Say("{0:0.000}..{1:0.000} x {2:0.000}..{3:0.000}", left / (double)width, (right + 1.0) / width, top / (double)height, (bottom + 1.0) / height);
            }
        }

        static bool IsOther(byte[] p, int i)
        {
            return p[i + 2] > 60 && p[i] > 60 && p[i + 1] < Math.Min(p[i + 2], p[i]) - 40;
        }

        sealed class Viewer
        {
            readonly Gpu gpu;
            readonly string folder;
            readonly List<Sent> sent = new List<Sent>();
            /// <summary>Where the game was in every picture while nobody else was there: the screen. Around it is the background of the stream.</summary>
            bool[] screen;
            int size;
            public volatile bool Learns;
            /// <summary>Pictures from which that is known, and those that were covered meanwhile</summary>
            public int Learned, Covered;
            /// <summary>From here on the other program may be seen (RecordingClock).</summary>
            public long Allowed = long.MaxValue;
            /// <summary>From here on somebody else is there: only such pictures are worth keeping.</summary>
            public long Since = long.MaxValue;
            int kept;

            public Viewer(Gpu gpu, string folder)
            {
                this.gpu = gpu;
                this.folder = folder;
            }

            public List<Sent> All { get { lock (sent) return sent.ToList(); } }
            /// <summary>So much of the picture the screen takes.</summary>
            public double Share { get { return size / (double)(Width * Height); } }

            public void See(Surface canvas, long time, long moment)
            {
                byte[] p = gpu.ReadPixels(canvas);
                bool learns = Learns;
                if (screen == null) screen = Enumerable.Repeat(true, p.Length / 4).ToArray();
                if (learns)
                {
                    // On a busy machine Windows may not be asked for a moment, and then everything is covered: that teaches nothing.
                    int game = 0;
                    for (int i = 0; i < p.Length; i += 4) if (p[i + 1] > 100 && p[i + 2] < 60 && p[i] < 60) game++;
                    learns = game > p.Length / 4 / 3;
                    if (learns) Learned++;
                    else Covered++;
                }
                Sent s = new Sent { Moment = moment };
                Box box = new Box(canvas.Width, canvas.Height);
                int green = 0, all = 0;
                for (int i = 0, n = 0; i < p.Length; i += 4, n++)
                {
                    int b = p[i], g = p[i + 1], r = p[i + 2];
                    bool isGame = g > 100 && r < 60 && b < 60;
                    if (learns && !isGame) screen[n] = false;
                    if (!screen[n]) continue;
                    all++;
                    if (isGame) green++;
                    bool isOther = IsOther(p, i);
                    // A point on the round edge of the screen is mixed with the background, and more so when the picture moves by a
                    // part of a point. There only the colour of the other program counts.
                    bool isStrange = r > 60 && IsInside(n, canvas.Width);
                    if (isStrange) s.Strange++;
                    if (isOther) s.Other++;
                    if (isStrange || isOther) box.Add(n);
                }
                size = all;
                s.Game = green / (double)Math.Max(1, all);
                s.Where = box.ToString();
                lock (sent) sent.Add(s);
                if (moment >= Interlocked.Read(ref Since) && moment < Interlocked.Read(ref Allowed) && IsLeak(s) && kept++ < 5) Keep(p, canvas.Width, canvas.Height, "acik-" + kept);
            }

            /// <summary>Whether all points around this one belong to the screen, too</summary>
            bool IsInside(int n, int width)
            {
                int x = n % width;
                if (x == 0 || x == width - 1 || n < width || n >= screen.Length - width) return false;
                for (int row = n - width; row <= n + width; row += width)
                    if (!screen[row - 1] || !screen[row] || !screen[row + 1]) return false;
                return true;
            }

            /// <summary>While the card is shown it is unlike the game everywhere; there only the colour of the other program tells.</summary>
            public static bool IsLeak(Sent s)
            {
                return s.Other > 0 || s.Game > 0.2 && s.Strange > 0;
            }

            void Keep(byte[] pixels, int width, int height, string name)
            {
                using (Bitmap b = new Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppRgb))
                {
                    System.Drawing.Imaging.BitmapData d = b.LockBits(new Rectangle(0, 0, width, height), System.Drawing.Imaging.ImageLockMode.WriteOnly, b.PixelFormat);
                    System.Runtime.InteropServices.Marshal.Copy(pixels, 0, d.Scan0, pixels.Length);
                    b.UnlockBits(d);
                    b.Save(Path.Combine(folder, name + ".png"));
                }
            }
        }

        // ------------------------------------------------------------------ The test

        public static int Run(string folder)
        {
            if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true")
            {
                Console.WriteLine("Pencere açar: yalnızca GitHub'ın makinelerinde");
                return 0;
            }
            folder = Path.GetFullPath(folder);
            Directory.CreateDirectory(folder);
            string work = Path.Combine(Path.GetTempPath(), "kadraj-desk-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("KADRAJ_SETTINGS"))) Environment.SetEnvironmentVariable("KADRAJ_SETTINGS", Path.Combine(work, "settings", "settings.json"));
            Console.WriteLine("Gerçek pencerelerle kalkan");
            using (Player game = new Player(work, "oyun.exe", "game"))
            using (Player other = new Player(work, "gizli.exe", "other"))
            {
                game.Do("show");
                Cursor.Position = new Point(Screen.PrimaryScreen.Bounds.Right - 1, Screen.PrimaryScreen.Bounds.Bottom - 1);
                Thread.Sleep(800);
                Record(folder, work, game, other);
            }
            Console.WriteLine(problems == 0 ? "TÜMÜ GEÇTİ" : problems + " SORUN");
            return problems == 0 ? 0 : 1;
        }

        static bool Comes(Func<bool> what, int milliseconds)
        {
            Stopwatch w = Stopwatch.StartNew();
            while (!what() && w.ElapsedMilliseconds < milliseconds) Thread.Sleep(20);
            return what();
        }

        static void Record(string folder, string work, Player game, Player other)
        {
            RecordingOptions o = new RecordingOptions { Source = CaptureSource.Displays()[0], SystemAudio = false, Fps = 30, Countdown = false };
            // Nobody is at home at this address, and the pictures are made for as long as it is tried.
            LiveOutput.GiveUp = 300 * RecordingClock.Second;
            o.Live = new LiveTarget { Url = "rtmp://127.0.0.1:9/live", Key = "test", Name = "Deneme", Settings = new LiveSettings { Width = Width, Height = Height, Fps = 30, VideoBitRate = 3e6 } };
            ShieldRules rules = o.Live.Settings.Shield = new ShieldRules(new string[0]) { LetsGameIn = true };
            Guid id = Guid.NewGuid();
            ProjectStore store = new ProjectStore(Path.Combine(work, "Kadraj"));
            RecordingSession s = new RecordingSession(id, o, store.MakeFolder(id), null);
            s.WaitForDevices(3000);
            s.Begin();
            Check(Comes(() => s.Live != null, 5000), "yayın kuruldu");
            if (s.Live == null)
            {
                s.Close(false);
                return;
            }
            int behind = (int)(1000 * StreamShield.Behind);
            List<string> steps = new List<string>();
            List<long> began = new List<long>();
            Action<string, long, int> step = delegate(string name, long at, int wait)
            {
                steps.Add(name);
                began.Add(at);
                Thread.Sleep(wait);
            };
            Viewer viewer = new Viewer(s.Live.Gpu, folder);
            s.Live.Drawn = viewer.See;
            Check(Comes(() => rules.Game != null, 8000) && rules.Game == game.Key, "tam ekran oyun kendiliğinden görünüyor" + (rules.Game == game.Key ? "" : ": " + (rules.Game ?? "kimse")));
            Thread.Sleep(behind + 700);
            viewer.Learns = true;
            Thread.Sleep(1200);
            viewer.Learns = false;
            Interlocked.Exchange(ref viewer.Since, RecordingClock.Now);
            step("açılıyor", other.Do("show"), 900);
            bool isKnown = Comes(() => s.Live.Shield.Status.Hidden.Contains(other.Key), 1000);
            string front = s.Live.Shield.Status.Front;
            step("sürükleniyor", other.Do("drag"), 400);
            step("küçülüyor", other.Do("minimize"), 1000);
            step("geri geliyor", other.Do("show"), 900);
            step("kapanıyor", other.Do("hide"), 1000);
            step("bildirim", other.Do("notify"), 700);
            string[] during = s.Live.Shield.Status.Hidden;
            Thread.Sleep(2500);
            step("oyun küçülüyor", game.Do("minimize"), 1500);
            step("oyun dönüyor", game.Do("show"), 1500);
            step("yeniden açılıyor", other.Do("show"), 900);
            long allowed = RecordingClock.Now;
            Interlocked.Exchange(ref viewer.Allowed, allowed);
            rules.Set(other.Key, true);
            step("izin verildi", allowed, 1800 + behind);
            bool isRunning;
            double allowedAt = s.Clock.Position(allowed, out isRunning) / (double)RecordingClock.Second;
            RecordingResult r = s.Finish();
            Exception problem = r.Project == null ? new UserException(r.Reason) : store.Save(r.Project);
            s.Close(problem == null);

            List<Sent> all = viewer.All, before = all.Where(p => p.Moment >= began[0] && p.Moment < allowed).ToList(), leaks = before.Where(Viewer.IsLeak).ToList();
            Check(isKnown && front == other.Key, "gizli pencere gerçekten açıktı ve en öndeydi: " + (front ?? "kimse"));
            for (int i = 0; i < steps.Count; i++)
            {
                long from = began[i], until = i + 1 < steps.Count ? began[i + 1] : long.MaxValue;
                List<Sent> here = all.Where(p => p.Moment >= from && p.Moment < until).ToList();
                Console.WriteLine(Say("      {0}: {1} resim, {2} açık (en çok {3} nokta), {4} kart", steps[i], here.Count, here.Count(Viewer.IsLeak), here.Select(p => Math.Max(p.Strange, p.Other)).DefaultIfEmpty(0).Max(), here.Count(p => p.Game <= 0.2)));
            }
            foreach (Sent p in leaks.Take(12)) Console.WriteLine(Say("      {0:0.000} s: {1} yabancı, {2} onun, oyun %{3:0}, {4}", (p.Moment - began[0]) / 1e7, p.Strange, p.Other, 100 * p.Game, p.Where));
            Check(viewer.Share > 0.5 && viewer.Learned > 5 && viewer.Learned > viewer.Covered, Say("ekran, yayının %{0:0} kadarı; {1} resimden, {2} resim kapalıydı", 100 * viewer.Share, viewer.Learned, viewer.Covered));
            Check(before.Count > 100 && leaks.Count == 0, Say("izin verilene kadar {0} resmin {1} tanesinde ondan bir iz var", before.Count, leaks.Count));
            Func<string, Sent[]> during2 = delegate(string name)
            {
                int i = steps.IndexOf(name);
                return all.Where(p => p.Moment >= began[i] && p.Moment < began[i + 1]).ToArray();
            };
            Check(during2("sürükleniyor").Average(p => p.Game) > 0.3, "o sırada oyunun kalanı görünüyor");
            Check(during2("oyun küçülüyor").Count(p => p.Game <= 0.01) > 5, "oyundan çıkınca kart geliyor");
            Check(during2("oyun dönüyor").Any(p => p.Game > 0.5), "oyuna dönünce oyun da geliyor");
            Check(all.Any(p => p.Moment > allowed && p.Other > 5000), "izin verilince o pencere de görünüyor: bu deneme onu görebiliyor");
            string[] news = during.Where(k => k != null && k != other.Key).ToArray();
            Console.WriteLine(news.Length > 0 ? "      bildirim geldi ve gizlendi: " + string.Join(", ", news.Select(Programs.NameOf)) : "      bu Windows bildirimi göstermedi");
            Compare(problem, r, store, allowedAt);
        }

        /// <summary>The recording beside the stream, as the editor shows it.</summary>
        static void Compare(Exception problem, RecordingResult r, ProjectStore store, double allowed)
        {
            Check(problem == null, "kaydedildi" + (problem == null ? "" : ": " + problem.Message));
            if (problem != null) return;
            Project covered = Sheet.ScreenOnly(r.Project, null), bare = Json.Copy(covered);
            bare.Masks.Clear();
            string folder = store.FolderOf(r.Project);
            int there = 0, seen = 0, blurred = 0;
            using (Painter with = new Painter(covered, new RecordingEvents(), folder, 640))
            using (Painter without = new Painter(bare, new RecordingEvents(), folder, 640))
                for (double t = 0; t < allowed - 0.1; t += 0.1)
                {
                    string where, open;
                    System.Windows.Media.Imaging.BitmapSource bareOne = without.At(t);
                    int real = Others(bareOne, null, null, out where);
                    if (real < 50) continue;
                    there++;
                    if (covered.Masks.Exists(m => m.Kind == MaskKind.Blur && m.Start <= t && m.End >= t)) blurred++;
                    else
                    {
                        // A cover has the mean colour of its place, which is that of the other program. What counts is what lies beside it,
                        // and only where the window really is: at its edge a cover mixes with the game.
                        int left = Others(with.At(t), bareOne, covered.Masks.Where(m => m.Start <= t && m.End >= t).ToList(), out open);
                        if (left == 0) continue;
                        seen++;
                        if (seen <= 25) Console.WriteLine(Say("      {0:0.00} s: {1} / {2} nokta, pencere {3}, açık {4}, kapaklar {5}", t, left, real, where, open,
                            string.Join(" + ", covered.Masks.Where(m => m.Start <= t && m.End >= t).Select(m => Say("{0:0.000}..{1:0.000} x {2:0.000}..{3:0.000}", m.X, m.X + m.Width, m.Y, m.Y + m.Height)))));
                    }
                }
            Check(there > 20 && seen == 0 && blurred < there / 2, Say("kayıtta {0} resimde var, kapaklarla {1} tanesinde görünüyor, {2} tanesi bulanık ({3} kapak)", there, seen, blurred, covered.Masks.Count));
        }

        static byte[] Pixels(System.Windows.Media.Imaging.BitmapSource picture)
        {
            System.Windows.Media.Imaging.FormatConvertedBitmap c = new System.Windows.Media.Imaging.FormatConvertedBitmap(picture, System.Windows.Media.PixelFormats.Bgra32, null, 0);
            byte[] p = new byte[picture.PixelWidth * picture.PixelHeight * 4];
            c.CopyPixels(p, picture.PixelWidth * 4, 0);
            return p;
        }

        static int Others(System.Windows.Media.Imaging.BitmapSource picture, System.Windows.Media.Imaging.BitmapSource and, List<Mask> covers, out string where)
        {
            byte[] p = Pixels(picture), q = and == null ? p : Pixels(and);
            int count = 0;
            Box box = new Box(picture.PixelWidth, picture.PixelHeight);
            for (int i = 0; i < p.Length; i += 4)
            {
                if (!IsOther(p, i) || !IsOther(q, i)) continue;
                double x = (i / 4 % picture.PixelWidth + 0.5) / picture.PixelWidth, y = (i / 4 / picture.PixelWidth + 0.5) / picture.PixelHeight;
                if (covers != null && covers.Exists(m => x >= m.X && x <= m.X + m.Width && y >= m.Y && y <= m.Y + m.Height)) continue;
                count++;
                box.Add(i / 4);
            }
            where = box.ToString();
            return count;
        }
    }
}
