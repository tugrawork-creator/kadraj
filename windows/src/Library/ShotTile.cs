using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kadraj.App;
using Kadraj.Design;

namespace Kadraj.Library
{
    /// <summary>On a screenshot: puts it on the clipboard, and says so afterwards.</summary>
    sealed class CopyPlate : PlateButton
    {
        public CopyPlate() : base(true)
        {
            IsDone = false;
        }

        public bool IsDone
        {
            set
            {
                string words = value ? Text.Get("Panoda") : Text.Get("Kopyala");
                Write(value ? Glyph.Check : Glyph.Copy, value ? Theme.Good : Theme.Text, words);
                AutomationProperties.SetName(this, words);
                Ui.Explain(this, value ? Text.Get("Ctrl+V ile yapıştır") : null);
            }
        }
    }

    /// <summary>One screenshot in its own proportions, below it what it is of and when it was taken.</summary>
    sealed class ShotTile : Grid
    {
        /// <summary>The height of what is written below the picture.</summary>
        public const double Words = 58;
        const double Radius = 16, Narrowest = 172;
        /// <summary>What is wider in relation to its height, a strip of a window for example, would make its whole row low.</summary>
        const double Widest = 3.2;
        /// <summary>What is small is not blown up, but a little more than its own size does no harm and saves it an edge.</summary>
        const double Largest = 1.3;

        public readonly ShotFile File;
        readonly Border picture, over;
        readonly TextBlock bare = Ui.Icon(Glyph.Picture, 30, Theme.Text3), name, date;
        readonly CopyPlate copy = new CopyPlate { Margin = new Thickness(11) };
        readonly Marking corners;
        bool isSelected, isOver, isNewest, isCopied, wasLoaded;
        int side;

        /// <summary>Frozen; null until it is there, or if it cannot be opened.</summary>
        public BitmapSource Picture { get; private set; }
        public event Action Opened;
        /// <summary>The button with the three dots was pressed.</summary>
        public event Action<FrameworkElement> Asked;
        /// <summary>It is wanted on the clipboard.</summary>
        public event Action Wanted;
        public event Action PictureChanged;

        public ShotTile(ShotFile file)
        {
            File = file;
            RowDefinitions.Add(new RowDefinition());
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(Words) });
            Focusable = true;
            FocusVisualStyle = null;
            Cursor = Cursors.Hand;

            // Where pictures are looked at it is always dark.
            Grid top = new Grid();
            top.Resources.MergedDictionaries.Add(Theme.Glass);
            Border ground = Theme.Paint(new Border { CornerRadius = new CornerRadius(Radius, Radius, 0, 0) }, Border.BackgroundProperty, Theme.Ground);
            picture = new Border();
            Button open = Ui.Button(Text.Get("Düzenle"), delegate { if (Opened != null) Opened(); }, "AccentButton", Glyph.Edit);
            Button more = Ui.IconButton(Glyph.More, Text.Get("Görüntünün seçenekleri"), null, "RoundButton", 15);
            more.Click += delegate { if (Asked != null) Asked(more); };
            copy.Click += delegate { if (Wanted != null) Wanted(); };
            // All of this can be done with the keyboard as well, on the card itself.
            open.Focusable = more.Focusable = copy.Focusable = false;
            more.Width = more.Height = 32;
            more.Margin = new Thickness(8);
            more.HorizontalAlignment = HorizontalAlignment.Right;
            more.VerticalAlignment = VerticalAlignment.Top;
            Grid buttons = new Grid();
            buttons.Children.Add(Ui.Centered(open));
            buttons.Children.Add(more);
            over = new Border { CornerRadius = ground.CornerRadius, Background = Theme.Brush(0x66000000), Child = buttons };
            Ui.Show(over, false);
            copy.Visibility = Visibility.Hidden;
            foreach (UIElement e in new UIElement[] { ground, bare, picture, over, copy }) top.Children.Add(e);
            Children.Add(top);

            name = Ui.Text(file.Title, 14.5, FontWeights.Bold);
            name.ToolTip = System.IO.Path.GetFileName(file.Path);
            date = Ui.Text("", 13, null, Theme.Text2);
            date.ToolTip = Format.Date(file.Time) + (file.Width > 0 ? " · " + file.Width + " × " + file.Height : "");
            Border body = Theme.Paint(new Border { CornerRadius = new CornerRadius(0, 0, Radius, Radius), Child = Ui.Margin(Ui.Column(0, name, date), 13, 8, 13, 0) }, Border.BackgroundProperty, Theme.Card);
            SetRow(body, 1);
            Children.Add(body);
            Border rim = Theme.Paint(new Border { CornerRadius = new CornerRadius(Radius), BorderThickness = new Thickness(1), IsHitTestVisible = false }, Border.BorderBrushProperty, Theme.Rim);
            corners = new Marking(Radius + 5.5, 3, Radius + 10) { Margin = new Thickness(-7) };
            foreach (UIElement e in new UIElement[] { rim, corners })
            {
                SetRowSpan(e, 2);
                Children.Add(e);
            }
            MouseEnter += delegate
            {
                isOver = true;
                Ui.Show(over, true);
                Motion.From(over, OpacityProperty, 0, 0.14);
                ShowCopy();
            };
            MouseLeave += delegate
            {
                isOver = false;
                Ui.Show(over, false);
                ShowCopy();
            };
            DragOut.From(this, delegate { return File.Path; });
            Tell();
        }

        /// <summary>"Today" becomes "yesterday" while the page is open.</summary>
        public void Tell()
        {
            date.Text = Format.When(File.Time);
            AutomationProperties.SetHelpText(this, date.Text);
        }

        /// <summary>How wide it wants to be in a row whose pictures have this height.</summary>
        /// <param name="most">The whole row</param>
        public double WidthAt(double height, double most)
        {
            double own = File.Width > 0 ? Math.Min(height * File.Width / File.Height, File.Width * Largest) : height * 16 / 9;
            return Math.Min(most, Math.Max(Narrowest, Math.Min(own, height * Widest)));
        }

        /// <summary>The newest ones are large, and what is mostly done with them stands on them.</summary>
        public bool IsNewest
        {
            set
            {
                if (isNewest == value) return;
                isNewest = value;
                ShowCopy();
            }
        }

        /// <summary>It is on the clipboard now, and the button says so.</summary>
        public bool IsCopied
        {
            set
            {
                isCopied = value;
                copy.IsDone = value;
                ShowCopy();
            }
        }

        /// <summary>Hidden, not gone: this happens in the middle of a layout, too.</summary>
        void ShowCopy()
        {
            copy.Visibility = isNewest || isOver || isCopied ? Visibility.Visible : Visibility.Hidden;
        }

        // ------------------------------------------------------------------ The picture

        /// <summary>Only what is near the part that is seen has its picture in memory.</summary>
        /// <param name="away">How far it is from there, in heights of that part</param>
        public void Watch(double away)
        {
            if (away < 1) Load(isNewest ? 1120 : 720);
            else if (away > 3 && wasLoaded)
            {
                wasLoaded = false;
                side = 0;
                if (Picture != null) Put(null);
            }
        }

        async void Load(int wanted)
        {
            if (wasLoaded && side >= wanted) return;
            wasLoaded = true;
            side = wanted;
            BitmapSource b = await Task.Run(delegate { return ShotShelf.Small(File.Path, wanted); });
            if (wasLoaded && side == wanted && b != null) Put(b);
        }

        void Put(BitmapSource b)
        {
            Picture = b;
            Ui.Show(bare, b == null);
            if (b == null) picture.Background = null;
            else
            {
                ImageBrush brush = new ImageBrush(b) { Stretch = Stretch.Uniform };
                RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality);
                picture.Background = brush;
                picture.MaxWidth = File.Width > 0 ? File.Width * Largest : double.PositiveInfinity;
                picture.MaxHeight = File.Height > 0 ? File.Height * Largest : double.PositiveInfinity;
                Round();
            }
            if (PictureChanged != null) PictureChanged();
        }

        /// <summary>Round corners only where the picture reaches into those of the card.</summary>
        void Round()
        {
            double w = picture.ActualWidth, h = picture.ActualHeight;
            Grid top = (Grid)picture.Parent;
            bool fills = File.Width > 0 && Math.Abs(top.ActualWidth - w) < 1 && Math.Abs(top.ActualHeight - h) < 1 && Math.Abs(w / Math.Max(1, h) - File.Width / (double)File.Height) < 0.02;
            picture.CornerRadius = fills ? new CornerRadius(Radius, Radius, 0, 0) : new CornerRadius(0);
        }

        protected override void OnRenderSizeChanged(SizeChangedInfo info)
        {
            base.OnRenderSizeChanged(info);
            if (Picture != null) Round();
        }

        // ------------------------------------------------------------------ Chosen

        public bool IsSelected
        {
            get { return isSelected; }
            set
            {
                isSelected = value;
                corners.Color = value ? Theme.Accent : null;
            }
        }

        protected override AutomationPeer OnCreateAutomationPeer()
        {
            return new CardPeer(this, delegate { return name.Text; }, delegate { if (Opened != null) Opened(); });
        }
    }

    /// <summary>
    /// Screenshots in rows that are as wide as the window, each in its own proportions. The first row has the newest ones and is
    /// higher than the others; what is left of it is the place of the next one.
    /// </summary>
    sealed class ShotRows : Panel
    {
        const double Gap = 16;

        readonly NextPlace next;
        List<ShotTile> tiles = new List<ShotTile>();
        Rect[] places = new Rect[0];
        Rect rest;
        double laid = -1, height;
        bool isWhole;

        /// <summary>Everything has its place now.</summary>
        public event Action Placed;

        public ShotRows(NextPlace next)
        {
            this.next = next;
        }

        /// <param name="isWhole">Nothing is looked for: then the newest ones are larger.</param>
        public void Show(List<ShotTile> wanted, bool isWhole)
        {
            bool isSame = this.isWhole == isWhole && wanted.Count == tiles.Count;
            for (int i = 0; isSame && i < wanted.Count; i++) isSame = tiles[i] == wanted[i];
            if (isSame) return;
            tiles = wanted;
            this.isWhole = isWhole;
            List<UIElement> all = new List<UIElement>(tiles);
            all.Add(next);
            Ui.SetChildren(this, all);
            laid = -1;
            InvalidateMeasure();
        }

        /// <summary>Counted from 0; -1: it is not here</summary>
        public int IndexOf(ShotTile tile)
        {
            return tiles.IndexOf(tile);
        }

        public ShotTile First { get { return tiles.Count > 0 && isWhole ? tiles[0] : null; } }
        /// <summary>Where the picture of the first one is.</summary>
        public Rect FirstPlace { get { return places.Length == 0 ? new Rect() : new Rect(places[0].X, places[0].Y, places[0].Width, Math.Max(1, places[0].Height - ShotTile.Words)); } }

        /// <summary>The pictures of those that are seen, or nearly, are loaded; those of others let go.</summary>
        /// <param name="from">How far down the visible part begins</param>
        public void Watch(double from, double high)
        {
            for (int i = 0; i < tiles.Count && i < places.Length; i++)
                tiles[i].Watch(Math.Max(0, Math.Max(from - places[i].Bottom, places[i].Top - from - high)) / high);
        }

        // ------------------------------------------------------------------ Rows

        /// <summary>The width of the tiles from one to before another in a row of this height, with what is between them.</summary>
        double WidthOf(int from, int to, double high, double all)
        {
            double sum = Gap * (to - from - 1);
            for (int i = from; i < to; i++) sum += tiles[i].WidthAt(high, all);
            return sum;
        }

        /// <summary>The height with which they fill the row. Some don't grow or shrink with it, so it has to be looked for.</summary>
        double HeightOf(int from, int to, double least, double most, double all)
        {
            for (int i = 0; i < 24; i++)
            {
                double middle = (least + most) / 2;
                if (WidthOf(from, to, middle, all) > all) most = middle;
                else least = middle;
            }
            return least;
        }

        void Lay(double all)
        {
            if (all == laid) return;
            laid = all;
            places = new Rect[tiles.Count];
            rest = new Rect();
            // On large displays the pictures are larger, too.
            double usual = 172 + Math.Max(0, all - 1032) * 0.07, y = 0;
            for (int i = 0; i < tiles.Count; )
            {
                bool isFirst = i == 0 && isWhole;
                double wanted = isFirst ? Math.Round(usual * 1.62) : usual, low = wanted * 0.55, high = wanted * 1.6;
                int from = i;
                while (i < tiles.Count && (i == from || WidthOf(from, i, wanted, all) < all)) i++;
                double shown = wanted;
                if (WidthOf(from, i, wanted, all) >= all)
                {
                    // One too many: with it they are lower than wanted, without it higher. Whatever is nearer.
                    shown = HeightOf(from, i, low, high, all);
                    double without = i - from > 1 ? HeightOf(from, i - 1, low, high, all) : double.PositiveInfinity;
                    if (WidthOf(from, i, shown, all) > all + 1 || wanted / shown > without / wanted && WidthOf(from, i - 1, without, all) > all * 0.97)
                    {
                        i--;
                        shown = without;
                    }
                }
                else
                {
                    // The last row. What is nearly full is filled; the first one leaves its rest to the next screenshot.
                    double left = all - WidthOf(from, i, wanted, all) - Gap;
                    if (isFirst && left >= 200)
                    {
                        // As wide as the picture of a display, not all of a wide window: then the hole would be what one sees first.
                        double display = Math.Round(wanted * 16 / 9);
                        rest = new Rect(all - left, y, left < display * 1.3 ? left : display, Math.Round(wanted) + ShotTile.Words);
                    }
                    else if (left < all * 0.2) shown = HeightOf(from, i, low, high, all);
                }
                shown = Math.Round(shown);
                double x = 0, over = WidthOf(from, i, shown, all) - all;
                for (int k = from; k < i; k++)
                {
                    double wide = tiles[k].WidthAt(shown, all);
                    // Rounding must not make the edge on the right uneven.
                    if (k == i - 1 && Math.Abs(over) < 6) wide = all - x;
                    places[k] = new Rect(x, y, Math.Max(1, wide), shown + ShotTile.Words);
                    tiles[k].IsNewest = isFirst;
                    x += wide + Gap;
                }
                y += shown + ShotTile.Words + Gap;
            }
            height = Math.Max(0, y - Gap);
        }

        protected override Size MeasureOverride(Size available)
        {
            double all = double.IsInfinity(available.Width) ? 1032 : Math.Max(1, available.Width);
            Lay(all);
            for (int i = 0; i < tiles.Count; i++) tiles[i].Measure(places[i].Size);
            // Not "collapsed": that would ask for another layout.
            next.Visibility = rest.Width > 0 ? Visibility.Visible : Visibility.Hidden;
            next.Measure(rest.Size);
            return new Size(all, height);
        }

        protected override Size ArrangeOverride(Size final)
        {
            Lay(Math.Max(1, final.Width));
            for (int i = 0; i < tiles.Count; i++) tiles[i].Arrange(places[i]);
            next.Arrange(rest);
            if (Placed != null) Placed();
            return final;
        }
    }
}
