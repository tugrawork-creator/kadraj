using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Editor;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Highlights
{
    /// <summary>
    /// The clip that is looked at, as it will be made. It floats in its own light; a click on it plays it or stops it. Below its
    /// edge there is room for what has just happened to it.
    /// </summary>
    sealed class HighlightStage : Panel
    {
        /// <summary>From the picture to the edges of the well, as in the editor</summary>
        public const double Side = 22, Above = 20, Below = 12;
        const double Corner = 10, PlaySize = 72;
        /// <summary>So far the light reaches beyond the picture.</summary>
        const double Reach = 110;

        readonly PreviewPlayer preview;
        readonly ClipPlayer player;
        readonly Project recording;
        readonly ImageBrush picture = new ImageBrush { Stretch = Stretch.Fill };
        readonly AmbientLight light;
        readonly Border shadow, news, note;
        readonly Rectangle screen;
        readonly Button play;
        readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(0.5) };
        UIElement message;
        /// <summary>It has been played before: nobody has to be told any more that a click on the picture does it.</summary>
        bool isHeld, wasPlayed;
        /// <summary>The news is about the clip that is seen.</summary>
        bool isOfClip;
        /// <summary>So long the news is still to be seen (seconds)</summary>
        double left;
        /// <summary>The window was not in front a moment ago.</summary>
        bool wasAway;

        /// <summary>The news has been seen long enough.</summary>
        public event Action NewsSeen;

        /// <param name="recording">Its shape is that of the picture until there is a clip.</param>
        public HighlightStage(Project recording, PreviewPlayer preview, ClipPlayer player)
        {
            this.recording = recording;
            this.preview = preview;
            this.player = player;
            light = new AmbientLight(preview, Reach);
            // The shadow is a thing of its own, so that it is not drawn anew with every picture.
            shadow = new Border
            {
                Background = Brushes.Black, CornerRadius = new CornerRadius(Corner), CacheMode = new BitmapCache(), IsHitTestVisible = false,
                Effect = new DropShadowEffect { BlurRadius = 40, ShadowDepth = 12, Direction = 270, Opacity = 0.5, Color = Colors.Black }
            };
            screen = new Rectangle { RadiusX = Corner, RadiusY = Corner, Fill = picture, Cursor = Cursors.Hand };
            RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.Linear);
            screen.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                e.Handled = true;
                player.Toggle();
            };
            play = Ui.IconButton(Glyph.Play, Text.Get("Oynat (Boşluk)"), player.Play, "RoundButton", 28);
            play.Width = play.Height = PlaySize;
            // There is another one below the picture.
            play.Focusable = false;
            play.Background = Theme.Brush(0xD90B0B0B);
            play.BorderBrush = Finder.GlassEdge;
            play.BorderThickness = new Thickness(1);
            Look.SetRadius(play, new CornerRadius(PlaySize / 2));
            note = Finder.Pill(null, new Thickness(16, 9, 18, 9));
            note.IsHitTestVisible = false;
            Ui.Show(note, false);
            news = Theme.Paint(new Border { CornerRadius = new CornerRadius(20), Padding = new Thickness(18, 12, 12, 12) }, Border.BackgroundProperty, Theme.Menu);
            news.SetResourceReference(EffectProperty, "Shadow");
            Ui.Show(news, false);
            foreach (UIElement e in new UIElement[] { light, shadow, screen, play, note, news }) Children.Add(e);
            timer.Tick += delegate
            {
                // Whoever comes back to the window has to find it there, and to read it.
                if (!IsSeen) wasAway = true;
                else if (wasAway)
                {
                    wasAway = false;
                    left = Math.Max(left, 6);
                }
                else if (left > 0) left -= timer.Interval.TotalSeconds;
                // Not while somebody is about to press its button. Whoever has clicked there has the keyboard there, too, but does not need it.
                else if (!news.IsMouseOver && !(news.IsKeyboardFocusWithin && InputManager.Current.MostRecentInputDevice is KeyboardDevice)) Quiet();
            };
            preview.Changed += Update;
            player.Changed += Update;
            Unloaded += delegate { timer.Stop(); };
            Update();
        }

        /// <summary>What is said instead of a picture; null = nothing.</summary>
        public UIElement Message
        {
            set
            {
                if (message == value) return;
                if (message != null) Children.Remove(message);
                message = value;
                if (value != null) Children.Insert(Children.IndexOf(note), value);
                Update();
            }
        }

        /// <summary>The clip is being made longer or shorter: nothing lies on the picture.</summary>
        public bool IsHeld
        {
            set
            {
                isHeld = value;
                news.Opacity = value ? 0 : 1;
                news.IsHitTestVisible = !value;
                Update();
            }
        }

        void Update()
        {
            wasPlayed |= player.IsPlaying;
            picture.ImageSource = preview.Picture;
            bool isThere = preview.Picture != null && player.Clip != null;
            Ui.Show(screen, isThere);
            Ui.Show(shadow, isThere);
            Ui.Show(light, isThere && !preview.IsSlow);
            Ui.Show(play, isThere && !wasPlayed && !isHeld);
            string problem = player.Clip == null ? null : preview.LoadError ?? preview.Issue;
            bool isWaiting = player.Clip != null && preview.IsLoading;
            Ui.Show(note, message == null && (problem != null || isWaiting));
            if (problem != null)
            {
                TextBlock words = Ui.Text(problem, 14, FontWeights.Bold, Theme.Warning);
                words.TextWrapping = TextWrapping.Wrap;
                words.MaxWidth = 460;
                note.Child = Ui.Row(10, Ui.Icon(Glyph.Warning, 16, Theme.Warning), words);
            }
            else if (isWaiting) note.Child = Ui.Row(12, new Spinner(18), Ui.Text(Text.Get("Önizleme hazırlanıyor…"), 14, null, Theme.Text2));
            else note.Child = null;
            InvalidateArrange();
        }

        // ------------------------------------------------------------------ What has just happened

        /// <summary>The window is in front. During a recording it is not even there.</summary>
        bool IsSeen
        {
            get
            {
                Window window = Window.GetWindow(this);
                return IsVisible && window != null && (window.IsActive || KadrajWindow.IsTest);
            }
        }

        /// <summary>What has just happened, and what can be done about it; to be told then.</summary>
        public UIElement Notice(string glyph, string title, string detail, params Button[] buttons)
        {
            return Notice(Ui.Icon(glyph, 18, glyph == Glyph.Warning ? Theme.Warning : glyph == Glyph.Check ? Theme.Good : Theme.Text), title, new[] { Ui.Note(detail, 13) }, buttons);
        }

        public UIElement Notice(UIElement sign, string title, TextBlock[] notes, params Button[] buttons)
        {
            // The words get what the rest leaves on the stage, but not more than one likes to read in a line.
            double widest = ActualWidth - 84;
            foreach (Button b in buttons)
            {
                b.Height = 40;
                b.FontFamily = Theme.Font;
                Look.SetRadius(b, new CornerRadius(20));
                b.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                widest -= b.DesiredSize.Width + 8;
            }
            widest = Math.Max(150, Math.Min(buttons.Length == 0 ? 400 : 320, widest));
            TextBlock t = Ui.Text(title, 14.5, FontWeights.Bold);
            t.MaxWidth = widest;
            t.HorizontalAlignment = HorizontalAlignment.Left;
            string all = title + ". " + string.Join(". ", notes.Select(n => n.Text));
            t.Loaded += delegate { Ui.Announce(t, all); };
            Stack words = Ui.Column(1, t);
            foreach (TextBlock note in notes)
            {
                note.MaxWidth = widest;
                // Not more than two lines of a name that somebody has given.
                note.MaxHeight = 2 * 18 + 1;
                note.TextTrimming = TextTrimming.CharacterEllipsis;
                note.HorizontalAlignment = HorizontalAlignment.Left;
                words.Children.Add(note);
            }
            Stack row = Ui.Row(14, sign, Ui.Margin(Ui.Middle(words), 0, 0, buttons.Length == 0 ? 10 : 6, 0));
            if (buttons.Length > 0) row.Children.Add(Ui.Middle(Ui.Row(8, buttons)));
            return row;
        }

        /// <param name="seconds">So long it is seen, not counting the time in which the window is not in front; 0 = until there is something newer</param>
        /// <param name="isOfClip">It is about the clip that is seen, and goes with it.</param>
        public void Tell(UIElement content, double seconds, bool isOfClip = false)
        {
            timer.Stop();
            wasAway = !IsSeen;
            left = seconds;
            this.isOfClip = isOfClip;
            news.Child = content;
            Ui.Show(news, true);
            news.BeginAnimation(OpacityProperty, null);
            InvalidateMeasure();
            if (seconds > 0) timer.Start();
        }

        /// <summary>Another clip is seen now. What was said about the last one would be taken for something about this one.</summary>
        public void Forget()
        {
            if (isOfClip) Quiet();
        }

        /// <summary>The news has been seen, or is not true any more.</summary>
        public void Quiet()
        {
            timer.Stop();
            isOfClip = false;
            if (news.Visibility != Visibility.Visible) return;
            UIElement last = news.Child;
            Ui.Fade(news, 0, 0.25, delegate
            {
                if (news.Child != last) return;
                Ui.Show(news, false);
                news.Child = null;
            });
            if (NewsSeen != null) NewsSeen();
        }

        /// <summary>What is said just now; null = nothing</summary>
        public UIElement Told { get { return news.Child; } }

        /// <summary>For the automatic tests</summary>
        public FrameworkElement News { get { return news; } }
        public FrameworkElement Note { get { return note; } }
        public Rect Place { get; private set; }

        // ------------------------------------------------------------------ Places

        protected override Size MeasureOverride(Size available)
        {
            foreach (UIElement e in InternalChildren) e.Measure(available);
            return new Size();
        }

        protected override Size ArrangeOverride(Size final)
        {
            // Whole pixels of the display
            double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            int width = (int)Math.Floor(Math.Max(2, final.Width - 2 * Side) * scale), height = (int)Math.Floor(Math.Max(2, final.Height - Above - Below) * scale);
            preview.SetRoom(width, height);
            int w, h;
            PreviewPlayer.CanvasIn(player.Clip ?? recording, width, height, int.MaxValue, out w, out h);
            double left = Math.Round(Side * scale) + Math.Floor((width - w) / 2.0), top = Math.Round(Above * scale) + Math.Floor((height - h) / 2.0);
            Rect r = Place = new Rect(left / scale, top / scale, w / scale, h / scale);
            foreach (UIElement e in InternalChildren)
            {
                Size s = e.DesiredSize;
                double middle = r.Left + r.Width / 2;
                if (e == light) e.Arrange(Rect.Inflate(r, Reach, Reach));
                else if (e == play) e.Arrange(new Rect(middle - s.Width / 2, r.Top + (r.Height - s.Height) / 2, s.Width, s.Height));
                else if (e == note) e.Arrange(new Rect(middle - s.Width / 2, r.Top + (r.Height - s.Height) / 2, s.Width, s.Height));
                else if (e == news) e.Arrange(new Rect(Math.Max(0, middle - s.Width / 2), Math.Max(0, r.Bottom - s.Height - 16), Math.Min(final.Width, s.Width), s.Height));
                else if (e == message) e.Arrange(new Rect(final));
                else e.Arrange(r);
            }
            return final;
        }
    }

    /// <summary>
    /// The colours of the picture on the wall behind it, soft and a little later, as a screen lights up a dark room. It looks at
    /// a few hundred points of the picture, so it costs next to nothing.
    /// </summary>
    sealed class AmbientLight : FrameworkElement
    {
        /// <summary>So many colours are taken from the picture across and down, and so many points the light itself has.</summary>
        const int Taken = 10, Points = 56;
        const double Strength = 0.62;

        readonly PreviewPlayer preview;
        readonly double reach;
        readonly double[] shown = new double[Taken * Taken * 3], wanted = new double[Taken * Taken * 3];
        readonly byte[] pixels = new byte[Points * Points * 4];
        readonly WriteableBitmap light = new WriteableBitmap(Points, Points, 96, 96, PixelFormats.Pbgra32, null);
        readonly DispatcherTimer timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(90) };
        readonly Random random = new Random(3);
        bool isSettled;

        public AmbientLight(PreviewPlayer preview, double reach)
        {
            this.preview = preview;
            this.reach = reach;
            IsHitTestVisible = false;
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.Linear);
            Action<int, double> wake = delegate
            {
                isSettled = false;
                if (IsVisible) timer.Start();
            };
            preview.Shown += wake;
            timer.Tick += delegate { Step(); };
            IsVisibleChanged += delegate
            {
                if (IsVisible) wake(0, 0);
                else timer.Stop();
            };
            Unloaded += delegate
            {
                timer.Stop();
                preview.Shown -= wake;
            };
        }

        protected override void OnRender(DrawingContext d)
        {
            d.DrawImage(light, new Rect(RenderSize));
        }

        void Step()
        {
            WriteableBitmap picture = preview.Picture;
            if (picture == null || ActualWidth <= 2 * reach || ActualHeight <= 2 * reach) return;
            if (isSettled)
            {
                timer.Stop();
                return;
            }
            Take(picture);
            double most = 0;
            for (int i = 0; i < shown.Length; i++)
            {
                double step = (wanted[i] - shown[i]) * 0.22;
                shown[i] += step;
                most = Math.Max(most, Math.Abs(step));
            }
            Draw();
            isSettled = most < 0.15;
        }

        /// <summary>The average colour of each field of the picture</summary>
        unsafe void Take(WriteableBitmap picture)
        {
            const int points = 4;
            byte* first = (byte*)picture.BackBuffer;
            int stride = picture.BackBufferStride, width = picture.PixelWidth, height = picture.PixelHeight;
            double[] raw = new double[wanted.Length];
            for (int n = 0; n < Taken * Taken; n++)
            {
                double b = 0, g = 0, r = 0;
                for (int k = 0; k < points * points; k++)
                {
                    int x = (int)((n % Taken + (k % points + 0.5) / points) / Taken * width), y = (int)((n / Taken + (k / points + 0.5) / points) / Taken * height);
                    byte* p = first + y * stride + x * 4;
                    b += p[0];
                    g += p[1];
                    r += p[2];
                }
                raw[n * 3] = b / (points * points);
                raw[n * 3 + 1] = g / (points * points);
                raw[n * 3 + 2] = r / (points * points);
            }
            // Each field takes something from its neighbours, and all of it is a little more colourful than the picture.
            for (int n = 0; n < Taken * Taken; n++)
            {
                double b = 0, g = 0, r = 0, all = 0;
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int x = n % Taken + dx, y = n / Taken + dy;
                        if (x < 0 || y < 0 || x >= Taken || y >= Taken) continue;
                        double share = (2 - Math.Abs(dx)) * (2 - Math.Abs(dy));
                        int i = (y * Taken + x) * 3;
                        b += raw[i] * share;
                        g += raw[i + 1] * share;
                        r += raw[i + 2] * share;
                        all += share;
                    }
                b /= all;
                g /= all;
                r /= all;
                double gray = 0.11 * b + 0.59 * g + 0.3 * r;
                wanted[n * 3] = gray + (b - gray) * 1.45;
                wanted[n * 3 + 1] = gray + (g - gray) * 1.45;
                wanted[n * 3 + 2] = gray + (r - gray) * 1.45;
            }
        }

        void Draw()
        {
            double width = ActualWidth - 2 * reach, height = ActualHeight - 2 * reach;
            for (int y = 0; y < Points; y++)
            {
                double py = (y + 0.5) / Points * ActualHeight - reach, dy = Math.Max(0, Math.Max(-py, py - height));
                int row;
                double ty = Between(py / height, out row);
                for (int x = 0; x < Points; x++)
                {
                    double px = (x + 0.5) / Points * ActualWidth - reach, dx = Math.Max(0, Math.Max(-px, px - width));
                    double far = Math.Min(1, Math.Sqrt(dx * dx + dy * dy) / (reach * 0.94)), alpha = (1 - far) * (1 - far) * Strength;
                    int column;
                    double tx = Between(px / width, out column);
                    int a = (row * Taken + column) * 3, below = Taken * 3, at = (y * Points + x) * 4;
                    // A trace of noise, so that no bands show
                    double noise = random.NextDouble() - 0.5;
                    for (int c = 0; c < 3; c++)
                    {
                        double top = shown[a + c] + (shown[a + 3 + c] - shown[a + c]) * tx, bottom = shown[a + below + c] + (shown[a + below + 3 + c] - shown[a + below + c]) * tx;
                        pixels[at + c] = (byte)Math.Max(0, Math.Min(255 * alpha, (top + (bottom - top) * ty) * alpha + noise + 0.5));
                    }
                    pixels[at + 3] = (byte)(255 * alpha + 0.5);
                }
            }
            light.WritePixels(new Int32Rect(0, 0, Points, Points), pixels, Points * 4, 0);
        }

        /// <summary>Between which two fields a place in the picture lies, and how far.</summary>
        static double Between(double place, out int field)
        {
            double at = Maths.Clamp(place * Taken - 0.5, 0, Taken - 1.0001);
            field = (int)at;
            double t = at - field;
            return t * t * (3 - 2 * t);
        }
    }
}
