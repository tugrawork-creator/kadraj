using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Export;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Editor
{
    /// <summary>
    /// The well: the picture of the edited video as large as it can be, with what is laid over it, and below it the time,
    /// the buttons for playing and the size of the video.
    /// </summary>
    sealed class PreviewPane : Grid
    {
        const double Corner = 10, Side = 22, Target = 40, PlaySize = 46, Under = 7, HintHeight = Finder.HintHeight, HintAir = Finder.HintAir;
        /// <summary>So much of its height is not for the picture.</summary>
        public const double BesidePicture = Stage.Above + Stage.Below + PlaySize + Under;

        readonly EditorModel model;
        readonly PreviewPlayer player;
        readonly Stage stage;
        readonly Rectangle screen;
        readonly ImageBrush picture = new ImageBrush { Stretch = Stretch.Fill };
        readonly BubbleOverlay bubble;
        readonly FocusOverlay focus;
        readonly MaskOverlay mask;
        readonly HiddenOverlay hidden;
        readonly CropOverlay crop;
        readonly FrameworkElement loading;
        readonly Border issue, zoomHint, frameHint;
        readonly TextBlock issueText, zoomText, frameText, time, total, size;
        readonly Button zoomButton, play;
        readonly ToggleButton filling;
        readonly Stack clock, playback, cropBar;
        readonly ColumnDefinition before = new ColumnDefinition(), behind = new ColumnDefinition();
        bool wasCropping;
        /// <summary>Nothing has been cropped yet, and the frame has not been touched: here somebody may need a hint.</summary>
        bool isFrameNew;

        public PreviewPane(EditorModel model, PreviewPlayer player)
        {
            this.model = model;
            this.player = player;
            RowDefinitions.Add(new RowDefinition());
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(PlaySize + Under) });
            Border well = new Border { Background = Theme.Well, CornerRadius = new CornerRadius(Theme.PanelRadius) };
            SetRowSpan(well, 2);
            Children.Add(well);

            screen = new Rectangle { RadiusX = Corner, RadiusY = Corner, Fill = picture };
            RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.Linear);
            bubble = new BubbleOverlay(model);
            focus = new FocusOverlay(model);
            mask = new MaskOverlay(model);
            hidden = new HiddenOverlay(model);
            crop = new CropOverlay(model);
            stage = new Stage(this);
            foreach (UIElement e in new UIElement[] { screen, bubble, focus, hidden, mask, crop }) stage.Children.Add(e);
            stage.MouseEnter += delegate { bubble.IsOffered = true; };
            stage.MouseLeave += delegate { bubble.IsOffered = false; };
            // What is being pulled must not lie under a hint.
            focus.IsMouseCapturedChanged += delegate { Update(); };
            crop.IsMouseCapturedChanged += delegate { Update(); };
            Children.Add(stage);

            TextBlock wait = Ui.Text(Text.Get("Önizleme hazırlanıyor…"), 14, null, Theme.Text2);
            wait.HorizontalAlignment = HorizontalAlignment.Center;
            loading = Ui.Centered(Ui.Column(14, new Spinner(28), wait));
            Children.Add(loading);

            issueText = Ui.Text("", 14, FontWeights.Bold, Theme.Warning);
            issueText.TextWrapping = TextWrapping.Wrap;
            issueText.MaxWidth = 460;
            issue = Finder.Pill(Ui.Row(10, Ui.Icon(Glyph.Warning, 16, Theme.Warning), issueText), new Thickness(16, 9, 18, 9));
            issue.Margin = new Thickness(Side + 12, Stage.Above + HintAir, Side + 12, Stage.Below + HintAir);
            issue.IsHitTestVisible = false;
            Children.Add(issue);

            zoomText = Ui.Text("", 14, FontWeights.Bold);
            zoomText.IsHitTestVisible = false;
            zoomButton = Ui.Button("", ToggleFocus);
            zoomButton.Height = 32;
            Look.SetRadius(zoomButton, new CornerRadius(16));
            zoomHint = Hint(Ui.Row(14, zoomText, zoomButton), new Thickness(18, 0, 3, 0));
            Children.Add(zoomHint);

            frameText = Ui.Text("", 14, FontWeights.Bold);
            frameHint = Hint(frameText, new Thickness(18, 0, 18, 0));
            frameHint.IsHitTestVisible = false;
            Children.Add(frameHint);

            // The time
            time = Ui.Text("", 22, FontWeights.ExtraBold);
            total = Ui.Text("", 15, null, Theme.Text2);
            foreach (TextBlock t in new[] { time, total }) Typography.SetNumeralAlignment(t, FontNumeralAlignment.Tabular);
            // On one line with the large figures beside it, not in their middle.
            total.Margin = new Thickness(0, 2 * (time.FontSize - total.FontSize) * (Theme.Font.Baseline - Theme.Font.LineSpacing / 2), 0, 0);
            clock = Ui.Middle(Ui.Row(8, time, total));
            clock.HorizontalAlignment = HorizontalAlignment.Left;

            // The buttons for playing
            play = Ui.IconButton(Glyph.Play, "", model.TogglePlay, "AccentButton", 18);
            play.Width = play.Height = PlaySize;
            play.Padding = new Thickness(0);
            Look.SetRadius(play, new CornerRadius(PlaySize / 2));
            playback = Ui.Middle(Ui.Row(4,
                Round(Glyph.Previous, Text.Get("Başa git (Home)"), delegate { model.Seek(0); }),
                Round(Glyph.ChevronLeft, Text.Get("Önceki kare (←)"), delegate { model.StepBy(-1); }),
                Ui.Margin(play, 4, 0, 4, 0),
                Round(Glyph.ChevronRight, Text.Get("Sonraki kare (→)"), delegate { model.StepBy(1); }),
                Round(Glyph.Next, Text.Get("Sona git (End)"), delegate { model.Seek(model.Duration); })));

            // While the picture is cropped they give their place to those of the frame.
            filling = Ui.Switch(Text.Get("Boşluksuz"), false, delegate(bool on) { KeepShape(on, crop.Area); });
            Ui.Explain(filling, Text.Get("Çerçeve, görüntünün videodaki yerinin biçiminde kalır; yanında boşluk olmaz"));
            cropBar = Ui.Middle(Ui.Row(8, Ui.Margin(filling, 0, 0, 12, 0),
                CropButton(Text.Get("Sıfırla"), ResetFrame, "Button", Text.Get("Çerçeveyi baştaki yerine koyar")),
                CropButton(Text.Get("Tamam"), ApplyCrop, "AccentButton", Text.Get("Çerçevenin içindekini tutar (Enter)")),
                CropButton(Text.Get("Vazgeç"), CancelCrop, "Button", Text.Get("Hiçbir şeyi değiştirmeden kapatır (Esc)"))));
            crop.Changed += delegate
            {
                if (crop.IsMouseCaptured) isFrameNew = false;
                UpdateFrameHint();
                if (!crop.IsMouseCaptured) PlaceHints();
            };

            size = Ui.Text("", 14, null, Theme.Text2);
            size.HorizontalAlignment = HorizontalAlignment.Right;
            size.ToolTip = Text.Get("Dışa aktarılacak videonun boyutu");

            // What is in the middle stays there, but in a narrow window it moves aside for the time.
            Grid below = new Grid { Height = PlaySize, Margin = new Thickness(Side, 0, Side, Under) };
            foreach (ColumnDefinition column in new[] { before, new ColumnDefinition { Width = GridLength.Auto }, behind }) below.ColumnDefinitions.Add(column);
            SetColumn(playback, 1);
            SetColumn(cropBar, 1);
            SetColumn(size, 2);
            foreach (UIElement e in new UIElement[] { clock, playback, cropBar, size }) below.Children.Add(e);
            SetRow(below, 1);
            Children.Add(below);

            model.Changed += Update;
            model.StateChanged += Update;
            model.Moved += UpdateTime;
            player.Changed += Update;
            SizeChanged += delegate { MakeRoom(); };
            Update();
        }

        static Border Hint(UIElement content, Thickness padding)
        {
            Border b = Finder.Hint(content, padding);
            b.Margin = new Thickness(0, Stage.Above + HintAir, 0, Stage.Below + HintAir);
            return b;
        }

        /// <summary>A hint lies at the upper edge, or at the lower one if the frame that it speaks of is up there.</summary>
        /// <param name="frame">In the picture. Null: there is none</param>
        void Place(Border hint, Rect? frame)
        {
            const double Band = HintHeight + 2 * HintAir;
            double above = Math.Max(0, screen.TranslatePoint(new Point(), stage).Y - Stage.Above);
            bool isTaken = frame.HasValue && frame.Value.Top + above < Band && frame.Value.Bottom - above < screen.ActualHeight - Band;
            hint.VerticalAlignment = isTaken ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        }

        static bool IsBelow(Border hint)
        {
            return hint.Visibility == Visibility.Visible && hint.VerticalAlignment == VerticalAlignment.Bottom;
        }

        static Button Round(string glyph, string tip, Action action)
        {
            Button b = Ui.IconButton(glyph, tip, action, "IconButton", 16);
            b.Width = b.Height = Target;
            Look.SetRadius(b, new CornerRadius(Target / 2));
            return Ui.Middle(b);
        }

        static Button CropButton(string title, Action action, string style, string tip)
        {
            Button b = Ui.Button(title, action, style);
            b.Height = Target;
            Look.SetRadius(b, new CornerRadius(Target / 2));
            return Ui.Middle(Ui.Explain(b, tip));
        }

        /// <summary>In a narrow window the size of the video gives way first, then its length. Nothing lies over something else.</summary>
        void MakeRoom()
        {
            if (ActualWidth < 1) return;
            Stack middle = model.IsCropping ? cropBar : playback;
            // The buttons for playing have air around their signs already.
            double apart = model.IsCropping ? 28 : 14;
            Size endless = new Size(double.PositiveInfinity, double.PositiveInfinity);
            Ui.Show(total, true);
            foreach (FrameworkElement e in new FrameworkElement[] { middle, clock, size })
            {
                // The words may just have changed, and the row around them does not know it yet.
                e.InvalidateMeasure();
                e.Measure(endless);
            }
            double room = ActualWidth - 2 * Side - middle.DesiredSize.Width - apart, left = clock.DesiredSize.Width, right = size.DesiredSize.Width + apart;
            // The size of a video that is being cropped is about to change.
            bool hasSize = !model.IsCropping && left + right <= room;
            Ui.Show(size, hasSize);
            Ui.Show(total, left <= room);
            before.MinWidth = (left <= room ? left : time.DesiredSize.Width) + apart;
            behind.MinWidth = hasSize ? right : 0;
            PlaceHints();
        }

        /// <summary>Over a small picture the button has to be enough, or the hint would hide what it speaks of.</summary>
        void PlaceHints()
        {
            Rect? frame = focus.FrameIn(screen.RenderSize);
            // What a camera has seen has no pointer to follow, and then no button.
            bool hasButton = zoomButton.Visibility == Visibility.Visible;
            Ui.Show(zoomText, true);
            zoomHint.Padding = new Thickness(18, 0, hasButton ? 3 : 18, 0);
            zoomHint.InvalidateMeasure();
            zoomHint.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            bool isOver = frame.HasValue && zoomHint.DesiredSize.Width > screen.ActualWidth - 2 * HintAir;
            if (isOver)
            {
                Ui.Show(zoomText, false);
                zoomHint.Padding = new Thickness(3, 0, 3, 0);
            }
            zoomHint.Opacity = isOver && !hasButton ? 0 : 1;
            zoomHint.IsHitTestVisible = hasButton;          // what is only read lets the clicks through to the video
            Place(zoomHint, frame);
            Place(frameHint, model.IsChoosingFace ? crop.FrameIn(screen.RenderSize) : (Rect?)null);
            // A problem is told at the other edge.
            issue.VerticalAlignment = IsBelow(zoomHint) || IsBelow(frameHint) ? VerticalAlignment.Top : VerticalAlignment.Bottom;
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
            Ui.Show(hidden, canEdit && model.EditedGroup != null);
            Ui.Show(crop, canEdit && model.IsCropping);
            Ui.Show(loading, player.IsLoading);
            Ui.Show(issue, player.Issue != null);
            issueText.Text = player.Issue ?? "";
            Ui.Show(zoomHint, zoom != null && !focus.IsMouseCaptured);
            if (zoom != null)
            {
                zoomText.Text = Text.Get(zoom.Focus.Manual ? "Büyütülecek yer için videoya tıkla ya da sürükle" : "Zoom imleci takip ediyor");
                Ui.SetContent(zoomButton, Text.Get(zoom.Focus.Manual ? "İmleci Takip Et" : "Sabit Nokta Seç"), null);
                Ui.Show(zoomButton, model.Project.Screen.HasPointer || !zoom.Focus.Manual);
            }
            Ui.Show(cropBar, model.IsCropping);
            Ui.Show(playback, !model.IsCropping);
            if (model.IsCropping && !wasCropping)
            {
                isFrameNew = Json.Same(Scene.CropOf(model.Project), Area.Unit);
                BeginFrame();
            }
            else if (model.IsCropping) FollowPlace();
            wasCropping = model.IsCropping;
            UpdateFrameHint();

            ((TextBlock)play.Content).Text = model.IsPlaying ? Glyph.Pause : Glyph.Play;
            Ui.Tip(play, Text.Get(model.IsPlaying ? "Duraklat (Boşluk)" : "Oynat (Boşluk)"));
            playback.IsEnabled = !player.IsLoading && player.LoadError == null;
            int width, height;
            Scene.CanvasSize(model.Project, Exporter.LongSide(model.Project), out width, out height);
            size.Text = width + " × " + height;
            stage.InvalidateArrange();
            UpdateTime();
            MakeRoom();
        }

        void UpdateTime()
        {
            time.Text = Format.Timecode(model.Time);
            total.Text = "/ " + Format.Timecode(model.Duration);
            // The layout may be another one there.
            foreach (PreviewOverlay o in new PreviewOverlay[] { bubble, focus, hidden, mask }) if (o.IsVisible) o.InvalidateVisual();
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

        /// <summary>Says what the frame is for. That of a face goes to the camera that was found, unless the user has moved it already.</summary>
        void UpdateFrameHint()
        {
            Ui.Show(frameHint, model.IsCropping && player.Picture != null && !crop.IsMouseCaptured && (model.IsChoosingFace || isFrameNew));
            if (!model.IsChoosingFace)
            {
                frameText.Text = Text.Get("Videoda kalacak yeri köşelerinden çekerek seç");
                return;
            }
            Area? found = model.FoundFace;
            bool isUntouched = Json.Same(crop.Area, UsualFace);
            // The usual place may be just where it is.
            if (found.HasValue && isUntouched && !crop.IsMouseCaptured && !Json.Same(crop.Area, found.Value))
            {
                // Comes back here.
                crop.Area = found.Value;
                return;
            }
            frameText.Text = Text.Get(isUntouched && model.IsLookingForFace ? "Kameran aranıyor…"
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
        public FocusOverlay ZoomFrame { get { return focus; } }
        public MaskOverlay MaskFrame { get { return mask; } }
        public HiddenOverlay HiddenPlaces { get { return hidden; } }
        public FrameworkElement CropBar { get { return cropBar; } }
        public FrameworkElement Clock { get { return clock; } }

        /// <summary>Gives the picture all the room there is, on whole pixels of the display.</summary>
        sealed class Stage : Panel
        {
            /// <summary>The picture does not touch the edge of the well.</summary>
            public const double Side = 20, Above = 20, Below = 10;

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
