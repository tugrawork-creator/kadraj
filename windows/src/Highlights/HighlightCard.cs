using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kadraj.App;
using Kadraj.Design;

namespace Kadraj.Highlights
{
    /// <summary>
    /// One of the best moments in the list: its place as a large number, a picture that goes through the moment under the mouse,
    /// and why it is there. The circle takes it into a video of several moments.
    /// </summary>
    sealed class HighlightCard : Border
    {
        /// <summary>So many pictures it goes through</summary>
        public const int Views = 8;
        const double PictureWidth = 156, PictureHeight = 88;

        readonly RankSign rank = new RankSign { Width = 51 };
        readonly ImageBrush image = new ImageBrush { Stretch = Stretch.UniformToFill };
        readonly Border picture, way;
        readonly TextBlock title = Ui.Text("", 13.5, FontWeights.SemiBold), time = Ui.Text("", 12.5, null, Theme.Text2), length = Ui.Text("", 11.5, FontWeights.SemiBold);
        readonly Stack signs = Ui.Row(7);
        readonly ToggleButton tick;
        bool isSelected;
        int view = -1;
        double[] views = new double[0];

        public Highlight Moment { get; private set; }
        /// <summary>It shall be seen.</summary>
        public event Action Chosen;
        /// <summary>It shall be a part of the video of several moments, or not any more.</summary>
        public event Action<bool> Ticked;

        public HighlightCard()
        {
            CornerRadius = new CornerRadius(14);
            Padding = new Thickness(4, 8, 8, 8);
            BorderThickness = new Thickness(1);
            Background = BorderBrush = Brushes.Transparent;
            Cursor = Cursors.Hand;
            Focusable = true;
            FocusVisualStyle = null;

            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            picture = new Border { CornerRadius = new CornerRadius(10), Background = image };
            way = new Border { Height = 3, Background = Theme.Accent, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(8, 0, 8, 5), CornerRadius = new CornerRadius(1.5) };
            Ui.Show(way, false);
            Grid view = new Grid { Width = PictureWidth, Height = PictureHeight };
            view.Children.Add(new Border { CornerRadius = new CornerRadius(10), Background = Theme.Brush(0xFF1B1B26) });
            view.Children.Add(picture);
            view.Children.Add(new Border
            {
                Background = Theme.Brush(0xC0101018), CornerRadius = new CornerRadius(8), Padding = new Thickness(7, 1, 7, 2), Margin = new Thickness(7), Child = length,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom
            });
            view.Children.Add(way);
            view.Children.Add(new Border { CornerRadius = new CornerRadius(10), BorderBrush = Theme.Brush(0x2EFFFFFF), BorderThickness = new Thickness(1) });
            view.MouseMove += delegate(object sender, MouseEventArgs e) { Look_(e.GetPosition(view).X / PictureWidth); };
            view.MouseLeave += delegate { Look_(-1); };

            tick = new SwitchButton { Style = TickStyle, VerticalAlignment = VerticalAlignment.Center };
            Ui.Tip(tick, Text.Get("Birden çok anı tek videoda birleştirmek için seç"));
            tick.Click += delegate { if (Ticked != null) Ticked(tick.IsChecked == true); };

            title.TextWrapping = TextWrapping.Wrap;
            title.MaxHeight = 38;
            Stack words = Ui.Column(4, title, time, signs);
            words.VerticalAlignment = VerticalAlignment.Center;
            // The number lies below the picture, which covers a bit of it.
            Grid all = new Grid();
            all.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(47) });
            all.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(PictureWidth) });
            all.ColumnDefinitions.Add(new ColumnDefinition());
            all.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            rank.HorizontalAlignment = HorizontalAlignment.Left;
            Grid.SetColumnSpan(rank, 2);
            Grid.SetColumn(view, 1);
            Grid.SetColumn(words, 2);
            Grid.SetColumn(tick, 3);
            words.Margin = new Thickness(12, 0, 6, 0);
            foreach (UIElement e in new UIElement[] { rank, view, words, tick }) all.Children.Add(e);
            Child = all;

            MouseEnter += delegate { Paint(); };
            MouseLeave += delegate { Paint(); };
            MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                e.Handled = true;
                Choose();
            };
        }

        void Choose()
        {
            if (Chosen != null) Chosen();
        }

        static Style tickStyle;

        /// <summary>A circle; with a check when it is chosen</summary>
        static Style TickStyle
        {
            get
            {
                if (tickStyle != null) return tickStyle;
                FrameworkElementFactory room = new FrameworkElementFactory(typeof(Grid)), circle = new FrameworkElementFactory(typeof(Border), "circle"), sign = new FrameworkElementFactory(typeof(TextBlock), "sign");
                room.SetValue(Panel.BackgroundProperty, Brushes.Transparent);
                circle.SetValue(WidthProperty, 24.0);
                circle.SetValue(HeightProperty, 24.0);
                circle.SetValue(CornerRadiusProperty, new CornerRadius(12));
                circle.SetValue(BorderThicknessProperty, new Thickness(1.5));
                circle.SetValue(BorderBrushProperty, Theme.Brush(0x59FFFFFF));
                circle.SetValue(BackgroundProperty, Theme.Brush(0x14FFFFFF));
                sign.SetValue(TextBlock.TextProperty, Glyph.Check);
                sign.SetValue(TextBlock.FontFamilyProperty, Theme.Icons);
                sign.SetValue(TextBlock.FontSizeProperty, 12.0);
                sign.SetValue(TextBlock.ForegroundProperty, Theme.Text);
                sign.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
                sign.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
                sign.SetValue(OpacityProperty, 0.0);
                room.AppendChild(circle);
                room.AppendChild(sign);
                ControlTemplate template = new ControlTemplate(typeof(ToggleButton)) { VisualTree = room };
                Trigger over = new Trigger { Property = IsMouseOverProperty, Value = true };
                over.Setters.Add(new Setter(BorderBrushProperty, Theme.Brush(0xB3FFFFFF), "circle"));
                over.Setters.Add(new Setter(OpacityProperty, 0.55, "sign"));
                Trigger on = new Trigger { Property = ToggleButton.IsCheckedProperty, Value = true };
                on.Setters.Add(new Setter(BackgroundProperty, Theme.Accent, "circle"));
                on.Setters.Add(new Setter(BorderBrushProperty, Theme.Accent, "circle"));
                on.Setters.Add(new Setter(OpacityProperty, 1.0, "sign"));
                Trigger focus = new Trigger { Property = IsKeyboardFocusedProperty, Value = true };
                focus.Setters.Add(new Setter(BorderBrushProperty, Theme.Text, "circle"));
                template.Triggers.Add(over);
                template.Triggers.Add(on);
                template.Triggers.Add(focus);
                Style s = new Style(typeof(ToggleButton));
                s.Setters.Add(new Setter(Control.TemplateProperty, template));
                s.Setters.Add(new Setter(WidthProperty, 32.0));
                s.Setters.Add(new Setter(HeightProperty, 44.0));
                s.Setters.Add(new Setter(CursorProperty, Cursors.Hand));
                s.Setters.Add(new Setter(FocusVisualStyleProperty, null));
                s.Seal();
                return tickStyle = s;
            }
        }

        // ------------------------------------------------------------------ What it shows

        static readonly HighlightReason[] Order = { HighlightReason.Mark, HighlightReason.Voice, HighlightReason.News, HighlightReason.Game };

        public static string TitleOf(HighlightReason reason)
        {
            switch (reason)
            {
                case HighlightReason.Mark: return Text.Get("İşaretledin");
                case HighlightReason.Voice: return Text.Get("Sesin yükseldi");
                case HighlightReason.News: return Text.Get("Ekran hareketlendi");
                case HighlightReason.Game: return Text.Get("Oyunun sesi yükseldi");
                default: return Text.Get("Senin seçtiğin");
            }
        }

        static string SignOf(HighlightReason reason)
        {
            return reason == HighlightReason.Mark ? Glyph.Flag : reason == HighlightReason.Voice ? Glyph.Microphone : reason == HighlightReason.News ? Glyph.Lightning : Glyph.Speaker;
        }

        /// <param name="number">Its place in the list</param>
        public void Show(Highlight h, int number, bool isSelected, bool isTicked)
        {
            if (Moment != h || h.From != from || h.Until != until)
            {
                from = h.From;
                until = h.Until;
                views = Enumerable.Range(0, Views).Select(i => from + (until - from) * (i + 0.5) / Views).ToArray();
                view = -1;
            }
            Moment = h;
            List<HighlightReason> reasons = Order.Where(r => (h.Reasons & r) != 0).ToList();
            bool isOwn = HighlightModel.IsOwn(h);
            rank.Number = isOwn ? 0 : number;
            title.Text = TitleOf(isOwn ? 0 : reasons[0]);
            time.Text = Format.Clock(h.Best);
            length.Text = Format.Clock(Math.Round(h.Until - h.From));
            signs.Children.Clear();
            // The first reason is told in words, the others only with their signs.
            foreach (HighlightReason r in reasons.Skip(1)) signs.Children.Add(Ui.Tip(Ui.Icon(SignOf(r), 12.5, Theme.Text2), TitleOf(r)));
            Ui.Show(signs, signs.Children.Count > 0);
            if (tick.IsChecked != isTicked) tick.IsChecked = isTicked;
            this.isSelected = isSelected;
            Paint();
        }

        double from, until;

        /// <summary>The moments of its pictures (seconds of the recording): the one that is seen first, and those that it goes through</summary>
        public double First { get { return Moment.Best; } }
        public IList<double> Others { get { return views; } }

        /// <summary>There may be another picture now.</summary>
        public void Renew(HighlightPictures pictures)
        {
            shown = pictures;
            BitmapSource next = view >= 0 ? pictures.At(views[view]) ?? pictures.At(First) : pictures.At(First);
            if (next != null || view < 0) image.ImageSource = next;
        }

        HighlightPictures shown;

        /// <param name="part">Where the mouse is on the picture (0 ... 1); less than 0: nowhere</param>
        public void Look_(double part)
        {
            int next = part < 0 ? -1 : Math.Min(Views - 1, (int)(part * Views));
            if (next == view) return;
            view = next;
            Ui.Show(way, view >= 0);
            way.Width = (PictureWidth - 16) * (view + 1) / Views;
            if (shown != null) Renew(shown);
        }

        void Paint()
        {
            Background = isSelected ? Theme.Brush(0x332F86FF) : IsMouseOver ? Theme.Brush(0x12FFFFFF) : Brushes.Transparent;
            BorderBrush = isSelected ? Theme.Brush(0xB32F86FF) : Brushes.Transparent;
        }

        /// <summary>For the automatic tests</summary>
        public ToggleButton Circle { get { return tick; } }
        public bool HasPicture { get { return image.ImageSource != null; } }

        // For screen readers: an item that can be chosen.
        protected override AutomationPeer OnCreateAutomationPeer()
        {
            return new Peer(this);
        }

        sealed class Peer : FrameworkElementAutomationPeer, System.Windows.Automation.Provider.IInvokeProvider
        {
            public Peer(HighlightCard card) : base(card) { }

            protected override AutomationControlType GetAutomationControlTypeCore() { return AutomationControlType.ListItem; }
            protected override bool IsControlElementCore() { return true; }
            public override object GetPattern(PatternInterface pattern) { return pattern == PatternInterface.Invoke ? this : base.GetPattern(pattern); }

            protected override string GetNameCore()
            {
                HighlightCard card = (HighlightCard)Owner;
                return (card.rank.Number > 0 ? card.rank.Number + ". " : "") + card.title.Text + ", " + card.time.Text;
            }

            public void Invoke()
            {
                HighlightCard card = (HighlightCard)Owner;
                card.Dispatcher.BeginInvoke((Action)card.Choose);
            }
        }
    }

    /// <summary>A large number as in a list of the best. The first three are warm, the others only have an edge.</summary>
    sealed class RankSign : FrameworkElement
    {
        static readonly Pen Edge = Make(0x80FFFFFF), Bright = Make(0xFFFFD9A8);
        static readonly Brush Glow = Vertical(0xFFFFC35C, 0xFFFF6F61, 0xFFC2399B), Dim = Theme.Brush(0x12FFFFFF);
        int number;

        public RankSign()
        {
            IsHitTestVisible = false;
        }

        static Pen Make(uint color)
        {
            Pen p = new Pen(Theme.Brush(color), 1.5) { LineJoin = PenLineJoin.Round };
            p.Freeze();
            return p;
        }

        static Brush Vertical(params uint[] colors)
        {
            LinearGradientBrush b = new LinearGradientBrush { StartPoint = new Point(0.3, 0), EndPoint = new Point(0.7, 1) };
            for (int i = 0; i < colors.Length; i++) b.GradientStops.Add(new GradientStop(Theme.Brush(colors[i]).Color, i / (double)(colors.Length - 1)));
            b.Freeze();
            return b;
        }

        /// <summary>0 = one that the user has chosen by themself</summary>
        public int Number
        {
            get { return number; }
            set
            {
                if (number == value) return;
                number = value;
                InvalidateVisual();
            }
        }

        protected override void OnRender(DrawingContext d)
        {
            string text = number > 0 ? number.ToString(CultureInfo.InvariantCulture) : "+";
            Typeface face = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Black, FontStretches.Normal);
            FormattedText letters = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, number > 9 ? 44 : 74, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            if (number > 9) letters.SetFontStretch(FontStretches.Condensed);
            Geometry g = letters.BuildGeometry(new Point());
            Rect b = g.Bounds;
            if (b.IsEmpty) return;
            // Its right edge goes below the picture.
            d.PushTransform(new TranslateTransform(Math.Max(-b.Left + 1, ActualWidth - b.Right), (ActualHeight - b.Height) / 2 - b.Top));
            bool isTop = number >= 1 && number <= 3;
            d.DrawGeometry(isTop ? Glow : Dim, isTop ? Bright : Edge, g);
            d.Pop();
        }
    }
}
