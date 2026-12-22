using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Highlights
{
    /// <summary>
    /// The clip as a piece of film below the picture. A single moment is seen together with what was before and after it, and can
    /// be made longer or shorter at its two ends. Several ones lie side by side, as they follow each other in the video. A click
    /// does not take the focus: the keys go on working for the window.
    /// </summary>
    sealed class ClipStrip : MarkedStrip
    {
        /// <summary>Room at both ends for the handles, above and below for the marker, and between two moments</summary>
        public const double Side = 22, Above = 9;
        const double Below = 5, Gap = 6, Corner = 9, HandleWidth = 14, FilmHeight = 52, MarkerWidth = 3, MarkerHead = 11;
        /// <summary>From a number to the edges of its piece of film</summary>
        const double Away = 5;
        /// <summary>At least so much of what was before and after a moment is seen (seconds).</summary>
        const double Around = 5;

        static readonly Brush Dark = Theme.Brush(0xB00B0B0B), Cut = Theme.Brush(0xC80B0B0B), Pointed = Theme.Brush(0x8CFFFFFF);
        static readonly Pen Frame = Line(Theme.Knob, 3), Grip = Line(Theme.Ink, 2), Between = Line(Theme.Well, 2);

        /// <summary>What lies side by side: seconds of the recording, and where they are seen</summary>
        sealed class Piece
        {
            public double From, Until, Left, Width;
            public Highlight Moment;

            public double PlaceOf(double time)
            {
                return Left + Width * Math.Max(0, Math.Min(1, (time - From) / (Until - From)));
            }

            public double At(double x)
            {
                return From + (Until - From) * Math.Max(0, Math.Min(1, (x - Left) / Width));
            }
        }

        readonly HighlightModel model;
        readonly ClipPlayer player;
        readonly HighlightPictures pictures;
        readonly List<Piece> pieces = new List<Piece>();
        readonly List<KeyValuePair<double, Rect>> slots = new List<KeyValuePair<double, Rect>>();
        List<double> wanted = new List<double>();
        TimeMap map;
        Project mapped;
        /// <summary>Of a single moment: which one it is, and what of the recording is seen around it</summary>
        Highlight single;
        double from, until;
        /// <summary>What the mouse holds: -1 the beginning, 1 the end, 2 the marker, 0 nothing</summary>
        int held;
        /// <summary>It played before the marker was taken, and shall go on from where it is let go.</summary>
        bool goesOn;
        double offset;
        double? pointed;
        /// <summary>The one with the marker; null = there is no marker.</summary>
        Piece current;

        /// <summary>Other small pictures are needed, see Wanted.</summary>
        public event Action WantsPictures;
        /// <summary>The user wants to see this moment of the clip (seconds of the clip).</summary>
        public event Action<double> Sought;
        /// <summary>The moment shall begin and end there (seconds of the recording). True: its beginning was moved.</summary>
        public event Action<Highlight, double, double, bool> Stretched;
        /// <summary>The user holds an end of it, or has let it go.</summary>
        public event Action<bool> Held;

        public ClipStrip(HighlightModel model, ClipPlayer player, HighlightPictures pictures)
        {
            this.model = model;
            this.player = player;
            this.pictures = pictures;
            Height = FilmHeight + Above + Below;
            MinWidth = 160;
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
            System.Windows.Automation.AutomationProperties.SetName(this, Text.Get("Klibin filmi: başını ve sonunu buradan ayarlarsın"));
            model.Changed += Follow;
            player.Moved += PlaceMarker;
            pictures.Added += InvalidateVisual;
            Follow();
        }

        // ------------------------------------------------------------------ What is where

        /// <summary>The moments of which small pictures are needed (seconds of the recording)</summary>
        public IList<double> Wanted { get { return wanted; } }

        double Long { get { return Math.Max(1, ActualWidth - 2 * Side); } }
        double High { get { return Math.Max(1, ActualHeight - Above - Below); } }

        void Follow()
        {
            IList<Highlight> shown = model.Shown;
            if (model.IsJoined || shown.Count == 0) single = null;
            else if (held == 0)
            {
                Highlight h = shown[0];
                // As long as there is enough to be seen on both sides, it does not move under the mouse.
                double end = model.Recording.Duration, near = Around * 0.6;
                bool isEnough = h.From - from >= Math.Min(near, h.From) && until - h.Until >= Math.Min(near, end - h.Until) && until - from < 4 * (h.Until - h.From) + 4 * Around;
                if (h != single || !isEnough || until > end)
                {
                    double around = Math.Max(Around, (h.Until - h.From) * 0.35);
                    from = Math.Max(0, h.From - around);
                    until = Math.Min(end, h.Until + around);
                }
                single = h;
            }
            if (model.Clip != mapped)
            {
                mapped = model.Clip;
                map = mapped == null ? null : mapped.TimeMap;
            }
            Lay();
        }

        protected override void OnRenderSizeChanged(SizeChangedInfo info)
        {
            base.OnRenderSizeChanged(info);
            SetMarker(MarkerWidth, 1.5, ActualHeight - 1.5, MarkerHead);
            Lay();
        }

        /// <summary>Where the moments and their small pictures lie</summary>
        void Lay()
        {
            pieces.Clear();
            slots.Clear();
            IList<Highlight> shown = model.Shown;
            if (single != null) pieces.Add(new Piece { From = from, Until = until, Left = Side, Width = Long, Moment = single });
            else if (shown.Count > 0)
            {
                double all = shown.Sum(h => h.Until - h.From), room = Math.Max(1, Long - Gap * (shown.Count - 1)), x = Side;
                foreach (Highlight h in shown)
                {
                    Piece p = new Piece { From = h.From, Until = h.Until, Left = x, Width = room * (h.Until - h.From) / all, Moment = h };
                    pieces.Add(p);
                    x += p.Width + Gap;
                }
            }
            double shape = Math.Max(0.6, Math.Min(2.2, model.Recording.Screen.PixelWidth / (double)Math.Max(1, model.Recording.Screen.PixelHeight)));
            foreach (Piece p in pieces)
            {
                int count = Math.Max(1, Math.Min(24, (int)Math.Round(p.Width / (High * shape))));
                for (int i = 0; i < count; i++)
                    slots.Add(new KeyValuePair<double, Rect>(model.Kept(p.From, p.Until, p.From + (p.Until - p.From) * (i + 0.5) / count), new Rect(p.Left + p.Width * i / count, Above, p.Width / count, High)));
            }
            List<double> next = slots.Select(s => s.Key).ToList();
            bool isNew = ActualWidth > 0 && !next.SequenceEqual(wanted);
            if (isNew) wanted = next;
            InvalidateVisual();
            InvalidateTop();
            PlaceMarker();
            if (isNew && WantsPictures != null) WantsPictures();
        }

        /// <summary>The place of the beginning and the end of a single moment. For the automatic tests, too.</summary>
        public double PlaceOf(double time)
        {
            Piece p = PieceOf(time);
            return p == null ? 0 : p.PlaceOf(time);
        }

        void PlaceMarker()
        {
            if (IsEndHeld || map == null || player.Clip != mapped || pieces.Count == 0)
            {
                Marker = null;
                SetCurrent(null);
                return;
            }
            // All of it lies between the handles: at the beginning and at the end it would cover one of them.
            const double half = MarkerWidth / 2 + 1.5;
            double time = map.SourceTime(player.Time);
            Piece p = PieceOf(time);
            double left = single != null ? p.PlaceOf(single.From) : p.Left, right = single != null ? p.PlaceOf(single.Until) : p.Left + p.Width;
            Marker = Math.Max(left + half, Math.Min(right - half, p.PlaceOf(time)));
            SetCurrent(p);
        }

        void SetCurrent(Piece p)
        {
            if (p == current) return;
            current = p;
            InvalidateTop();
        }

        /// <summary>The one in which this moment of the recording lies. Never null if there is one at all.</summary>
        Piece PieceOf(double time)
        {
            return pieces.FirstOrDefault(p => time >= p.From && time <= p.Until) ?? pieces.FirstOrDefault();
        }

        Piece PieceAt(double x)
        {
            return pieces.LastOrDefault(p => x >= p.Left - Gap / 2) ?? pieces.FirstOrDefault();
        }

        // ------------------------------------------------------------------ Drawing

        protected override void OnRender(DrawingContext d)
        {
            d.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));       // so that the mouse is heard everywhere
            foreach (Piece p in pieces)
            {
                Rect place = new Rect(p.Left, Above, p.Width, High), edge = place;
                d.PushClip(new RectangleGeometry(place, Corner, Corner));
                d.DrawRectangle(Theme.Lane, null, place);
                foreach (KeyValuePair<double, Rect> slot in slots)
                {
                    if (slot.Value.Left < place.Left - 0.01 || slot.Value.Right > place.Right + 0.01) continue;
                    DrawPicture(d, slot);
                    if (slot.Value.Left > place.Left + 1) d.DrawLine(Between, slot.Value.TopLeft, slot.Value.BottomLeft);
                }
                DrawCuts(d, p);
                if (single != null)
                {
                    double left = p.PlaceOf(single.From), right = p.PlaceOf(single.Until);
                    d.DrawRectangle(Dark, null, new Rect(place.Left, place.Top, Math.Max(0, left - place.Left), place.Height));
                    d.DrawRectangle(Dark, null, new Rect(right, place.Top, Math.Max(0, place.Right - right), place.Height));
                }
                d.Pop();
                if (edge.Width > 1) edge.Inflate(-0.5, -0.5);
                d.DrawRoundedRectangle(null, Finder.Rim, edge, Corner - 0.5, Corner - 0.5);       // a dark picture would have no end
            }
            if (single != null && pieces.Count > 0) DrawHandles(d, pieces[0].PlaceOf(single.From), pieces[0].PlaceOf(single.Until));
        }

        /// <summary>Of the clip itself, without what is seen around it</summary>
        double LeftOf(Piece p) { return single != null ? p.PlaceOf(single.From) + 3 : p.Left; }
        double RightOf(Piece p) { return single != null ? p.PlaceOf(single.Until) - 3 : p.Left + p.Width; }

        bool HasRoom(Piece p)
        {
            return RightOf(p) - LeftOf(p) >= NumberSign.Wide + 2 * Away;
        }

        /// <summary>The number of the moment, where it is at its best: whoever makes the clip shorter sees what must stay in it.</summary>
        void DrawNumber(DrawingContext d, Piece p, double dpi)
        {
            const double high = 20;
            double left = LeftOf(p), right = RightOf(p);
            double x = HasRoom(p) ? Math.Max(left + Away, Math.Min(right - Away - NumberSign.Wide, p.PlaceOf(p.Moment.Best) - NumberSign.Wide / 2))
                : Math.Max(Side, Math.Min(Side + Long - NumberSign.Wide, (left + right - NumberSign.Wide) / 2));
            NumberSign.Draw(d, new Rect(x, Above + Away, NumberSign.Wide, high), model.NumberOf(p.Moment), true, false, false, dpi);
        }

        /// <summary>
        /// Where the mouse is, and the numbers: the marker goes behind them. Among many moments the one that is seen now has its
        /// number, however narrow it is.
        /// </summary>
        protected override void OnRenderTop(DrawingContext d)
        {
            if (pointed != null && held == 0 && pieces.Count > 0 && HandleAt(pointed.Value) == 0) d.DrawRectangle(Pointed, null, new Rect(pointed.Value - 0.75, Above, 1.5, High));
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            foreach (Piece p in pieces) if (HasRoom(p)) DrawNumber(d, p, dpi);
            if (single == null && current != null && !HasRoom(current)) DrawNumber(d, current, dpi);
        }

        void DrawPicture(DrawingContext d, KeyValuePair<double, Rect> slot)
        {
            BitmapSource b = pictures.At(slot.Key);
            if (b == null) return;
            Rect r = slot.Value;
            double k = Math.Max(r.Width / b.PixelWidth, r.Height / b.PixelHeight), wide = b.PixelWidth * k, high = b.PixelHeight * k;
            d.PushClip(new RectangleGeometry(r));
            d.DrawImage(b, new Rect(r.Left + (r.Width - wide) / 2, r.Top + (r.Height - high) / 2, wide, high));
            d.Pop();
        }

        /// <summary>What the user has cut out in the editor stays out, and that is seen here.</summary>
        void DrawCuts(DrawingContext d, Piece p)
        {
            foreach (Highlight cut in model.CutBetween(p.From, p.Until))
            {
                double left = p.PlaceOf(cut.From);
                Rect place = new Rect(left, Above, Math.Max(0, p.PlaceOf(cut.Until) - left), High);
                d.DrawRectangle(Cut, null, place);
                d.DrawRectangle(Hatch, null, place);
            }
        }

        /// <summary>A white frame around the clip. Its two ends are thick, and there it can be pulled.</summary>
        void DrawHandles(DrawingContext d, double left, double right)
        {
            const double round = 8;
            double top = Above, bottom = Above + High;
            d.DrawLine(Frame, new Point(left - 1, top + 1.5), new Point(right + 1, top + 1.5));
            d.DrawLine(Frame, new Point(left - 1, bottom - 1.5), new Point(right + 1, bottom - 1.5));
            foreach (int end in new[] { -1, 1 })
            {
                double x = end < 0 ? left - HandleWidth : right;
                // Round on the outside only
                StreamGeometry g = new StreamGeometry();
                using (StreamGeometryContext c = g.Open())
                {
                    double inner = end < 0 ? x + HandleWidth : x, outer = end < 0 ? x : x + HandleWidth;
                    SweepDirection turn = end < 0 ? SweepDirection.Counterclockwise : SweepDirection.Clockwise;
                    c.BeginFigure(new Point(inner, top), true, true);
                    c.LineTo(new Point(outer - end * round, top), true, false);
                    c.ArcTo(new Point(outer, top + round), new Size(round, round), 0, false, turn, true, false);
                    c.LineTo(new Point(outer, bottom - round), true, false);
                    c.ArcTo(new Point(outer - end * round, bottom), new Size(round, round), 0, false, turn, true, false);
                    c.LineTo(new Point(inner, bottom), true, false);
                }
                g.Freeze();
                d.DrawGeometry(Theme.Knob, null, g);
                foreach (int side in new[] { -1, 1 })
                    d.DrawLine(Grip, new Point(x + HandleWidth / 2 + side * 2, Above + High / 2 - 7), new Point(x + HandleWidth / 2 + side * 2, Above + High / 2 + 7));
            }
        }

        // ------------------------------------------------------------------ Mouse

        /// <summary>-1 the beginning, 1 the end, 0 none of them</summary>
        int HandleAt(double x)
        {
            if (single == null || pieces.Count == 0) return 0;
            const double near = 9;
            double left = pieces[0].PlaceOf(single.From), right = pieces[0].PlaceOf(single.Until);
            if (x >= right - 1 && x <= right + HandleWidth + near) return 1;
            if (x <= left + 1 && x >= left - HandleWidth - near) return -1;
            return 0;
        }

        /// <summary>The mouse holds the beginning or the end of the clip. Nothing else may change it meanwhile.</summary>
        public bool IsEndHeld { get { return held == -1 || held == 1; } }

        public void Press(double x)
        {
            if (pieces.Count == 0) return;
            held = HandleAt(x);
            if (held == 0)
            {
                held = 2;
                // It would begin to play anew at every step of the mouse, and would run away from it in between.
                goesOn = player.IsPlaying;
                player.Pause();
            }
            else
            {
                offset = x - pieces[0].PlaceOf(held < 0 ? single.From : single.Until);
                if (Held != null) Held(true);
            }
            Move(x);
        }

        public void Move(double x)
        {
            pointed = x;
            if (held == 2) Seek(x);
            else if (held != 0 && single != null && pieces.Count > 0)
            {
                double at = pieces[0].At(x - offset);
                if (held < 0) at = Math.Min(at, single.Until - HighlightModel.Shortest);
                else at = Math.Max(at, single.From + HighlightModel.Shortest);
                if (Stretched != null) Stretched(single, held < 0 ? at : single.From, held < 0 ? single.Until : at, held < 0);
            }
            Cursor = IsEndHeld || held == 0 && HandleAt(x) != 0 ? Cursors.SizeWE : Cursors.Hand;
            InvalidateTop();
        }

        public void Release()
        {
            if (held == 0) return;
            bool wasEnd = IsEndHeld;
            held = 0;
            if (wasEnd && Held != null) Held(false);
            Follow();
            InvalidateTop();
            // At the end of the clip it would begin once more.
            if (!wasEnd && goesOn && IsVisible && player.Time < player.Duration - 0.05) player.Play();
        }

        void Seek(double x)
        {
            Piece p = PieceAt(x);
            if (p == null || map == null || map.Entries.Length == 0) return;
            double source = Math.Max(p.Moment.From, Math.Min(p.Moment.Until, p.At(x)));
            // What was cut out is not there: the next thing that is.
            double? time = map.OutputTime(source);
            for (int i = 0; time == null && i < map.Entries.Length; i++) if (map.Entries[i].Clip.SourceStart >= source) time = map.Entries[i].OutputStart;
            if (Sought != null) Sought(time ?? player.Duration);
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            e.Handled = true;
            if (held == 0 && CaptureMouse()) Press(e.GetPosition(this).X);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            Move(e.GetPosition(this).X);
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            e.Handled = held != 0;
            ReleaseMouseCapture();
        }

        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            Release();
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            pointed = null;
            InvalidateTop();
        }
    }
}
