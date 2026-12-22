using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Kadraj.Design;
using Kadraj.Interop;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Characters
{
    /// <summary>
    /// A character in a window. Its card is as large as the element; the ears look out above it and the paws a little below,
    /// so there should be some room (about a fifth and a tenth of its height). Without its card it reaches a little beyond both
    /// sides as well. It blinks, looks at the mouse, and speaks along with a sound level that somebody else measures. It only
    /// moves while it can be seen: in a window that floats above all others always, in the other ones while Kadraj is in front.
    /// </summary>
    sealed class CharacterView : FrameworkElement
    {
        /// <summary>The room that the picture has beyond the card, in parts of its height; at the sides only without a card</summary>
        public const double Above = 0.26, Below = 0.12, Beside = 0.26;
        /// <summary>The mouse moves on a piece of the screen that is so many units wide and high, with the character in its middle.</summary>
        const double Wide = 1900, High = 1200;

        /// <summary>Friendly, and not straight ahead: for a picture that stands still</summary>
        static readonly CharacterPose rest = new CharacterPose { Turn = 0.10, Tilt = 0.045, Nod = 0.015, Smile = 0.55, Breath = 0.5, GazeX = -0.12 };

        readonly DispatcherTimer timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
        readonly Stopwatch clock = new Stopwatch();
        readonly LiveVoice voice = new LiveVoice();
        CharacterMind mind;
        CharacterStyle character;
        double radius = double.NaN, ground = double.NaN;
        string folder;
        bool isStill, isDrawing, isStale = true;
        WriteableBitmap picture;
        Rect place;
        long done;
        double peak = -1, heardAt;

        public CharacterView()
        {
            IsHitTestVisible = false;
            timer.Tick += delegate { Go(); };
            IsVisibleChanged += delegate { Update(); };
        }

        /// <summary>Null: nobody, and nothing to see.</summary>
        public CharacterStyle Character
        {
            get { return character; }
            set
            {
                if (Json.Same(character, value)) return;
                character = Json.Copy(value);
                if (character == null) picture = null;
                Expire();
            }
        }

        /// <summary>That of a recording, if it is one of the user's own and may only be there.</summary>
        public string Folder
        {
            get { return folder; }
            set
            {
                if (folder == value) return;
                folder = value;
                if (character != null && character.Own != null) Expire();
            }
        }

        /// <summary>That of the corners of its card. Without one it is as round as can be.</summary>
        public double Radius
        {
            get { return radius; }
            set
            {
                if (radius.Equals(value)) return;
                radius = value;
                Expire();
            }
        }

        /// <summary>
        /// For somebody without a card: so far below this element (units) is the edge on which they stand. At 0 it cuts them off,
        /// as the edge of a video does. NaN: there is none near, and their body ends in an arc.
        /// </summary>
        public double Ground
        {
            get { return ground; }
            set
            {
                if (ground.Equals(value)) return;
                ground = value;
                if (character != null && !character.HasCard) Expire();
            }
        }

        /// <summary>One picture that does not move: for lists and buttons.</summary>
        public bool IsStill
        {
            get { return isStill; }
            set
            {
                if (isStill == value) return;
                isStill = value;
                Expire();
            }
        }

        /// <summary>
        /// How loud the microphone is: the loudest sample since the last time (0 ... 1), as often as it is measured.
        /// Negative: nobody listens. When nothing more comes the mouth closes.
        /// </summary>
        public void Hear(double loudest)
        {
            peak = loudest;
            heardAt = clock.Elapsed.TotalSeconds;
        }

        /// <summary>For tests: what is seen, how it was meant, and how often it has been drawn.</summary>
        public BitmapSource Picture { get { return picture; } }
        public bool HasPicture { get { return picture != null && !isStale; } }
        public CharacterPose Pose { get; private set; }
        public int Drawn { get; private set; }

        /// <summary>It is the same one, but its pictures are not.</summary>
        public void Renew()
        {
            if (character != null) Expire();
        }

        void Expire()
        {
            isStale = true;
            InvalidateVisual();
            Update();
        }

        protected override void OnRenderSizeChanged(SizeChangedInfo info)
        {
            base.OnRenderSizeChanged(info);
            Expire();
        }

        protected override void OnDpiChanged(DpiScale before, DpiScale now)
        {
            base.OnDpiChanged(before, now);
            Expire();
        }

        bool CanBeSeen { get { return IsVisible && character != null && ActualWidth >= 4 && ActualHeight >= 4; } }

        void Update()
        {
            bool moves = CanBeSeen && !isStill;
            if (moves && !timer.IsEnabled)
            {
                clock.Start();
                mind = mind ?? new CharacterMind(false);
                done = Now;
            }
            timer.IsEnabled = moves;
            if (moves && isStale) Go();
            else if (CanBeSeen && isStale && !isDrawing) Order(rest);
        }

        long Now { get { return (long)(clock.Elapsed.TotalSeconds * CharacterMind.Rate); } }

        /// <summary>Somebody who has switched off movements in Windows only sees the mouth move.</summary>
        static bool IsCalm { get { return !SystemParameters.ClientAreaAnimation; } }

        /// <summary>
        /// Whoever works in another program has the windows of Kadraj behind that. While something is recorded no window of Kadraj
        /// has the focus, and yet the character on the desktop is what the user speaks through.
        /// </summary>
        bool IsLookedAt
        {
            get
            {
                Window own = Window.GetWindow(this);
                if (own == null || own.Topmost || Application.Current == null) return true;
                if (KadrajWindow.IsTest) return KadrajWindow.PretendsFocus;
                foreach (Window w in Application.Current.Windows) if (w.IsActive) return true;
                return false;
            }
        }

        /// <summary>The next picture</summary>
        void Go()
        {
            if (!CanBeSeen || isDrawing || !isStale && !IsLookedAt) return;
            long now = Now;
            int due = (int)Math.Min(CharacterMind.Rate / 4, now - done);
            done = now;
            Vec? pointer = Pointer();
            CharacterMoment m = new CharacterMoment();
            for (int i = Math.Max(1, due); i > 0; i--) m = mind.Next(Mouth(), pointer, false, false);
            CharacterPose pose = m.Seen(new Area(-Wide / 2, -High / 2, Wide / 2, High / 2), new Area(-ActualWidth / 2, -ActualHeight / 2, ActualWidth / 2, ActualHeight / 2));
            if (IsCalm) pose = new CharacterPose { Open = pose.Open, Wide = pose.Wide, Teeth = pose.Teeth, Speaks = pose.Speaks, Smile = rest.Smile, Breath = rest.Breath };
            Order(pose);
        }

        /// <summary>A level says how loud somebody is and nothing about their lips: so these move a little by themselves.</summary>
        Mouth Mouth()
        {
            double now = clock.Elapsed.TotalSeconds;
            if (!(peak > 0) || now - heardAt > 0.3) return voice.Of(new VoiceStep { Level = -100, Hiss = -40 });
            // Loudest samples are higher than what one hears as loudness.
            Mouth m = voice.Of(new VoiceStep { Level = (float)(20 * Math.Log10(Math.Min(1, peak)) - 9), Hiss = -40 });
            m.Wide = 0.5 * Math.Sin(now * 9.1) * Math.Sin(now * 3.7);
            return m;
        }

        /// <summary>Where the mouse is around this element; null: nobody knows.</summary>
        Vec? Pointer()
        {
            Desktop.PointI p;
            if (KadrajWindow.IsTest || PresentationSource.FromVisual(this) == null || !Desktop.GetCursorPos(out p)) return null;
            Point at = PointFromScreen(new Point(p.X, p.Y));
            return new Vec(0.5 + (at.X - ActualWidth / 2) / Wide, 0.5 + (at.Y - ActualHeight / 2) / High).Clamp01();
        }

        void Order(CharacterPose pose)
        {
            double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            int width = (int)Math.Round(ActualWidth * scale), height = (int)Math.Round(ActualHeight * scale), above = (int)Math.Ceiling(height * Above), below = (int)Math.Ceiling(height * Below);
            if (width < 4 || height < 4) return;
            bool isFree = !character.HasCard;
            int beside = isFree ? (int)Math.Ceiling(height * Beside) : 0, wide = beside + width + beside;
            if (isFree && ground >= 0) below = Math.Min(below, (int)Math.Round(ground * scale));
            double round = Math.Min(width, height) / 2.0;
            Rect where = new Rect(-beside / scale, -above / scale, wide / scale, (above + height + below) / scale);
            isDrawing = true;
            isStale = false;
            Pose = pose;
            CharacterStudio.Draw(new CharacterStudio.Order
            {
                Who = character, Folder = folder, Pose = pose, Width = wide, Height = above + height + below, Card = new Area(beside, above, beside + width, above + height),
                Radius = double.IsNaN(radius) ? round : Math.Min(round, radius * scale),
                Done = pixels => Dispatcher.BeginInvoke(DispatcherPriority.Render, (Action)delegate { Take(pixels, wide, above + height + below, where); })
            });
        }

        void Take(byte[] pixels, int width, int height, Rect where)
        {
            isDrawing = false;
            if (pixels != null && character != null)
            {
                bool isNew = picture == null || picture.PixelWidth != width || picture.PixelHeight != height;
                if (isNew) picture = new WriteableBitmap(width, height, 96, 96, PixelFormats.Pbgra32, null);
                picture.WritePixels(new Int32Rect(0, 0, width, height), pixels, width * 4, 0);
                Drawn++;
                if (isNew || where != place) InvalidateVisual();
                place = where;
            }
            // Something else is wanted by now.
            if (isStale) Update();
        }

        protected override void OnRender(DrawingContext d)
        {
            if (character == null || ActualWidth < 4 || ActualHeight < 4) return;
            if (picture != null)
            {
                d.DrawImage(picture, place);
                return;
            }
            // The first picture takes a moment. Its card is there already, if it has one.
            if (!character.HasCard) return;
            double round = Math.Min(ActualWidth, ActualHeight) / 2;
            if (!double.IsNaN(radius)) round = Math.Min(round, radius);
            d.DrawRoundedRectangle(GroundOf(Cast.LookOf(character)), null, new Rect(RenderSize), round, round);
        }

        /// <summary>The card without anybody on it</summary>
        internal static Brush GroundOf(Colouring colour)
        {
            return new LinearGradientBrush(ToColor(colour.Top), ToColor(colour.Bottom), 90);
        }

        static Color ToColor(Rgba c)
        {
            return Color.FromRgb((byte)Math.Round(c.R * 255), (byte)Math.Round(c.G * 255), (byte)Math.Round(c.B * 255));
        }
    }
}
