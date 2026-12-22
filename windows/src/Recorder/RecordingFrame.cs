using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Kadraj.Capture;
using Kadraj.Design;
using Kadraj.Interop;

namespace Kadraj.Recorder
{
    /// <summary>
    /// While it counts down, the corners from the recorder window stand around the display or the window itself: one sees
    /// what will be in the recording and where it ends. They are in no recording, and gone when it begins. Four small
    /// windows, because one as large as the display would have to be drawn anew as a whole with every step.
    /// </summary>
    sealed class RecordingFrame
    {
        /// <summary>Where they stand in the recorder window on which "start" was pressed, in pixels of the desktop: they come from there.</summary>
        public static RectI Origin;

        const double Arm = 112, Thickness = 14, Radius = 32;
        /// <summary>Of one corner with everything that belongs to it.</summary>
        public const double Side = Arm + Thickness;
        static readonly TimeSpan Way = TimeSpan.FromSeconds(0.5);

        sealed class CornerWindow : OverlayWindow
        {
            readonly bool right, low;

            /// <param name="corner">0 upper left, 1 upper right, 2 lower left, 3 lower right</param>
            public CornerWindow(int corner, CaptureSource source) : base(Side, Side, source)
            {
                right = corner % 2 == 1;
                low = corner >= 2;
                Content = new Mark { Right = right, Low = low };
                IsHitTestVisible = false;
            }

            public double PixelsPerPoint { get { return Scale; } }

            protected override void OnSourceInitialized(EventArgs e)
            {
                base.OnSourceInitialized(e);
                long style = Desktop.GetWindowLongPtr(Handle, Desktop.ExStyle).ToInt64();
                Desktop.SetWindowLongPtr(Handle, Desktop.ExStyle, new IntPtr(style | Desktop.Transparent));
            }

            /// <summary>Puts it into its corner of the rectangle.</summary>
            public void Put(RectI around)
            {
                if (KadrajWindow.IsTest || Handle == IntPtr.Zero) return;
                int side = (int)Math.Round(Width * Scale);
                const uint noSize = 1, noOrder = 4, noActivate = 0x10;
                Desktop.SetWindowPos(Handle, IntPtr.Zero, right ? around.Right - side : around.Left, low ? around.Bottom - side : around.Top, 0, 0, noSize | noOrder | noActivate);
            }
        }

        /// <summary>Red, with a thin dark edge that keeps it visible on red.</summary>
        public sealed class Mark : FrameworkElement
        {
            public bool Right, Low;
            static readonly Geometry Line = Corners.UpperLeft(Arm, Radius);
            static readonly Pen Edge = Corners.Pen(Theme.Brush(0x73000000), Thickness), Red = Corners.Pen(Theme.Record, Thickness - 2);

            protected override void OnRender(DrawingContext d)
            {
                Rect r = new Rect(Thickness / 2, Thickness / 2, 0, 0);
                d.PushTransform(new MatrixTransform(Right ? -1 : 1, 0, 0, Low ? -1 : 1, Right ? ActualWidth : 0, Low ? ActualHeight : 0));
                d.PushTransform(new TranslateTransform(r.X, r.Y));
                d.DrawGeometry(null, Edge, Line);
                d.DrawGeometry(null, Red, Line);
                d.Pop();
                d.Pop();
            }
        }

        readonly List<CornerWindow> corners = new List<CornerWindow>();
        readonly Stopwatch watch = new Stopwatch();
        RectI from, to;

        public RecordingFrame(CaptureSource source)
        {
            RectI display = source.Display;
            to = source.Bounds;
            source.Locate(ref to);
            for (int i = 0; i < 4; i++) corners.Add(new CornerWindow(i, source));
            if (source.IsWindow)
            {
                // Around the window, as far as the display goes.
                int room = (int)Math.Round((Thickness + 2) * corners[0].PixelsPerPoint);
                to = new RectI(Math.Max(display.Left, to.Left - room), Math.Max(display.Top, to.Top - room), Math.Min(display.Right, to.Right + room), Math.Min(display.Bottom, to.Bottom + room));
            }
            from = Origin;
            Origin = new RectI();
            // Not over from another display, which may have other points; and without a window they come from close by.
            bool isHere = from.Width > 0 && from.Left >= display.Left && from.Right <= display.Right && from.Top >= display.Top && from.Bottom <= display.Bottom;
            if (isHere) return;
            int near = Math.Min(to.Width, to.Height) / 12;
            from = new RectI(to.Left + near, to.Top + near, to.Right - near, to.Bottom - near);
        }

        public void Show()
        {
            foreach (CornerWindow c in corners)
            {
                c.Opacity = 0;
                c.Show();
                c.Put(Motion.IsOn ? from : to);
                if (Motion.IsOn) c.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, TimeSpan.FromSeconds(0.12)));
                else c.Opacity = 1;
            }
            if (!Motion.IsOn) return;
            watch.Start();
            CompositionTarget.Rendering += Move;
        }

        void Move(object sender, EventArgs e)
        {
            double t = Math.Min(1, watch.Elapsed.TotalSeconds / Way.TotalSeconds), k = 1 - Math.Pow(1 - t, 4);
            RectI now = new RectI(Between(from.Left, to.Left, k), Between(from.Top, to.Top, k), Between(from.Right, to.Right, k), Between(from.Bottom, to.Bottom, k));
            foreach (CornerWindow c in corners) c.Put(now);
            if (t >= 1) CompositionTarget.Rendering -= Move;
        }

        static int Between(int a, int b, double k)
        {
            return (int)Math.Round(a + (b - a) * k);
        }

        public void Close()
        {
            CompositionTarget.Rendering -= Move;
            foreach (CornerWindow c in corners) c.Close();
            corners.Clear();
        }
    }
}
