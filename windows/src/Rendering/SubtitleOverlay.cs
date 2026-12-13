using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kadraj.Models;

namespace Kadraj.Rendering
{
    /// <summary>What is being said, on top of everything else in the video. Zooms leave it alone.</summary>
    sealed class SubtitleOverlay : IDisposable
    {
        /// <summary>From one line to the next, for each pixel that the letters are high.</summary>
        const double LineHeight = 1.25;

        readonly Gpu gpu;
        Surface picture;
        string pictureKey;

        public SubtitleOverlay(Gpu gpu)
        {
            this.gpu = gpu;
        }

        public void Dispose()
        {
            if (picture != null) picture.Dispose();
            picture = null;
            pictureKey = null;
        }

        /// <summary>Draws onto the current target of the graphics card.</summary>
        public void Draw(Scene scene, double time)
        {
            Subtitles s = scene.Subtitles;
            if (s == null) return;
            double at = s.VideoTime(time);
            Cue cue = s.At(at);
            if (cue == null) return;
            SubtitleStyle style = scene.Project.Subtitles;
            int spoken = style.HighlightsWord ? s.SpokenAt(cue, at) : -1;
            double size = Subtitles.FontSize(style) * scene.Unit;
            int[] places;
            string key = string.Join("|", s.Line(cue, 0, out places), s.Line(cue, 1, out places), spoken, style.Look, ColorOf(style.TextColor), ColorOf(style.HighlightColor),
                size.ToString("R", CultureInfo.InvariantCulture), scene.Width);
            if (picture == null || key != pictureKey)
            {
                Dispose();
                picture = Paint(s, cue, spoken, style, size, scene.Width * 0.94);
                pictureKey = key;
            }
            double left = Maths.Round((scene.Width - picture.Width) / 2.0), top = Maths.Round(Subtitles.Top(style.Position, (double)scene.Width / scene.Height, scene.Height, picture.Height));
            Constants c = new Constants();
            c.SetCanvas(scene.Width, scene.Height);
            c.Quad = new Float4(left, top, left + picture.Width, top + picture.Height);
            c.A = new Float4(1.0 / picture.Width, 1.0 / picture.Height, -left / picture.Width, -top / picture.Height);
            c.B = new Float4(1, 0, 0, 0);
            gpu.Draw("Copy", ref c, true, picture.View);
        }

        static Color ColorOf(Rgba c)
        {
            Func<double, byte> b = delegate(double v) { return (byte)Maths.Round(Maths.Sane(v, 0, 1, 1) * 255); };
            return Color.FromArgb(b(c.A), b(c.R), b(c.G), b(c.B));
        }

        /// <param name="room">A word that is longer than this makes the letters smaller.</param>
        Surface Paint(Subtitles s, Cue cue, int spoken, SubtitleStyle style, double size, double room)
        {
            bool isBox = style.Look == SubtitleLook.Box;
            Typeface face = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, isBox ? FontWeights.SemiBold : FontWeights.Bold, FontStretches.Normal);
            Brush color = new SolidColorBrush(ColorOf(style.TextColor)), highlight = new SolidColorBrush(ColorOf(style.HighlightColor));
            List<FormattedText> lines = new List<FormattedText>();
            double widest = 0, beside = isBox ? 0.42 : 0.2;
            for (int n = 0, first = 0; first < cue.Count; n++)
            {
                int[] places;
                string text = s.Line(cue, n, out places);
                FormattedText line = new FormattedText(text, CultureInfo.InvariantCulture, s.IsFromRight ? FlowDirection.RightToLeft : FlowDirection.LeftToRight, face, size, color, 1);
                int word = spoken - first;
                if (word >= 0 && word < places.Length - 1) line.SetForegroundBrush(highlight, places[word], text.Substring(places[word], places[word + 1] - places[word]).TrimEnd().Length);
                lines.Add(line);
                widest = Math.Max(widest, line.Width);
                first += places.Length - 1;
            }
            double smaller = Math.Min(1, room / (widest + 2 * beside * size));
            size *= smaller;
            foreach (FormattedText line in lines) line.SetFontSize(size);
            widest *= smaller;

            double above = (isBox ? 0.2 : 0.12) * size, width = widest + 2 * beside * size, height = lines.Count * LineHeight * size + 2 * above;
            DrawingVisual visual = new DrawingVisual();
            using (DrawingContext d = visual.RenderOpen())
            {
                if (isBox) d.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(235, 14, 14, 18)), null, new Rect(0, 0, width, height), size * 0.3, size * 0.3);
                // The edges of both lines first: none of them may cover a letter.
                for (int pass = isBox ? 1 : 0; pass < 2; pass++)
                    for (int n = 0; n < lines.Count; n++)
                    {
                        FormattedText line = lines[n];
                        // Lines that are read from the right are placed by their right end.
                        Point at = new Point((width + (s.IsFromRight ? line.Width : -line.Width)) / 2, above + (n + 0.5) * LineHeight * size - line.Height / 2);
                        if (pass == 1)
                        {
                            d.DrawText(line, at);
                            continue;
                        }
                        Geometry letters = line.BuildGeometry(at);
                        d.DrawGeometry(null, Edge(0x40, 0.3 * size), letters);
                        d.DrawGeometry(null, Edge(0xF0, 0.15 * size), letters);
                    }
            }
            return KeyOverlay.ToSurface(gpu, visual, width, height);
        }

        static Pen Edge(byte opacity, double width)
        {
            return new Pen(new SolidColorBrush(Color.FromArgb(opacity, 10, 10, 14)), width) { LineJoin = PenLineJoin.Round };
        }
    }
}
