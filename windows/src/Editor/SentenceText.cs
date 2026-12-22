using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.TextFormatting;
using Kadraj.App;
using Kadraj.Design;

namespace Kadraj.Editor
{
    /// <summary>
    /// The words of one sentence. It breaks and draws its lines itself: behind what is marked or being said lies a plate with
    /// round corners, and what is about to go has a dashed line below it. A TextBlock can do neither.
    /// </summary>
    sealed class SentenceText : FrameworkElement
    {
        /// <summary>From one line to the next.</summary>
        const double LineHeight = 23;
        const double LetterSize = 15;
        /// <summary>The spaces are those of larger letters: a plate behind one word must not touch the next.</summary>
        const double GapSize = 19.5;
        /// <summary>A plate reaches that far beyond its words, and begins that much lower than the line: there the letters are in its middle.</summary>
        const double Beside = 2.5, Lower = 1;

        /// <summary>For the thread of the interface.</summary>
        static readonly TextFormatter formatter = TextFormatter.Create(TextFormattingMode.Ideal);
        static readonly Typeface face = new Typeface(Theme.Font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

        /// <summary>How some letters look.</summary>
        sealed class Lettering : TextRunProperties
        {
            readonly double size;
            readonly Brush color;

            public Lettering(double size, Brush color, double scale)
            {
                this.size = size;
                this.color = color;
                PixelsPerDip = scale;
            }

            public override Typeface Typeface { get { return face; } }
            public override double FontRenderingEmSize { get { return size; } }
            public override double FontHintingEmSize { get { return size; } }
            public override TextDecorationCollection TextDecorations { get { return null; } }
            public override Brush ForegroundBrush { get { return color; } }
            public override Brush BackgroundBrush { get { return null; } }
            public override CultureInfo CultureInfo { get { return Text.Culture; } }
            public override TextEffectCollection TextEffects { get { return null; } }
        }

        sealed class Paragraph : TextParagraphProperties
        {
            readonly FlowDirection direction;
            readonly TextRunProperties letters;

            public Paragraph(FlowDirection direction, TextRunProperties letters)
            {
                this.direction = direction;
                this.letters = letters;
            }

            public override FlowDirection FlowDirection { get { return direction; } }
            public override TextAlignment TextAlignment { get { return TextAlignment.Left; } }
            public override double LineHeight { get { return SentenceText.LineHeight; } }
            public override bool FirstLineInParagraph { get { return false; } }
            public override TextRunProperties DefaultTextRunProperties { get { return letters; } }
            public override TextWrapping TextWrapping { get { return TextWrapping.Wrap; } }
            public override TextMarkerProperties TextMarkerProperties { get { return null; } }
            public override double Indent { get { return 0; } }
        }

        /// <summary>A pause stands in the line like one wide letter: how long it is, with room on both sides for the plate behind it.</summary>
        sealed class PauseMark : TextEmbeddedObject
        {
            public const double Room = 7;
            const double Size = 12.5;

            readonly string text;
            readonly int at, length;
            readonly bool isMirrored;
            readonly TextRunProperties properties;
            readonly FormattedText letters;

            /// <param name="isMirrored">In a text from right to left everything is drawn as in a mirror; the formatter turns only its own letters back.</param>
            public PauseMark(string text, int at, int length, Brush color, double scale, bool isMirrored)
            {
                this.text = text;
                this.at = at;
                this.length = length;
                this.isMirrored = isMirrored;
                properties = new Lettering(Size, color, scale);
                letters = new FormattedText(text.Substring(at, length), Text.Culture, FlowDirection.LeftToRight, face, Size, color, scale);
            }

            public override LineBreakCondition BreakBefore { get { return LineBreakCondition.BreakDesired; } }
            public override LineBreakCondition BreakAfter { get { return LineBreakCondition.BreakDesired; } }
            public override bool HasFixedSize { get { return true; } }
            public override CharacterBufferReference CharacterBufferReference { get { return new CharacterBufferReference(text, at); } }
            public override int Length { get { return length; } }
            public override TextRunProperties Properties { get { return properties; } }

            public override TextEmbeddedObjectMetrics Format(double remainingParagraphWidth)
            {
                return new TextEmbeddedObjectMetrics(letters.Width + 2 * Room, letters.Height, letters.Baseline);
            }

            public override Rect ComputeBoundingBox(bool rightToLeft, bool sideways)
            {
                return new Rect(0, -letters.Baseline, letters.Width + 2 * Room, letters.Height);
            }

            public override void Draw(DrawingContext d, Point origin, bool rightToLeft, bool sideways)
            {
                if (isMirrored) d.PushTransform(new ScaleTransform(-1, 1, origin.X + Room + letters.Width / 2, 0));
                d.DrawText(letters, new Point(origin.X + Room, origin.Y - letters.Baseline));
                if (isMirrored) d.Pop();
            }
        }

        /// <summary>Hands the text to the formatter: each item, and each gap behind one, with its own look.</summary>
        sealed class Pieces : TextSource
        {
            readonly SentenceText owner;

            public Pieces(SentenceText owner)
            {
                this.owner = owner;
            }

            public override TextRun GetTextRun(int at)
            {
                string text = owner.text;
                if (at >= text.Length) return new TextEndOfParagraph(1);
                int item = owner.IndexAt(at);
                bool isGap = at >= owner.ends[item];
                int length = (isGap ? owner.StartOf(item + 1) : owner.ends[item]) - at;
                if (!isGap && owner.Is(item, SpokenList.Pause))
                    return new PauseMark(text, at, length, owner.ColorOf(item), PixelsPerDip, owner.FlowDirection == FlowDirection.RightToLeft);
                return new TextCharacters(text, at, length, new Lettering(isGap ? GapSize : LetterSize, owner.ColorOf(item), PixelsPerDip));
            }

            public override TextSpan<CultureSpecificCharacterBufferRange> GetPrecedingText(int limit)
            {
                CharacterBufferRange before = limit > 0 ? new CharacterBufferRange(owner.text, 0, limit) : CharacterBufferRange.Empty;
                return new TextSpan<CultureSpecificCharacterBufferRange>(limit, new CultureSpecificCharacterBufferRange(Text.Culture, before));
            }

            public override int GetTextEffectCharacterIndexFromTextSourceCharacterIndex(int at)
            {
                return at;
            }
        }

        readonly SpokenList list;
        readonly Pieces pieces;
        readonly List<TextLine> lines = new List<TextLine>();
        string text = "";
        int first;
        /// <summary>For each item where it begins and ends in the text. What lies between two of them is a gap.</summary>
        int[] starts = new int[0], ends = new int[0];
        /// <summary>See SpokenList: Cut, Marked ...</summary>
        int[] looks = new int[0];
        double room;

        public SentenceText(SpokenList list)
        {
            this.list = list;
            pieces = new Pieces(this);
            Cursor = Cursors.IBeam;
        }

        /// <summary>The words of these items, some of which may have been corrected.</summary>
        public void Spell(int first, int count)
        {
            this.first = first;
            starts = new int[count];
            ends = new int[count];
            looks = new int[count];
            System.Text.StringBuilder all = new System.Text.StringBuilder();
            for (int i = 0; i < count; i++)
            {
                starts[i] = all.Length;
                all.Append(list.TextOf(first + i));
                ends[i] = all.Length;
                looks[i] = list.LookOf(first + i);
                if (i + 1 < count && list.HasSpaceBetween(first + i, first + i + 1)) all.Append(' ');
            }
            text = all.ToString();
            System.Windows.Automation.AutomationProperties.SetName(this, text);
            Forget();
            InvalidateMeasure();
            InvalidateVisual();
        }

        /// <summary>What has become of the words. Only if it is something else than before, they are drawn again.</summary>
        public void Paint(bool isForced)
        {
            bool isOther = isForced;
            for (int i = 0; i < looks.Length; i++)
            {
                int now = list.LookOf(first + i);
                isOther |= now != looks[i];
                looks[i] = now;
            }
            if (!isOther) return;
            // The lines break where they did: only their colours are others.
            if (lines.Count > 0) Break(room);
            InvalidateVisual();
        }

        // ------------------------------------------------------------------ Lines

        int StartOf(int item)
        {
            return item < starts.Length ? starts[item] : text.Length;
        }

        /// <summary>The item that a letter belongs to; the gap belongs to the one before it.</summary>
        int IndexAt(int letter)
        {
            int i = Array.BinarySearch(starts, letter);
            // Items without letters begin where the next one does.
            if (i < 0) i = Math.Max(0, ~i - 1);
            while (i + 1 < starts.Length && starts[i + 1] <= letter) i++;
            return i;
        }

        bool Is(int item, int look)
        {
            return item < looks.Length && (looks[item] & look) != 0;
        }

        Brush ColorOf(int item)
        {
            return list.ColorOf(Is(item, SpokenList.Marked) ? SpokenList.OnPlateProperty : Is(item, SpokenList.Cut) ? SpokenList.FaintProperty : Is(item, SpokenList.Doomed) ? SpokenList.GoingProperty
                : Is(item, SpokenList.Pause | SpokenList.Hidden) ? SpokenList.QuietProperty : SpokenList.LettersProperty);
        }

        void Forget()
        {
            foreach (TextLine l in lines) l.Dispose();
            lines.Clear();
        }

        void Break(double width)
        {
            Forget();
            room = width;
            double scale = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            pieces.PixelsPerDip = scale;
            Paragraph paragraph = new Paragraph(FlowDirection, new Lettering(LetterSize, list.ColorOf(SpokenList.LettersProperty), scale));
            TextLineBreak before = null;
            for (int at = 0; at < text.Length; )
            {
                TextLine line = formatter.FormatLine(pieces, at, width, paragraph, before);
                lines.Add(line);
                before = line.GetTextLineBreak();
                at += line.Length;
            }
        }

        protected override Size MeasureOverride(Size available)
        {
            double width = Math.Max(1, Math.Min(available.Width, 10000));
            if (lines.Count == 0 || width != room) Break(width);
            double widest = 0;
            foreach (TextLine l in lines) widest = Math.Max(widest, l.Width);
            return new Size(Math.Min(widest, width), lines.Count * LineHeight);
        }

        // ------------------------------------------------------------------ Drawing

        /// <summary>Where the items from a to b are, one piece for each line that they reach.</summary>
        List<Rect> PlacesOf(int a, int b)
        {
            List<Rect> places = new List<Rect>();
            int at = 0;
            double y = 0;
            foreach (TextLine line in lines)
            {
                // The gap at the end of a line is no more to be seen.
                int from = Math.Max(starts[a], at), to = Math.Min(ends[b], at + line.Length - line.TrailingWhitespaceLength);
                if (to > from)
                    foreach (TextBounds bounds in line.GetTextBounds(from, to - from)) places.Add(new Rect(bounds.Rectangle.X, y, bounds.Rectangle.Width, LineHeight));
                at += line.Length;
                y += LineHeight;
            }
            return places;
        }

        void DrawPlates(DrawingContext d, Brush color, int a, int b, double smaller = 0, double beside = Beside)
        {
            foreach (Rect r in PlacesOf(a, b)) d.DrawRoundedRectangle(color, null, new Rect(r.X - beside, r.Y + Lower + smaller, r.Width + 2 * beside, LineHeight - 1 - 2 * smaller), 5, 5);
        }

        protected override void OnRender(DrawingContext d)
        {
            // For the mouse, which is also between the letters.
            d.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
            for (int i = 0; i < looks.Length; i++)
            {
                int last = i;
                if (Is(i, SpokenList.Marked))
                {
                    while (Is(last + 1, SpokenList.Marked)) last++;
                    DrawPlates(d, list.ColorOf(SpokenList.PlateProperty), i, last);
                }
                else if (Is(i, SpokenList.Pause)) DrawPlates(d, list.ColorOf(SpokenList.PauseProperty), i, i, 1.5, 0);
                i = last;
            }
            for (int i = 0; i < looks.Length; i++)
            {
                if (!Is(i, SpokenList.Current)) continue;
                // A light plate on the dark ground, a dark one on what is marked.
                bool isMarked = Is(i, SpokenList.Marked);
                if (isMarked) d.PushOpacity(0.18);
                DrawPlates(d, list.ColorOf(isMarked ? SpokenList.OnPlateProperty : SpokenList.SpokenProperty), i, i, 0, Is(i, SpokenList.Pause) ? 0 : Beside);
                if (isMarked) d.Pop();
            }
            double y = 0;
            foreach (TextLine line in lines)
            {
                line.Draw(d, new Point(0, y), FlowDirection == FlowDirection.RightToLeft ? InvertAxes.Horizontal : InvertAxes.None);
                y += LineHeight;
            }
            Pen going = new Pen(list.ColorOf(SpokenList.GoingProperty), 1.5) { DashStyle = new DashStyle(new[] { 2.0, 1.6 }, 0), DashCap = PenLineCap.Flat };
            for (int i = 0; i < looks.Length; i++)
            {
                int last = i;
                if (Is(i, SpokenList.Cut))
                {
                    // One line through all that went together. On what is marked it has the colour of the letters there.
                    while (Is(last + 1, SpokenList.Cut) && Is(last + 1, SpokenList.Marked) == Is(i, SpokenList.Marked)) last++;
                    foreach (Rect r in PlacesOf(i, last)) DrawLine(d, new Pen(ColorOf(i), 1.2), r, -4.3);
                }
                else if (Is(i, SpokenList.Doomed) && !Is(i, SpokenList.Marked))
                {
                    // Below the letters of a pause, but still on its plate.
                    bool isPause = Is(i, SpokenList.Pause);
                    double shorter = isPause ? PauseMark.Room : 0;
                    foreach (Rect r in PlacesOf(i, i)) DrawLine(d, going, new Rect(r.X + shorter, r.Y, r.Width - 2 * shorter, r.Height), isPause ? 3 : 4.3);
                }
                i = last;
            }
        }

        /// <param name="lower">Than what the letters stand on</param>
        void DrawLine(DrawingContext d, Pen pen, Rect place, double lower)
        {
            double y = place.Y + lines[(int)Math.Round(place.Y / LineHeight)].Baseline + lower;
            d.DrawLine(pen, new Point(place.X, y), new Point(place.Right, y));
        }

        // ------------------------------------------------------------------ Finding words

        /// <summary>The item nearest to a point.</summary>
        public int ItemNear(Point p)
        {
            int line = (int)Math.Floor(p.Y / LineHeight);
            if (looks.Length == 0 || line < 0) return first;
            if (line >= lines.Count) return first + looks.Length - 1;
            return first + IndexAt(Math.Min(lines[line].GetCharacterHitFromDistance(p.X).FirstCharacterIndex, text.Length - 1));
        }

        /// <summary>The middle of an item.</summary>
        public Point PointOf(int item)
        {
            Rect r = PlacesOf(item - first, item - first)[0];
            return new Point(r.X + r.Width / 2, r.Y + r.Height / 2);
        }

        /// <summary>A text for those who listen to the screen, with the words as its name.</summary>
        sealed class Peer : FrameworkElementAutomationPeer
        {
            public Peer(SentenceText owner) : base(owner) { }

            protected override AutomationControlType GetAutomationControlTypeCore()
            {
                return AutomationControlType.Text;
            }

            protected override string GetClassNameCore()
            {
                return "SentenceText";
            }
        }

        protected override AutomationPeer OnCreateAutomationPeer()
        {
            return new Peer(this);
        }
    }
}
