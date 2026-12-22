using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Highlights;
using Kadraj.Recorder;

namespace Kadraj.Library
{
    /// <summary>
    /// The newest recording large, the others beside and below it, in columns that are as many as there is room for. Of the
    /// first two rows, what is left over is the place of the next recording.
    /// </summary>
    sealed class Showcase : Panel
    {
        const double Gap = 16, PictureShape = 122.0 / 246;

        readonly NextPlace next;
        LibraryCard large;
        List<LibraryCard> others = new List<LibraryCard>();
        int columns = 4;
        double cell, row;

        /// <summary>Everything has its place now.</summary>
        public event Action Placed;

        public Showcase(NextPlace next)
        {
            this.next = next;
        }

        /// <param name="newest">Null: all are of the same size</param>
        public void Show(LibraryCard newest, List<LibraryCard> cards)
        {
            List<UIElement> wanted = new List<UIElement>();
            if (newest != null) wanted.Add(newest);
            wanted.AddRange(cards);
            if (newest != null) wanted.Add(next);
            large = newest;
            others = cards;
            Ui.SetChildren(this, wanted);
        }

        /// <summary>From the newest to the oldest.</summary>
        public List<LibraryCard> Cards
        {
            get
            {
                List<LibraryCard> all = new List<LibraryCard>(others);
                if (large != null) all.Insert(0, large);
                return all;
            }
        }

        /// <summary>The pictures of those that are seen, or nearly, are loaded; those of others let go.</summary>
        /// <param name="from">How far down the visible part begins</param>
        public void Watch(double from, double height)
        {
            if (large != null) large.Watch(AwayFrom(LargePlace, from, height));
            for (int i = 0; i < others.Count; i++) others[i].Watch(AwayFrom(PlaceOf(i), from, height));
        }

        static double AwayFrom(Rect place, double from, double height)
        {
            return Math.Max(0, Math.Max(from - place.Bottom, place.Top - from - height)) / height;
        }

        /// <summary>Where the newest one is.</summary>
        public Rect LargePlace { get { return PlaceOf(0, 0, 2, 2); } }

        void Count(double width)
        {
            // On large displays a card is larger, too: nobody wants ten small ones beside each other.
            double narrowest = 208 + Math.Max(0, width - 1032) * 0.08;
            columns = Math.Max(3, (int)((width + Gap) / (narrowest + Gap)));
            cell = Math.Max(1, (width - (columns - 1) * Gap) / columns);
            row = Math.Round(cell * PictureShape) + LibraryCard.Words;
        }

        Rect PlaceOf(int column, int line, int wide = 1, int high = 1)
        {
            return new Rect(column * (cell + Gap), line * (row + Gap), wide * cell + (wide - 1) * Gap, high * row + (high - 1) * Gap);
        }

        Rect PlaceOf(int card)
        {
            if (large == null) return PlaceOf(card % columns, card / columns);
            int beside = columns - 2, below = card - 2 * beside;
            return below < 0 ? PlaceOf(2 + card % beside, card / beside) : PlaceOf(below % columns, 2 + below / columns);
        }

        /// <summary>
        /// Where the next recording would stand; as large as the newest one while that is alone, and empty if both rows are full.
        /// Never all that is left in a wide window: then the hole would be what one sees first.
        /// </summary>
        Rect PlaceOfNext()
        {
            int beside = columns - 2, count = others.Count;
            if (count == 0) return PlaceOf(2, 0, Math.Min(2, beside), 2);
            return count >= 2 * beside ? new Rect() : PlaceOf(2 + count % beside, count / beside);
        }

        protected override Size MeasureOverride(Size available)
        {
            double width = double.IsInfinity(available.Width) ? 1032 : available.Width;
            Count(width);
            if (large != null)
            {
                large.Measure(LargePlace.Size);
                Rect left = PlaceOfNext();
                // Not "collapsed": that would ask for another layout.
                next.Visibility = left.Width > 0 ? Visibility.Visible : Visibility.Hidden;
                next.Measure(left.Size);
            }
            foreach (LibraryCard c in others) c.Measure(new Size(cell, row));
            int cells = others.Count + (large != null ? 4 : 0), lines = Math.Max(large != null ? 2 : 0, (cells + columns - 1) / columns);
            return new Size(width, lines == 0 ? 0 : lines * (row + Gap) - Gap);
        }

        protected override Size ArrangeOverride(Size final)
        {
            Count(final.Width);
            if (large != null)
            {
                large.Arrange(LargePlace);
                next.Arrange(PlaceOfNext());
            }
            for (int i = 0; i < others.Count; i++) others[i].Arrange(PlaceOf(i));
            if (Placed != null) Placed();
            return final;
        }
    }

    /// <summary>An empty viewfinder: here the next recording will stand, or the next screenshot.</summary>
    sealed class NextPlace : Button
    {
        public static NextPlace ForRecording(Action action)
        {
            Ellipse dot = new Ellipse { Width = 16, Height = 16, Fill = Theme.Record };
            return new NextPlace(dot, Theme.Record, Text.Get("Sıradaki kaydın"), Text.Get("Başlatmak için tıkla"), Text.Get("Yeni bir ekran kaydı başlat (Ctrl+N)"), action);
        }

        public static NextPlace ForShot(Action action)
        {
            return new NextPlace(Ui.Icon(Glyph.Shot, 24), Theme.Accent, Text.Get("Sıradaki görüntün"), Text.Get("Almak için tıkla"), Text.Get("Ekran görüntüsü al"), action);
        }

        /// <param name="lit">The corners with the mouse over it</param>
        NextPlace(FrameworkElement sign, Brush lit, string name, string hint, string tip, Action action)
        {
            Style = Theme.Style("BareButton");
            FocusVisualStyle = Theme.Style("RoundedFocus");
            Cursor = Cursors.Hand;
            Border ground = new Border { CornerRadius = new CornerRadius(16), Background = Brushes.Transparent };
            Look.SetRadius(this, ground.CornerRadius);
            Marking corners = new Marking(14.5, 3, 26) { Color = Theme.FillStrong };
            TextBlock title = Ui.Text(name, 15, FontWeights.Bold), text = Ui.Text(hint, 13, null, Theme.Text2);
            sign.HorizontalAlignment = title.HorizontalAlignment = text.HorizontalAlignment = HorizontalAlignment.Center;
            Grid all = new Grid();
            foreach (UIElement e in new UIElement[] { ground, corners, Ui.Centered(Ui.Column(10, sign, Ui.Column(1, title, text))) }) all.Children.Add(e);
            Content = all;
            System.Windows.Automation.AutomationProperties.SetName(this, name);
            Ui.Explain(this, tip);
            Click += delegate { action(); };
            MouseEnter += delegate
            {
                corners.Color = lit;
                Theme.Paint(ground, Border.BackgroundProperty, Theme.Fill);
            };
            MouseLeave += delegate
            {
                corners.Color = Theme.FillStrong;
                ground.Background = Brushes.Transparent;
            };
        }
    }

    /// <summary>A button on a picture: a dark plate whose edge is seen on a black picture as well.</summary>
    class PlateButton : Button
    {
        protected readonly bool IsLarge;
        protected readonly Border Plate;
        /// <summary>The plate, and above it what is written there.</summary>
        protected readonly Grid Layers = new Grid();
        readonly TextBlock sign, title;

        public PlateButton(bool isLarge)
        {
            IsLarge = isLarge;
            Style = Theme.Style("BareButton");
            FocusVisualStyle = Theme.Style("CapsuleFocus");
            Cursor = Cursors.Hand;
            Height = isLarge ? 34 : 26;
            HorizontalAlignment = HorizontalAlignment.Left;
            VerticalAlignment = VerticalAlignment.Bottom;
            sign = Ui.Icon("", isLarge ? 15 : 13);
            title = Ui.Text("", isLarge ? 14 : 13.5, FontWeights.Bold);
            Typography.SetNumeralAlignment(title, FontNumeralAlignment.Tabular);
            Plate = Theme.Paint(new Border { CornerRadius = new CornerRadius(Height / 2), BorderThickness = new Thickness(1) }, Border.BorderBrushProperty, Theme.Rim);
            Layers.Children.Add(Plate);
            Layers.Children.Add(Ui.Margin(Ui.Row(isLarge ? 8 : 6, Ui.Middle(sign), Ui.Middle(title)), isLarge ? 14 : 10, 0, isLarge ? 16 : 12, 1));
            Content = Layers;
            MouseEnter += delegate { Theme.Paint(Plate, Border.BackgroundProperty, Theme.FillOver); };
            MouseLeave += delegate { Theme.Paint(Plate, Border.BackgroundProperty, Theme.Card); };
            Theme.Paint(Plate, Border.BackgroundProperty, Theme.Card);
        }

        /// <param name="color">Of the sign</param>
        protected void Write(string glyph, Brush color, string words)
        {
            sign.Text = glyph;
            Theme.Paint(sign, TextBlock.ForegroundProperty, color);
            title.Text = words;
        }
    }

    /// <summary>On the picture of a recording: opens its best moments.</summary>
    sealed class MomentsButton : PlateButton
    {
        public MomentsButton(bool isLarge) : base(isLarge)
        {
            string words = Text.Get("En İyi Anlar");
            Write(HighlightsWindow.Star, Theme.Text, words);
            AutomationProperties.SetName(this, words);
            Ui.Explain(this, Text.Get("Kaydın öne çıkan yerlerini bulur; beğendiğini tek tıkla klip yaparsın"));
        }
    }

    /// <summary>For those who listen to the screen: a recording or a picture is an item that can be opened.</summary>
    sealed class CardPeer : FrameworkElementAutomationPeer, IInvokeProvider
    {
        readonly Func<string> name;
        readonly Action open;

        public CardPeer(FrameworkElement card, Func<string> name, Action open) : base(card)
        {
            this.name = name;
            this.open = open;
        }

        protected override AutomationControlType GetAutomationControlTypeCore() { return AutomationControlType.ListItem; }
        protected override string GetNameCore() { return name(); }
        protected override bool IsControlElementCore() { return true; }
        public override object GetPattern(PatternInterface pattern) { return pattern == PatternInterface.Invoke ? this : base.GetPattern(pattern); }

        public void Invoke()
        {
            Owner.Dispatcher.BeginInvoke(open);
        }
    }

    /// <summary>There is no recording yet: a large viewfinder with the button that makes the first one.</summary>
    sealed class EmptyLibrary : Grid
    {
        public EmptyLibrary(Action record, Action open)
        {
            StartButton start = new StartButton { Title = Text.Get("İlk Kaydını Başlat"), Width = 240, Height = 240 };
            start.Click += delegate { record(); };
            Grid stage = new Grid { Width = 640, Height = 428 };
            stage.Resources.MergedDictionaries.Add(Theme.Glass);
            stage.Children.Add(Theme.Paint(new Border { CornerRadius = new CornerRadius(26) }, Border.BackgroundProperty, Theme.Ground));
            stage.Children.Add(new Marking(24, 12, 70) { Margin = new Thickness(16), Color = Theme.Record });
            stage.Children.Add(Ui.Centered(start));

            TextBlock title = Ui.Text(Text.Get("Henüz kayıt yok"), 26, FontWeights.ExtraBold), text = Ui.Note("", 15);
            title.HorizontalAlignment = HorizontalAlignment.Center;
            text.TextAlignment = TextAlignment.Center;
            string hint = Text.Get("Kaydettiklerin burada durur.") + (HotKeys.IsAvailable ? " " + Text.Format("Kayıt için istediğin an %@ tuşlarına bas.", HotKeys.RecordName) : "");
            Ui.Emphasize(text, hint, HotKeys.RecordName);
            Button film = Ui.Button(Text.Get("Video Aç…"), open, "Button", Glyph.Film);
            film.Height = 44;
            film.FontSize = 15;
            film.Padding = new Thickness(22, 0, 24, 0);
            film.HorizontalAlignment = HorizontalAlignment.Center;
            Look.SetRadius(film, new CornerRadius(22));
            Ui.Explain(film, Text.Get("Hazır bir videoyu buraya sürükleyip de bırakabilirsin (Ctrl+O)"));

            Margin = new Thickness(24, 8, 24, 24);
            VerticalAlignment = VerticalAlignment.Center;
            RowDefinitions.Add(new RowDefinition());
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            // In a small window the viewfinder is smaller.
            Children.Add(new Viewbox { StretchDirection = StretchDirection.DownOnly, Child = stage });
            Stack words = Ui.Margin(Ui.Column(18, Ui.Column(2, title, text), film), 0, 20, 0, 0);
            SetRow(words, 1);
            Children.Add(words);
        }
    }

    /// <summary>While a video is dragged over the library: it can be let go here.</summary>
    sealed class DropTarget : Grid
    {
        public DropTarget()
        {
            IsHitTestVisible = false;
            Margin = new Thickness(24, 8, 24, 24);
            Children.Add(Theme.Paint(new Border { CornerRadius = new CornerRadius(28) }, Border.BackgroundProperty, Theme.Card));
            Children.Add(new Marking(24, 8, 74) { Color = Theme.Accent });
            TextBlock title = Ui.Text(Text.Get("Videoyu buraya bırak"), 26, FontWeights.ExtraBold), text = Ui.Text(Text.Get("Kadraj kütüphaneye bir kopyasını alır; dosyan olduğu gibi kalır."), 15, null, Theme.Text2);
            title.HorizontalAlignment = text.HorizontalAlignment = HorizontalAlignment.Center;
            Children.Add(Ui.Centered(Ui.Column(16, Ui.Icon(Glyph.Film, 44), Ui.Column(3, title, text))));
            Ui.Show(this, false);
        }
    }
}
