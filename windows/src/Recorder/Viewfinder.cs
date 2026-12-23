using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Kadraj.App;
using Kadraj.Capture;
using Kadraj.Characters;
using Kadraj.Design;
using Kadraj.Models;

namespace Kadraj.Recorder
{
    /// <summary>A picture with round corners. A new one appears over the old one.</summary>
    sealed class FadingPicture : Grid
    {
        readonly double radius;
        BitmapSource source;
        Border shown;

        public FadingPicture(double radius)
        {
            this.radius = radius;
            IsHitTestVisible = false;
        }

        public BitmapSource Source
        {
            get { return source; }
            set
            {
                if (source == value) return;
                source = value;
                Border old = shown;
                shown = null;
                if (value == null)
                {
                    // Also one that was only just being replaced.
                    Children.Clear();
                    return;
                }
                Action gone = delegate { if (old != null) Children.Remove(old); };
                ImageBrush brush = new ImageBrush(value) { Stretch = Stretch.UniformToFill };
                RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality);
                shown = new Border { Background = brush, CornerRadius = new CornerRadius(radius) };
                Children.Add(shown);
                if (old != null) Motion.From(shown, OpacityProperty, 0, 0.16, gone);
            }
        }
    }

    /// <summary>The corners around what will be recorded. When that becomes something else, they travel there.</summary>
    sealed class CornerFrame : FrameworkElement
    {
        struct Shape
        {
            public Rect Place;
            public double Arm, Thickness, Radius;
        }

        static readonly DependencyProperty WayProperty = DependencyProperty.Register("Way", typeof(double), typeof(CornerFrame), new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));
        Shape from, to;
        bool isShown;

        public CornerFrame()
        {
            IsHitTestVisible = false;
        }

        /// <param name="picture">What they stand around; empty = nothing, then they are gone</param>
        /// <param name="isSmall">Around one of several pictures</param>
        /// <param name="moves">Whether they travel: not while the picture itself moves</param>
        /// <param name="focuses">There is something else in the same place: they grip it anew</param>
        public void Go(Rect picture, bool isSmall, bool moves, bool focuses)
        {
            if (picture.IsEmpty)
            {
                isShown = false;
                InvalidateVisual();
                return;
            }
            Shape next = new Shape { Thickness = isSmall ? 7 : 10, Arm = isSmall ? 28 : 53, Radius = isSmall ? 9.5 : 17 };
            next.Place = Rect.Inflate(picture, isSmall ? 2.5 : 3, isSmall ? 2.5 : 3);
            bool isSame = isShown && next.Place == to.Place && next.Arm == to.Arm;
            if (isSame && !focuses) return;
            from = isShown ? Now : next;
            if (isSame) from.Place = Rect.Inflate(next.Place, 14, 14);
            to = next;
            if (isShown && moves) Motion.Run(this, WayProperty, 0.26);
            else
            {
                BeginAnimation(WayProperty, null);
                from = to;
            }
            isShown = true;
            InvalidateVisual();
        }

        Shape Now
        {
            get
            {
                double k = (double)GetValue(WayProperty);
                return new Shape
                {
                    Place = Motion.Between(from.Place, to.Place, k), Arm = Motion.Between(from.Arm, to.Arm, k),
                    Thickness = Motion.Between(from.Thickness, to.Thickness, k), Radius = Motion.Between(from.Radius, to.Radius, k)
                };
            }
        }

        protected override void OnRender(DrawingContext d)
        {
            if (!isShown) return;
            Shape s = Now;
            Corners.Draw(d, s.Place, Corners.UpperLeft(Math.Min(s.Arm, Math.Min(s.Place.Width, s.Place.Height) / 2.4), s.Radius), Corners.Pen(Theme.Record, s.Thickness));
        }
    }

    /// <summary>
    /// Shows what will be recorded: the display or the window as it looks now, the camera where the video will have it, or
    /// the camera alone. The corners stand around what is in the recording, and nowhere else.
    /// </summary>
    sealed class Viewfinder : Grid
    {
        public const double Wide = 752, High = 482;
        const double Edge = 16;
        /// <summary>Of each of the two columns below a game.</summary>
        const double KeepWide = 366, LengthsWide = 342;
        /// <summary>Seconds of a game that can be kept.</summary>
        static readonly int[] Lengths = { 15, 30, 60, 120 };

        readonly SourceViews views;
        readonly CameraWatch camera;
        readonly TextBlock waiting = Ui.Icon(Glyph.Display, 40, Theme.Text3);
        readonly FadingPicture picture = new FadingPicture(13);
        readonly CameraView whole;
        readonly Grid bubble = new Grid { IsHitTestVisible = false };
        readonly FrameworkElement bubbleSign;
        readonly CameraView face;
        readonly Ellipse shade = new Ellipse { Fill = Theme.Brush(0x47000000) }, ring;
        /// <summary>Without a card it stands on the lower edge of the picture.</summary>
        readonly CharacterView character = new CharacterView { Ground = 0 };
        readonly WindowGallery gallery = new WindowGallery();
        readonly CornerFrame corners = new CornerFrame();
        // The game
        readonly Stack gameOptions;
        readonly Segments lengths;
        readonly TextBlock gameNote = Ui.Text("", 14, null, Theme.Text2);
        /// <summary>The two ways to a clip: with a shortcut, and with a shout.</summary>
        readonly Stack ways;
        readonly TextBlock keyTitle = Ui.Text("", 14), keyNote = Ui.Text("", 13, null, Theme.Text2), shoutNote = Ui.Text("", 13, null, Theme.Text2);
        readonly ToggleButton shout, copies;
        // When there is nothing to see
        readonly Stack message;
        readonly TextBlock messageSign = Ui.Icon("", 34, Theme.Text2), messageTitle = Ui.Text("", 17, FontWeights.Bold), messageNote = Ui.Note("", 14);
        readonly Button openSettings, shot = ShotButton();
        readonly ToggleButton director = DirectorButton();
        /// <summary>The camera shows for a moment how it comes forward.</summary>
        readonly ScaleTransform forward = new ScaleTransform(1, 1);
        bool hasMicrophone;
        readonly Spinner spinner = Ui.Centered(new Spinner(28));

        RecordingKind kind;
        CaptureSource source;
        List<CaptureSource> windows = new List<CaptureSource>();
        bool isListed, hasCameras, isMinimized, isStreaming;
        string shownKey;
        BitmapSource snapshot;
        readonly DispatcherTimer snapshotTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(0.6) };

        /// <summary>The user has chosen this window.</summary>
        public event Action<CaptureSource> Picked;
        public event Action Reload;
        /// <summary>The whole game or only the last seconds, and how many.</summary>
        public event Action KeepingChanged;
        /// <summary>The window takes its light from this picture, which is here in the viewfinder; null: none.</summary>
        public event Action<BitmapSource, Rect> Lit;

        /// <summary>Where the picture of what is recorded stands; empty when there is none.</summary>
        public Rect Place { get; private set; }

        public Viewfinder(SourceViews views, CameraWatch camera)
        {
            this.views = views;
            this.camera = camera;
            Resources.MergedDictionaries.Add(Theme.Glass);
            Place = Rect.Empty;

            Border glass = new Border { CornerRadius = new CornerRadius(24) };
            Theme.Paint(glass, Border.BackgroundProperty, Theme.Ground);

            whole = new CameraView(camera.Picture) { Corner = 13 };
            ring = Theme.Paint(new Ellipse(), Shape.StrokeProperty, Theme.Text);
            face = new CameraView(camera.Picture);
            Grid none = new Grid();
            none.Children.Add(Theme.Paint(new Ellipse(), Shape.FillProperty, Theme.FillOver));
            Viewbox sign = new Viewbox { Child = Ui.Icon(Glyph.Video, 20), Margin = new Thickness(0) };
            none.Children.Add(sign);
            bubbleSign = none;
            none.SizeChanged += delegate { sign.Margin = new Thickness(none.ActualWidth * 0.32); };
            // Ears reach over the ring.
            foreach (UIElement e in new UIElement[] { shade, none, face, ring, character }) bubble.Children.Add(e);

            gallery.Picked += delegate(CaptureSource s) { if (Picked != null) Picked(s); };
            bubble.RenderTransform = forward;
            bubble.RenderTransformOrigin = new Point(1, 1);
            foreach (ToggleButton each in new[] { director, gallery.Director }) each.Click += delegate
            {
                ShowDirector();
                if (Settings.Shared.LiveDirector) ComeForward();
            };
            gallery.Reload += delegate { if (Reload != null) Reload(); };
            gallery.Scrolled += delegate { if (kind == RecordingKind.Window) PlaceChosen(false); };

            Settings settings = Settings.Shared;
            Segments keep = new Segments(new[] { Text.Get("Oyunun tamamı"), Text.Get("Yalnızca son saniyeler") }, settings.Replay ? 1 : 0);
            keep.Width = KeepWide;
            lengths = new Segments(Array.ConvertAll(Lengths, delegate(int seconds) { return Format.Roughly(seconds); }), Math.Max(0, Array.IndexOf(Lengths, settings.ReplayLength)));
            lengths.Width = LengthsWide;
            keep.Height = lengths.Height = 44;
            keep.Changed += delegate(int i)
            {
                settings.Replay = i == 1;
                ShowKeeping();
                if (KeepingChanged != null) KeepingChanged();
            };
            lengths.Changed += delegate(int i)
            {
                settings.ReplayLength = Lengths[i];
                ShowKeeping();
                if (KeepingChanged != null) KeepingChanged();
            };
            string shoutTitle = Text.Get("Bağırınca kendiliğinden klip al");
            shout = Ui.Switch(shoutTitle, settings.Reactions, delegate(bool on) { settings.Reactions = on; });
            shout.Content = Way(Glyph.Microphone, Ui.Text(shoutTitle, 14, FontWeights.Bold), null);
            shout.Width = LengthsWide - 6;
            shout.HorizontalAlignment = HorizontalAlignment.Left;
            // Not a part of the switch: it has to be read also when that is off limits.
            Grid shouting = new Grid { Width = LengthsWide };
            shouting.Children.Add(shout);
            shouting.Children.Add(Way("", null, shoutNote));
            Grid pressing = Way(Glyph.Keyboard, keyTitle, keyNote);
            pressing.Children.Add(copies = CopyButton());
            pressing.Width = KeepWide;
            ways = Ui.Row(12, pressing, shouting);
            Grid below = new Grid { Height = WayHigh };
            below.Children.Add(Ui.Centered(gameNote));
            below.Children.Add(ways);
            Stack choices = Ui.Row(12, keep, lengths);
            choices.HorizontalAlignment = HorizontalAlignment.Center;
            gameOptions = Ui.Column(11, choices, below);
            Ui.At(gameOptions, Edge, 370, Wide - 2 * Edge);
            HasMicrophone = false;

            openSettings = Ui.Button(Text.Get("Windows Ayarları"), delegate { RecordingDevices.OpenSettings(false); });
            openSettings.HorizontalAlignment = HorizontalAlignment.Center;
            messageTitle.HorizontalAlignment = HorizontalAlignment.Center;
            messageNote.TextAlignment = TextAlignment.Center;
            message = Ui.Centered(Ui.Column(8, messageSign, Ui.Margin(messageTitle, 0, 6, 0, 0), messageNote, Ui.Margin(openSettings, 0, 8, 0, 0)));
            message.MaxWidth = 420;

            waiting.IsHitTestVisible = false;
            foreach (UIElement e in new UIElement[] { glass, waiting, picture, whole, message, spinner, gallery, bubble, corners, gameOptions, shot, director }) Children.Add(e);

            views.Arrived += delegate(CaptureSource s)
            {
                gallery.Show(s, views.Of(s));
                if (kind == RecordingKind.Window || IsSource(s)) Lay(false);
            };
            camera.Changed += delegate { Lay(false); };
            // The first pictures of a camera are often dark.
            snapshotTimer.Tick += delegate
            {
                snapshotTimer.Stop();
                if (kind != RecordingKind.Camera || camera.Picture.Bitmap == null) return;
                snapshot = new WriteableBitmap(camera.Picture.Bitmap);
                snapshot.Freeze();
                Shine();
            };
            ShowKeeping();
        }

        /// <summary>Whoever only wants a picture of what is seen here does not have to record it.</summary>
        public static Button ShotButton()
        {
            Button b = Ui.Button(Text.Get("Ekran Görüntüsü"), delegate { Shots.ShotTaker.Shared.Begin(); }, "Button", Glyph.Shot);
            b.Height = 40;
            b.Padding = new Thickness(14, 0, 17, 0);
            b.BorderThickness = new Thickness(1);
            Look.SetRadius(b, new CornerRadius(20));
            Theme.Paint(b, Control.BackgroundProperty, Theme.Card);
            Theme.Paint(b, Control.BorderBrushProperty, Theme.Rim);
            string tip = Text.Get("Ekranın, bir pencerenin ya da seçtiğin alanın resmini al");
            Ui.Explain(b, tip);
            // The user can change the shortcut at any time.
            b.ToolTipOpening += delegate { b.ToolTip = tip + (HotKeys.ShotName != null ? " (" + HotKeys.ShotName + ")" : ""); };
            return b;
        }

        /// <summary>Whether a clip goes to the clipboard as well: whoever plays with friends wants to show it to them now and not later.</summary>
        static ToggleButton CopyButton()
        {
            string title = Text.Get("Klibi panoya da koy");
            ToggleButton b = new SwitchButton
            {
                Style = Theme.Style("Chip"), Height = 32, FontSize = 13, IsChecked = Settings.Shared.CopyClips, HorizontalAlignment = HorizontalAlignment.Right,
                Content = Ui.Row(6, Ui.Middle(new TextBlock { Text = Glyph.Copy, FontFamily = Theme.Icons, FontSize = 13 }), Ui.Middle(new TextBlock { Text = Text.Get("Panoya da") }))
            };
            AutomationProperties.SetName(b, title);
            Ui.Explain(b, Text.Format("Klip kaydedilince Discord'a sığacak boyutta (%lld MB) hazırlanıp panoya konur. Sohbete Ctrl+V ile yapıştırırsın. Panoda önceden ne varsa onun yerine geçer.", Settings.Shared.ChatLimit));
            b.Click += delegate { Settings.Shared.CopyClips = b.IsChecked == true; };
            return b;
        }

        /// <summary>
        /// Whether the camera of the stream is directed. Where the camera is seen before, because that is what it changes. Its look
        /// is that of the button for a picture; there may be several, and all of them are the same switch.
        /// </summary>
        public static ToggleButton DirectorButton()
        {
            string title = Text.Get("Yönetmen");
            ToggleButton b = new SwitchButton
            {
                Style = Theme.Style("Chip"), Height = 40, FontSize = 14, IsChecked = Settings.Shared.LiveDirector,
                Content = Ui.Row(8, Ui.Middle(new TextBlock { Text = Glyph.Wand, FontFamily = Theme.Icons, FontSize = 15 }), Ui.Middle(new TextBlock { Text = title }))
            };
            AutomationProperties.SetName(b, title);
            Look.SetRadius(b, new CornerRadius(20));
            b.Click += delegate { Settings.Shared.LiveDirector = b.IsChecked == true; };
            return b;
        }

        /// <summary>A picture as large as the room allows, in the middle of it.</summary>
        public static Rect Fit(Rect room, double proportion)
        {
            double w = Math.Min(room.Width, room.Height * proportion), h = w / proportion;
            return new Rect(room.X + (room.Width - w) / 2, room.Y + (room.Height - h) / 2, w, h);
        }

        /// <param name="source">What is recorded; null when nothing is chosen</param>
        /// <param name="isListed">False as long as it is not known what there is</param>
        /// <param name="isMinimized">There is no source because the chosen window is only minimized</param>
        public void Show(RecordingKind kind, CaptureSource source, List<CaptureSource> windows, bool hasCameras, bool isListed, bool isMinimized)
        {
            this.isMinimized = isMinimized;
            this.kind = kind;
            this.source = source;
            this.windows = windows;
            this.hasCameras = hasCameras;
            this.isListed = isListed;
            if (kind != RecordingKind.Camera) snapshot = null;
            Lay(true);
        }

        bool IsSource(CaptureSource s)
        {
            return source != null && s.IsWindow == source.IsWindow && s.Handle == source.Handle && s.Device == source.Device;
        }

        const double WayHigh = 40;

        /// <summary>A sign, what it is and what it means, below the text of the choice above. What is null stays free.</summary>
        static Grid Way(string glyph, TextBlock title, TextBlock note)
        {
            Grid g = new Grid { Height = WayHigh, HorizontalAlignment = HorizontalAlignment.Stretch };
            g.Children.Add(Ui.At(Ui.Icon(glyph, 18, Theme.Text2), 13, 11));
            if (title != null) g.Children.Add(Ui.At(title, 44, 1));
            if (note != null) g.Children.Add(Ui.At(note, 44, 21));
            g.IsHitTestVisible = title != null;
            return g;
        }

        void ShowKeeping()
        {
            Settings settings = Settings.Shared;
            Ui.Show(lengths, settings.Replay);
            Ui.Show(ways, settings.Replay);
            Ui.Show(gameNote, !settings.Replay);
            Ui.Emphasize(keyTitle, Text.Format("%@ klip kaydeder", HotKeys.MarkName), HotKeys.MarkName);
            // How long it is stands beside it. The longest one has nothing left to grow.
            keyNote.Text = settings.ReplayLength < ClipOrder.Longest ? Text.Get("Hemen yine basınca klip uzar") : Text.Format("Son %@ bellekte bekler", Format.Roughly(settings.ReplayLength));
        }

        /// <summary>Without a microphone nobody can be heard shouting.</summary>
        public bool HasMicrophone
        {
            set
            {
                hasMicrophone = value;
                ShowDirector();
                shout.IsEnabled = value;
                shoutNote.Text = value ? Text.Get("Yalnızca sesinin yüksekliğine bakar") : Text.Get("Önce mikrofonu aç");
                Ui.Explain(shout, value ? Text.Get("Sesin her zamankinden çok yükselince o an klip olur. Kadraj ne dediğine bakmaz, yalnızca ne kadar yüksek söylediğine.") : shoutNote.Text);
            }
        }

        /// <param name="moves">Something else was chosen: the corners travel there</param>
        void Lay(bool moves)
        {
            bool isGallery = kind == RecordingKind.Window, isCamera = kind == RecordingKind.Camera, isGame = kind == RecordingKind.Game;
            Ui.Show(gallery, isGallery);
            Ui.Show(gameOptions, isGame);
            Rect room = new Rect(Edge, Edge, Wide - 2 * Edge, isGame ? 336 : High - 2 * Edge);
            BitmapSource now = isGallery || isCamera ? null : views.Of(source);
            // Then only the card of the camera shows it, quite small.
            if (isGame) camera.Picture.Rows = Rows(80);

            if (isGallery) gallery.Fill(windows, source, views.Of);
            else if (isCamera)
            {
                CameraState state = camera.State;
                bool comes = state == CameraState.Showing || state == CameraState.Opening || state == CameraState.Paused || !isListed || state == CameraState.Off && hasCameras;
                Place = !comes ? Rect.Empty : Fit(room, camera.Height > 0 ? camera.Width / (double)camera.Height : 16 / 9.0);
                if (!comes) snapshot = null;
                camera.Picture.Rows = Rows(comes ? Place.Height : 80);
            }
            else if (now != null) Place = Fit(room, now.PixelWidth / (double)now.PixelHeight);
            else if (source != null && source.Bounds.Width > 0 && source.Bounds.Height > 0) Place = Fit(room, source.Bounds.Width / (double)source.Bounds.Height);
            else Place = source != null || !isListed ? Fit(room, 1.6) : Rect.Empty;

            picture.Source = now;
            bool isLive = isCamera && camera.State == CameraState.Showing;
            Ui.Show(whole, isLive);
            Ui.Show(waiting, !isGallery && !isCamera && now == null && source != null);
            if (isGallery) PlaceChosen(moves);
            else
            {
                if (!Place.IsEmpty)
                {
                    foreach (FrameworkElement e in new FrameworkElement[] { picture, whole }) Ui.At(e, Place.X, Place.Y, Place.Width, Place.Height);
                    Ui.At(waiting, Place.X, Place.Y + Place.Height / 2 - 20, Place.Width);
                    waiting.TextAlignment = TextAlignment.Center;
                }
                corners.Clip = null;
                string key = source == null ? "" : source.IsWindow ? source.Handle.ToString() : source.Device;
                corners.Go(Place, false, moves, moves && shownKey != null && shownKey != key);
                shownKey = key;
            }
            // The camera is not on the screen, and beside the windows there is a button of its own.
            Ui.Show(shot, !isGallery && !isCamera && !Place.IsEmpty);
            if (!Place.IsEmpty) Ui.At(shot, Place.X + 16, Place.Bottom - 16 - shot.Height);
            ShowBubble();
            ShowMessage();
            Shine();
        }

        void PlaceChosen(bool moves)
        {
            Place = gallery.Chosen;
            shownKey = null;
            corners.Clip = gallery.Scrolls ? new RectangleGeometry(WindowGallery.Window) : null;
            corners.Go(Place, true, moves, false);
            ShowBubble();
        }

        int Rows(double height)
        {
            return (int)Math.Min(720, Math.Ceiling(height * VisualTreeHelper.GetDpi(this).DpiScaleY));
        }

        /// <summary>Who stands in for the camera; null: nobody.</summary>
        public CharacterStyle Character
        {
            set
            {
                if (Json.Same(character.Character, value)) return;
                character.Character = value;
                ShowBubble();
            }
        }

        /// <summary>Whoever is in the video of a game is in its stream, too.</summary>
        public bool IsStreaming
        {
            set
            {
                if (isStreaming == value) return;
                isStreaming = value;
                ShowBubble();
            }
        }

        /// <summary>See CharacterView.Hear</summary>
        public void Hear(double loudest)
        {
            character.Hear(loudest);
        }

        /// <summary>
        /// As in a new video: in the lower right corner, and somebody without a card on the lower edge. Nothing covers a game
        /// while it is played, so there is none.
        /// </summary>
        void ShowBubble()
        {
            bool isCharacter = character.Character != null, hasCamera = camera.State != CameraState.Off && camera.State != CameraState.Missing;
            bool on = !Place.IsEmpty && (kind == RecordingKind.Screen || kind == RecordingKind.Window) && (isCharacter || hasCamera);
            ShowDirector();
            Ui.Show(bubble, on);
            // Whoever has just chosen somebody would look for them there.
            bool isSeen = camera.State == CameraState.Showing || camera.State == CameraState.Opening || camera.State == CameraState.Paused;
            gameNote.Text = isCharacter ? Text.Get(isStreaming ? "Karakterin oyununu örtmez, videoda ve yayında görünür. Bastığın tuşlar izlenmez." : "Karakterin oyununu örtmez, yalnızca videoda görünür. Bastığın tuşlar izlenmez.")
                : isSeen ? Text.Get(isStreaming ? "Kameran oyununu örtmez, videoda ve yayında görünür. Bastığın tuşlar izlenmez." : "Kameran oyununu örtmez, yalnızca videoda görünür. Bastığın tuşlar izlenmez.")
                : Text.Get("Oyunun üstünde yalnızca küçük bir kayıt işareti durur; bastığın tuşlar izlenmez.");
            if (!on) return;
            bool isSmall = kind == RecordingKind.Window, isFree = isCharacter && !character.Character.HasCard;
            double shorter = Math.Min(Place.Width, Place.Height), side = Math.Max(isSmall ? 34 : 64, shorter * 0.245), edge = isSmall ? 7 : shorter * 0.04;
            Ui.At(bubble, Place.Right - edge - side, Place.Bottom - (isFree ? 0 : edge) - side, side, side);
            Ui.Show(shade, !isFree);
            Ui.Show(ring, !isFree);
            shade.Margin = new Thickness(-side * 0.04, -side * 0.02, -side * 0.04, -side * 0.06);
            ring.StrokeThickness = isSmall ? 2 : 2.5;
            ring.Margin = new Thickness(isCharacter ? -ring.StrokeThickness : -1);
            bubble.Clip = isSmall && gallery.Scrolls ? new RectangleGeometry(new Rect(-side / 2, WindowGallery.Window.Top - bubble.Margin.Top, side * 2, WindowGallery.Window.Height)) : null;
            // While the camera is off, its last picture would look as if it were on.
            Ui.Show(face, !isCharacter && camera.State == CameraState.Showing);
            Ui.Show(bubbleSign, !isCharacter && camera.State != CameraState.Showing);
            camera.Picture.Rows = Rows(Math.Max(side, 52));
        }

        /// <summary>Only a stream has a director, and only one with somebody to be seen and heard.</summary>
        void ShowDirector()
        {
            bool isSomebody = character.Character != null || camera.State != CameraState.Off && camera.State != CameraState.Missing, on = Settings.Shared.LiveDirector;
            bool isWanted = isStreaming && isSomebody && kind != RecordingKind.Camera && !Place.IsEmpty;
            foreach (ToggleButton b in new[] { director, gallery.Director })
            {
                b.IsChecked = on && hasMicrophone;
                b.IsEnabled = hasMicrophone;
                b.Opacity = hasMicrophone ? 1 : 0.6;
                Ui.Explain(b, hasMicrophone ? Text.Get("Konuşunca büyür, oyun kızışınca köşeye çekilir, bağırınca öne çıkar. Yayın bunun için bir saniye geriden gider.") : Text.Get("Önce mikrofonu aç"));
            }
            Ui.Show(gallery.Director, isWanted);
            Ui.Show(director, isWanted && kind != RecordingKind.Window);
            if (isWanted) Ui.At(director, Place.X + 16, Place.Y + 16);
        }

        /// <summary>So that everybody sees at once what the switch is about.</summary>
        void ComeForward()
        {
            if (!SystemParameters.ClientAreaAnimation) return;
            DoubleAnimationUsingKeyFrames way = new DoubleAnimationUsingKeyFrames();
            SineEase ease = new SineEase { EasingMode = EasingMode.EaseInOut };
            way.KeyFrames.Add(new EasingDoubleKeyFrame(1.45, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0.5)), ease));
            way.KeyFrames.Add(new EasingDoubleKeyFrame(1.45, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(1.5)), ease));
            way.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(2)), ease));
            way.FillBehavior = FillBehavior.Stop;
            forward.BeginAnimation(ScaleTransform.ScaleXProperty, way);
            forward.BeginAnimation(ScaleTransform.ScaleYProperty, way);
        }

        void Say(string glyph, string title, string note, bool settings = false)
        {
            messageSign.Text = glyph;
            messageTitle.Text = title;
            messageNote.Text = note ?? "";
            Ui.Show(messageNote, note != null);
            Ui.Show(openSettings, settings);
            Ui.Show(message, true);
        }

        void ShowMessage()
        {
            Ui.Show(message, false);
            Ui.Show(spinner, false);
            if (!isListed) return;
            if (kind == RecordingKind.Window)
            {
                if (windows.Count == 0) Say(Glyph.Window, Text.Get("Kaydedilebilecek açık pencere yok"), Text.Get("Kaydetmek istediğin programı aç. Simge durumundaki pencereler burada görünmez."));
                return;
            }
            if (kind != RecordingKind.Camera)
            {
                if (source != null) return;
                if (kind == RecordingKind.Game && isMinimized) Say(Glyph.Game, Text.Get("Oyunun penceresi simge durumunda"), Text.Get("Görev çubuğundan geri getir, sonra buraya dön."));
                else if (kind == RecordingKind.Game) Say(Glyph.Game, Text.Get("Oyunun penceresi artık açık değil"), Text.Get("Yukarıdan başka bir pencere ya da ekran seç."));
                else Say(Glyph.Display, Text.Get("Ekran bulunamadı."), null);
                return;
            }
            switch (camera.State)
            {
                case CameraState.Off:
                    if (hasCameras) Ui.Show(spinner, true);
                    else Say(Glyph.Video, Text.Get("Kamera bulunamadı"), Text.Get("Bir kamera bağla; Kadraj onu kendiliğinden görür."));
                    break;
                case CameraState.Missing:
                case CameraState.NotConnected:
                    Say(Glyph.Video, Text.Get("Kamera bağlı değil"), Text.Get("Kamerayı bağla ya da aşağıdan başka bir kamera seç."));
                    break;
                case CameraState.NoPermission:
                    Say(Glyph.Lock, Text.Get("Kamera izni yok"), Text.Get("Windows, programların kamerayı kullanmasına izin vermiyor."), true);
                    break;
                case CameraState.Busy:
                    Say(Glyph.Video, Text.Get("Kamera açılamadı"), Text.Get("Başka bir program onu kullanıyor olabilir."));
                    break;
                case CameraState.Paused:
                    Say(Glyph.Pause, Text.Get("Kamera duraklatıldı"), Text.Get("Pencereye dönünce yeniden açılır"));
                    break;
                case CameraState.Opening:
                    Ui.Show(spinner, true);
                    break;
            }
        }

        void Shine()
        {
            if (Lit == null) return;
            if (kind == RecordingKind.Camera)
            {
                if (snapshot == null && camera.State == CameraState.Showing && !snapshotTimer.IsEnabled) snapshotTimer.Start();
                Lit(snapshot, Place);
            }
            else Lit(views.Of(source), kind == RecordingKind.Window ? new Rect(Edge, Edge, Wide - 2 * Edge, High - 2 * Edge) : Place);
        }
    }
}
