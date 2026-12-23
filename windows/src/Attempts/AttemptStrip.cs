using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Highlights;
using Kadraj.Models;

namespace Kadraj.Attempts
{
    /// <summary>
    /// The whole recording from beginning to end, and in it every try as a block: white is the one that is looked at, the last
    /// one has the colour of Kadraj, because with it, it worked, and those that are left out are dark. A click goes there. It
    /// does not take the focus: the keys go on working for the window.
    /// </summary>
    sealed class AttemptStrip : MarkedStrip
    {
        /// <summary>Room at both ends, and above and below for the marker</summary>
        public const double Side = 8, Above = 9;
        const double Below = 5, High = 40, Corner = 5, Between = 2, MarkerWidth = 3, MarkerHead = 11;

        static readonly Brush Track = Theme.Brush(0xFF1E1E1E), Quiet = Theme.Brush(0xFF5C5C5C), Out = Theme.Brush(0xFF303030), Over = Theme.Brush(0x33FFFFFF);
        static readonly Brush Won = (Brush)Theme.Studio["Accent"], OnWon = (Brush)Theme.Studio["OnAccent"], Dim = Theme.Brush(0xFF8A8A8A);

        readonly AttemptModel model;
        readonly ClipPlayer player;
        /// <summary>The one that is looked at</summary>
        Beginning shown;
        double? pointed;

        /// <summary>The user wants to see this moment (seconds of the recording).</summary>
        public event Action<double> Sought;

        public AttemptStrip(AttemptModel model, ClipPlayer player)
        {
            this.model = model;
            this.player = player;
            Height = High + Above + Below;
            MinWidth = 160;
            Cursor = Cursors.Hand;
            AutomationProperties.SetName(this, Text.Get("Kaydın tamamı ve içindeki denemeler"));
            model.Changed += InvalidateVisual;
            player.Moved += Follow;
        }

        double Long { get { return Math.Max(1, ActualWidth - 2 * Side); } }
        double Duration { get { return Math.Max(0.001, model.Recording.Duration); } }

        public double PlaceOf(double time)
        {
            return Side + Long * Math.Max(0, Math.Min(1, time / Duration));
        }

        double At(double x)
        {
            return Duration * Math.Max(0, Math.Min(1, (x - Side) / Long));
        }

        /// <summary>The one that is looked at has a block of another colour.</summary>
        public Beginning Shown
        {
            set
            {
                if (shown == value) return;
                shown = value;
                InvalidateVisual();
            }
        }

        void Follow()
        {
            Marker = player.Clip == null ? (double?)null : PlaceOf(player.Clip.TimeMap.SourceTime(player.Time));
        }

        protected override void OnRenderSizeChanged(SizeChangedInfo info)
        {
            base.OnRenderSizeChanged(info);
            SetMarker(MarkerWidth, 1.5, ActualHeight - 1.5, MarkerHead);
            Follow();
        }

        protected override void OnRender(DrawingContext d)
        {
            // The mouse is over all of it, not only over what is drawn.
            d.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
            d.DrawRoundedRectangle(Track, null, new Rect(Side, Above, Long, High), Corner, Corner);
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            IList<Beginning> all = model.Beginnings;
            List<Attempt> attempts = model.Attempts;
            Beginning over = pointed.HasValue ? model.At(At(pointed.Value)) : null;
            for (int i = 0; i < all.Count; i++)
            {
                Beginning b = all[i];
                Attempt a = attempts.Find(x => x.From == b.At);
                bool isLast = a != null && a == attempts[attempts.Count - 1];
                double left = PlaceOf(b.At), right = PlaceOf(model.UntilOf(b));
                Rect block = new Rect(left, Above, Math.Max(1.5, right - left - Between), High);
                double corner = Math.Min(Corner, block.Width / 2);
                Brush ground = b == shown ? Theme.Knob : a == null ? Out : isLast ? Won : Quiet;
                d.DrawRoundedRectangle(ground, null, block, corner, corner);
                if (b == over && b != shown) d.DrawRoundedRectangle(Over, null, block, corner, corner);
                if (a == null) continue;
                FormattedText t = Paint.Strong(a.Number.ToString(CultureInfo.InvariantCulture), 13, b == shown ? Theme.Ink : isLast ? OnWon : Theme.Knob, dpi);
                if (t.Width + 6 <= block.Width) d.DrawText(t, new Point(block.Left + (block.Width - t.Width) / 2, block.Top + (block.Height - t.Height) / 2));
            }
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            e.Handled = true;
            CaptureMouse();
            Seek(e.GetPosition(this).X);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            pointed = e.GetPosition(this).X;
            InvalidateVisual();
            if (IsMouseCaptured) Seek(pointed.Value);
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            base.OnMouseLeave(e);
            pointed = null;
            InvalidateVisual();
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            ReleaseMouseCapture();
        }

        void Seek(double x)
        {
            if (Sought != null) Sought(At(x));
        }
    }
}
