using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Media;
using Kadraj.Models;

namespace Kadraj.Rendering
{
    /// <summary>
    /// Where everything of a subtitle is at a moment, compared with where it rests. Nothing but the time decides about it:
    /// the preview, the exported file and the small pictures in the editor move in the same way.
    /// </summary>
    struct SubtitleMovement
    {
        /// <summary>Seconds</summary>
        const double PopTime = 0.16, JumpTime = 0.24, ComeTime = 0.13, GlideTime = 0.09;

        /// <summary>All of it: how far aside, how large and how much there</summary>
        public double Aside, Grown, Opacity;
        /// <summary>The word that is being said: how far up and how large. And how far its plate has come from the word before: 0 ... 1</summary>
        public double WordUp, WordGrown, Glide;

        /// <param name="size">How high the letters are</param>
        /// <param name="sinceCue">Seconds since these words are there, and since the last of them is being said</param>
        public static SubtitleMovement At(SubtitleStyle style, double size, double sinceCue, double sinceWord)
        {
            SubtitleMovement m = new SubtitleMovement { Grown = 1, Opacity = 1, WordGrown = 1, Glide = Eased(sinceWord / GlideTime) };
            bool isAlone = style.Spoken == SpokenLook.Alone;
            switch (style.Motion ?? SubtitleMotion.None)
            {
                case SubtitleMotion.Slide:
                    double left = 1 - Eased(sinceCue / ComeTime);
                    m.Aside = -0.9 * size * left;
                    m.Opacity = 1 - 0.7 * left;
                    break;
                case SubtitleMotion.Pop:
                    if (isAlone) Come(ref m, sinceCue, 0.08);
                    else m.WordGrown = 1 + 0.15 * Wave(sinceWord / PopTime);
                    break;
                case SubtitleMotion.Appear: Come(ref m, sinceCue, 0); break;
                case SubtitleMotion.Jump: m.WordUp = 0.2 * size * Wave(sinceWord / JumpTime); break;
            }
            return m;
        }

        /// <param name="beyond">How much too large it is on the way</param>
        static void Come(ref SubtitleMovement m, double since, double beyond)
        {
            double p = Maths.Clamp(since / ComeTime, 0, 1);
            m.Grown = 0.78 + 0.22 * Eased(p) + beyond * Wave(p);
            m.Opacity = 0.3 + 0.7 * Math.Min(1, 2 * p);
        }

        /// <summary>Fast at first, then slower: 0 ... 1</summary>
        static double Eased(double x)
        {
            x = 1 - Maths.Clamp(x, 0, 1);
            return 1 - x * x * x;
        }

        /// <summary>From 0 to 1 and back</summary>
        static double Wave(double x)
        {
            return Math.Sin(Math.PI * Maths.Clamp(x, 0, 1));
        }
    }

    /// <summary>
    /// Draws the lines of one subtitle: for the video (SubtitleOverlay) and for the small pictures one chooses from
    /// (SubtitleSample). It is one drawing, of which only some words may be shown: what moves is drawn apart from what stays,
    /// and both fit onto each other.
    /// </summary>
    sealed class SubtitlePainter
    {
        /// <summary>Of the first line and the last one, for each pixel that the letters are high. From one to the next it may be more: SubtitleFont.LineHeight.</summary>
        const double LineHeight = 1.25;
        /// <summary>How far the plate of a word reaches beyond its letters, and above and below a capital one.</summary>
        const double PlateBeside = 0.17, PlateAbove = 0.21;
        /// <summary>From here on a colour is light, and what is written on it dark.</summary>
        const double Light = 0.55;

        sealed class Line
        {
            public FormattedText Text;
            public Point At;
        }

        readonly SubtitleStyle style;
        /// <summary>How high a capital letter is, for each pixel of the size</summary>
        readonly double capital;
        readonly List<Line> lines = new List<Line>();
        /// <summary>For each word: where its letters are, and the part of the drawing that is only its own.</summary>
        readonly List<Rect> words = new List<Rect>(), cells = new List<Rect>();
        /// <summary>And its line, and which characters of it they are</summary>
        readonly List<int[]> characters = new List<int[]>();
        /// <summary>How high the letters are, in pixels</summary>
        public readonly double Size;
        public readonly double Width, Height;

        SubtitlePainter(SubtitleStyle style)
        {
            this.style = style;
        }

        /// <summary>How high so many lines are, if none of them is too long. Nothing is laid out for it.</summary>
        public static double HeightOf(SubtitleStyle style, int lines, double size)
        {
            SubtitleFont font = SubtitleFont.Of(style);
            return (LineHeight + (lines - 1) * font.LineHeight + 2 * new SubtitlePainter(style).Above) * size * font.Scale;
        }

        /// <param name="texts">The lines, and where each of their words begins (Subtitles.Line)</param>
        /// <param name="room">A line that is longer than this makes the letters smaller.</param>
        public SubtitlePainter(SubtitleStyle style, List<string> texts, List<int[]> places, string language, bool isFromRight, double size, double room)
        {
            this.style = style;
            SubtitleFont font = SubtitleFont.Of(style);
            capital = Maths.Sane(font.Face.CapsHeight, 0.4, 1, 0.7);
            size *= font.Scale;
            double widest = 0, beside = IsBox ? 0.42 : Math.Max(0.2, Rim + 0.1), above = Above;
            if (Spoken == SpokenLook.Box) beside = Math.Max(beside, PlateBeside + 0.05);
            if (font.Face.Style != FontStyles.Normal) beside += 0.12;
            foreach (string text in texts)
            {
                string shown = font.IsCapital ? Letters.Capitals(text, language) : text;
                FormattedText line = font.Lay(shown, isFromRight, size);
                lines.Add(new Line { Text = line });
                widest = Math.Max(widest, line.Width);
                if (IsAsBefore) continue;
                // Letters may lean out of their place, those of some fonts without being told to.
                Rect ink = line.BuildGeometry(new Point(isFromRight ? line.Width : 0, 0)).Bounds;
                if (!ink.IsEmpty) beside = Math.Max(beside, Rim + 0.03 + Math.Max(-ink.Left, ink.Right - line.Width) / size);
            }
            double smaller = Math.Min(1, room / (widest + 2 * beside * size));
            Size = size *= smaller;
            foreach (Line line in lines) line.Text.SetFontSize(size);
            widest *= smaller;
            Width = widest + 2 * beside * size;
            Height = (LineHeight + (lines.Count - 1) * font.LineHeight + 2 * above) * size;
            for (int n = 0; n < lines.Count; n++)
            {
                FormattedText text = lines[n].Text;
                // Lines that are read from the right are placed by their right end.
                lines[n].At = new Point((Width + (isFromRight ? text.Width : -text.Width)) / 2, (above + LineHeight / 2 + n * font.LineHeight) * size - text.Height / 2);
                Measure(n, texts[n], places[n]);
            }
        }

        /// <summary>How much there is above and below the lines, for each pixel that the letters are high.</summary>
        double Above
        {
            get
            {
                double above = IsBox ? 0.2 : 0.12;
                // Other letters than those of Windows may reach further down, and thick edges and shadows do.
                if (!IsAsBefore) above = Math.Max(above, 0.12 + Rim);
                return Spoken == SpokenLook.Box ? Math.Max(above, 0.16) : above;
            }
        }

        /// <summary>Between two words the drawing is parted in the middle; the outer ones reach to its edge.</summary>
        void Measure(int n, string text, int[] places)
        {
            double top = n == 0 ? 0 : Height / 2, bottom = n == lines.Count - 1 ? Height : Height / 2;
            List<Rect> found = new List<Rect>();
            for (int i = 0; i < places.Length - 1; i++)
            {
                int length = text.Substring(places[i], places[i + 1] - places[i]).TrimEnd().Length;
                characters.Add(new[] { n, places[i], length });
                Geometry g = length > 0 ? lines[n].Text.BuildHighlightGeometry(lines[n].At, places[i], length) : null;
                found.Add(g == null || g.Bounds.IsEmpty ? new Rect(lines[n].At, new Size(0, 0)) : g.Bounds);
            }
            List<int> order = new List<int>();
            for (int i = 0; i < found.Count; i++) order.Add(i);
            order.Sort((a, b) => found[a].Left != found[b].Left ? found[a].Left.CompareTo(found[b].Left) : a.CompareTo(b));
            Rect[] own = new Rect[found.Count];
            for (int k = 0; k < order.Count; k++)
            {
                double left = k == 0 ? 0 : (found[order[k - 1]].Right + found[order[k]].Left) / 2, right = k == order.Count - 1 ? Width : (found[order[k]].Right + found[order[k + 1]].Left) / 2;
                own[order[k]] = new Rect(left, top, Math.Max(0, right - left), bottom - top);
            }
            words.AddRange(found);
            cells.AddRange(own);
        }

        // ------------------------------------------------------------------ What is set

        bool IsBox { get { return style.Look == SubtitleLook.Box; } }
        /// <summary>Letters on a plate have neither. What was chosen for them without one stays in the project.</summary>
        double EdgeWidth { get { return IsBox ? 0 : Maths.Sane(style.Edge ?? 0.15, 0, 0.4, 0.15); } }
        /// <summary>The faint one around it, if there is no hard shadow</summary>
        double SoftWidth { get { return Math.Max(0.3, 1.6 * EdgeWidth); } }
        /// <summary>How far edge and shadow reach beyond a letter.</summary>
        double Rim { get { return ShadowWay > 0 || EdgeWidth == 0 || IsAsBefore ? EdgeWidth / 2 + ShadowWay : SoftWidth / 2; } }
        /// <summary>The looks of before 3.0 keep their place in the video, even if the end of the faint edge is missing below a "g".</summary>
        bool IsAsBefore { get { return style.Font == null && !style.Edge.HasValue && !style.Shadow.HasValue; } }
        double ShadowWay { get { return IsBox ? 0 : Maths.Sane(style.Shadow ?? 0, 0, 0.2, 0); } }
        SpokenLook Spoken { get { return style.Spoken ?? SpokenLook.Colour; } }

        public static Color ColorOf(Rgba c)
        {
            Func<double, byte> b = delegate(double v) { return (byte)Maths.Round(Maths.Sane(v, 0, 1, 1) * 255); };
            return Color.FromArgb(b(c.A), b(c.R), b(c.G), b(c.B));
        }

        /// <summary>Whether what is written on this colour has to be dark.</summary>
        static bool IsLight(Rgba c)
        {
            return 0.2126 * c.R * c.R + 0.7152 * c.G * c.G + 0.0722 * c.B * c.B > Light;
        }

        // ------------------------------------------------------------------ Where words are

        public int Count { get { return words.Count; } }

        /// <summary>The part of the drawing that belongs to a word.</summary>
        public Rect Cell(int word)
        {
            return cells[word];
        }

        /// <summary>Its middle, around which it grows</summary>
        public Point Middle(int word)
        {
            Rect w = words[word];
            return new Point(w.X + w.Width / 2, w.Y + w.Height / 2);
        }

        /// <summary>Where the plate behind a word is.</summary>
        public Rect Plate(int word)
        {
            Rect w = words[word];
            Line line = lines[characters[word][0]];
            return new Rect(w.X - PlateBeside * Size, line.At.Y + line.Text.Baseline - (capital + PlateAbove) * Size, w.Width + 2 * PlateBeside * Size, (capital + 2 * PlateAbove) * Size);
        }

        /// <summary>
        /// The plate while it comes from the word before. What lies ahead of it is covered at once and the end follows, so
        /// that no letter of this word is ever beside it.
        /// </summary>
        /// <param name="way">How much of the way it has come: 0 ... 1</param>
        public Rect PlateOnItsWay(int word, double way)
        {
            Rect to = Plate(word);
            if (word == 0 || way >= 1) return to;
            Rect from = Plate(word - 1);
            // In another line it is there at once.
            if (Math.Abs(from.Y - to.Y) > 0.5 * Size) return to;
            double left = Math.Min(to.Left, from.Left + (to.Left - from.Left) * way), right = Math.Max(to.Right, from.Right + (to.Right - from.Right) * way);
            return new Rect(left, to.Y, right - left, to.Height);
        }

        // ------------------------------------------------------------------ Drawing

        /// <summary>The plate behind all lines, if this look has one.</summary>
        public void DrawGround(DrawingContext d)
        {
            if (!IsBox) return;
            Color color = style.BoxColor.HasValue ? ColorOf(style.BoxColor.Value) : Color.FromArgb(235, 14, 14, 18);
            d.DrawRoundedRectangle(new SolidColorBrush(color), null, new Rect(0, 0, Width, Height), Size * 0.3, Size * 0.3);
        }

        /// <summary>The plate of a word, drawn into a place of this size.</summary>
        public void DrawPlate(DrawingContext d, Rect place)
        {
            d.DrawRoundedRectangle(new SolidColorBrush(ColorOf(style.HighlightColor)), null, place, Size * 0.24, Size * 0.24);
        }

        /// <param name="shown">Which words; null: all of them</param>
        /// <param name="lit">Which of them have the other colour; null: none</param>
        /// <param name="isOnPlate">Only the letters themselves, readable on the plate of a word</param>
        public void DrawWords(DrawingContext d, Predicate<int> shown, Predicate<int> lit, bool isOnPlate)
        {
            Rgba plain = style.TextColor;
            // White on a light plate cannot be read. It stays white in the project: the Mac and Kadraj 2 have no other plate than a dark one.
            if (IsBox && style.BoxColor.HasValue && style.BoxColor.Value.A > 0.5 && IsLight(style.BoxColor.Value) && IsLight(plain)) plain = Rgba.Hex(0x111116);
            if (isOnPlate && IsLight(style.HighlightColor) == IsLight(plain)) plain = IsLight(style.HighlightColor) ? Rgba.Hex(0x111116) : Rgba.White;
            Brush text = new SolidColorBrush(ColorOf(plain)), other = new SolidColorBrush(ColorOf(style.HighlightColor));
            if (shown != null)
            {
                GeometryGroup parts = new GeometryGroup();
                for (int i = 0; i < cells.Count; i++) if (shown(i)) parts.Children.Add(new RectangleGeometry(cells[i]));
                d.PushClip(parts);
            }
            if (ShadowWay > 0 && !isOnPlate)
            {
                Brush shadow = new SolidColorBrush(style.ShadowColor.HasValue ? ColorOf(style.ShadowColor.Value) : Color.FromArgb(230, 10, 10, 14));
                foreach (Line line in lines)
                    d.DrawGeometry(shadow, new Pen(shadow, EdgeWidth * Size) { LineJoin = PenLineJoin.Round }, line.Text.BuildGeometry(new Point(line.At.X + ShadowWay * Size, line.At.Y + ShadowWay * Size)));
            }
            // The edges of both lines first: none of them may cover a letter.
            if (EdgeWidth > 0 && !isOnPlate)
                foreach (Line line in lines)
                {
                    Geometry letters = line.Text.BuildGeometry(line.At);
                    Color edge = style.EdgeColor.HasValue ? ColorOf(style.EdgeColor.Value) : Color.FromArgb(0xF0, 10, 10, 14);
                    if (ShadowWay == 0) d.DrawGeometry(null, Edge(Color.FromArgb((byte)(edge.A * 0x40 / 0xF0), edge.R, edge.G, edge.B), SoftWidth * Size), letters);
                    d.DrawGeometry(null, Edge(edge, EdgeWidth * Size), letters);
                }
            foreach (Line line in lines) line.Text.SetForegroundBrush(text);
            for (int i = 0; lit != null && i < characters.Count; i++)
                if (characters[i][2] > 0 && lit(i)) lines[characters[i][0]].Text.SetForegroundBrush(other, characters[i][1], characters[i][2]);
            foreach (Line line in lines) d.DrawText(line.Text, line.At);
            if (shown != null) d.Pop();
        }

        /// <summary>
        /// Everything at once, as it is at a moment: for pictures that are not a video. SubtitleOverlay draws the same in
        /// parts, on the graphics card.
        /// </summary>
        /// <param name="spoken">The word that is being said</param>
        /// <param name="said">How much of it has been said: 0 ... 1</param>
        public void DrawMoment(DrawingContext d, int spoken, double said, SubtitleMovement m)
        {
            bool isLit = style.HighlightsWord, isFilled = Spoken == SpokenLook.Fill && isLit, hasPlate = Spoken == SpokenLook.Box && isLit, isTyped = Spoken == SpokenLook.Typed;
            bool isAlone = Spoken == SpokenLook.Alone, isApart = !isAlone && (hasPlate || isFilled || m.WordGrown != 1 || m.WordUp != 0);
            d.PushOpacity(m.Opacity);
            d.PushTransform(new TranslateTransform(m.Aside, isAlone ? -m.WordUp : 0));
            d.PushTransform(new ScaleTransform(m.Grown, m.Grown, Width / 2, Height / 2));
            DrawGround(d);
            if (hasPlate)
            {
                DrawPlate(d, PlateOnItsWay(spoken, m.Glide));
            }
            Predicate<int> lit = null;
            if (isFilled) lit = i => i < spoken;
            else if (isLit) lit = i => i == spoken;
            DrawWords(d, i => (!isTyped || i <= spoken) && (!isApart || i != spoken), lit, false);
            if (isApart)
            {
                Point middle = Middle(spoken);
                d.PushTransform(new TranslateTransform(0, -m.WordUp));
                d.PushTransform(new ScaleTransform(m.WordGrown, m.WordGrown, middle.X, middle.Y));
                DrawWords(d, i => i == spoken, i => isLit && !hasPlate && !isFilled, hasPlate);
                if (isFilled)
                {
                    Rect cell = Cell(spoken);
                    d.PushClip(new RectangleGeometry(new Rect(cell.X, cell.Y, cell.Width * Maths.Clamp(said, 0, 1), cell.Height)));
                    DrawWords(d, i => i == spoken, i => true, false);
                    d.Pop();
                }
                d.Pop();
                d.Pop();
            }
            d.Pop();
            d.Pop();
            d.Pop();
        }

        static Pen Edge(Color color, double width)
        {
            return new Pen(new SolidColorBrush(color), width) { LineJoin = PenLineJoin.Round };
        }
    }
}
