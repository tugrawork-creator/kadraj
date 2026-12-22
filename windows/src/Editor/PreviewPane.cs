using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Export;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Editor
{
    /// <summary>The picture of the edited video, with what is laid over it, and the buttons for playing below.</summary>
    sealed class PreviewPane : Grid
    {
        const double Corner = 10;

        readonly EditorModel model;
        readonly PreviewPlayer player;
        readonly Stage stage;
        readonly ImageBrush picture = new ImageBrush { Stretch = Stretch.Fill };
        readonly BubbleOverlay bubble;
        readonly FocusOverlay focus;
        readonly MaskOverlay mask;
        readonly CropOverlay crop;
        readonly Border loading, issue, zoomHint, faceHint, cropBar;
        Border playback, canvas, clock;
        readonly TextBlock issueText, zoomText, faceText, cropText, time, total, size;
        readonly Button zoomButton, play;
        readonly ToggleButton filling;
        readonly UIElement transport;
        bool wasCropping;

        public PreviewPane(EditorModel model, PreviewPlayer player)
        {
            this.model = model;
            this.player = player;
            RowDefinitions.Add(new RowDefinition());
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(48) });

            // The picture floats above the backdrop. Its shadow is a thing of its own, so that it is not drawn anew with
            // every picture.
            Border shadow = new Border
            {
                Background = Brushes.Black, CornerRadius = new CornerRadius(Corner), CacheMode = new BitmapCache(), IsHitTestVisible = false,
                Effect = new DropShadowEffect { BlurRadius = 46, ShadowDepth = 14, Direction = 270, Opacity = 0.55, Color = Colors.Black }
            };
            Rectangle screen = new Rectangle { RadiusX = Corner, RadiusY = Corner, Fill = picture };
            RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.Linear);
            bubble = new BubbleOverlay(model);
            focus = new FocusOverlay(model);
            mask = new MaskOverlay(model);
            crop = new CropOverlay(model);
            stage = new Stage(this);
            foreach (UIElement e in new UIElement[] { shadow, screen, bubble, focus, mask, crop }) stage.Children.Add(e);
            Children.Add(stage);

            loading = Pill(Ui.Column(12, new Spinner(26), Ui.Text(Text.Get("Önizleme hazırlanıyor…"), 13, null, Theme.Text2)), 14, new Thickness(24, 20, 24, 18));
            Children.Add(Ui.Centered(loading));
            issueText = Ui.Text("", 12.5, null, Theme.Warning);
            issue = Pill(Ui.Row(8, Ui.Icon(Glyph.Warning, 14, Theme.Warning), issueText), 16, new Thickness(12, 7, 14, 7));
            issue.VerticalAlignment = VerticalAlignment.Bottom;
            issue.Margin = new Thickness(40, 0, 40, 34);
            issue.IsHitTestVisible = false;
            Children.Add(issue);

            zoomText = Ui.Text("", 12.5, FontWeights.SemiBold);
            zoomText.IsHitTestVisible = false;
            zoomButton = Ui.Button("", ToggleFocus, "PlainButton");
            zoomButton.Foreground = Theme.Brush(0xFF7DB4FF);
            zoomButton.FontWeight = FontWeights.SemiBold;
            zoomHint = Pill(Ui.Row(6, zoomText, zoomButton), 17, new Thickness(14, 3, 6, 3));
            zoomHint.VerticalAlignment = VerticalAlignment.Top;
            zoomHint.Margin = new Thickness(0, 24, 0, 0);
            Children.Add(zoomHint);

            faceText = Ui.Text("", 12.5, FontWeights.SemiBold);
            faceHint = Pill(faceText, 17, new Thickness(14, 8, 14, 8));
            faceHint.VerticalAlignment = VerticalAlignment.Top;
            faceHint.Margin = new Thickness(0, 24, 0, 0);
            faceHint.IsHitTestVisible = false;
            Children.Add(faceHint);

            cropText = Ui.Text("", 12.5, FontWeights.SemiBold);
            cropText.MinWidth = 84;
            filling = new SwitchButton { Style = Theme.Style("Chip"), Content = new TextBlock { Text = Text.Get("Boşluksuz") }, Margin = new Thickness(0, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(filling, Text.Get("Boşluksuz"));
            filling.ToolTip = Text.Get("Çerçeve, görüntünün videodaki yerinin biçiminde kalır; yanında boşluk olmaz");
            filling.Click += delegate { KeepShape(filling.IsChecked == true, crop.Area); };
            // In the place of the buttons for playing: on the picture it would cover the edge of a frame.
            cropBar = Pill(Ui.Row(6, Ui.Icon(Glyph.Crop, 14), Ui.Margin(cropText, 2, 0, 8, 0), filling,
                Ui.Button(Text.Get("Sıfırla"), ResetFrame), Ui.Button(Text.Get("Tamam"), ApplyCrop, "AccentButton"),
                Ui.Button(Text.Get("Vazgeç"), CancelCrop)), 20, new Thickness(14, 5, 5, 5));
            cropBar.VerticalAlignment = VerticalAlignment.Center;
            crop.Changed += delegate
            {
                cropText.Text = Pixels(crop.Area);
                UpdateFace();
            };

            time = Ui.Text("", 12.5, FontWeights.SemiBold);
            total = Ui.Text("", 12.5, null, Theme.Text2);
            size = Ui.Text("", 11.5, FontWeights.SemiBold, Theme.Text2);
            play = Ui.IconButton(Glyph.Play, "", model.TogglePlay, "AccentButton", 15);
            play.Width = play.Height = 36;
            play.Padding = new Thickness(0);
            Look.SetRadius(play, new CornerRadius(18));
            transport = Transport();
            SetRow(transport, 1);
            Children.Add(transport);
            // In the middle, but in a narrow window it moves aside for the time.
            Grid below = new Grid { Margin = new Thickness(6, 0, 6, 0) };
            ColumnDefinition beside = new ColumnDefinition();
            below.ColumnDefinitions.Add(beside);
            below.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            below.ColumnDefinitions.Add(new ColumnDefinition());
            clock.SizeChanged += delegate { beside.MinWidth = clock.ActualWidth + 8; };
            Grid.SetColumn(cropBar, 1);
            below.Children.Add(cropBar);
            SetRow(below, 1);
            Children.Add(below);

            model.Changed += Update;
            model.StateChanged += Update;
            model.Moved += UpdateTime;
            player.Changed += Update;
            Update();
        }

        static Border Pill(UIElement content, double radius, Thickness padding)
        {
            return new Border
            {
                Background = Theme.Brush(0xE61B1B26), BorderBrush = Theme.Rim, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(radius), Padding = padding,
                HorizontalAlignment = HorizontalAlignment.Center, Child = content
            };
        }

        static Border Capsule(UIElement content, double height, double side)
        {
            Border b = Ui.Glass(content, height / 2, 0);
            b.Height = height;
            b.Padding = new Thickness(side, 0, side, 0);
            b.VerticalAlignment = VerticalAlignment.Center;
            return b;
        }

        UIElement Transport()
        {
            Grid g = new Grid { Margin = new Thickness(6, 0, 6, 2) };
            clock = Capsule(Ui.Row(5, time, Ui.Text("/", 12.5, null, Theme.Text3), total), 30, 13);
            clock.HorizontalAlignment = HorizontalAlignment.Left;
            canvas = Capsule(size, 30, 13);
            canvas.HorizontalAlignment = HorizontalAlignment.Right;
            canvas.ToolTip = Text.Get("Dışa aktarma çözünürlüğü ve en-boy oranı");
            playback = Capsule(Ui.Row(2,
                Ui.IconButton(Glyph.Previous, Text.Get("Başa git (Home)"), delegate { model.Seek(0); }),
                Ui.IconButton(Glyph.ChevronLeft, Text.Get("Önceki kare (←)"), delegate { model.StepBy(-1); }),
                Ui.Margin(play, 6, 0, 6, 0),
                Ui.IconButton(Glyph.ChevronRight, Text.Get("Sonraki kare (→)"), delegate { model.StepBy(1); }),
                Ui.IconButton(Glyph.Next, Text.Get("Sona git (End)"), delegate { model.Seek(model.Duration); })), 46, 9);
            playback.HorizontalAlignment = HorizontalAlignment.Center;
            g.Children.Add(clock);
            g.Children.Add(canvas);
            g.Children.Add(playback);
            return g;
        }

        string Pixels(Area a)
        {
            return Math.Round(a.Width * model.Project.Screen.PixelWidth) + " × " + Math.Round(a.Height * model.Project.Screen.PixelHeight);
        }

        // ------------------------------------------------------------------ What is shown

        void Update()
        {
            picture.ImageSource = player.Picture;
            Zoom zoom = model.IsPlaying || player.IsLoading || model.IsCropping ? null : model.SelectedZoom;
            bool canEdit = player.Picture != null;
            Ui.Show(bubble, canEdit && !model.IsPlaying && !model.IsCropping && model.EditedFocus == null);
            Ui.Show(focus, canEdit && model.EditedFocus != null);
            Ui.Show(mask, canEdit && model.EditedMask != null);
            Ui.Show(crop, canEdit && model.IsCropping);
            Ui.Show(loading, player.IsLoading);
            Ui.Show(issue, player.Issue != null);
            issueText.Text = player.Issue ?? "";
            Ui.Show(zoomHint, zoom != null);
            if (zoom != null)
            {
                zoomText.Text = Text.Get(zoom.Focus.Manual ? "Odak için önizlemeye tıkla veya sürükle" : "Zoom imleci takip ediyor");
                Ui.SetContent(zoomButton, Text.Get(zoom.Focus.Manual ? "İmleci Takip Et" : "Odağı Elle Seç"), null);
                Ui.Show(zoomButton, model.Project.Screen.HasPointer || !zoom.Focus.Manual);
            }
            Ui.Show(faceHint, canEdit && model.IsChoosingFace);
            Ui.Show(cropBar, model.IsCropping);
            Ui.Show(playback, !model.IsCropping);
            Ui.Show(canvas, !model.IsCropping);
            if (model.IsCropping && !wasCropping) BeginFrame();
            else if (model.IsCropping)
            {
                FollowPlace();
                UpdateFace();
            }
            wasCropping = model.IsCropping;

            ((TextBlock)play.Content).Text = model.IsPlaying ? Glyph.Pause : Glyph.Play;
            Ui.Tip(play, Text.Get(model.IsPlaying ? "Duraklat (Boşluk)" : "Oynat (Boşluk)"));
            transport.IsEnabled = !player.IsLoading && player.LoadError == null;
            int width, height;
            Scene.CanvasSize(model.Project, Exporter.LongSide(model.Project), out width, out height);
            size.Text = width + "×" + height + " · " + Titles.Of(model.Project.Style.Aspect);
            stage.InvalidateArrange();
            UpdateTime();
        }

        void UpdateTime()
        {
            time.Text = Format.Timecode(model.Time);
            total.Text = Format.Timecode(model.Duration);
            // The layout may be another one there.
            foreach (PreviewOverlay o in new PreviewOverlay[] { bubble, focus, mask }) if (o.IsVisible) o.InvalidateVisual();
        }

        void ToggleFocus()
        {
            Zoom zoom = model.SelectedZoom;
            if (zoom == null) return;
            ZoomFocus next = zoom.Focus.Manual ? new ZoomFocus() : model.CursorAt(zoom);
            model.UpdateZoom(zoom.Id, delegate(Zoom z) { z.Focus = next; });
        }

        // ------------------------------------------------------------------ The frame of what is kept, or of the face

        /// <summary>Where the face is in most streams, for a start.</summary>
        public static readonly Area UsualFace = new Area(0, 0.7, 0.3, 1);

        /// <summary>Width / height of the place in the video that the frame is for. Null: nothing has to be filled.</summary>
        double? framePlace;

        double? PlaceOfFrame()
        {
            return model.IsChoosingFace ? null : Arrangement.PlaceAspect(model.Project);
        }

        void BeginFrame()
        {
            framePlace = PlaceOfFrame();
            Ui.Show(filling, framePlace.HasValue);
            filling.IsChecked = framePlace.HasValue && Arrangement.IsFilled(model.Project);
            crop.Ratio = null;
            if (!model.IsChoosingFace) KeepShape(filling.IsChecked == true, Scene.CropOf(model.Project));
            else if (model.Project.IsFaceInFilm) crop.Area = Scene.FaceOf(model.Project);
            else ResetFrame();
        }

        /// <summary>The video or its camera has got another shape while the frame is open: if it fills its place, it goes on doing so.</summary>
        void FollowPlace()
        {
            double? was = framePlace, place = PlaceOfFrame();
            if (was == place) return;
            framePlace = place;
            bool isKept = crop.Ratio.HasValue && was.HasValue && place.HasValue;
            Ui.Show(filling, place.HasValue);
            filling.IsChecked = isKept;
            KeepShape(isKept, isKept ? Arrangement.Reshaped(model.Project, crop.Area, was.Value, place.Value) : crop.Area);
        }

        /// <param name="isKept">The frame has the shape of the place that it is for, from now on.</param>
        void KeepShape(bool isKept, Area area)
        {
            double? place = isKept ? Arrangement.PlaceAspect(model.Project) : null;
            if (place.HasValue) area = Arrangement.Largest(model.Project, area, place.Value);
            crop.Ratio = place.HasValue ? area.Width / area.Height : (double?)null;
            crop.Area = area;
        }

        void ResetFrame()
        {
            if (!model.IsChoosingFace)
            {
                KeepShape(crop.Ratio.HasValue, Area.Unit);
                return;
            }
            if (!model.FoundFace.HasValue) model.LookForFace();
            crop.Area = model.FoundFace ?? UsualFace;
        }

        /// <summary>The frame goes to the camera that was found, unless the user has moved it already.</summary>
        void UpdateFace()
        {
            if (!model.IsChoosingFace) return;
            Area? found = model.FoundFace;
            bool isUntouched = Json.Same(crop.Area, UsualFace);
            // The usual place may be just where it is.
            if (found.HasValue && isUntouched && !crop.IsMouseCaptured && !Json.Same(crop.Area, found.Value))
            {
                // Comes back here.
                crop.Area = found.Value;
                return;
            }
            faceText.Text = Text.Get(isUntouched && model.IsLookingForFace ? "Kameran aranıyor…"
                : found.HasValue && Json.Same(crop.Area, found.Value) ? "Kameran bulundu; çerçeve tam oturmadıysa düzelt" : "Çerçeveyi, kameranın göründüğü yere getir");
        }

        public void ApplyCrop()
        {
            if (!model.IsCropping) return;
            Area a = crop.Area;
            bool isFace = model.IsChoosingFace;
            model.IsCropping = false;
            if (isFace) model.SetFace(a);
            else if (Json.Same(a, Area.Unit)) model.RemoveCrop();
            else model.SetCrop(a);
        }

        public void CancelCrop()
        {
            model.IsCropping = false;
        }

        /// <summary>The bubble of the camera; when it is clicked, somebody wants its settings.</summary>
        public BubbleOverlay Bubble { get { return bubble; } }

        /// <summary>For the automatic tests.</summary>
        public CropOverlay CropFrame { get { return crop; } }
        public FrameworkElement CropBar { get { return cropBar; } }
        public FrameworkElement Clock { get { return clock; } }

        /// <summary>Gives the picture all the room there is, on whole pixels of the display.</summary>
        sealed class Stage : Panel
        {
            const double Side = 26, Above = 14, Below = 20;

            readonly PreviewPane pane;

            public Stage(PreviewPane pane)
            {
                this.pane = pane;
            }

            protected override Size MeasureOverride(Size available)
            {
                foreach (UIElement e in InternalChildren) e.Measure(available);
                return new Size();
            }

            protected override Size ArrangeOverride(Size final)
            {
                double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
                int width = (int)Math.Floor(Math.Max(2, final.Width - 2 * Side) * scale), height = (int)Math.Floor(Math.Max(2, final.Height - Above - Below) * scale);
                pane.player.SetRoom(width, height);
                int w, h;
                PreviewPlayer.CanvasIn(pane.model.Shown, width, height, int.MaxValue, out w, out h);
                double left = Math.Round(Side * scale) + Math.Floor((width - w) / 2.0), top = Math.Round(Above * scale) + Math.Floor((height - h) / 2.0);
                Rect r = new Rect(left / scale, top / scale, w / scale, h / scale);
                foreach (UIElement e in InternalChildren) e.Arrange(r);
                return final;
            }
        }
    }
}
