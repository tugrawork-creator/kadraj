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
    /// <summary>The panel below the preview: tools, ruler and tracks, and how much of them is seen.</summary>
    sealed class Timeline : Grid
    {
        const double ToolbarHeight = 44, HeaderWidth = 34, ScrollHeight = 14;
        /// <summary>Points per second</summary>
        const double SmallestScale = 20, LargestScale = 400;

        readonly EditorModel model;
        readonly Tracks tracks;
        readonly Playhead playhead = new Playhead();
        readonly ScrollBar scroll = new ScrollBar { Orientation = Orientation.Horizontal, Margin = new Thickness(HeaderWidth, 2, 8, 0) };
        readonly ValueSlider scale = new ValueSlider(0, 1, 0.001) { Width = 110, VerticalAlignment = VerticalAlignment.Center };
        readonly Tool split, delete, zoom, auto, mask, layout;
        readonly TextBlock layoutSign, maskSign;
        readonly RowDefinition trackRow = new RowDefinition();
        bool isFitted = true, isUpdating;
        int clips;

        /// <summary>A button of the toolbar; only its sign if there is little room.</summary>
        sealed class Tool : Button
        {
            readonly TextBlock label;

            public Tool(string title, string glyph, string tip, Action action, bool opensMenu = false)
            {
                Style = Theme.Style("PlainButton");
                Height = 30;
                Padding = new Thickness(9, 0, 9, 0);
                label = new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center };
                TextBlock sign = Ui.Icon(glyph, 14);
                sign.ClearValue(TextBlock.ForegroundProperty);
                Content = Ui.Row(7, sign, label, opensMenu ? Ui.Icon(Glyph.ChevronDown, 8, Theme.Text2) : null);
                Ui.Explain(this, tip);
                System.Windows.Automation.AutomationProperties.SetName(this, title);
                Click += delegate { action(); };
            }

            public bool IsCompact { set { Ui.Show(label, !value); } }
        }

        public Timeline(EditorModel model, Thumbnails thumbnails)
        {
            this.model = model;
            tracks = new Tracks(model, thumbnails);
            clips = model.Project.Clips.Count;
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(ToolbarHeight) });
            RowDefinitions.Add(trackRow);
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(ScrollHeight) });
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(HeaderWidth) });
            ColumnDefinitions.Add(new ColumnDefinition());

            split = new Tool(Text.Get("Böl"), Glyph.Cut, Text.Get("Klibi oynatma başlığından ikiye böl (S)"), model.Split);
            delete = new Tool(Text.Get("Sil"), Glyph.Delete, Text.Get("Seçili klibi, zoomu, görünümü ya da maskeyi sil (Delete)"), model.DeleteSelection);
            zoom = new Tool(Text.Get("Zoom Ekle"), Glyph.ZoomIn, Text.Get("Oynatma başlığına 2 saniyelik zoom ekle (Z)"), delegate { model.AddZoom(model.Time); });
            auto = new Tool(Text.Get("Otomatik Zoom"), Glyph.Wand, Text.Get("Otomatik zoom: tıklamalardan yeniden oluştur veya tüm zoomları kaldır"), OpenAutoMenu, true);
            mask = new Tool(Text.Get("Maske Ekle"), Glyph.Hide, Text.Get("Görüntünün bir bölümünü bulanıklaştır (M)"), delegate { model.AddMask(model.Time); });
            layout = new Tool(Text.Get("Görünüm Ekle"), Glyph.Layout, Text.Get("Bu bölümde ekranı ve kamerayı başka türlü yerleştir (L)"), delegate { model.AddLayout(model.Time); });
            // Where nobody knows of a pointer, nobody knows of a click.
            Ui.Show(auto, model.Project.Screen.HasPointer);
            Stack tools = Ui.Row(2, split, delete, Ui.Margin(Ui.VerticalLine(18), 6, 0, 6, 0), zoom, auto, layout, mask, Ui.Spacer(),
                Ui.IconButton(Glyph.ZoomOut, Text.Get("Uzaklaştır"), delegate { ZoomBy(1 / 1.5); }, "IconButton", 13), scale,
                Ui.IconButton(Glyph.ZoomIn, Text.Get("Yakınlaştır"), delegate { ZoomBy(1.5); }, "IconButton", 13));
            tools.Margin = new Thickness(8, 0, 10, 0);
            Ui.Tip(scale, Text.Get("Zaman çizelgesini yakınlaştır / uzaklaştır"));
            SetColumnSpan(tools, 2);
            Children.Add(tools);

            Canvas signs = new Canvas();
            signs.Children.Add(Sign(Glyph.Film, Text.Get("Klipler"), PartKind.Clip));
            signs.Children.Add(Sign(Glyph.Zoom, Text.Get("Zoomlar"), PartKind.Zoom));
            layoutSign = Sign(Glyph.Layout, Text.Get("Görünümler"), PartKind.Layout);
            maskSign = Sign(Glyph.Hide, Text.Get("Maskeler"), PartKind.Mask);
            signs.Children.Add(layoutSign);
            signs.Children.Add(maskSign);
            SetRow(signs, 1);
            Children.Add(signs);

            foreach (UIElement e in new UIElement[] { tracks, playhead })
            {
                SetRow(e, 1);
                SetColumn(e, 1);
                Children.Add(e);
            }
            SetRow(scroll, 2);
            SetColumnSpan(scroll, 2);
            scroll.VerticalAlignment = VerticalAlignment.Top;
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
            SizeChanged += delegate { ShowNames(); };
            model.Changed += Update;
            model.StateChanged += Update;
            model.Moved += Follow;
            Update();
        }

        TextBlock Sign(string glyph, string tip, PartKind kind)
        {
            TextBlock t = Ui.Icon(glyph, 14, Theme.Text3);
            t.Width = HeaderWidth - 4;
            t.TextAlignment = TextAlignment.Center;
            Ui.Tip(t, tip);
            Canvas.SetLeft(t, 4);
            Canvas.SetTop(t, tracks.MiddleOf(kind) - 9);
            return t;
        }

        public Tracks Tracks { get { return tracks; } }

        // ------------------------------------------------------------------ What can be done

        void Update()
        {
            bool isComplete = !model.IsCropping;
            split.IsEnabled = model.CanSplit && isComplete;
            delete.IsEnabled = isComplete && model.CanDelete;
            auto.IsEnabled = zoom.IsEnabled = mask.IsEnabled = layout.IsEnabled = isComplete;
            // Without a camera there is nothing to arrange. A character can take its place at any time.
            Ui.Show(layout, model.Project.HasCameraVideo);
            ShowNames();
            Ui.Show(layoutSign, tracks.Has(PartKind.Layout));
            Ui.Show(maskSign, tracks.Has(PartKind.Mask));
            Canvas.SetTop(maskSign, tracks.MiddleOf(PartKind.Mask) - 9);
            trackRow.Height = new GridLength(tracks.FullHeight);
            Height = ToolbarHeight + tracks.FullHeight + ScrollHeight;
            if (model.Project.Clips.Count != clips && isFitted) Fit();
            else Keep();
            clips = model.Project.Clips.Count;
        }

        void ShowNames()
        {
            bool isNarrow = ActualWidth > 0 && ActualWidth < (model.Project.HasCameraVideo ? 970 : 840);
            foreach (Tool t in new[] { split, delete, zoom, auto, layout, mask }) t.IsCompact = isNarrow;
            scale.Width = isNarrow ? 80 : 110;
        }

        void OpenAutoMenu()
        {
            ContextMenu menu = new ContextMenu { PlacementTarget = auto, Placement = PlacementMode.Bottom };
            menu.Items.Add(Ui.MenuItem(Text.Get("Yeniden Oluştur"), model.RenewAutoZooms, Glyph.Refresh));
            MenuItem none = Ui.MenuItem(Text.Get("Tümünü Kaldır"), model.RemoveAllZooms, Glyph.Delete);
            none.IsEnabled = model.Project.Zooms.Count > 0;
            menu.Items.Add(none);
            menu.IsOpen = true;
        }

        // ------------------------------------------------------------------ Scale and place

        double Fitting { get { return Math.Max(1e-4, (tracks.ActualWidth - Tracks.Leading - Tracks.Trailing) / Math.Max(model.Duration, 0.001)); } }
        double Smallest { get { return Math.Min(SmallestScale, Fitting); } }
        double Largest { get { return Math.Max(LargestScale, Fitting); } }

        /// <summary>Everything can be seen.</summary>
        void Fit()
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
        void SetScale(double value, double time, double x)
        {
            value = Maths.Clamp(value, Smallest, Largest);
            isFitted = Math.Abs(value - Fitting) < Fitting * 0.001;
            tracks.Scale = value;
            tracks.Offset = Tracks.Leading + time * value - x;
            UpdateView();
        }

        void ZoomBy(double factor)
        {
            SetScale(tracks.Scale * factor, model.Time, tracks.ActualWidth / 2);
        }

        public void ScrollBy(double points)
        {
            tracks.Offset += points;
            UpdateView();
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
            scale.Value = Math.Log(tracks.Scale / Smallest) / Math.Log(Largest / Smallest);
            playhead.Position = tracks.X(model.Time);
            isUpdating = false;
        }

        /// <summary>The playhead stays in view.</summary>
        void Follow()
        {
            double x = tracks.X(model.Time), width = tracks.ActualWidth;
            if (!tracks.IsHeld && width > 100 && (x < 0 || x > width - (model.IsPlaying ? 24 : 0)))
            {
                tracks.Offset += x - width * (model.IsPlaying ? 0.08 : 0.5);
                UpdateView();
            }
            else playhead.Position = x;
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
