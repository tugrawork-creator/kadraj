using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Models;

namespace Kadraj.Highlights
{
    /// <summary>
    /// One of the best moments in the list: a picture that goes through the moment under the mouse, on it the number that it has
    /// everywhere in the window, and beside it why it is there and when it was. The circle takes it into a video of several moments.
    /// </summary>
    sealed class HighlightCard : Border
    {
        /// <summary>So many pictures it goes through</summary>
        public const int Views = 8;
        public const double PictureWidth = 132, PictureHeight = 74, Round = 10;
        /// <summary>Around the picture: in it lie the corners of the one that is looked at.</summary>
        public const double Room = 10;

        readonly NumberSign sign = new NumberSign();
        readonly ImageBrush image = new ImageBrush { Stretch = Stretch.UniformToFill };
        readonly Marking corners = new Marking(Round + 4.5, 3, Round + 9) { Margin = new Thickness(-6) };
        readonly ScreenSource screen;
        /// <summary>At the lower edge of the picture: how far the mouse is, how long the moment is, and that there is a clip of it</summary>
        readonly Border way, plate, done;
        /// <summary>The flag that a mark has in the editor, too</summary>
        readonly TextBlock flag = Ui.Icon(Glyph.Flag, 13);
        readonly TextBlock title = Ui.Text("", 14.5, FontWeights.Bold), about = Ui.Note("", 13), length = Ui.Text("", 12.5, FontWeights.Bold);
        readonly ToggleButton tick;
        bool isSelected, hasClip;
        int number, view = -1;
        double[] views = new double[0];

        public Highlight Moment { get; private set; }
        /// <summary>It shall be seen.</summary>
        public event Action Chosen;
        /// <summary>It shall be a part of the video of several moments, or not any more.</summary>
        public event Action<bool> Ticked;

        /// <param name="screen">Of the recording. What is heard in it has another name in a game than in a lesson.</param>
        public HighlightCard(ScreenSource screen)
        {
            this.screen = screen;
            CornerRadius = new CornerRadius(16);
            Padding = new Thickness(Room, Room, 2, Room);
            Background = Brushes.Transparent;
            Cursor = Cursors.Hand;
            Focusable = false;

            // The picture. Where pictures are looked at it is always dark.
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            Grid view = new Grid { Width = PictureWidth, Height = PictureHeight };
            way = new Border { Height = 3, Background = Theme.Knob, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(8, 0, 8, 6), CornerRadius = new CornerRadius(1.5) };
            Ui.Show(way, false);
            length.Foreground = Theme.Knob;
            Typography.SetNumeralAlignment(length, FontNumeralAlignment.Tabular);
            plate = Plate(length, HorizontalAlignment.Right);
            TextBlock clip = Ui.Text(Text.Get("Klip"), 12.5, FontWeights.Bold);
            clip.Foreground = Theme.Knob;
            done = Plate(Ui.Row(5, Ui.Icon(Glyph.Check, 11, Theme.Good), clip), HorizontalAlignment.Left);
            Ui.Show(done, false);
            sign.HorizontalAlignment = HorizontalAlignment.Left;
            sign.VerticalAlignment = VerticalAlignment.Top;
            sign.Margin = new Thickness(5);
            Border rim = new Border { CornerRadius = new CornerRadius(Round), BorderBrush = Finder.GlassEdge, BorderThickness = new Thickness(1), IsHitTestVisible = false };
            foreach (UIElement e in new UIElement[]
            {
                new Border { CornerRadius = new CornerRadius(Round), Background = Theme.Lane }, new Border { CornerRadius = new CornerRadius(Round), Background = image }, rim, sign, plate, done, way, corners
            }) view.Children.Add(e);
            view.MouseMove += delegate(object sender, MouseEventArgs e) { Browse(e.GetPosition(view).X / PictureWidth); };
            view.MouseLeave += delegate { Browse(-1); };

            tick = new SwitchButton { Style = TickStyle, VerticalAlignment = VerticalAlignment.Center };
            Ui.Explain(tick, Text.Get("Tek videoda birleştirmek istediğin anları seç. Ctrl+Boşluk bakılanı seçer."));
            // Space ticks it, as with every such button. Enter is for the moment itself, see OnKeyDown.
            KeyboardNavigation.SetAcceptsReturn(tick, false);
            tick.Click += delegate { if (Ticked != null) Ticked(tick.IsChecked == true); };

            title.TextWrapping = about.TextWrapping = TextWrapping.Wrap;
            title.LineHeight = 19;
            title.MaxHeight = 38;
            about.LineHeight = 18;
            about.MaxHeight = 36;
            foreach (TextBlock t in new[] { title, about }) t.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            Typography.SetNumeralAlignment(about, FontNumeralAlignment.Tabular);
            Child = Ui.Row(0, Ui.Margin(view, 0, 0, 14, 0), Ui.Stretch(Ui.Middle(Ui.Column(2, Ui.Row(6, flag, Ui.Stretch(title)), about))), tick);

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

        /// <summary>For whoever came to the circle with the keys: Enter does what a click on the card does.</summary>
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Handled || e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.None) return;
            e.Handled = true;
            if (!KadrajWindow.IsHeld(e)) Choose();
        }

        /// <summary>For words on the picture</summary>
        static Border Plate(UIElement content, HorizontalAlignment side)
        {
            return new Border
            {
                Background = Theme.Brush(0xE00B0B0B), CornerRadius = new CornerRadius(8), Height = 21, Padding = new Thickness(7, 0, 7, 1), Margin = new Thickness(5), Child = content,
                HorizontalAlignment = side, VerticalAlignment = VerticalAlignment.Bottom
            };
        }

        static Style tickStyle;

        /// <summary>A circle; with a check when it is chosen</summary>
        internal static Style TickStyle
        {
            get
            {
                if (tickStyle != null) return tickStyle;
                const double size = 26;
                FrameworkElementFactory room = new FrameworkElementFactory(typeof(Grid)), circle = new FrameworkElementFactory(typeof(Border), "circle"), sign = new FrameworkElementFactory(typeof(Path), "sign");
                room.SetValue(Panel.BackgroundProperty, Brushes.Transparent);
                circle.SetValue(WidthProperty, size);
                circle.SetValue(HeightProperty, size);
                circle.SetValue(CornerRadiusProperty, new CornerRadius(size / 2));
                circle.SetValue(BorderThicknessProperty, new Thickness(2));
                circle.SetResourceReference(BorderBrushProperty, "Text3");
                circle.SetValue(BackgroundProperty, Brushes.Transparent);
                sign.SetValue(Path.DataProperty, Geometry.Parse("M0,4.5 L4,8.5 L11.5,0"));
                sign.SetValue(Shape.StrokeThicknessProperty, 2.2);
                sign.SetValue(Shape.StrokeStartLineCapProperty, PenLineCap.Round);
                sign.SetValue(Shape.StrokeEndLineCapProperty, PenLineCap.Round);
                sign.SetValue(Shape.StrokeLineJoinProperty, PenLineJoin.Round);
                sign.SetResourceReference(Shape.StrokeProperty, "Text");
                sign.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
                sign.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
                sign.SetValue(OpacityProperty, 0.0);
                room.AppendChild(circle);
                room.AppendChild(sign);
                ControlTemplate template = new ControlTemplate(typeof(ToggleButton)) { VisualTree = room };
                Trigger over = new Trigger { Property = IsMouseOverProperty, Value = true };
                over.Setters.Add(new Setter(BorderBrushProperty, new DynamicResourceExtension("Text"), "circle"));
                over.Setters.Add(new Setter(OpacityProperty, 0.6, "sign"));
                Trigger on = new Trigger { Property = ToggleButton.IsCheckedProperty, Value = true };
                on.Setters.Add(new Setter(BackgroundProperty, new DynamicResourceExtension("Accent"), "circle"));
                // The edge of one brush on another of the same colour can still be seen.
                on.Setters.Add(new Setter(BorderThicknessProperty, new Thickness(0), "circle"));
                on.Setters.Add(new Setter(Shape.StrokeProperty, new DynamicResourceExtension("OnAccent"), "sign"));
                on.Setters.Add(new Setter(OpacityProperty, 1.0, "sign"));
                template.Triggers.Add(over);
                template.Triggers.Add(on);
                Style s = new Style(typeof(ToggleButton));
                s.Setters.Add(new Setter(OverridesDefaultStyleProperty, true));
                s.Setters.Add(new Setter(Control.TemplateProperty, template));
                s.Setters.Add(new Setter(WidthProperty, 44.0));
                s.Setters.Add(new Setter(HeightProperty, 44.0));
                s.Setters.Add(new Setter(CursorProperty, Cursors.Hand));
                s.Setters.Add(new Setter(FocusVisualStyleProperty, Theme.Style("CircleFocus")));
                s.Seal();
                return tickStyle = s;
            }
        }

        // ------------------------------------------------------------------ What it shows

        static readonly HighlightReason[] Order = { HighlightReason.Mark, HighlightReason.Voice, HighlightReason.Chat, HighlightReason.News, HighlightReason.Game };

        string TitleOf(HighlightReason reason)
        {
            switch (reason)
            {
                case HighlightReason.Mark: return Text.Get("İşaretledin");
                // An opened video has one sound only, and nobody knows whose voice is in it.
                case HighlightReason.Voice: return screen.IsFilm ? Text.Get("Ses yükseldi") : Text.Get("Sesin yükseldi");
                case HighlightReason.Chat: return Text.Get("Sohbet coştu");
                case HighlightReason.News: return Text.Get("Ekran hareketlendi");
                case HighlightReason.Game: return screen.Game ? Text.Get("Oyunun sesi yükseldi") : Text.Get("Bilgisayar sesi yükseldi");
                default: return Text.Get("Sen buldun");
            }
        }

        /// <summary>What else there was, in a word or two: the best moments have the most reasons.</summary>
        string ShortOf(HighlightReason reason)
        {
            return reason == HighlightReason.Voice ? Text.Get("sesin") : reason == HighlightReason.Chat ? Text.Get("sohbet") : reason == HighlightReason.News ? Text.Get("hareket") : screen.Game ? Text.Get("oyunun sesi") : Text.Get("bilgisayar sesi");
        }

        /// <param name="number">Its place among the best; 0 = the user has pointed to it.</param>
        /// <param name="hasClip">It is in the library by now.</param>
        /// <param name="seconds">How long it is as a video: without what is cut out of it, and as fast as it is played</param>
        /// <param name="kept">The nearest second that the user has not cut out</param>
        public void Show(Highlight h, int number, bool isSelected, bool isTicked, bool hasClip, double seconds, Func<double, double> kept)
        {
            double[] next = Enumerable.Range(0, Views).Select(i => kept(h.From + (h.Until - h.From) * (i + 0.5) / Views)).ToArray();
            if (Moment != h || !views.SequenceEqual(next))
            {
                views = next;
                Browse(-1);
            }
            first = kept(h.Best);
            Moment = h;
            this.number = number;
            sign.Show(number, isSelected);
            List<HighlightReason> reasons = Order.Where(r => (h.Reasons & r) != 0).ToList();
            title.Text = TitleOf(reasons.Count > 0 ? reasons[0] : 0);
            Ui.Show(flag, (h.Reasons & HighlightReason.Mark) != 0);
            // The first reason is the title. A line ends between two of the others, not in the middle of one.
            about.Text = Format.Clock(h.Best) + (reasons.Count > 1 ? " · " + string.Join(", ", reasons.Skip(1).Select(r => ShortOf(r).Replace(' ', '\u00A0'))) : "");
            seconds = Math.Max(1, Math.Round(seconds));
            length.Text = seconds < 60 ? Text.Format("%lld sn", (int)seconds) : Format.Clock(seconds);
            if (tick.IsChecked != isTicked) tick.IsChecked = isTicked;
            this.isSelected = isSelected;
            this.hasClip = hasClip;
            Ui.Show(done, hasClip && view < 0);
            corners.Color = isSelected ? Theme.Knob : null;
            AutomationProperties.SetName(tick, Words);
            AutomationProperties.SetItemStatus(this, isSelected ? Text.Get("Seçili") : "");
            Paint();
        }

        /// <summary>For those who listen to the screen</summary>
        public string Words
        {
            get { return (number > 0 ? number + ". " : "") + title.Text + ", " + about.Text + ", " + length.Text + (hasClip ? ", " + Text.Get("Klip") : ""); }
        }

        double first;

        /// <summary>The moments of its pictures (seconds of the recording): the one that is seen first, and those that it goes through</summary>
        public double First { get { return first; } }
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
        public void Browse(double part)
        {
            int next = part < 0 ? -1 : Math.Min(Views - 1, (int)(part * Views));
            if (next == view) return;
            view = next;
            Ui.Show(way, view >= 0);
            Ui.Show(plate, view < 0);
            Ui.Show(done, hasClip && view < 0);
            way.Width = (PictureWidth - 16) * (view + 1) / Views;
            if (shown != null) Renew(shown);
        }

        void Paint()
        {
            if (isSelected) Theme.Paint(this, BackgroundProperty, Theme.FillOver);
            else if (IsMouseOver) Theme.Paint(this, BackgroundProperty, Theme.Fill);
            else Background = Brushes.Transparent;
        }

        /// <summary>For the automatic tests</summary>
        public ToggleButton Circle { get { return tick; } }
        public bool HasPicture { get { return image.ImageSource != null; } }
        public bool SaysClip { get { return done.Visibility == Visibility.Visible; } }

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
                return ((HighlightCard)Owner).Words;
            }

            public void Invoke()
            {
                HighlightCard card = (HighlightCard)Owner;
                card.Dispatcher.BeginInvoke((Action)card.Choose);
            }
        }
    }
}
