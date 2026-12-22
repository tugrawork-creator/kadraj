using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Kadraj.App;
using Kadraj.Design;

namespace Kadraj.Recorder
{
    /// <summary>
    /// The button that starts: the red dot of Kadraj's sign, grown large, with a ring around it like that of a camera. It
    /// says in words what it does.
    /// </summary>
    sealed class StartButton : Button
    {
        /// <summary>The red of what starts a recording, a little lighter above.</summary>
        public static readonly Brush Ball = Shine();
        /// <summary>The side for which the measures below are meant.</summary>
        public const double Side = 212;
        const double Ring = 6, ToBall = 13, Largest = 32;

        sealed class Face : FrameworkElement
        {
            public static readonly DependencyProperty RingProperty = Register("Ring"), FocusColorProperty = Register("FocusColor"), QuietProperty = Register("Quiet"), QuietTextProperty = Register("QuietText");
            public static readonly DependencyProperty SwellProperty = DependencyProperty.Register("Swell", typeof(double), typeof(Face), new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));
            static readonly Typeface Heavy = new Typeface(Theme.Font, FontStyles.Normal, FontWeights.ExtraBold, FontStretches.Normal);
            readonly StartButton owner;

            public Face(StartButton owner)
            {
                this.owner = owner;
                Theme.Paint(this, RingProperty, Theme.Text);
                Theme.Paint(this, FocusColorProperty, Theme.Focus);
                Theme.Paint(this, QuietProperty, Theme.FillOver);
                Theme.Paint(this, QuietTextProperty, Theme.Text2);
            }

            static DependencyProperty Register(string name)
            {
                return DependencyProperty.Register(name, typeof(Brush), typeof(Face), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
            }

            /// <summary>The light that the ball throws on the window.</summary>
            static Brush Glow()
            {
                Color red = Theme.Hex(0xFF4A35), none = red;
                red.A = (byte)(Theme.IsLight ? 41 : 66);
                none.A = 0;
                RadialGradientBrush b = new RadialGradientBrush();
                b.GradientStops.Add(new GradientStop(red, 0));
                b.GradientStops.Add(new GradientStop(red, 0.55));
                b.GradientStops.Add(new GradientStop(none, 1));
                b.Freeze();
                return b;
            }

            protected override HitTestResult HitTestCore(PointHitTestParameters hit)
            {
                double c = ActualWidth / 2;
                return (hit.HitPoint - new Point(c, c)).Length <= c ? new PointHitTestResult(this, hit.HitPoint) : null;
            }

            protected override void OnRender(DrawingContext d)
            {
                double c = ActualWidth / 2, k = ActualWidth / Side, ball = c - ToBall * k;
                Point middle = new Point(c, c);
                bool isReady = owner.IsEnabled || owner.IsWorking;
                if (isReady) d.DrawEllipse(Glow(), null, middle, 160 * k, 160 * k);
                d.PushOpacity(isReady ? 1 : 0.35);
                d.DrawEllipse(null, new Pen((Brush)GetValue(RingProperty), Ring * k), middle, c - Ring * k / 2, c - Ring * k / 2);
                d.Pop();
                double swollen = ball * (double)GetValue(SwellProperty);
                d.DrawEllipse(isReady ? Ball : (Brush)GetValue(QuietProperty), null, middle, swollen, swollen);
                Write(d, c, ball, k, isReady ? Theme.OnRecord : (Brush)GetValue(QuietTextProperty));
                if (owner.IsKeyboardFocused && InputManager.Current.MostRecentInputDevice is KeyboardDevice)
                    d.DrawEllipse(null, new Pen((Brush)GetValue(FocusColorProperty), 2.5), middle, c + 4, c + 4);
            }

            /// <summary>In as many lines, and as large, as the words have room for in the ball.</summary>
            void Write(DrawingContext d, double c, double ball, double k, Brush color)
            {
                if (string.IsNullOrEmpty(owner.title)) return;
                double pixels = VisualTreeHelper.GetDpi(this).PixelsPerDip, best = 0;
                string[] words = owner.title.Split(' ');
                List<string> lines = null;
                for (int cuts = 0; cuts < 1 << Math.Min(words.Length - 1, 5); cuts++)
                {
                    List<string> now = new List<string> { words[0] };
                    for (int i = 1; i < words.Length; i++)
                    {
                        if (i <= 5 && (cuts & 1 << i - 1) != 0) now.Add(words[i]);
                        else now[now.Count - 1] += " " + words[i];
                    }
                    if (now.Count > 3) continue;
                    double size = Fitting(now, ball - 16 * k, Largest * k, pixels);
                    // Rather fewer lines than letters that are a trifle larger.
                    if (lines != null && size <= best * (now.Count > lines.Count ? 1.04 : 0.96)) continue;
                    best = size;
                    lines = now;
                }
                for (int i = 0; i < lines.Count; i++)
                {
                    FormattedText t = Letters(lines[i], best, color, pixels);
                    d.DrawText(t, new Point(c - t.Width / 2, c + Middle(i, lines.Count) * best + best * 0.35 - t.Baseline));
                }
            }

            static FormattedText Letters(string text, double size, Brush color, double pixels)
            {
                return new FormattedText(text, Text.Culture, FlowDirection.LeftToRight, Heavy, size, color, null, TextFormattingMode.Ideal, pixels);
            }

            /// <summary>From the middle of the ball to that of a line, in sizes of the letters.</summary>
            static double Middle(int line, int count)
            {
                return (line - (count - 1) / 2.0) * 1.12;
            }

            static double Fitting(List<string> lines, double radius, double largest, double pixels)
            {
                double size = largest;
                for (int i = 0; i < lines.Count; i++)
                {
                    // A letter of size 1 that is as far from the middle as the outer edge of this line: x² + y² = r²
                    double half = Letters(lines[i], 100, Brushes.Black, pixels).Width / 200, away = Math.Abs(Middle(i, lines.Count)) + 0.4;
                    size = Math.Min(size, radius / Math.Sqrt(half * half + away * away));
                }
                return size;
            }
        }

        static Brush Shine()
        {
            LinearGradientBrush b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            b.GradientStops.Add(new GradientStop(Theme.Hex(0xFF6A4F), 0));
            b.GradientStops.Add(new GradientStop(Theme.Hex(0xFF4A35), 0.55));
            b.GradientStops.Add(new GradientStop(Theme.Hex(0xF43A26), 1));
            b.Freeze();
            return b;
        }

        readonly Face face;
        string title;
        bool isWorking;

        public StartButton()
        {
            Style = Theme.Style("BareButton");
            Content = face = new Face(this);
            Cursor = Cursors.Hand;
            MouseEnter += delegate { Swell(); };
            MouseLeave += delegate { Swell(); };
            IsEnabledChanged += delegate { Refresh(); };
            GotKeyboardFocus += delegate { face.InvalidateVisual(); };
            LostKeyboardFocus += delegate { face.InvalidateVisual(); };
        }

        protected override void OnIsPressedChanged(DependencyPropertyChangedEventArgs e)
        {
            base.OnIsPressedChanged(e);
            Swell();
        }

        void Swell()
        {
            Motion.To(face, Face.SwellProperty, !IsEnabled ? 1 : IsPressed ? 0.97 : IsMouseOver ? 1.02 : 1, 0.12);
        }

        void Refresh()
        {
            Swell();
            face.InvalidateVisual();
        }

        /// <summary>What it does, and its name.</summary>
        public string Title
        {
            get { return title; }
            set
            {
                if (title == value) return;
                title = value;
                AutomationProperties.SetName(this, value);
                face.InvalidateVisual();
            }
        }

        /// <summary>It has been pressed: it cannot be pressed again, but it does not look forbidden.</summary>
        public bool IsWorking
        {
            get { return isWorking; }
            set
            {
                isWorking = value;
                Refresh();
            }
        }
    }

    /// <summary>
    /// Beside the viewfinder, from top to bottom: the cards, a sentence, the button that starts, and how to stop. When a card
    /// opens the button gets smaller, and the sentence goes when it has no room.
    /// </summary>
    sealed class SideColumn : Panel
    {
        const double Air = 24, ToHint = 12;
        readonly UIElement cards, sentence, start, hint;

        public SideColumn(UIElement cards, UIElement sentence, UIElement start, UIElement hint)
        {
            this.cards = cards;
            this.sentence = sentence;
            this.start = start;
            this.hint = hint;
            foreach (UIElement e in new[] { cards, sentence, start, hint }) Children.Add(e);
        }

        double SideOfStart(double height)
        {
            return Math.Max(96, Math.Min(StartButton.Side, height - cards.DesiredSize.Height - hint.DesiredSize.Height - ToHint - Air));
        }

        protected override Size MeasureOverride(Size available)
        {
            foreach (UIElement e in new[] { cards, sentence, hint }) e.Measure(new Size(available.Width, double.PositiveInfinity));
            double side = SideOfStart(available.Height);
            start.Measure(new Size(side, side));
            return available;
        }

        protected override Size ArrangeOverride(Size final)
        {
            double side = SideOfStart(final.Height), top = final.Height - hint.DesiredSize.Height - ToHint - side;
            cards.Arrange(new Rect(0, 0, final.Width, cards.DesiredSize.Height));
            hint.Arrange(new Rect(0, final.Height - hint.DesiredSize.Height, final.Width, hint.DesiredSize.Height));
            start.Arrange(new Rect((final.Width - side) / 2, top, side, side));
            double free = top - cards.DesiredSize.Height, needed = sentence.DesiredSize.Height;
            sentence.Arrange(new Rect(0, cards.DesiredSize.Height + (free - needed) / 2, final.Width, needed));
            sentence.Opacity = free >= needed + Air ? 1 : 0;
            return final;
        }
    }
}
