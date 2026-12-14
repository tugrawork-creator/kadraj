using System;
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
        static readonly Brush RulerBack = Theme.Brush(0x08FFFFFF), RulerLine = Theme.Brush(0x1AFFFFFF), LongTick = Theme.Brush(0x66FFFFFF), ShortTick = Theme.Brush(0x33FFFFFF), LaneBack = Theme.Brush(0x0DFFFFFF);
        static readonly Brush ClipBack = Paint.Down(0xFF426199, 0xFF2B4270), ClipShade = Paint.Down(0x00000000, 0xA6000000, 0.45), TileLine = Theme.Brush(0x47000000), Badge = Theme.Brush(0xFFFFA94D), BadgeText = Theme.Brush(0xCC000000);
        static readonly Brush ZoomBack = Paint.Down(0xFFA169FA, 0xFF804DE0), AutoBack = Paint.Down(0xFF7A73F7, 0xFF5C54D9), MaskBack = Paint.Down(0xFF2FA6A0, 0xFF1F7F80), LayoutBack = Paint.Down(0xFFDB5F97, 0xFFB03F78), Mark = Theme.Brush(0xE6FFFFFF), Quiet = Theme.Brush(0xB3FFFFFF);
        static readonly Pen ClipLine = Paint.Line(0x24FFFFFF, 1), ClipOver = Paint.Line(0x61FFFFFF, 1), ClipChosen = Paint.Line(0xFF4F9BFF, 2.5);
        static readonly Pen BarLine = Paint.Line(0x33FFFFFF, 1), BarOver = Paint.Line(0x73FFFFFF, 1), BarChosen = Paint.Line(0xFFFFFFFF, 2);
        static readonly Pen ZoomGhost = Paint.Line(0xCCB58CFF, 1.25, 3), MaskGhost = Paint.Line(0xCC55CFC8, 1.25, 3), LayoutGhost = Paint.Line(0xCCF08BBB, 1.25, 3);

        /// <summary>Seconds between two long ticks, and how many short ones that makes.</summary>
        static readonly double[,] TickSteps =
        {
            { 0.2, 4 }, { 0.5, 5 }, { 1, 5 }, { 2, 4 }, { 5, 5 }, { 10, 5 }, { 15, 3 }, { 30, 6 }, { 60, 6 }, { 120, 4 }, { 300, 5 }, { 600, 5 }, { 900, 3 },
            { 1800, 6 }, { 3600, 6 }, { 7200, 4 }, { 21600, 6 }, { 86400, 4 }
        };

        double dpi = 1;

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
                if (Has(kind)) d.DrawRoundedRectangle(LaneBack, null, new Rect(left, TopOf(kind), width, HeightOf(kind)), 8, 8);
            foreach (Bar b in Bars())
            {
                if (b.Rect.Right < -4 || b.Rect.Left > ActualWidth + 4) continue;
                if (b.Clip != null) DrawClip(d, b);
                else DrawBar(d, b);
            }
            if (ghostEnd > ghostStart && grab == Grab.None) DrawGhost(d);
            else if (model.Project.Zooms.Count == 0 && width > 220)
            {
                FormattedText t = Paint.Label(Text.Get("Zoom eklemek için buraya tıkla"), 11.5, false, Theme.Text3, dpi);
                d.DrawText(t, new Point(Math.Max(left, 0) + 14, ZoomTop + (ZoomHeight - t.Height) / 2));
            }
        }

        /// <summary>On whole pixels of the display.</summary>
        double Aligned(double x)
        {
            return Math.Round(x * dpi) / dpi;
        }

        void DrawRuler(DrawingContext d)
        {
            d.DrawRectangle(RulerBack, null, new Rect(0, 0, ActualWidth, Ruler));
            d.DrawRectangle(RulerLine, null, new Rect(0, Ruler - 1, ActualWidth, 1));
            int row = 0;
            while (row < TickSteps.GetLength(0) - 1 && TickSteps[row, 0] * scale < 64) row++;
            double major = TickSteps[row, 0], step = major / TickSteps[row, 1];
            long count = (long)TickSteps[row, 1], first = Math.Max(0, (long)Math.Floor((offset - Leading - 60) / scale / step)), last = (long)Math.Floor((offset - Leading + ActualWidth) / scale / step);
            for (long i = first; i <= last; i++)
            {
                bool isLong = i % count == 0;
                double x = Aligned(X(i * step)), height = isLong ? 9 : 4;
                d.DrawRectangle(isLong ? LongTick : ShortTick, null, new Rect(x, Ruler - 1 - height, 1 / dpi, height));
                if (!isLong) continue;
                string label = major < 1 ? Format.Timecode(i * step) : Format.Clock(i * step + 1e-6);
                d.DrawText(Paint.Label(label, 10, false, Theme.Text2, dpi), new Point(x + 4, 4));
            }
            // The moments that were marked while recording: small flags.
            foreach (double t in model.Marks)
            {
                double x = Aligned(X(t));
                if (x < -8 || x > ActualWidth + 8) continue;
                d.DrawRectangle(Theme.Orange, null, new Rect(x, Ruler - 13, 1.5, 12));
                StreamGeometry flag = new StreamGeometry();
                using (StreamGeometryContext c = flag.Open())
                {
                    c.BeginFigure(new Point(x, Ruler - 13), true, true);
                    c.LineTo(new Point(x + 7, Ruler - 10), false, false);
                    c.LineTo(new Point(x, Ruler - 7), false, false);
                }
                d.DrawGeometry(Theme.Orange, null, flag);
            }
        }

        bool IsOver(Bar b)
        {
            return held != null ? Same(held, b) : Same(hovered, b);
        }

        void DrawClip(DrawingContext d, Bar b)
        {
            Rect r = b.Rect;
            bool isSelected = IsSelected(b), isOver = IsOver(b);
            RectangleGeometry shape = new RectangleGeometry(r, 8, 8);
            d.DrawGeometry(ClipBack, null, shape);
            d.PushClip(shape);
            d.PushOpacity(0.9);
            DrawPictures(d, b);
            d.Pop();
            d.DrawRectangle(ClipShade, null, r);
            if (r.Width > 46) DrawClipText(d, b);
            d.Pop();
            double half = isSelected ? 1.25 : 0.5;
            Rect line = r;
            line.Inflate(-Math.Min(half, r.Width / 2), -half);
            d.DrawRoundedRectangle(null, isSelected ? ClipChosen : isOver ? ClipOver : ClipLine, line, 8 - half, 8 - half);
            if (isSelected || isOver) DrawHandles(d, r, 14, 22);
        }

        void DrawClipText(DrawingContext d, Bar b)
        {
            double x = Math.Max(b.Rect.Left, 0) + 12, end = b.Rect.Right - 8, bottom = b.Rect.Bottom - 6;
            FormattedText length = Paint.Label(Format.Length(b.Clip.OutputDuration), 11.5, true, Brushes.White, dpi);
            if (x + length.Width > end) return;
            d.DrawText(length, new Point(x, bottom - length.Height));
            if (Math.Abs(b.Clip.Speed - 1) < 0.001) return;
            x += length.Width + 7;
            FormattedText speed = Paint.Label(Format.Factor(b.Clip.Speed), 10, true, BadgeText, dpi);
            if (x + speed.Width + 12 > end) return;
            d.DrawRoundedRectangle(Badge, null, new Rect(x, bottom - length.Height, speed.Width + 12, length.Height), 7, 7);
            d.DrawText(speed, new Point(x + 6, bottom - (length.Height + speed.Height) / 2));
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
                d.DrawRectangle(TileLine, null, new Rect(Aligned(tile.Right) - 1 / dpi, r.Top, 1 / dpi, r.Height));
            }
        }

        void DrawBar(DrawingContext d, Bar b)
        {
            Rect r = b.Rect;
            bool isSelected = IsSelected(b), isOver = IsOver(b);
            double half = isSelected ? 1 : 0.5;
            Rect line = r;
            line.Inflate(-Math.Min(half, r.Width / 2), -half);
            d.DrawRoundedRectangle(b.Mask != null ? MaskBack : b.Layout != null ? LayoutBack : b.Zoom.IsAuto ? AutoBack : ZoomBack, isSelected ? BarChosen : isOver ? BarOver : BarLine, line, 7, 7);
            if (r.Width > 34)
            {
                double x = Math.Max(r.Left, 0) + 11, end = r.Right - 11, middle = r.Top + r.Height / 2;
                if (b.Layout != null)
                {
                    if (x + LayoutSign.Width <= r.Right - 6) LayoutSign.Draw(d, b.Layout, new Point(x, middle - LayoutSign.Height / 2), Mark);
                    x += LayoutSign.Width + 6;
                }
                else
                {
                    FormattedText sign = Paint.Sign(b.Mask != null ? Glyph.Hide : Glyph.Zoom, 12, Mark, dpi);
                    if (x + sign.Width <= r.Right - 6) d.DrawText(sign, new Point(x, middle - sign.Height / 2));
                    x += sign.Width + 6;
                }
                string name = b.Mask != null ? Titles.Of(b.Mask.Kind) : b.Layout != null ? Titles.Of(b.Layout.Layout, b.Layout.Side) : Format.Factor(Math.Round(b.Zoom.Scale, 1));
                x = DrawWord(d, name, true, Brushes.White, x, end, middle);
                if (b.Zoom != null && b.Zoom.Focus.Manual) DrawWord(d, Text.Get("Sabit"), false, Quiet, x, end, middle);
                else if (b.Zoom != null && b.Zoom.IsAuto) DrawWord(d, Text.Get("Oto"), false, Quiet, x, end, middle);
            }
            if (isSelected || isOver) DrawHandles(d, r, 18, 14);
        }

        /// <summary>Leaves it out if there is no room. Returns where the next one begins.</summary>
        double DrawWord(DrawingContext d, string word, bool isBold, Brush color, double x, double end, double middle)
        {
            FormattedText t = Paint.Label(word, isBold ? 11.5 : 10.5, isBold, color, dpi);
            if (x + t.Width > end) return double.MaxValue;
            d.DrawText(t, new Point(x, middle - t.Height / 2));
            return x + t.Width + 8;
        }

        static void DrawHandles(DrawingContext d, Rect r, double from, double height)
        {
            if (r.Width <= from) return;
            double y = r.Top + (r.Height - height) / 2;
            d.DrawRoundedRectangle(Mark, null, new Rect(r.Left + 3.5, y, 3, height), 1.5, 1.5);
            d.DrawRoundedRectangle(Mark, null, new Rect(r.Right - 6.5, y, 3, height), 1.5, 1.5);
        }

        /// <summary>What a click here would add.</summary>
        void DrawGhost(DrawingContext d)
        {
            Rect r = Span(ghostKind, ghostStart, ghostEnd);
            r.Inflate(-0.5, -0.5);
            d.DrawRoundedRectangle(LaneBack, ghostKind == PartKind.Zoom ? ZoomGhost : ghostKind == PartKind.Layout ? LayoutGhost : MaskGhost, r, 7, 7);
            FormattedText t = Paint.Sign(Glyph.Add, 12, Mark, dpi);
            if (r.Width > 20) d.DrawText(t, new Point(r.Left + (r.Width - t.Width) / 2, r.Top + (r.Height - t.Height) / 2));
        }
    }

    /// <summary>The line at the moment that is shown.</summary>
    sealed class Playhead : FrameworkElement
    {
        const double Top = 9;
        static readonly Brush Red = Theme.Brush(0xFFFF4F5C);
        static readonly Pen Shade = Paint.Line(0x59000000, 1);
        double x = double.NaN;

        public Playhead()
        {
            IsHitTestVisible = false;
            ClipToBounds = true;
        }

        public double Position
        {
            get { return x; }
            set
            {
                if (x == value) return;
                x = value;
                InvalidateVisual();
            }
        }

        protected override void OnRender(DrawingContext d)
        {
            if (double.IsNaN(x)) return;
            StreamGeometry g = new StreamGeometry();
            using (StreamGeometryContext c = g.Open())
            {
                c.BeginFigure(new Point(x - 6.5, Top + 3), true, true);
                c.ArcTo(new Point(x - 3.5, Top), new Size(3, 3), 0, false, SweepDirection.Clockwise, true, false);
                c.LineTo(new Point(x + 3.5, Top), true, false);
                c.ArcTo(new Point(x + 6.5, Top + 3), new Size(3, 3), 0, false, SweepDirection.Clockwise, true, false);
                c.LineTo(new Point(x + 6.5, Top + 9.5), true, false);
                c.LineTo(new Point(x, Top + 16), true, false);
                c.LineTo(new Point(x - 6.5, Top + 9.5), true, false);
            }
            d.DrawRectangle(Red, null, new Rect(x - 0.75, Top + 14, 1.5, Math.Max(0, ActualHeight - Top - 14)));
            d.DrawGeometry(Red, Shade, g);
        }
    }
}
