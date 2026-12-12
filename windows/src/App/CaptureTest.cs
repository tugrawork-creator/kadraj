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
        const int Bars = 16, TonePitch = 15000;
        const long Second = RecordingClock.Second;

        /// <summary>Shows the milliseconds since it was opened as black and white bars.</summary>
        sealed class TimeWindow : Form
        {
            public readonly long Origin = RecordingClock.Now;
            public readonly ManualResetEvent Ready = new ManualResetEvent(false);
            public volatile bool Closing_;
            public Size Wanted;
            public IntPtr Window;

            public TimeWindow(int display)
            {
                FormBorderStyle = FormBorderStyle.None;
                ShowInTaskbar = false;
                TopMost = true;
                StartPosition = FormStartPosition.Manual;
                RectI area = CaptureSource.Displays()[display].Bounds;
                ClientSize = Wanted = new Size(640, 360);
                Location = new Point(area.Right - 660, area.Bottom - 440);
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
                Text = "Kadraj deneme penceresi";
            }

            protected override bool ShowWithoutActivation { get { return true; } }

            protected override CreateParams CreateParams
            {
                get
                {
                    CreateParams p = base.CreateParams;
                    p.ExStyle |= (int)Desktop.NoActivate;
                    return p;
                }
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                long ms = (RecordingClock.Now - Origin) / 10000;
                int w = ClientSize.Width, h = ClientSize.Height;
                for (int b = 0; b < Bars; b++)
                    e.Graphics.FillRectangle((ms >> b & 1) != 0 ? Brushes.White : Brushes.Black, Rectangle.FromLTRB(b * w / Bars, 0, (b + 1) * w / Bars, h / 2));
                e.Graphics.FillRectangle(Brushes.Orange, 0, h / 2, w / 2, h - h / 2);
                e.Graphics.FillRectangle(Brushes.SteelBlue, w / 2, h / 2, w - w / 2, h - h / 2);
                e.Graphics.FillRectangle(Brushes.White, (int)(ms / 4 % w), h * 3 / 4, 24, h / 8);
            }

            public void Loop()
            {
                Show();
                Window = Handle;
                Refresh();
                Ready.Set();
                IntPtr timer = Desktop.CreateExactTimer();
                IntPtr[] signals = { timer };
                while (!Closing_)
                {
                    Application.DoEvents();
                    if (ClientSize != Wanted) ClientSize = Wanted;
                    Refresh();
                    Desktop.SetTimer(timer, Second / 60);
                    Desktop.MsgWaitForMultipleObjectsEx(1, signals, 100, 0, 0);
                }
                Desktop.CloseHandle(timer);
                Close();
            }
        }

        readonly Gpu gpu;
        int problems;

        CaptureTest(Gpu gpu)
        {
            this.gpu = gpu;
        }

        void Check(bool fine, string what)
        {
            if (!fine) problems++;
            Console.WriteLine((fine ? "  tamam  " : "  HATA   ") + what);
        }

        static string Ms(double units)
        {
            return (units / 10000).ToString("0.0");
        }

        /// <param name="display">Which display the window opens on; 0 = the main one</param>
        public static int Run(string folder, bool moveMouse, int display)
        {
            Directory.CreateDirectory(folder);
            TimeWindow window = null;
            ManualResetEvent made = new ManualResetEvent(false);
            Thread ui = new Thread(delegate()
            {
                window = new TimeWindow(display);
                made.Set();
                window.Loop();
            });
            ui.SetApartmentState(ApartmentState.STA);
            ui.Start();
            made.WaitOne();
            window.Ready.WaitOne(5000);
            try
            {
                using (Gpu gpu = new Gpu())
                {
                    Console.WriteLine(gpu.Name + (gpu.IsSoftware ? " (yazılım)" : ""));
                    CaptureTest t = new CaptureTest(gpu);
                    t.Record(window, folder, moveMouse);
                    Console.WriteLine(t.problems == 0 ? "TÜMÜ GEÇTİ" : t.problems + " SORUN");
                    return t.problems == 0 ? 0 : 1;
                }
            }
            finally
            {
                window.Closing_ = true;
                ui.Join(3000);
            }
        }

        void Record(TimeWindow window, string folder, bool moveMouse)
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
            long resized = 0, opened, first;
            Area before, after;
            double clicksWanted = 0;
            RecordingEvents events;
            int width, height;
            opened = RecordingClock.Now;
            using (ScreenRecorder recorder = new ScreenRecorder(gpu, source, 60, true, path, clock))
            {
                width = recorder.Width;
                height = recorder.Height;
                Check(recorder.WaitForPicture(3000), "ilk görüntü " + Ms(RecordingClock.Now - opened) + " ms sonra, " + width + "x" + height + ", " + recorder.EncoderName);
                first = RecordingClock.Now + Second / 20;
                clock.Start(first);
                using (InputTracker input = new InputTracker(source, delegate { return recorder.Content; }, false, clock))
                {
                    Wait(clock, 2.5);
                    if (moveMouse) clicksWanted = ClickInside(source.Bounds);
                    before = recorder.Content;
                    clock.Pause(RecordingClock.Now);
                    Thread.Sleep(800);
                    clock.Resume(RecordingClock.Now);
                    Wait(clock, 5);
                    window.Wanted = new Size(400, 360);
                    resized = clock.Position(RecordingClock.Now);
                    Wait(clock, 7);
                    recorder.Tend();
                    after = recorder.Content;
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
            Pictures(path, window.Origin, clock, length, width, height, before, after, resized);
            if (audible) Tones(path, clock, toneStarts, length);
            Cursor(events, length, clicksWanted);
        }

        static void Wait(RecordingClock clock, double until)
        {
            while (clock.Position(RecordingClock.Now) < until * Second) Thread.Sleep(5);
        }

        // ------------------------------------------------------------------ Comparison

        void Pictures(string path, long origin, RecordingClock clock, double length, int width, int height, Area before, Area after, long resized)
        {
            Console.WriteLine("İçerik: önce " + Print(before) + ", sonra " + Print(after));
            Check(Math.Abs(after.Width - 400.0 / 640) < 0.02 && after.Height > 0.98, "pencere daralınca görüntü ortalandı");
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
                int unreadable = 0;
                string odd = "";
                for (double t = 0; t < length; t += 0.002)
                {
                    VideoPicture picture = reader.At(t);
                    if (picture == null || picture.Time == last) continue;
                    if (last >= 0) steps.Add(picture.Time - last);
                    last = picture.Time;
                    if (Math.Abs(last * 1e7 - resized) < Second / 4) continue;   // in between
                    renderer.Draw(scene, picture, null, t, canvas);
                    int ms = Read(gpu.ReadPixels(canvas), width, height, last * 1e7 < resized ? before : after);
                    long drawn = origin + ms * 10000L;
                    bool running;
                    double delay = last * 1e7 - clock.Position(drawn, out running);
                    // The very first picture was drawn before the beginning and is shown from zero on.
                    if (last == 0) continue;
                    if (delay < -Second / 20 || delay > Second / 4)
                    {
                        unreadable++;
                        if (odd.Length < 200) odd += " " + last.ToString("0.000") + ":" + Ms(delay);
                    }
                    else delays.Add(delay);
                }
                delays.Sort();
                steps.Sort();
                Check(delays.Count > length * 40, delays.Count + " kare okundu, " + (steps.Count / length).ToString("0.0") + " kare/sn");
                Check(unreadable <= 1, unreadable + " kare yanlış zamanda" + odd);
                if (delays.Count < 10) return;
                double median = delays[delays.Count / 2], low = delays[delays.Count / 50], high = delays[delays.Count - 1 - delays.Count / 50];
                Check(high - low < Second / 25, "çizimden görüntüye " + Ms(low) + " / " + Ms(median) + " / " + Ms(high) + " ms (en az, orta, en çok)");
                Console.WriteLine("  kare aralıkları " + (steps[steps.Count / 50] * 1000).ToString("0.0") + " / " + (steps[steps.Count / 2] * 1000).ToString("0.0") + " / " + (steps[steps.Count - 1] * 1000).ToString("0.0") + " ms");
            }
        }

        static string Print(Area a)
        {
            return a.Left.ToString("0.000") + " " + a.Top.ToString("0.000") + " " + a.Right.ToString("0.000") + " " + a.Bottom.ToString("0.000");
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
