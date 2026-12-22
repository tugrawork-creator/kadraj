using System;
using System.Globalization;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Kadraj.App;
using Kadraj.Capture;
using Kadraj.Design;
using Kadraj.Interop;

namespace Kadraj.Recorder
{
    /// <summary>
    /// "3, 2, 1" in the middle of the display, on the button that was pressed: the ring around it runs out, and then it
    /// records.
    /// </summary>
    sealed class CountdownWindow : OverlayWindow
    {
        const double Disc = 236;

        sealed class Face : FrameworkElement
        {
            const double Ring = 109, Ball = 98, Letters = 144;
            static readonly Typeface Heavy = new Typeface(Theme.Font, FontStyles.Normal, FontWeights.ExtraBold, FontStretches.Normal);
            static readonly Pen Track = Corners.Pen(Theme.Brush(0x40FFFFFF), 7), Rest = Corners.Pen(Theme.Brush(0xFFF6F4F8), 7);
            /// <summary>The number, and how large it still is while it arrives.</summary>
            public int Number;
            public double Size = 1;
            /// <summary>How much of the time is left, 1 ... 0.</summary>
            public double Left = 1;

            protected override void OnRender(DrawingContext d)
            {
                Point c = new Point(Disc / 2, Disc / 2);
                d.DrawEllipse(null, Track, c, Ring, Ring);
                if (Left > 0.999) d.DrawEllipse(null, Rest, c, Ring, Ring);
                else if (Left > 0.001)
                {
                    double a = Left * 2 * Math.PI;
                    StreamGeometry arc = new StreamGeometry();
                    using (StreamGeometryContext g = arc.Open())
                    {
                        g.BeginFigure(new Point(c.X, c.Y - Ring), false, false);
                        g.ArcTo(new Point(c.X + Ring * Math.Sin(a), c.Y - Ring * Math.Cos(a)), new Size(Ring, Ring), 0, Left > 0.5, SweepDirection.Clockwise, true, false);
                    }
                    d.DrawGeometry(null, Rest, arc);
                }
                d.DrawEllipse(StartButton.Ball, null, c, Ball, Ball);
                if (Number == 0) return;
                FormattedText t = new FormattedText(Number.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Heavy, Letters * Size, Theme.OnRecord, null,
                    TextFormattingMode.Ideal, VisualTreeHelper.GetDpi(this).PixelsPerDip);
                // Its middle by the height of the digits, not by that of the line.
                d.DrawText(t, new Point(c.X - t.Width / 2, c.Y + Letters * Size * 0.36 - t.Baseline));
            }
        }

        readonly Face face = new Face { Width = Disc, Height = Disc };
        readonly TaskCompletionSource<bool> done = new TaskCompletionSource<bool>();
        readonly DispatcherTimer timer = new DispatcherTimer(DispatcherPriority.Send) { Interval = TimeSpan.FromMilliseconds(15) };
        readonly int seconds;
        long start;
        bool hasKey;
        const int EscapeId = 0x4B45;

        /// <summary>Not in the middle of the display but below it: there the large picture of a camera stays free.</summary>
        readonly bool isLow;

        /// <param name="isLive">The recording is streamed as well: the countdown says so.</param>
        public CountdownWindow(int seconds, CaptureSource source, bool isLow = false, bool isLive = false) : base(440, 370, source)
        {
            this.seconds = seconds;
            this.isLow = isLow;
            face.Number = seconds;
            Grid disc = new Grid { Width = Disc, Height = Disc, HorizontalAlignment = HorizontalAlignment.Center };
            disc.Children.Add(new Ellipse { Fill = Theme.Brush(0xFF09080B), CacheMode = new BitmapCache(), Effect = Shadow() });
            disc.Children.Add(face);

            Button cancel = Ui.Button(Text.Get("Vazgeç"), Cancel);
            TextBlock escape = Ui.Text("Esc", 14, FontWeights.Medium, Theme.Text2);
            cancel.Content = Ui.Row(9, Ui.Text(Text.Get("Vazgeç"), 14.5), escape);
            cancel.Height = 40;
            Look.SetRadius(cancel, new CornerRadius(14));
            Theme.Paint(cancel, BackgroundProperty, Theme.FillOver);
            cancel.Focusable = false;
            Grid pill = Plate(Ui.Row(18, Ui.Text(isLive ? Text.Get("Kayıt ve yayın başlıyor") : Text.Get("Kayıt başlıyor"), 15, FontWeights.Bold), cancel), new Thickness(20, 0, 7, 0));
            pill.Height = 54;
            pill.HorizontalAlignment = HorizontalAlignment.Center;
            Content = Ui.Centered(Ui.Column(18, disc, pill));
            Corner = 20;
            Shade = 25;
            timer.Tick += delegate { Tick(); };
        }

        protected override Desktop.PointI Position(int width, int height)
        {
            if (!isLow) return base.Position(width, height);
            return new Desktop.PointI(Area.Left + (Area.Width - width) / 2, Math.Min(Area.Bottom - height, Area.Top + (int)(Area.Height * 0.72) - height / 2));
        }

        /// <summary>False if it was cancelled.</summary>
        public Task<bool> Run()
        {
            Show();
            // Without taking the focus from the program that is recorded, the key has to be asked for system-wide.
            hasKey = Desktop.RegisterHotKey(Handle, EscapeId, 0x4000, 0x1B);
            HwndSource.FromHwnd(Handle).AddHook(delegate(IntPtr window, int message, IntPtr w, IntPtr l, ref bool handled)
            {
                if (message == 0x312 && w.ToInt32() == EscapeId) Cancel();
                return IntPtr.Zero;
            });
            start = RecordingClock.Now;
            Tick();
            timer.Start();
            return done.Task;
        }

        void Tick()
        {
            double passed = (RecordingClock.Now - start) / (double)RecordingClock.Second;
            if (passed >= seconds)
            {
                End(true);
                return;
            }
            face.Number = seconds - (int)passed;
            face.Left = 1 - passed / seconds;
            // Each number arrives a little larger and settles.
            double young = Math.Max(0, 1 - (passed - (int)passed) / 0.28);
            face.Size = Motion.IsOn ? 1 + 0.22 * young * young * young : 1;
            face.InvalidateVisual();
        }

        public void Cancel()
        {
            End(false);
        }

        void End(bool finished)
        {
            if (!timer.IsEnabled && done.Task.IsCompleted) return;
            timer.Stop();
            if (hasKey) Desktop.UnregisterHotKey(Handle, EscapeId);
            hasKey = false;
            Close();
            done.TrySetResult(finished);
        }
    }
}
