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
        const double Side = 14, Rim = 4, Gap = 5, Corner = 8, HandleWidth = 11;
        /// <summary>At least so much of what was before and after a moment is seen (seconds).</summary>
        const double Around = 5;

        static readonly Brush Dark = Theme.Brush(0xB4090910), Cut = Theme.Brush(0xCC090910), Pointed = Theme.Brush(0x8CFFFFFF), Empty = Theme.Brush(0x1AFFFFFF), Hot = Theme.Brush(0xFFFFB04D);
        static readonly Pen Edge = Line(0x2EFFFFFF, 1), Frame = Line(Theme.Accent, 2.5), Grip = Line(White, 2), Ring = Line(0xA6000000, 1.5);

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
        double offset;
        double? pointed;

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
            Height = 56;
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
        double High { get { return Math.Max(1, ActualHeight - 2 * Rim); } }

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
            SetMarker(4, 1.5, ActualHeight - 1.5);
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
                    slots.Add(new KeyValuePair<double, Rect>(p.From + (p.Until - p.From) * (i + 0.5) / count, new Rect(p.Left + p.Width * i / count, Rim, p.Width / count, High)));
            }
            List<double> next = slots.Select(s => s.Key).ToList();
            bool isNew = ActualWidth > 0 && !next.SequenceEqual(wanted);
            if (isNew) wanted = next;
            InvalidateVisual();
            PlaceMarker();
            if (isNew && WantsPictures != null) WantsPictures();
        }

        /// <summary>The place of the beginning and the end of a single moment. For the automatic tests, too.</summary>
        public double PlaceOf(double time)
        {
            Piece p = pieces.FirstOrDefault(q => time >= q.From && time <= q.Until) ?? pieces.FirstOrDefault();
            return p == null ? 0 : p.PlaceOf(time);
        }

        void PlaceMarker()
        {
            Marker = held == -1 || held == 1 || map == null || player.Clip != mapped || pieces.Count == 0 ? (double?)null : PlaceOf(map.SourceTime(player.Time));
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
                Rect place = new Rect(p.Left, Rim, p.Width, High);
                d.PushClip(new RectangleGeometry(place, Corner, Corner));
                d.DrawRectangle(Empty, null, place);
                foreach (KeyValuePair<double, Rect> slot in slots) if (slot.Value.Left >= place.Left - 0.01 && slot.Value.Right <= place.Right + 0.01) DrawPicture(d, slot);
                DrawCuts(d, p);
                if (single != null)
                {
                    double left = p.PlaceOf(single.From), right = p.PlaceOf(single.Until);
                    d.DrawRectangle(Dark, null, new Rect(place.Left, place.Top, Math.Max(0, left - place.Left), place.Height));
                    d.DrawRectangle(Dark, null, new Rect(right, place.Top, Math.Max(0, place.Right - right), place.Height));
                }
                d.Pop();
                d.DrawRoundedRectangle(null, Edge, place, Corner, Corner);
            }
            if (single != null && pieces.Count > 0) DrawHandles(d, pieces[0].PlaceOf(single.From), pieces[0].PlaceOf(single.Until));
            foreach (Piece p in pieces)
            {
                // The moment itself
                double x = p.PlaceOf(p.Moment.Best);
                if (!HighlightModel.IsOwn(p.Moment)) d.DrawEllipse(Hot, Ring, new Point(x, Rim), 3.5, 3.5);
            }
        }

        /// <summary>Where the mouse is</summary>
        protected override void OnRenderTop(DrawingContext d)
        {
            if (pointed != null && held == 0 && pieces.Count > 0 && HandleAt(pointed.Value) == 0) d.DrawRectangle(Pointed, null, new Rect(pointed.Value - 0.75, Rim, 1.5, High));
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
                d.DrawRectangle(Cut, null, new Rect(left, Rim, Math.Max(0, p.PlaceOf(cut.Until) - left), High));
            }
        }

        void DrawHandles(DrawingContext d, double left, double right)
        {
            Rect frame = new Rect(left - HandleWidth / 2, Rim, Math.Max(1, right - left + HandleWidth), High);
            d.DrawRoundedRectangle(null, Frame, Rect.Inflate(frame, 0, -1.25), 7, 7);
            foreach (int end in new[] { -1, 1 })
            {
                double x = end < 0 ? left - HandleWidth : right;
                // Round on the outside only
                StreamGeometry g = new StreamGeometry();
                using (StreamGeometryContext c = g.Open())
                {
                    double top = Rim, bottom = Rim + High, inner = end < 0 ? x + HandleWidth : x, outer = end < 0 ? x : x + HandleWidth, round = end * 7;
                    SweepDirection turn = end < 0 ? SweepDirection.Counterclockwise : SweepDirection.Clockwise;
                    c.BeginFigure(new Point(inner, top), true, true);
                    c.LineTo(new Point(outer - round, top), true, false);
                    c.ArcTo(new Point(outer, top + 7), new Size(7, 7), 0, false, turn, true, false);
                    c.LineTo(new Point(outer, bottom - 7), true, false);
                    c.ArcTo(new Point(outer - round, bottom), new Size(7, 7), 0, false, turn, true, false);
                    c.LineTo(new Point(inner, bottom), true, false);
                }
                g.Freeze();
                d.DrawGeometry(Theme.Accent, null, g);
                d.DrawLine(Grip, new Point(x + HandleWidth / 2, Rim + High / 2 - 7), new Point(x + HandleWidth / 2, Rim + High / 2 + 7));
            }
        }

        // ------------------------------------------------------------------ Mouse

        /// <summary>-1 the beginning, 1 the end, 0 none of them</summary>
        int HandleAt(double x)
        {
            if (single == null || pieces.Count == 0) return 0;
            const double near = 5;
            double left = pieces[0].PlaceOf(single.From), right = pieces[0].PlaceOf(single.Until);
            if (x >= right - 1 && x <= right + HandleWidth + near) return 1;
            if (x <= left + 1 && x >= left - HandleWidth - near) return -1;
            return 0;
        }

        public void Press(double x)
        {
            if (pieces.Count == 0) return;
            held = HandleAt(x);
            if (held == 0) held = 2;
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
            else if (held != 0)
            {
                double at = pieces[0].At(x - offset);
                if (held < 0) at = Math.Min(at, single.Until - HighlightModel.Shortest);
                else at = Math.Max(at, single.From + HighlightModel.Shortest);
                if (Stretched != null) Stretched(single, held < 0 ? at : single.From, held < 0 ? single.Until : at, held < 0);
            }
            Cursor = held == 1 || held == -1 || held == 0 && HandleAt(x) != 0 ? Cursors.SizeWE : Cursors.Hand;
            InvalidateTop();
        }

        public void Release()
        {
            if (held == 0) return;
            bool wasHandle = held != 2;
            held = 0;
            if (wasHandle && Held != null) Held(false);
            Follow();
            InvalidateTop();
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
