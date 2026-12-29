using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using Kadraj.Capture;
using Kadraj.Interop;
using Kadraj.Media;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.App
{
    /// <summary>
    /// --capture-test: records a small window of its own in which bars show the time, plays short tones beside it, pauses,
    /// changes the size of the window and then compares the movie with what happened when. Records nothing else, except
    /// that other programs may be heard.
    /// </summary>
    sealed class CaptureTest
    {
        const int Bars = TestWindow.Bars, TonePitch = 15000;
        const long Second = RecordingClock.Second;

        readonly Gpu gpu;
        int problems;

        /// <summary>So long may it take until everything is right again after a change of the size.</summary>
        const long Settling = Second * 7 / 10;

        /// <summary>Where the window is in the picture, from this moment of the recording on.</summary>
        struct Phase
        {
            /// <summary>And from when on everything in the picture has to be right</summary>
            public long Start, Settled;
            public Area Content;
        }

        readonly List<Phase> phases = new List<Phase>();

        /// <summary>When the newest picture that has got into the film came to the screen.</summary>
        long newest;
        /// <summary>
        /// How often there was no new picture for some time. Once may be the machine; then the same is recorded anew, and whatever
        /// happens again is Kadraj.
        /// </summary>
        int gaps;

        CaptureTest(Gpu gpu)
        {
            this.gpu = gpu;
        }

        void Check(bool fine, string what)
        {
            if (!fine) problems++;
            Console.WriteLine((fine ? "  tamam  " : "  HATA   ") + what);
        }

        /// <summary>There are new pictures again, only late.</summary>
        void CheckGap(string what)
        {
            gaps++;
            Check(gaps == 1, what + (gaps == 1 ? " (bir kez olabilir, aynısı yeniden kaydedilecek)" : " (" + gaps + ". kez)"));
        }

        void Follow(ScreenRecorder recorder)
        {
            recorder.Wrote = delegate(long seen, long at, bool paused) { Interlocked.Exchange(ref newest, seen); };
        }

        static string Ms(double units)
        {
            return (units / 10000).ToString("0.0");
        }

        /// <param name="display">Which display the window opens on; 0 = the main one</param>
        /// <param name="moveMouse">Clicks into the window, too</param>
        /// <param name="movePointer">Only puts the pointer on the window, to see whether it gets into the film of a game</param>
        public static int Run(string folder, bool moveMouse, int display, bool movePointer = false)
        {
            Directory.CreateDirectory(folder);
            TestWindow window = TestWindow.Open(display);
            try
            {
                using (Gpu gpu = new Gpu())
                {
                    Console.WriteLine(gpu.Name + (gpu.IsSoftware ? " (yazılım)" : ""));
                    CaptureTest t = new CaptureTest(gpu);
                    t.Record(window, folder, moveMouse);
                    if (t.gaps > 0)
                    {
                        window.End();
                        window = TestWindow.Open(display);
                        t.phases.Clear();
                        t.Record(window, folder, moveMouse);
                    }
                    if (moveMouse || movePointer) t.RecordPointer(window, folder);
                    window.End();
                    window = TestWindow.Open(display, true);
                    int before = t.gaps;
                    t.RecordFramed(window, folder);
                    if (t.gaps > before)
                    {
                        window.End();
                        window = TestWindow.Open(display, true);
                        t.RecordFramed(window, folder);
                    }
                    t.OpenAtOnce(display);
                    t.ChangedDisplay();
                    Console.WriteLine(t.problems == 0 ? "TÜMÜ GEÇTİ" : t.problems + " SORUN");
                    return t.problems == 0 ? 0 : 1;
                }
            }
            finally
            {
                window.End();
            }
        }

        /// <summary>Kadraj waits beside the clock for days, and the shortcut takes the display from the old list.</summary>
        void ChangedDisplay()
        {
            CaptureSource s = CaptureSource.Displays()[0];
            RectI real = s.Bounds;
            s.Bounds = new RectI(real.Left - 2560, real.Top, real.Left - 2560 + real.Width * 4 / 3, real.Top + real.Height * 4 / 3);
            using (InputTracker t = new InputTracker(s, delegate { return new Area(0, 0, 1, 1); }, false, new RecordingClock()))
            {
                Vec middle = t.Place(new Desktop.PointI { X = real.Left + real.Width / 2, Y = real.Top + real.Height / 2 });
                Check(Math.Abs(middle.X - 0.5) < 0.001 && Math.Abs(middle.Y - 0.5) < 0.001 && Math.Abs(t.Width - real.Width / s.Scale) < 1,
                    "sonradan değişen ekranda imleç yerinde: " + middle.X.ToString("0.000") + ", " + middle.Y.ToString("0.000"));
            }
        }

        /// <summary>Windows may refuse a window in the moment in which it appears.</summary>
        void OpenAtOnce(int display)
        {
            long longest = 0;
            int accepted = 0;
            for (int i = 0; i < 20; i++)
            {
                TestWindow window = TestWindow.Open(display);
                long begin = RecordingClock.Now;
                try
                {
                    GraphicsCapture.ForWindow(window.Window);
                    accepted++;
                }
                catch (UserException) { }
                longest = Math.Max(longest, RecordingClock.Now - begin);
                window.End();
            }
            Check(accepted == 20, accepted + " yeni pencere kaydedilebiliyor, en uzun bekleme " + Ms(longest) + " ms");
        }

        void Record(TestWindow window, string folder, bool moveMouse)
        {
            string path = Path.Combine(folder, "kayit.mov");
            CaptureSource source = CaptureSource.Window(window.Window);
            Console.WriteLine("Kaynak: " + source.Title + ", " + source.Bounds.Width + "x" + source.Bounds.Height + ", ölçek " + source.Scale);
            RecordingClock clock = new RecordingClock();
            List<long> toneStarts = new List<long>();
            long played = 0;
            const int toneEvery = 48000, toneLength = 2400;
            InputTracker.CountsOwnWindows = true;
            // Very quiet and high, so that nobody is disturbed: one tone per second.
            SoundOutput output = new SoundOutput(delegate(float[] samples, int frames)
            {
                for (int i = 0; i < frames; i++, played++)
                {
                    long phase = played % toneEvery;
                    float v = phase < toneLength ? (float)(0.03 * Math.Sin(2 * Math.PI * TonePitch * phase / 48000)) : 0;
                    samples[i * 2] = samples[i * 2 + 1] = v;
                }
            });
            bool audible = output.WaitUntilOpen(2000);
            Console.WriteLine(audible ? "Ses çıkışı açık" : "Ses çıkışı yok (0x" + output.Failure.ToString("X8") + ")");
            long opened, first, resumed;
            double clicksWanted = 0;
            RecordingEvents events;
            int width, height;
            opened = RecordingClock.Now;
            using (ScreenRecorder recorder = new ScreenRecorder(gpu, source, 60, true, path, clock))
            {
                width = recorder.Width;
                height = recorder.Height;
                Follow(recorder);
                Check(recorder.WaitForPicture(3000), "ilk görüntü " + Ms(RecordingClock.Now - opened) + " ms sonra, " + width + "x" + height + ", " + recorder.EncoderName);
                first = RecordingClock.Now + Second / 20;
                clock.Start(first);
                using (InputTracker input = new InputTracker(source, delegate { return recorder.Content; }, false, clock))
                {
                    Wait(clock, 2.5);
                    if (moveMouse) clicksWanted = ClickInside(source.Bounds);
                    phases.Add(new Phase { Content = recorder.Content });
                    PauseWhileStill(window, clock);
                    Thread.Sleep(800);
                    resumed = RecordingClock.Now;
                    clock.Resume(resumed);
                    Wait(clock, 4.5);
                    Resize(window, new Size(400, 360), recorder, clock);
                    Resize(window, new Size(700, 300), recorder, clock);
                    Resize(window, new Size(640, 360), recorder, clock);
                    Pull(window, recorder, clock);
                    // Stopped while it is paused.
                    PauseWhileStill(window, clock);
                    Thread.Sleep(400);
                    clock.Stop(RecordingClock.Now);
                    events = input.Snapshot();
                }
                // When the tones could be heard
                if (audible)
                {
                    double heard = output.Heard;
                    long now = RecordingClock.Now;
                    for (long k = 0; k <= played / toneEvery; k++) toneStarts.Add(now + (long)((k * toneEvery / 48000.0 - heard) * 1e7));
                }
                opened = RecordingClock.Now;
                recorder.Finish();
                Console.WriteLine("Dosya " + Ms(RecordingClock.Now - opened) + " ms'de kapandı, " + (new FileInfo(path).Length / 1e6).ToString("0.0") + " MB");
                Check(recorder.Failure == null, "kayıt hatasız " + recorder.Failure);
            }
            output.Dispose();
            double length = clock.Position(long.MaxValue) / 1e7;
            Pictures(path, window, clock, length, width, height, resumed);
            if (audible) Tones(path, clock, toneStarts, length);
            Cursor(events, length, clicksWanted);
        }

        /// <summary>
        /// A film has no pointer in it: the editor draws its own where the mouse was. Only the film of a game takes the one
        /// on the screen, because nobody follows the mouse there.
        /// </summary>
        void RecordPointer(TestWindow window, string folder)
        {
            Console.WriteLine("Sistemin imleci");
            window.IsStill = false;
            CaptureSource source = CaptureSource.Window(window.Window);
            RectI b = source.Bounds;
            // On the blue part, above the white bar that wanders.
            int x = b.Width * 7 / 10, y = b.Height * 56 / 100;
            Desktop.SetCursorPos(b.Left + x, b.Top + y);
            Thread.Sleep(300);
            bool isShown = Desktop.IsPointerShown(), wasByKeys = true;
            if (!isShown)
            {
                // GitHub's machines have no mouse; with "mouse keys" Windows draws a pointer all the same.
                wasByKeys = Desktop.MovePointerByKeys(true);
                Thread.Sleep(500);
                Desktop.SetCursorPos(b.Left + x + 2, b.Top + y);
                Desktop.SetCursorPos(b.Left + x, b.Top + y);
                Thread.Sleep(300);
                isShown = Desktop.IsPointerShown();
                Console.WriteLine("  (fare yok; fare tuşlarıyla imleç " + (isShown ? "göründü)" : "yine görünmüyor)"));
            }
            int[] seen = new int[2];
            for (int round = 0; round < 2; round++)
            {
                string path = Path.Combine(folder, round == 0 ? "imlecsiz.mov" : "imlecli.mov");
                RecordingClock clock = new RecordingClock();
                int width, height;
                using (ScreenRecorder recorder = new ScreenRecorder(gpu, source, 60, false, path, clock, round == 1))
                {
                    if (!recorder.WaitForPicture(3000))
                    {
                        if (!wasByKeys) Desktop.MovePointerByKeys(false);
                        Check(false, "ilk görüntü");
                        return;
                    }
                    width = recorder.Width;
                    height = recorder.Height;
                    clock.Start(RecordingClock.Now);
                    Wait(clock, 0.8);
                    clock.Stop(RecordingClock.Now);
                    recorder.Finish();
                    Check(recorder.Failure == null, "kayıt hatasız " + recorder.Failure);
                }
                seen[round] = PointerPixels(path, width, height, x * width / b.Width, y * height / b.Height);
            }
            if (!wasByKeys) Desktop.MovePointerByKeys(false);
            Check(seen[0] >= 0 && seen[0] <= 3, "olağan kayıtta sistemin imleci yok: " + seen[0] + " piksel");
            if (isShown) Check(seen[1] >= 20, "oyun kaydında imleç filmde: " + seen[1] + " piksel");
            else Console.WriteLine("  (bu masaüstünde imleç gösterilmiyor, oyun kaydındaki imleç denenemedi: " + seen[1] + " piksel)");
        }

        /// <summary>How many pixels beside a place on the blue part are not blue. -1 = the film cannot be read.</summary>
        int PointerPixels(string path, int width, int height, int x, int y)
        {
            using (VideoReader reader = new VideoReader(gpu, path))
            using (FrameRenderer renderer = new FrameRenderer(gpu))
            using (Surface canvas = gpu.CreateCanvas(width, height))
            {
                Project p = Project.New("Deneme", reader.Duration, new ScreenSource { PixelWidth = width, PixelHeight = height }, null);
                p.Style.Padding = p.Style.CornerRadius = p.Style.ShadowOpacity = 0;
                p.CursorStyle.Visible = false;
                Scene scene = new Scene(p, new RecordingEvents(), width, height, null);
                VideoPicture picture = reader.At(reader.Duration * 0.6);
                if (picture == null) return -1;
                renderer.Draw(scene, picture, null, picture.Time, canvas);
                byte[] pixels = gpu.ReadPixels(canvas);
                int count = 0;
                for (int v = Math.Max(0, y - 4); v < Math.Min(height, y + 48); v++)
                    for (int u = Math.Max(0, x - 4); u < Math.Min(width, x + 40); u++)
                        if (Math.Abs(pixels[(v * width + u) * 4 + 1] - Color.SteelBlue.G) > 40) count++;
                return count;
            }
        }

        /// <summary>
        /// Most windows have edges that nobody sees. They must not get into the size of the video, or everything in it would
        /// be blurred a little.
        /// </summary>
        void RecordFramed(TestWindow window, string folder)
        {
            Console.WriteLine("Çerçeveli pencere");
            CaptureSource source = CaptureSource.Window(window.Window);
            RecordingClock clock = new RecordingClock();
            using (ScreenRecorder recorder = new ScreenRecorder(gpu, source, 60, false, Path.Combine(folder, "cerceveli.mov"), clock))
            {
                Follow(recorder);
                Check(recorder.WaitForPicture(3000), "ilk görüntü");
                clock.Start(RecordingClock.Now);
                Wait(clock, 0.7);
                Check(recorder.Width == (source.Bounds.Width & ~1) && recorder.Height == (source.Bounds.Height & ~1) && Print(recorder.Content) == Print(Area.Unit),
                    "görünen boyutuyla kaydediliyor: " + source.Bounds.Width + "x" + source.Bounds.Height + " / " + recorder.Width + "x" + recorder.Height + ", yeri " + Print(recorder.Content));
                bool hadFrame = recorder.HasFrame;
                window.Wanted = new Size(400, 360);
                Settle(window, recorder, clock, Second * 6 / 5, delegate
                {
                    // As long as the window itself is as it was, its old place is the right one.
                    RectI b;
                    return Desktop.VisibleBounds(window.Window, out b) && b.Width != source.Bounds.Width && IsInPlace(recorder, b.Width, b.Height);
                });
                RectI now = CaptureSource.Window(window.Window).Bounds;
                CheckPlace(recorder, now.Width, now.Height);
                // Windows 11 24H2 tells every size.
                Check(recorder.HasFrame == hadFrame || Environment.OSVersion.Version.Build < 26100, "ekrandaki sarı çerçeve " + (hadFrame ? "baştan beri var" : recorder.HasFrame ? "geri geldi" : "yok"));
                clock.Stop(RecordingClock.Now);
                recorder.Finish();
                Check(recorder.Failure == null, "kayıt hatasız " + recorder.Failure);
            }
        }

        /// <summary>
        /// "--display-away": a display leaves Windows while it is recorded, for a moment, for longer or for good. It is not really
        /// taken away here: its handle and its name are no longer those of any display. Only on the machines of GitHub: it
        /// records the screen.
        /// </summary>
        public static int Away(string folder)
        {
            if (!ShotTest.IsOnGitHub) return 1;
            Directory.CreateDirectory(folder);
            TestWindow window = TestWindow.Open(0);
            CaptureTest test;
            using (Gpu gpu = new Gpu())
            {
                test = new CaptureTest(gpu);
                const long second = RecordingClock.Second;
                int number = 0;
                // Seconds until it ends, or -1 if it goes on for so long; "then" may bring the display back.
                Func<long, bool, double, Action<ScreenRecorder, CaptureSource, Func<bool>>, double> record = null;
                record = delegate(long endures, bool hasName, double wait, Action<ScreenRecorder, CaptureSource, Func<bool>> then)
                {
                    CaptureSource source = CaptureSource.Displays()[0];
                    List<string> identities = source.Identities;
                    string name = source.Title, path = Path.Combine(folder, "away" + ++number + ".mov");
                    RecordingClock clock = new RecordingClock();
                    long newest = 0, ended = 0;
                    int before = test.gaps;
                    double after = -1;
                    using (ScreenRecorder recorder = new ScreenRecorder(gpu, source, 60, false, path, clock))
                    {
                        recorder.Endures = endures;
                        recorder.Wrote = delegate(long seen, long at, bool paused) { Interlocked.Exchange(ref newest, seen); };
                        recorder.Ended += delegate { Interlocked.CompareExchange(ref ended, RecordingClock.Now, 0); };
                        Func<bool> goesOn = () => ended == 0 && RecordingClock.Now - Interlocked.Read(ref newest) < second / 2;
                        recorder.WaitForPicture(3000);
                        clock.Start(RecordingClock.Now);
                        Thread.Sleep(800);
                        recorder.Tend();
                        test.CheckLive(recorder, goesOn, "ekran kaydediliyor");
                        long left = RecordingClock.Now;
                        // Windows counts the upper half of such a number up before it gives the lower one away again.
                        source.Handle = new IntPtr(source.Handle.ToInt64() + 0x20000);
                        if (!hasName)
                        {
                            source.Title = "Yok";
                            source.Identities = new List<string> { "Yok" };
                        }
                        while (RecordingClock.Now - left < wait * second && ended == 0)
                        {
                            recorder.Tend();
                            Thread.Sleep(100);
                        }
                        if (ended != 0) after = (ended - left) / (double)second;
                        source.Title = name;
                        source.Identities = identities;
                        if (then != null) then(recorder, source, goesOn);
                        clock.Stop(RecordingClock.Now);
                        recorder.Finish();
                        test.Check(recorder.Failure == null, "kayıt hatasız " + recorder.Failure);
                    }
                    double length = clock.Position(long.MaxValue) / 1e7;
                    using (VideoReader reader = new VideoReader(gpu, path)) test.Check(Math.Abs(reader.Duration - length) < 0.1, "film tam: " + reader.Duration.ToString("0.0") + " / " + length.ToString("0.0") + " sn");
                    return test.gaps > before && before == 0 ? record(endures, hasName, wait, then) : after;
                };
                Action<ScreenRecorder, CaptureSource, Func<bool>> returns = delegate(ScreenRecorder recorder, CaptureSource source, Func<bool> goesOn)
                {
                    for (int i = 0; i < 15 && !source.Exists; i++, Thread.Sleep(100)) recorder.Tend();
                    // It has been opened anew under the other handle, and that takes a moment.
                    Thread.Sleep(1000);
                    recorder.Tend();
                    test.CheckLive(recorder, () => source.Exists && goesOn(), "ekran geri geldi, kayıt canlı görüntüyle sürüyor");
                };

                Console.WriteLine("Ekran bir anlığına gidiyor");
                test.Check(record(15 * second, true, 1.5, returns) < 0, "kayıt bitmedi");
                Console.WriteLine("Ekran uzun süre yok");
                test.Check(record(long.MaxValue, false, 3.5, returns) < 0, "son anlar saklanırken bekleniyor");
                Console.WriteLine("Ekran geri gelmiyor");
                double end = record(2 * second, false, 6, null);
                test.Check(end > 1.8 && end < 3, "kayıt bekledikten sonra bitiyor: " + end.ToString("0.0") + " sn");
                Console.WriteLine("Yayında");
                end = record(0, true, 3, null);
                test.Check(end >= 0 && end < 0.5, "yayın beklemiyor: " + end.ToString("0.0") + " sn");
            }
            window.End();
            Console.WriteLine(test.problems == 0 ? "TÜMÜ GEÇTİ" : test.problems + " SORUN");
            return test.problems;
        }

        /// <summary>
        /// Whether new pictures get into the film. A machine that stands still at this very moment gets up to 5 seconds more. Then
        /// they have to keep coming: a single one counts as new for half a second, so it is looked for longer than that.
        /// </summary>
        void CheckLive(ScreenRecorder recorder, Func<bool> goesOn, string what)
        {
            bool isLive = goesOn();
            if (!isLive)
            {
                const int enough = 8;
                long asked = RecordingClock.Now;
                int inRow = 0;
                while (inRow < enough && RecordingClock.Now < asked + 5 * Second)
                {
                    Thread.Sleep(100);
                    recorder.Tend();
                    inRow = goesOn() ? inRow + 1 : 0;
                }
                isLive = inRow == enough;
                if (isLive) CheckGap("yeni görüntüler " + Ms(RecordingClock.Now - asked) + " ms geç geldi");
            }
            Check(isLive, what);
        }

        /// <summary>
        /// "--capture-lost": what a recording does if the programs of Windows that take its pictures crash. Only on the machines of
        /// GitHub: it stops them.
        /// </summary>
        public static int Lost(string folder)
        {
            if (!ShotTest.IsOnGitHub) return 1;
            Directory.CreateDirectory(folder);
            int problems = 0;
            foreach (string which in new[] { "CaptureService", "dwm" })
            {
                Console.WriteLine("Kayıt sırasında " + which + " çöküyor");
                string path = Path.Combine(folder, which + ".mov");
                TestWindow window = TestWindow.Open(0);
                using (Gpu gpu = new Gpu())
                {
                    CaptureTest test = new CaptureTest(gpu);
                    CaptureSource source = CaptureSource.Window(window.Window);
                    RecordingClock clock = new RecordingClock();
                    using (ScreenRecorder recorder = new ScreenRecorder(gpu, source, 60, false, path, clock))
                    {
                        recorder.WaitForPicture(3000);
                        clock.Start(RecordingClock.Now);
                        Thread.Sleep(1500);
                        string stop = which == "dwm" ? "Stop-Process -Name dwm -Force"
                            : "Get-CimInstance Win32_Service | Where-Object { $_.Name -like 'CaptureService*' -and $_.ProcessId -gt 0 } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force }";
                        using (System.Diagnostics.Process p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("powershell", "-NoProfile -Command \"" + stop + "\"") { UseShellExecute = false })) p.WaitForExit();
                        double stopped = clock.Position(RecordingClock.Now) / 1e7, back = -1;
                        // The new size is only known if there are new pictures.
                        window.Wanted = new Size(400, 360);
                        for (int i = 0; i < 300 && back < 0; i++)
                        {
                            Thread.Sleep(100);
                            recorder.Tend();
                            if (recorder.Content.Width < 0.7) back = clock.Position(RecordingClock.Now) / 1e7;
                        }
                        Thread.Sleep(1000);
                        clock.Stop(RecordingClock.Now);
                        recorder.Finish();
                        string says = back < 0 ? "30 saniyede dönmedi" : (back - stopped).ToString("0.0") + " sn sonra döndü";
                        // Windows Server 2022 shows no window any more after that, neither old nor new ones.
                        bool isOld = Environment.OSVersion.Version.Build < 22000;
                        if (which == "dwm" && isOld) Console.WriteLine("  (" + says + ")");
                        else test.Check(back > 0, "görüntü kendiliğinden geri geliyor: " + says);
                        test.Check(recorder.Failure == null, "kayıt hatasız " + recorder.Failure);
                    }
                    double length = clock.Position(long.MaxValue) / 1e7;
                    using (VideoReader reader = new VideoReader(gpu, path)) test.Check(Math.Abs(reader.Duration - length) < 0.1, "film duruyor: " + reader.Duration.ToString("0.0") + " / " + length.ToString("0.0") + " sn");
                    problems += test.problems;
                }
                window.End();
            }
            Console.WriteLine(problems == 0 ? "TÜMÜ GEÇTİ" : problems + " SORUN");
            return problems;
        }

        /// <summary>The window keeps its shape in the middle of the picture, whatever size it gets.</summary>
        void Resize(TestWindow window, Size size, ScreenRecorder recorder, RecordingClock clock)
        {
            window.Wanted = size;
            long start = clock.Position(RecordingClock.Now), settled = Settle(window, recorder, clock, Settling, delegate { return IsInPlace(recorder, size.Width, size.Height); });
            phases.Add(new Phase { Start = start, Settled = settled, Content = recorder.Content });
            CheckPlace(recorder, size.Width, size.Height);
        }

        /// <summary>
        /// Waits after a change of the size until the window is in its place in the picture, at most 5 seconds, and then long enough
        /// to have something to look at. After "limit" no new picture may have the old place any more. It may only take longer if
        /// there was no new picture at all: then the machine was busy, or a part of Windows began anew.
        /// </summary>
        /// <param name="limit">Counts from when the window itself had changed: on a busy machine that is later than it was asked to.</param>
        /// <returns>From when on the film has to be right</returns>
        long Settle(TestWindow window, ScreenRecorder recorder, RecordingClock clock, long limit, Func<bool> isInPlace)
        {
            long asked = RecordingClock.Now, misplaced = 0;
            bool isRight;
            while (true)
            {
                // This one first: a picture that comes between the two looks must not count as misplaced.
                long seen = Interlocked.Read(ref newest);
                isRight = seen >= asked && isInPlace();
                if (isRight || RecordingClock.Now > asked + 5 * Second) break;
                misplaced = seen;
                Thread.Sleep(50);
                recorder.Tend();
            }
            long now = RecordingClock.Now, changed = window.PaintedAfter(asked);
            // The first time it was drawn it may still have had the old size.
            if (changed != long.MaxValue) changed = window.PaintedAfter(changed);
            changed = Math.Min(changed, now);
            long due = changed + limit;
            if (!isRight) Check(false, "boyut değiştikten " + Ms(now - changed) + " ms sonra hâlâ yerinde değil");
            else if (misplaced > due) Check(false, "boyut değiştikten " + Ms(misplaced - changed) + " ms sonraki yeni görüntü hâlâ eski yerinde");
            // The looks are some time apart. If it was only just late, the film shows whether anything was wrong.
            else if (now > due + Second / 10)
            {
                CheckGap("boyut değişince " + Ms(now - changed) + " ms yeni görüntü gelmedi");
                due = now;
            }
            long settled = clock.Position(due);
            Wait(clock, settled / 1e7 + 0.5);
            recorder.Tend();
            return settled;
        }

        static bool IsInPlace(ScreenRecorder recorder, int width, int height)
        {
            Area content = recorder.Content;
            double k = Math.Min(recorder.Width / (double)width, recorder.Height / (double)height), w = width * k / recorder.Width, h = height * k / recorder.Height;
            return Math.Abs(content.Width - w) < 0.02 && Math.Abs(content.Height - h) < 0.02 && Math.Abs(content.Left + content.Right - 1) < 0.02 && Math.Abs(content.Top + content.Bottom - 1) < 0.02;
        }

        void CheckPlace(ScreenRecorder recorder, int width, int height)
        {
            Check(IsInPlace(recorder, width, height), "pencere " + width + "x" + height + " olunca yeri " + Print(recorder.Content));
        }

        long pullStart, pullEnd;

        /// <summary>Somebody pulls at the edge of the window for a second.</summary>
        void Pull(TestWindow window, ScreenRecorder recorder, RecordingClock clock)
        {
            pullStart = clock.Position(RecordingClock.Now);
            for (int i = 1; i <= 60; i++)
            {
                int d = 4 * Math.Min(i, 60 - i);
                window.Wanted = new Size(640 - d, 360 - d / 2);
                Thread.Sleep(16);
            }
            pullEnd = clock.Position(RecordingClock.Now);
            long settled = Settle(window, recorder, clock, Settling, delegate { return IsInPlace(recorder, 640, 360); });
            phases.Add(new Phase { Start = pullEnd, Settled = settled, Content = recorder.Content });
            Check(Math.Abs(recorder.Content.Width - 1) < 0.02 && Math.Abs(recorder.Content.Height - 1) < 0.02, "kenarından çekildikten sonra yeri " + Print(recorder.Content));
        }

        static void Wait(RecordingClock clock, double until)
        {
            while (clock.Position(RecordingClock.Now) < until * Second) Thread.Sleep(5);
        }

        /// <summary>The first change after some time of rest comes when it is paused already: that is the hardest case.</summary>
        static void PauseWhileStill(TestWindow window, RecordingClock clock)
        {
            window.IsStill = true;
            Thread.Sleep(100);
            clock.Pause(RecordingClock.Now);
            window.IsStill = false;
        }

        // ------------------------------------------------------------------ Comparison

        void Pictures(string path, TestWindow window, RecordingClock clock, double length, int width, int height, long resumed)
        {
            using (VideoReader reader = new VideoReader(gpu, path))
            using (FrameRenderer renderer = new FrameRenderer(gpu))
            using (Surface canvas = gpu.CreateCanvas(width, height))
            {
                Check(Math.Abs(reader.Duration - length) < 0.03, "süre " + reader.Duration.ToString("0.000") + " / " + length.ToString("0.000") + " sn");
                Project p = Project.New("Deneme", length, new ScreenSource { PixelWidth = width, PixelHeight = height }, null);
                p.Style.Padding = p.Style.CornerRadius = p.Style.ShadowOpacity = 0;
                p.CursorStyle.Visible = false;
                Scene scene = new Scene(p, new RecordingEvents(), width, height, null);
                List<double> delays = new List<double>(), steps = new List<double>();
                double last = -1;
                int unreadable = 0, stood = 0;
                string odd = "", paused = "", broken = "";
                long sketched = -1;
                double still = 0;
                for (double t = 0; t < length; t += 0.002)
                {
                    VideoPicture picture = reader.At(t);
                    if (picture == null || picture.Time == last) continue;
                    if (last >= 0) steps.Add(picture.Time - last);
                    if (picture.Time * 1e7 > pullStart && last * 1e7 < pullEnd) still = Math.Max(still, picture.Time - last);
                    last = picture.Time;
                    Phase phase = phases.FindLast(delegate(Phase x) { return x.Start <= last * 1e7 + Second / 4; });
                    renderer.Draw(scene, picture, null, t, canvas);
                    byte[] pixels = gpu.ReadPixels(canvas);
                    bool settled = last * 1e7 >= phase.Settled && (last * 1e7 < pullStart || last * 1e7 > pullEnd + Settling);
                    if (!HasColours(pixels, width, height, settled ? phase.Content.Width : 0))
                    {
                        // What one sees there says more than when it was.
                        if (phase.Start != sketched) Console.WriteLine("  bozuk kare " + last.ToString("0.000") + ", yeri " + Print(phase.Content) + ":" + Sketch(pixels, width, height));
                        sketched = phase.Start;
                        broken += " " + last.ToString("0.000");
                    }
                    if (!settled) continue;
                    int ms = Read(pixels, width, height, phase.Content);
                    long drawn = window.Origin + ms * 10000L;
                    bool running;
                    double delay = last * 1e7 - clock.Position(drawn, out running);
                    // The very first picture was drawn before the beginning and is shown from zero on.
                    if (last == 0) continue;
                    // Only what is on the screen when it goes on may come from a pause.
                    if (!running && clock.Position(drawn) > 0 && (drawn < resumed - Second / 10 || drawn > resumed)) paused += " " + last.ToString("0.000");
                    // An old picture is right as long as the window itself has drawn no newer one. The next one is at least 1 ms away.
                    long next = window.PaintedAfter(drawn + Second / 1000);
                    if (delay > Second / 4 && (next == long.MaxValue || last * 1e7 - clock.Position(next) < Second / 4))
                    {
                        stood++;
                        continue;
                    }
                    if (delay < -Second / 20 || delay > Second / 4)
                    {
                        unreadable++;
                        if (odd.Length < 200) odd += " " + last.ToString("0.000") + ":" + Ms(delay) + "/" + Ms(last * 1e7 - clock.Position(next));
                    }
                    else delays.Add(delay);
                }
                delays.Sort();
                steps.Sort();
                // Without a graphics card, Windows itself draws fewer pictures, and not at regular times.
                Check(steps.Count > length * (gpu.IsSoftware ? 15 : 40) && delays.Count > length * 10, delays.Count + " kare okundu, " + (steps.Count / length).ToString("0.0") + " kare/sn");
                if (stood > 0) Console.WriteLine("  (" + stood + " karede pencerenin kendisi durmuştu)");
                Check(unreadable <= 1, unreadable + " kare yanlış zamanda" + odd);
                Check(paused == "", "duraklatılmışken görünenler filmde yok" + paused);
                Check(broken == "", "boyut değişirken de bozuk kare yok" + broken);
                Check(still > 0 && still < (gpu.IsSoftware ? 0.25 : 0.12), "kenarından çekilirken görüntü akıyor, en uzun duraklama " + Ms(still * 1e7) + " ms");
                if (delays.Count < 10) return;
                double median = delays[delays.Count / 2], low = delays[delays.Count / 50], high = delays[delays.Count - 1 - delays.Count / 50];
                Check(high - low < (gpu.IsSoftware ? Second / 8 : Second / 25), "çizimden görüntüye " + Ms(low) + " / " + Ms(median) + " / " + Ms(high) + " ms (en az, orta, en çok)");
                Console.WriteLine("  kare aralıkları " + (steps[steps.Count / 50] * 1000).ToString("0.0") + " / " + (steps[steps.Count / 2] * 1000).ToString("0.0") + " / " + (steps[steps.Count - 1] * 1000).ToString("0.0") + " ms");
            }
        }

        static string Print(Area a)
        {
            return a.Left.ToString("0.000") + " " + a.Top.ToString("0.000") + " " + a.Right.ToString("0.000") + " " + a.Bottom.ToString("0.000");
        }

        /// <summary>
        /// The lower half of the window is orange on the left and blue on the right. A picture that was lost on its way is
        /// black, and one may lack a part.
        /// </summary>
        /// <param name="share">How much of the picture the window takes up; 0 = unknown</param>
        static bool HasColours(byte[] pixels, int width, int height, double share)
        {
            int orange = 0, blue = 0, y = height * 5 / 8;
            for (int x = 0; x < width; x++)
            {
                int green = pixels[(y * width + x) * 4 + 1];
                if (Math.Abs(green - Color.Orange.G) < 16) orange++;
                else if (Math.Abs(green - Color.SteelBlue.G) < 16) blue++;
            }
            if (share == 0) return orange > width * 0.15;
            return Math.Abs(orange - width * share / 2) < width * 0.02 && Math.Abs(blue - width * share / 2) < width * 0.02;
        }

        /// <summary>A picture in a few letters: black, white, orange, blue (mavi), anything else.</summary>
        static string Sketch(byte[] pixels, int width, int height)
        {
            const int columns = 64, rows = 12;
            string all = "";
            for (int r = 0; r < rows; r++)
            {
                all += "\n    ";
                for (int c = 0; c < columns; c++)
                {
                    int at = ((2 * r + 1) * height / (2 * rows) * width + (2 * c + 1) * width / (2 * columns)) * 4, blue = pixels[at], green = pixels[at + 1], red = pixels[at + 2];
                    all += red + green + blue < 60 ? '.' : red + green + blue > 700 ? 'B' : red > 200 && blue < 80 ? 'T' : blue > 140 && red < 110 ? 'M' : '?';
                }
            }
            return all;
        }

        static int Read(byte[] pixels, int width, int height, Area content)
        {
            int ms = 0;
            for (int b = 0; b < Bars; b++)
            {
                int x = (int)((content.Left + (b + 0.5) / Bars * content.Width) * width), y = (int)((content.Top + 0.25 * content.Height) * height);
                if (pixels[(y * width + x) * 4 + 1] > 128) ms |= 1 << b;
            }
            return ms;
        }

        void Tones(string path, RecordingClock clock, List<long> starts, double length)
        {
            using (AudioReader reader = AudioReader.Open(path))
            {
                Check(reader != null, "ses izi");
                if (reader == null) return;
                int frames = (int)(length * 48000);
                float[] all = new float[frames * 2];
                reader.Read(0, all, 0, frames);
                // How strong the pitch is in every 2 ms
                const int block = 96;
                double[] strength = new double[frames / block];
                for (int i = 0; i < strength.Length; i++)
                {
                    double re = 0, im = 0;
                    for (int k = 0; k < block; k++)
                    {
                        double w = 2 * Math.PI * TonePitch * k / 48000, v = all[(i * block + k) * 2];
                        re += v * Math.Cos(w);
                        im += v * Math.Sin(w);
                    }
                    strength[i] = Math.Sqrt(re * re + im * im) / block * 2;
                }
                double loudest = 0;
                foreach (double s in strength) loudest = Math.Max(loudest, s);
                string shifts = "";
                int found = 0, wanted = 0;
                double worst = 0;
                foreach (long start in starts)
                {
                    bool running;
                    long position = clock.Position(start, out running);
                    bool stillRunning;
                    clock.Position(start + Second / 10, out stillRunning);
                    if (!running || !stillRunning || position < Second / 5 || position > length * 1e7 - Second / 5) continue;
                    wanted++;
                    int expected = (int)(position / 1e7 * 48000 / block), at = -1;
                    for (int i = Math.Max(1, expected - 75); i < Math.Min(strength.Length, expected + 75); i++)
                        if (strength[i] > loudest / 2 && strength[i - 1] <= loudest / 2)
                        {
                            at = i;
                            break;
                        }
                    if (at < 0) continue;
                    found++;
                    double shift = at * block / 48.0 - position / 1e4;
                    worst = Math.Max(worst, Math.Abs(shift));
                    shifts += " " + shift.ToString("0");
                }
                Check(found == wanted && found > 3, found + " / " + wanted + " ton, duyulduğu ana göre (ms):" + shifts);
                Check(worst < 60, "en büyük ses kayması " + worst.ToString("0") + " ms");
            }
        }

        // ------------------------------------------------------------------ Mouse

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern void mouse_event(uint flags, int x, int y, int data, IntPtr extra);

        /// <summary>Only where nobody works at the computer.</summary>
        static double ClickInside(RectI b)
        {
            Desktop.SetCursorPos(b.Left + b.Width / 4, b.Top + b.Height / 2);
            Thread.Sleep(200);
            mouse_event(2, 0, 0, 0, IntPtr.Zero);
            mouse_event(4, 0, 0, 0, IntPtr.Zero);
            Thread.Sleep(200);
            mouse_event(8, 0, 0, 0, IntPtr.Zero);
            mouse_event(16, 0, 0, 0, IntPtr.Zero);
            Thread.Sleep(200);
            return 2;
        }

        void Cursor(RecordingEvents e, double length, double clicks)
        {
            double last = -1;
            bool sorted = true;
            foreach (CursorSample s in e.Cursor)
            {
                if (s.T <= last) sorted = false;
                last = s.T;
            }
            Check(sorted && e.Cursor.Count > 3 && last > length - 0.1 && last <= length + 0.02, e.Cursor.Count + " fare konumu, sonuncusu " + last.ToString("0.000") + " sn");
            Console.WriteLine("  " + e.Clicks.Count + " tıklama");
            if (clicks == 0) return;
            Check(e.Clicks.Count == clicks && Math.Abs(e.Clicks[0].X - 0.25) < 0.01 && Math.Abs(e.Clicks[0].Y - 0.5) < 0.01 && e.Clicks[1].Button == 1, "tıklamalar yerinde");
        }
    }
}
