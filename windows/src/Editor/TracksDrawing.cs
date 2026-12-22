using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Editor
{
    /// <summary>How the tracks look. Only what can be seen is drawn.</summary>
    sealed partial class Tracks
    {
        const double ClipCorner = 12, LaneCorner = 9;
        /// <summary>How wide the grips at the ends of what is chosen are.</summary>
        const double ClipGrip = 13, LaneGrip = 10;
        /// <summary>The white frame around what is chosen, and the dark line between it and the colour of a lane.</summary>
        const double Frame = 2, Between = 2;
        /// <summary>The flag of a marked moment, and how far from its pole the name begins.</summary>
        const double FlagWidth = 13, FlagName = 17;

        // The editor is always dark, so what is drawn here can keep its colours.
        static readonly Brush Quiet = InStudio("Text2"), Hint = InStudio("Text3"), LongTick = InStudio("Text3"), ShortTick = InStudio("FillStrong");
        /// <summary>What was covered without the user</summary>
        static readonly Brush Calm = Theme.Brush(0x4D93E2AB);
        static readonly Brush Unseen = InStudio("FillOver"), Bright = Theme.Knob, Shade = Theme.Brush(0xB80B0B0B), Lit = Theme.Brush(0x33FFFFFF);
        static readonly Pen Over = Corners.Pen(Bright, 2);

        /// <summary>Seconds between two long ticks, and how many short ones that makes.</summary>
        static readonly double[,] TickSteps =
        {
            { 0.2, 4 }, { 0.5, 5 }, { 1, 2 }, { 2, 4 }, { 5, 5 }, { 10, 5 }, { 15, 3 }, { 30, 6 }, { 60, 6 }, { 120, 4 }, { 300, 5 }, { 600, 5 }, { 900, 3 },
            { 1800, 6 }, { 3600, 6 }, { 7200, 4 }, { 21600, 6 }, { 86400, 4 }
        };

        double dpi = 1;
        readonly List<Rect> words = new List<Rect>();

        /// <summary>Where words stand on the ruler: what the plate of the playhead touches of them it hides as a whole.</summary>
        public List<Rect> Words { get { return words; } }

        /// <summary>The ruler looks different now.</summary>
        public event Action Drawn;

        static Brush InStudio(string name)
        {
            return (Brush)Theme.Studio[name];
        }

        static Brush ColorOf(PartKind kind)
        {
            return kind == PartKind.Zoom ? Theme.Zoom : kind == PartKind.Layout ? Theme.Layout : Theme.Mask;
        }

        protected override void OnRenderSizeChanged(SizeChangedInfo info)
        {
            base.OnRenderSizeChanged(info);
            Refresh();
        }

        protected override void OnRender(DrawingContext d)
        {
            dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            DrawRuler(d);
            double left = X(0), width = Math.Max(0, model.Duration * scale);
            foreach (PartKind kind in new[] { PartKind.Zoom, PartKind.Layout, PartKind.Mask })
                if (Has(kind)) d.DrawRoundedRectangle(Theme.Lane, null, new Rect(left, TopOf(kind), width, HeightOf(kind)), LaneCorner, LaneCorner);
            bool hasGhost = ghostEnd > ghostStart && grab == Grab.None;
            if (hasGhost) DrawGhost(d);
            else if (model.Project.Zooms.Count == 0)
            {
                FormattedText t = Paint.Label(Text.Get("Zoom eklemek için buraya tıkla"), 13.5, false, Hint, dpi);
                double x = Math.Max(left, 0) + 14;
                if (x + t.Width < left + width - 14) d.DrawText(t, new Point(x, MiddleOf(PartKind.Zoom) - t.Height / 2));
            }
            // What is chosen lies above its neighbours, as it does for the mouse.
            Bar chosen = null;
            foreach (Bar b in Bars())
                if (IsSelected(b) && !b.Group.HasValue) chosen = b;
                else if (b.Group.HasValue) DrawGroup(d, b, IsSelected(b), Same(held ?? hovered, b));
                else Draw(d, b, false);
            if (chosen != null) Draw(d, chosen, true);
            if (Drawn != null) Drawn();
        }

        void Draw(DrawingContext d, Bar b, bool isChosen)
        {
            if (b.Rect.Right < -4 || b.Rect.Left > ActualWidth + 4) return;
            bool isOver = held != null ? Same(held, b) : Same(hovered, b);
            if (b.Clip != null) DrawClip(d, b, isChosen, isOver);
            else DrawBlock(d, b, isChosen, isOver);
        }

        /// <summary>On whole pixels of the display.</summary>
        double Aligned(double x)
        {
            return Math.Round(x * dpi) / dpi;
        }

        /// <summary>The corners of something that may be very narrow, so that it does not become pointed.</summary>
        static double RoundOf(Rect r, double usual)
        {
            return Math.Max(0, Math.Min(usual, Math.Min(r.Width, r.Height) / 2));
        }

        static void Fill(DrawingContext d, Brush color, Rect r, double corner)
        {
            corner = RoundOf(r, corner);
            d.DrawRoundedRectangle(color, null, r, corner, corner);
        }

        // ------------------------------------------------------------------ Ruler

        void DrawRuler(DrawingContext d)
        {
            // The flags come first: a time that would lie under one gives way.
            words.Clear();
            DrawFlags(d);
            List<Flag> taken = Flags();
            int row = 0;
            while (row < TickSteps.GetLength(0) - 1 && TickSteps[row, 0] * scale < (TickSteps[row, 0] < 1 ? 80 : 64)) row++;
            double major = TickSteps[row, 0], step = major / TickSteps[row, 1];
            long count = (long)TickSteps[row, 1];
            long first = Math.Max(0, (long)Math.Floor((offset - Leading - 80) / scale / step)), last = (long)Math.Floor((offset - Leading + ActualWidth) / scale / step);
            for (long i = first; i <= last; i++)
            {
                if (i * step > model.Duration + 1e-6) break;
                bool isLong = i % count == 0;
                // The short ones stay below the figures.
                double x = Aligned(X(i * step)), height = isLong ? 11 : 4;
                Rect tick = new Rect(x, Ruler - 1 - height, 1 / dpi, height);
                if (!taken.Exists(f => f.Room.IntersectsWith(tick))) d.DrawRectangle(isLong ? LongTick : ShortTick, null, tick);
                if (!isLong) continue;
                FormattedText t = Paint.Label(major < 1 ? Format.Timecode(i * step) : Format.Clock(i * step + 1e-6), 12.5, false, Quiet, dpi);
                Rect at = new Rect(x + 6, Ruler - 11 - t.Height / 2, t.Width, t.Height);
                // Half a time says nothing.
                if (at.Left < 0 || at.Right > ActualWidth - 4 || taken.Exists(f => f.Room.IntersectsWith(at))) continue;
                d.DrawText(t, at.TopLeft);
                words.Add(at);
            }
        }

        /// <summary>A moment that was marked while recording: a small flag, with its name where there is room.</summary>
        struct Flag
        {
            public double Time;
            public bool HasName;
            /// <summary>Its part of the ruler: a click there goes to its very moment, and no time is written there.</summary>
            public Rect Room;
        }

        /// <summary>Those that can be seen.</summary>
        List<Flag> Flags()
        {
            if (flags != null) return flags;
            flags = new List<Flag>();
            List<double> marks = model.Marks;
            double name = marks.Count > 0 ? NameOfFlag().Width : 0;
            for (int i = 0; i < marks.Count; i++)
            {
                double x = X(marks[i]), end = i + 1 < marks.Count ? X(marks[i + 1]) - 10 : ActualWidth - 6;
                if (x < -FlagWidth || x > ActualWidth) continue;
                bool hasName = x + FlagName + name <= end;
                flags.Add(new Flag { Time = marks[i], HasName = hasName, Room = new Rect(x - 4, 0, 8 + (hasName ? FlagName + name : FlagWidth), Ruler) });
            }
            return flags;
        }

        FormattedText NameOfFlag()
        {
            return Paint.Label(Text.Get("İşaret"), 12.5, true, InStudio("Text"), dpi);
        }

        void DrawFlags(DrawingContext d)
        {
            foreach (Flag f in Flags())
            {
                double x = Aligned(X(f.Time));
                StreamGeometry flag = new StreamGeometry();
                using (StreamGeometryContext c = flag.Open())
                {
                    c.BeginFigure(new Point(x, 2), true, true);
                    c.LineTo(new Point(x + 2, 2), false, false);
                    c.LineTo(new Point(x + FlagWidth, 8), false, false);
                    c.LineTo(new Point(x + 2, 14), false, false);
                    c.LineTo(new Point(x + 2, Ruler), false, false);
                    c.LineTo(new Point(x, Ruler), false, false);
                }
                d.DrawGeometry(Bright, null, flag);
                if (!f.HasName) continue;
                FormattedText name = NameOfFlag();
                Rect at = new Rect(x + FlagName, Ruler - 11 - name.Height / 2, name.Width, name.Height);
                d.DrawText(name, at.TopLeft);
                words.Add(at);
            }
        }

        // ------------------------------------------------------------------ Clips

        void DrawClip(DrawingContext d, Bar b, bool isChosen, bool isOver)
        {
            Rect r = b.Rect;
            double corner = RoundOf(r, ClipCorner);
            d.PushClip(new RectangleGeometry(r, corner, corner));
            d.DrawRectangle(Unseen, null, r);
            DrawPictures(d, b);
            DrawPauses(d, b);
            d.Pop();
            DrawClipText(d, b, isChosen);
            if (isChosen)
            {
                double end = GripOf(r, ClipGrip);
                Rect around = new Rect(r.Left - 1, r.Top - Frame, r.Width + 2, r.Height + 2 * Frame), within = new Rect(r.Left + end, r.Top, Math.Max(0, r.Width - 2 * end), r.Height);
                double outer = RoundOf(around, ClipCorner + 1), inner = RoundOf(within, 5);
                GeometryGroup frame = new GeometryGroup { FillRule = FillRule.EvenOdd };
                frame.Children.Add(new RectangleGeometry(around, outer, outer));
                frame.Children.Add(new RectangleGeometry(within, inner, inner));
                d.DrawGeometry(Bright, null, frame);
                DrawGrips(d, r, end, 3, 22, Theme.Ink);
            }
            else if (isOver)
            {
                Rect line = r;
                line.Inflate(-1, -1);
                corner = RoundOf(line, ClipCorner - 1);
                d.DrawRoundedRectangle(null, Over, line, corner, corner);
                // White on pictures that may be white.
                DrawGrips(d, r, GripOf(r, ClipGrip + 3), 7, 25, Theme.Ink);
                DrawGrips(d, r, GripOf(r, ClipGrip + 3), 4, 22, Bright);
            }
        }

        /// <summary>Narrow parts keep something to take hold of between their ends.</summary>
        static double GripOf(Rect r, double usual)
        {
            return Math.Min(usual, r.Width / 4);
        }

        /// <summary>A short bar in the middle of both ends: they can be pulled.</summary>
        static void DrawGrips(DrawingContext d, Rect r, double end, double width, double height, Brush color)
        {
            if (end < width + 3) return;
            double y = r.Top + (r.Height - height) / 2;
            d.DrawRoundedRectangle(color, null, new Rect(r.Left + (end - width) / 2, y, width, height), width / 2, width / 2);
            d.DrawRoundedRectangle(color, null, new Rect(r.Right - (end + width) / 2, y, width, height), width / 2, width / 2);
        }

        /// <summary>How long it is, and how much faster than it was recorded.</summary>
        void DrawClipText(DrawingContext d, Bar b, bool isChosen)
        {
            FormattedText length = Paint.Label(Format.Length(b.Clip.OutputDuration), 13, true, InStudio("Text"), dpi);
            double wide = length.Width + 18, right = b.Rect.Right - (isChosen ? ClipGrip + 4 : 6), x = Math.Max(b.Rect.Left, 0) + ClipGrip + 9;
            if (x + wide > right) x = Math.Max(b.Rect.Left, 0) + (isChosen ? ClipGrip + 4 : 6);
            if (x + wide > right) return;
            Rect plate = PlateAt(b, x, wide);
            d.DrawRoundedRectangle(Theme.Well, null, plate, 7, 7);
            d.DrawText(length, new Point(x + 9, plate.Top + (plate.Height - length.Height) / 2));
            if (Math.Abs(b.Clip.Speed - 1) < 0.001) return;
            x += wide + 5;
            FormattedText sign = Paint.Sign(Glyph.Speed, 14, InStudio("Text"), dpi), speed = Paint.Strong(Format.Factor(b.Clip.Speed), 13, InStudio("Text"), dpi);
            wide = sign.Width + speed.Width + 23;
            if (x + wide > right) return;
            plate = PlateAt(b, x, wide);
            d.DrawRoundedRectangle(Theme.Well, null, plate, 7, 7);
            d.DrawText(sign, new Point(x + 8, plate.Top + (plate.Height - sign.Height) / 2));
            d.DrawText(speed, new Point(x + 14 + sign.Width, plate.Top + (plate.Height - speed.Height) / 2));
        }

        static Rect PlateAt(Bar b, double x, double width)
        {
            double height = 24, below = b.Rect.Height < 60 ? 5 : 7;
            return new Rect(x, b.Rect.Bottom - below - height, width, height);
        }

        void DrawPictures(DrawingContext d, Bar b)
        {
            Project p = model.Project;
            Area crop = Scene.CropOf(p);
            double aspect = p.Screen.PixelWidth > 0 && p.Screen.PixelHeight > 0 ? p.Screen.PixelWidth * crop.Width / (p.Screen.PixelHeight * crop.Height) : 16.0 / 9;
            Rect r = b.Rect;
            double width = Math.Max(28, Math.Round(r.Height * aspect));
            int first = (int)Math.Max(0, Math.Floor(-r.Left / width)), last = (int)Math.Floor((Math.Min(ActualWidth, r.Right) - r.Left) / width);
            bool isCropped = !Json.Same(crop, Area.Unit);
            for (int i = first; i <= last; i++)
            {
                BitmapSource picture = thumbnails.At(Math.Min(b.Clip.SourceStart + (i + 0.5) * width / scale * b.Clip.Speed, b.Clip.SourceEnd));
                Rect tile = new Rect(r.Left + i * width, r.Top, width, r.Height);
                if (picture != null && isCropped)
                {
                    double w = tile.Width / crop.Width, h = tile.Height / crop.Height;
                    d.PushClip(new RectangleGeometry(tile));
                    d.DrawImage(picture, new Rect(tile.Left - crop.Left * w, tile.Top - crop.Top * h, w, h));
                    d.Pop();
                }
                else if (picture != null) d.DrawImage(picture, tile);
                d.DrawRectangle(Theme.Well, null, new Rect(Aligned(tile.Right) - 1 / dpi, r.Top, 1 / dpi, r.Height));
            }
        }

        // ------------------------------------------------------------------ Where nothing happens

        /// <summary>A part of the video in which nothing happens, as it lies on the strip.</summary>
        struct Pause
        {
            public double Left, Right, Seconds;
            public string Name;
        }

        /// <summary>Those that were found and have not been cut out or made quick yet.</summary>
        List<Pause> Pauses()
        {
            if (pauses != null) return pauses;
            pauses = new List<Pause>();
            foreach (IdlePart p in model.IdleInVideo(EditorModel.FastestSpeed))
            {
                double from = model.Map.NearestOutputTime(p.Start), to = model.Map.NearestOutputTime(p.End);
                if (to > from) pauses.Add(new Pause { Left = X(from), Right = X(to), Seconds = to - from, Name = Text.Get(model.Project.Screen.IsAlone ? "Sessiz" : "Hareketsiz") });
            }
            return pauses;
        }

        /// <summary>They lie in the shade, with a word that says why.</summary>
        void DrawPauses(DrawingContext d, Bar b)
        {
            foreach (Pause p in Pauses())
            {
                double left = Math.Max(p.Left, b.Rect.Left), right = Math.Min(p.Right, b.Rect.Right);
                if (right <= left || right < 0 || left > ActualWidth) continue;
                d.DrawRectangle(Shade, null, new Rect(left, b.Rect.Top, right - left, b.Rect.Height));
                // Where the clip itself begins or ends nothing has to be marked.
                foreach (double x in new[] { left, right - 1 })
                    if (x > b.Rect.Left && x < b.Rect.Right - 1) d.DrawRectangle(Hint, null, new Rect(Aligned(x), b.Rect.Top, 1, b.Rect.Height));
                FormattedText word = Paint.Label(p.Name, 12.5, true, InStudio("Text"), dpi);
                double from = Math.Max(left, 0), to = Math.Min(right, ActualWidth);
                // The upper half: below there is how long the clip is.
                if (word.Width + 12 <= to - from) d.DrawText(word, new Point((from + to - word.Width) / 2, b.Rect.Top + (b.Rect.Height < 60 ? 2 : 9)));
            }
        }

        // ------------------------------------------------------------------ Zooms, layouts and masks

        void DrawBlock(DrawingContext d, Bar b, bool isChosen, bool isOver)
        {
            Rect r = b.Rect;
            Brush color = ColorOf(b.Part.Kind);
            double left = r.Left, right = r.Right;
            if (isChosen)
            {
                double end = GripOf(r, LaneGrip);
                Fill(d, Bright, new Rect(r.Left - 1, r.Top - Frame, r.Width + 2, r.Height + 2 * Frame), LaneCorner + Frame);
                Rect within = new Rect(r.Left + end, r.Top, Math.Max(0, r.Width - 2 * end), r.Height);
                Fill(d, Theme.Ink, within, 6);
                double between = Math.Min(Between, within.Width / 4);
                left = within.Left + between;
                right = within.Right - between;
                Fill(d, color, new Rect(left, r.Top + Between, right - left, r.Height - 2 * Between), 4.5);
                DrawGrips(d, r, end, 2.5, 14, Theme.Ink);
            }
            else
            {
                Fill(d, color, r, LaneCorner);
                if (isOver)
                {
                    Fill(d, Lit, r, LaneCorner);
                    DrawGrips(d, r, GripOf(r, LaneGrip), 2.5, 14, Theme.Ink);
                }
            }
            double air = isChosen ? 7 : 12;
            DrawBlockText(d, b, Math.Max(left, 0) + air, right - air + 3, r.Top + r.Height / 2);
        }

        /// <summary>What the shield or the finder has covered: calmer than what the user has made, and without anything to pull.</summary>
        void DrawGroup(DrawingContext d, Bar b, bool isChosen, bool isOver)
        {
            Rect r = b.Rect;
            if (r.Right < -4 || r.Left > ActualWidth + 4) return;
            if (isChosen)
            {
                Fill(d, Bright, new Rect(r.Left - 1, r.Top - Frame, r.Width + 2, r.Height + 2 * Frame), LaneCorner + Frame);
                Fill(d, Theme.Lane, new Rect(r.Left + 1, r.Top, Math.Max(0, r.Width - 2), r.Height), LaneCorner);
                Fill(d, Calm, new Rect(r.Left + 1, r.Top, Math.Max(0, r.Width - 2), r.Height), LaneCorner);
            }
            else Fill(d, Calm, r, LaneCorner);
            if (isOver && !isChosen) Fill(d, Lit, r, LaneCorner);
            FormattedText sign = Paint.Sign(Glyph.Shield, 15, Theme.Mask, dpi), name = Paint.Label(Titles.Short(b.Group.Value), 13.5, true, Theme.Mask, dpi);
            double x = Math.Max(r.Left, 0) + 10, end = r.Right - 9, middle = r.Top + r.Height / 2;
            if (x + sign.Width > end) return;
            d.DrawText(sign, new Point(x, middle - sign.Height / 2));
            x += sign.Width + 7;
            if (x + name.Width <= end) d.DrawText(name, new Point(x, middle - name.Height / 2));
        }

        /// <summary>Only what fits; half a word would be worse than none.</summary>
        void DrawBlockText(DrawingContext d, Bar b, double x, double end, double middle)
        {
            if (b.Zoom != null)
            {
                FormattedText factor = Paint.Strong(Format.Factor(b.Zoom.Scale), 15, Theme.Ink, dpi);
                if (x + factor.Width > end) return;
                double baseline = middle + 5.5;
                d.DrawText(factor, new Point(x, baseline - factor.Baseline));
                if (!b.Zoom.Focus.Manual && !b.Zoom.IsAuto) return;
                FormattedText word = Paint.Label(Text.Get(b.Zoom.Focus.Manual ? "Sabit" : "Otomatik"), 13.5, true, Theme.Ink, dpi);
                x += factor.Width + 8;
                if (x + word.Width <= end) d.DrawText(word, new Point(x, baseline - word.Baseline));
                return;
            }
            FormattedText name = Paint.Label(b.Mask != null ? Titles.Of(b.Mask.Kind) : Titles.Of(b.Layout.Layout, b.Layout.Side), 13.5, true, Theme.Ink, dpi);
            if (b.Mask != null)
            {
                FormattedText sign = Paint.Sign(Glyph.Hide, 15, Theme.Ink, dpi);
                if (x + name.Width <= end) d.DrawText(name, new Point(x, middle - name.Height / 2));
                else if (x + sign.Width <= end) d.DrawText(sign, new Point(x, middle - sign.Height / 2));
                return;
            }
            if (x + LayoutSign.Width > end) return;
            LayoutSign.Draw(d, b.Layout, new Point(x, middle - LayoutSign.Height / 2), Theme.Ink);
            x += LayoutSign.Width + 8;
            if (x + name.Width <= end) d.DrawText(name, new Point(x, middle - name.Height / 2));
        }

        /// <summary>What a click here would add.</summary>
        void DrawGhost(DrawingContext d)
        {
            Rect r = Span(ghostKind, ghostStart, ghostEnd);
            Brush color = ColorOf(ghostKind);
            Pen line = new Pen(color, 1.5) { DashStyle = new DashStyle(new double[] { 3, 3 }, 0) };
            r.Inflate(-0.75, -0.75);
            d.DrawRoundedRectangle(null, line, r, LaneCorner - 0.75, LaneCorner - 0.75);
            string title = Text.Get(ghostKind == PartKind.Zoom ? "Zoom Ekle" : ghostKind == PartKind.Layout ? "Görünüm Ekle" : "Maske Ekle");
            FormattedText plus = Paint.Sign(Glyph.Add, 13, color, dpi), name = Paint.Label(title, 13.5, true, color, dpi);
            double wide = plus.Width + 7 + name.Width, middle = r.Top + r.Height / 2;
            bool hasName = wide + 14 <= r.Width;
            if (plus.Width + 6 > r.Width) return;
            double x = r.Left + (r.Width - (hasName ? wide : plus.Width)) / 2;
            d.DrawText(plus, new Point(x, middle - plus.Height / 2));
            if (hasName) d.DrawText(name, new Point(x + plus.Width + 7, middle - name.Height / 2));
        }
    }

    /// <summary>
    /// The line at the moment that is shown, and the time on a plate on the ruler. While the video plays only this moves;
    /// nothing else of the timeline is drawn anew.
    /// </summary>
    sealed class Playhead : FrameworkElement
    {
        /// <summary>Of the plate, as long as the video is shorter than an hour.</summary>
        public const double PlateWidth = 70;
        const double PlateTop = 1, PlateHeight = 25, LineWidth = 5, Rim = 1.5, Air = 8;
        /// <summary>There the short ticks of the ruler begin: they stay.</summary>
        const double UnderWords = 21;
        static readonly Brush Ground = (Brush)Theme.Studio["Card"];

        readonly Tracks tracks;
        readonly double left;
        readonly FormattedText[] signs = new FormattedText[128];
        double x = double.NaN, digit, dpi;
        string time = "";

        /// <param name="left">Where the tracks begin; before that there are their names</param>
        public Playhead(Tracks tracks, double left)
        {
            this.tracks = tracks;
            this.left = left;
            tracks.Drawn += InvalidateVisual;
            IsHitTestVisible = false;
            ClipToBounds = true;
        }

        /// <param name="x">In the tracks</param>
        /// <param name="isResting">Then the line stands on whole pixels; while it moves that would make it stumble.</param>
        public void Show(double x, double seconds, bool isResting)
        {
            double scale = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            if (isResting) x = Math.Round(x * scale) / scale;
            string now = Format.Timecode(seconds);
            if (this.x == x && time == now) return;
            this.x = x;
            time = now;
            InvalidateVisual();
        }

        /// <summary>The plate stays inside of the panel, also where the line stands at its edge.</summary>
        public static double MiddleOfPlate(double x, double low, double high, double width)
        {
            return Math.Max(low + Air + width / 2, Math.Min(high - Air - width / 2, x));
        }

        protected override void OnRender(DrawingContext d)
        {
            double at = left + x;
            if (double.IsNaN(x) || x < -LineWidth / 2 || at > ActualWidth) return;
            Prepare();
            Rect line = new Rect(at - LineWidth / 2, PlateTop + PlateHeight - 4, LineWidth, Math.Max(0, ActualHeight - Rim - PlateTop - PlateHeight + 4)), rim = line;
            rim.Inflate(Rim, Rim);
            d.DrawRoundedRectangle(Theme.Ink, null, rim, 3.5, 3.5);
            d.DrawRoundedRectangle(Theme.Knob, null, line, 2, 2);

            double wide = 0;
            foreach (char c in time) wide += WidthOf(c);
            double width = Math.Max(PlateWidth, wide + 18);
            Rect plate = new Rect(MiddleOfPlate(at, 0, ActualWidth, width) - width / 2, PlateTop, width, PlateHeight);
            // Half a time beside the plate would only look like dirt.
            Rect room = new Rect(plate.X - left - 4, 0, width + 8, PlateHeight);
            foreach (Rect word in tracks.Words)
                if (word.IntersectsWith(room)) d.DrawRectangle(Ground, null, new Rect(word.X + left, word.Y, word.Width, Math.Min(word.Height, UnderWords - word.Y)));
            rim = plate;
            rim.Inflate(Rim, Rim);
            d.DrawRoundedRectangle(Theme.Ink, null, rim, 9.5, 9.5);
            d.DrawRoundedRectangle(Theme.Knob, null, plate, 8, 8);
            double pen = plate.Left + (width - wide) / 2;
            foreach (char c in time)
            {
                // Every figure takes the same room, or the time would tremble while it runs.
                FormattedText t = signs[c];
                d.DrawText(t, new Point(pen + (WidthOf(c) - t.Width) / 2, plate.Top + (PlateHeight - t.Height) / 2));
                pen += WidthOf(c);
            }
        }

        /// <summary>The figures are made once and used again.</summary>
        void Prepare()
        {
            double scale = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            if (scale != dpi)
            {
                Array.Clear(signs, 0, signs.Length);
                dpi = scale;
                digit = 0;
                for (char c = '0'; c <= '9'; c++) digit = Math.Max(digit, SignOf(c).Width);
            }
            foreach (char c in time) SignOf(c);
        }

        FormattedText SignOf(char c)
        {
            return signs[c] ?? (signs[c] = Paint.Strong(c.ToString(), 14, Theme.Ink, dpi));
        }

        double WidthOf(char c)
        {
            return c >= '0' && c <= '9' ? digit : signs[c].Width;
        }
    }
}
