using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Rendering;

namespace Kadraj.Editor
{
    /// <summary>The panel below the preview: tools, ruler and tracks with their names, and how much of them is seen.</summary>
    sealed class Timeline : Grid
    {
        const double NamesWidth = 100, Side = 8, Between = 2, Divider = 17, SliderWidth = 96, SmallSlider = 64, ButtonWidth = 32, WordGap = 4;
        /// <summary>Points per second</summary>
        const double SmallestScale = 20, LargestScale = 400;

        readonly EditorModel model;
        readonly Tracks tracks;
        readonly Playhead playhead;
        readonly ScrollBar scroll = new ScrollBar
        {
            Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(NamesWidth + Tracks.Leading, 0, Tracks.Trailing, 0)
        };
        readonly ValueSlider scale = new ValueSlider(0, 1, 0.001) { Width = SliderWidth, VerticalAlignment = VerticalAlignment.Center };
        readonly ToolButton split, delete, zoom, auto, mask, layout;
        readonly TextBlock scaleWord;
        readonly FrameworkElement[] names;
        readonly Savings savings = new Savings();
        readonly RowDefinition toolRow = new RowDefinition(), trackRow = new RowDefinition(), scrollRow = new RowDefinition();
        double room = double.PositiveInfinity;
        bool isFitted = true, isUpdating;
        int clips;

        public Timeline(EditorModel model, Thumbnails thumbnails)
        {
            this.model = model;
            tracks = new Tracks(model, thumbnails);
            playhead = new Playhead(tracks, NamesWidth) { Margin = new Thickness(0, 0, 0, -4) };
            clips = model.Project.Clips.Count;
            foreach (RowDefinition row in new[] { toolRow, trackRow, scrollRow }) RowDefinitions.Add(row);
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(NamesWidth) });
            ColumnDefinitions.Add(new ColumnDefinition());

            split = Tool(Text.Get("Böl"), null, Glyph.Cut, null, Text.Get("Klibi oynatma başlığından ikiye böl (S)"), model.Split);
            delete = Tool(Text.Get("Sil"), null, Glyph.Delete, null, Text.Get("Seçili klibi, zoomu, görünümü ya da maskeyi sil (Delete)"), model.DeleteSelection);
            zoom = Tool(Text.Get("Zoom Ekle"), Titles.Of(PartKind.Zoom), Glyph.ZoomIn, Theme.Zoom,
                Text.Get("Oynatma başlığına 2 saniyelik zoom ekle (Z)"), delegate { model.AddZoom(model.Time); });
            auto = Tool(Text.Get("Otomatik Zoom"), Text.Get("Otomatik"), Glyph.Lightning, Theme.Zoom,
                Text.Get("Otomatik zoom: tıklamalardan yeniden oluştur veya tüm zoomları kaldır"), OpenAutoMenu, true);
            layout = Tool(Text.Get("Görünüm Ekle"), Titles.Of(PartKind.Layout), Glyph.Layout, Theme.Layout,
                Text.Get("Bu bölümde ekranı ve kamerayı başka türlü yerleştir (L)"), delegate { model.AddLayout(model.Time); });
            mask = Tool(Text.Get("Maske Ekle"), Titles.Of(PartKind.Mask), Glyph.Hide, Theme.Mask,
                Text.Get("Görüntünün bir bölümünü bulanıklaştır (M)"), delegate { model.AddMask(model.Time); });
            // Where nobody knows of a pointer, nobody knows of a click.
            Ui.Show(auto, model.Project.Screen.HasPointer);

            // How long a second is here. Without the word people took it for the zoom of the video.
            scaleWord = Ui.Text(Text.Get("Ölçek"), 13, FontWeights.Bold, Theme.Text2);
            scaleWord.Margin = new Thickness(0, 0, WordGap, 0);
            Ui.Tip(scale, Text.Get("Zaman çizelgesinin ölçeği; videonun zoomu değil"));
            FrameworkElement line = Ui.Margin(Ui.VerticalLine(22), 8, 0, 8, 0);
            Stack tools = Ui.Row(Between, split, delete, line, zoom, auto, layout, mask, Ui.Spacer(),
                Ui.Row(0, scaleWord, ScaleButton(Glyph.Minus, Text.Get("Daha uzun bir bölüm görünsün (Ctrl ve fare tekerleği)"), 1 / 1.5), scale,
                    ScaleButton(Glyph.Add, Text.Get("Daha çok ayrıntı görünsün (Ctrl ve fare tekerleği)"), 1.5)));
            tools.Margin = new Thickness(Side, 0, Side + 2, 0);
            SetColumnSpan(tools, 2);
            Children.Add(tools);

            // The signs say most, so words go first where one of them is enough, and the scale can be smaller.
            savings.Add(() => SliderWidth - SmallSlider, delegate(bool isGiven) { scale.Width = isGiven ? SmallSlider : SliderWidth; });
            Give(ToolButton.Whole, ToolButton.Brief, zoom, auto, layout, mask);
            Give(ToolButton.Whole, ToolButton.Bare, split, delete);
            // The word goes much later than the slider: without it nobody knows what the two buttons beside it are for.
            savings.Add(() => SmallSlider, delegate(bool isGiven) { Ui.Show(scale, !isGiven); });
            Give(ToolButton.Brief, ToolButton.Bare, auto);
            savings.Add(() => Divider + Between, delegate(bool isGiven) { Ui.Show(line, !isGiven); });
            savings.Add(() => WidthOfWord, delegate(bool isGiven) { Ui.Show(scaleWord, !isGiven); });
            Give(ToolButton.Brief, ToolButton.Bare, zoom, layout, mask);

            Canvas gutter = new Canvas();
            names = new[] { NameOf(PartKind.Clip, Glyph.Film), NameOf(PartKind.Zoom, Glyph.Zoom), NameOf(PartKind.Layout, Glyph.Layout), NameOf(PartKind.Mask, Glyph.Hide) };
            foreach (FrameworkElement name in names) gutter.Children.Add(name);
            SetRow(gutter, 1);
            Children.Add(gutter);

            SetRow(tracks, 1);
            SetColumn(tracks, 1);
            Children.Add(tracks);
            SetRow(playhead, 1);
            SetColumnSpan(playhead, 2);
            Children.Add(playhead);
            SetRow(scroll, 2);
            SetColumnSpan(scroll, 2);
            Children.Add(scroll);

            scale.Changed += delegate(double v) { SetScale(Smallest * Math.Pow(Largest / Smallest, v), model.Time, tracks.ActualWidth / 2); };
            scroll.Scroll += delegate(object sender, ScrollEventArgs e)
            {
                tracks.Offset = e.NewValue;
                UpdateView();
            };
            tracks.Scrolled += UpdateView;
            tracks.SizeChanged += delegate
            {
                if (isFitted) Fit();
                else Keep();
            };
            SizeChanged += delegate(object sender, SizeChangedEventArgs e) { if (e.WidthChanged) savings.Make(FullWidth - ActualWidth); };
            model.Changed += Update;
            model.StateChanged += Update;
            model.Moved += Follow;
            Update();
        }

        static ToolButton Tool(string title, string brief, string glyph, Brush color, string tip, Action action, bool opensMenu = false)
        {
            ToolButton b = new ToolButton(title, glyph, action, color, opensMenu);
            b.SetTitle(title, brief);
            return Ui.Explain(b, tip);
        }

        Button ScaleButton(string glyph, string tip, double factor)
        {
            Button b = Ui.IconButton(glyph, tip, delegate { SetScale(tracks.Scale * factor, model.Time, tracks.ActualWidth / 2); }, "IconButton", 14);
            b.Width = b.Height = ButtonWidth;
            return Ui.Middle(b);
        }

        /// <summary>A track and its name.</summary>
        static FrameworkElement NameOf(PartKind kind, string glyph)
        {
            Stack row = Ui.Row(7, Ui.Icon(glyph, 16, Theme.Text2), Ui.Text(Titles.Of(kind), 13, FontWeights.Bold, Theme.Text2));
            row.Height = 20;
            row.Tag = kind;
            Canvas.SetLeft(row, 12);
            return row;
        }

        public Tracks Tracks { get { return tracks; } }

        // ------------------------------------------------------------------ Room

        /// <summary>As high as it may be. Where the usual heights need more, everything here is a little flatter.</summary>
        public double Room
        {
            get { return room; }
            set
            {
                if (room == value) return;
                room = value;
                Update();
            }
        }

        double WidthOfWord { get { return WordGap + ToolButton.WidthOf(scaleWord.Text, scaleWord.FontSize); } }

        /// <summary>So much the tools would need with all their words.</summary>
        double FullWidth
        {
            get
            {
                double sum = 2 * Side + 2 + Divider + WidthOfWord + 2 * ButtonWidth + SliderWidth + 2 * Between;
                foreach (ToolButton t in new[] { split, delete, zoom, auto, layout, mask }) if (t.Visibility == Visibility.Visible) sum += t.WidthWith(ToolButton.Whole) + Between;
                return sum + 12;
            }
        }

        /// <summary>These lose words together: one that keeps them beside others that do not would look like a mistake.</summary>
        void Give(int from, int to, params ToolButton[] tools)
        {
            savings.Add(delegate
            {
                double sum = 0;
                foreach (ToolButton t in tools) if (t.Visibility == Visibility.Visible) sum += t.WidthWith(from) - t.WidthWith(to);
                return sum;
            }, delegate(bool isGiven)
            {
                foreach (ToolButton t in tools)
                    if (isGiven) t.Words = to;
                    else if (from == ToolButton.Whole) t.Words = from;
            });
        }

        // ------------------------------------------------------------------ What can be done

        void Update()
        {
            double above = 50, below = 17;
            tracks.IsLow = above + tracks.UsualHeight + below > room;
            if (tracks.IsLow)
            {
                above = 44;
                below = 11;
            }
            bool isComplete = !model.IsCropping;
            split.IsEnabled = model.CanSplit && isComplete;
            delete.IsEnabled = isComplete && model.CanDelete;
            auto.IsEnabled = zoom.IsEnabled = mask.IsEnabled = layout.IsEnabled = isComplete;
            // Without a camera there is nothing to arrange. A character can take its place at any time.
            bool arranges = model.Project.HasCameraVideo;
            if (arranges != (layout.Visibility == Visibility.Visible))
            {
                Ui.Show(layout, arranges);
                if (ActualWidth > 0) savings.Make(FullWidth - ActualWidth);
            }
            foreach (FrameworkElement name in names)
            {
                PartKind kind = (PartKind)name.Tag;
                Ui.Show(name, tracks.Has(kind));
                Canvas.SetTop(name, tracks.MiddleOf(kind) - name.Height / 2);
            }
            toolRow.Height = new GridLength(above);
            trackRow.Height = new GridLength(tracks.FullHeight);
            scrollRow.Height = new GridLength(below);
            Height = above + tracks.FullHeight + below;
            if (model.Project.Clips.Count != clips && isFitted) Fit();
            else Keep();
            clips = model.Project.Clips.Count;
        }

        void OpenAutoMenu()
        {
            ContextMenu menu = BuildAutoMenu();
            menu.PlacementTarget = auto;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }

        public ContextMenu BuildAutoMenu()
        {
            ContextMenu menu = new ContextMenu();
            menu.Items.Add(Ui.MenuItem(Text.Get("Yeniden Oluştur"), model.RenewAutoZooms, Glyph.Refresh));
            MenuItem none = Ui.MenuItem(Text.Get("Tümünü Kaldır"), model.RemoveAllZooms, Glyph.Delete);
            none.IsEnabled = model.Project.Zooms.Count > 0;
            Look.SetIsDangerous(none, true);
            menu.Items.Add(none);
            return menu;
        }

        // ------------------------------------------------------------------ Scale and place

        double Fitting { get { return Math.Max(1e-4, (tracks.ActualWidth - Tracks.Leading - Tracks.Trailing) / Math.Max(model.Duration, 0.001)); } }
        double Smallest { get { return Math.Min(SmallestScale, Fitting); } }
        double Largest { get { return Math.Max(LargestScale, Fitting); } }

        /// <summary>Everything can be seen.</summary>
        public void Fit()
        {
            if (tracks.ActualWidth < 200) return;
            isFitted = true;
            tracks.Scale = Fitting;
            tracks.Offset = 0;
            UpdateView();
        }

        /// <summary>The view stays where it is, as far as there still is something.</summary>
        void Keep()
        {
            tracks.Offset = tracks.Offset;
            UpdateView();
        }

        /// <param name="time">This moment lies at x afterwards</param>
        public void SetScale(double value, double time, double x)
        {
            value = Maths.Clamp(value, Smallest, Largest);
            isFitted = Math.Abs(value - Fitting) < Fitting * 0.001;
            tracks.Scale = value;
            tracks.Offset = Tracks.Leading + time * value - x;
            UpdateView();
        }

        public void ScrollBy(double points)
        {
            tracks.Offset += points;
            UpdateView();
        }

        /// <summary>Where the slider stands with this scale.</summary>
        double PlaceOf(double value)
        {
            return Math.Log(value / Smallest) / Math.Log(Largest / Smallest);
        }

        void UpdateView()
        {
            if (isUpdating) return;
            isUpdating = true;
            double beyond = tracks.FullWidth - tracks.ActualWidth;
            scroll.Visibility = beyond > 1 ? Visibility.Visible : Visibility.Hidden;
            scroll.Maximum = Math.Max(0, beyond);
            scroll.ViewportSize = scroll.LargeChange = Math.Max(1, tracks.ActualWidth);
            scroll.SmallChange = 40;
            scroll.Value = tracks.Offset;
            scale.Value = PlaceOf(tracks.Scale);
            // A double click shows everything again.
            scale.Standard = PlaceOf(Fitting);
            ShowTime();
            isUpdating = false;
        }

        void ShowTime()
        {
            playhead.Show(tracks.X(model.Time), model.Time, !model.IsPlaying);
        }

        /// <summary>The playhead stays in view.</summary>
        void Follow()
        {
            double x = tracks.X(model.Time), width = tracks.ActualWidth;
            if (!tracks.IsHeld && width > 100 && (x < 0 || x > width - (model.IsPlaying ? Tracks.Trailing - 2 : 0)))
            {
                tracks.Offset += x - width * (model.IsPlaying ? 0.08 : 0.5);
                UpdateView();
            }
            else ShowTime();
            split.IsEnabled = model.CanSplit && !model.IsCropping;
        }

        protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
        {
            e.Handled = true;
            if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
            {
                double x = e.GetPosition(tracks).X;
                SetScale(tracks.Scale * Math.Pow(1.0016, e.Delta), tracks.TimeAt(x), x);
            }
            else ScrollBy(-e.Delta * 0.8);
        }
    }
}
