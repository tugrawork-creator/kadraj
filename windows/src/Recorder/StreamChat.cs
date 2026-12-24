using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Kadraj.App;
using Kadraj.Capture;
using Kadraj.Design;
using Kadraj.Interop;
using Kadraj.Live;

namespace Kadraj.Recorder
{
    /// <summary>The chat of a stream: whose, where it stands, and who gets a clip by asking for it there.</summary>
    sealed class ChatOptions
    {
        public const string Nobody = "nobody", Trusted = "trusted", Subscribers = "subscribers", Everybody = "everybody";
        public static readonly string[] Clippers = { Nobody, Trusted, Subscribers, Everybody };

        /// <summary>See TwitchChat.ChannelOf</summary>
        public string Channel;
        /// <summary>0 = top left, 1 = top right, 2 = bottom left, 3 = bottom right</summary>
        public int Corner;
        /// <summary>One of Clippers</summary>
        public string Clips = Trusted;

        public bool MayClip(ChatRank rank)
        {
            return Clips == Everybody || Clips == Subscribers && rank >= ChatRank.Subscriber || Clips == Trusted && rank == ChatRank.Trusted;
        }
    }

    /// <summary>
    /// What is seen of a chat, and the clips that viewers ask for. Does not know about windows. Thread of the interface.
    /// </summary>
    sealed class ChatRoom : IChatReader
    {
        /// <summary>More are never seen at once.</summary>
        public const int Most = 30;
        /// <summary>Seconds from one clip to the next, whoever asks</summary>
        public const double Pause = 30;

        readonly ChatOptions options;
        readonly Func<double> now;
        /// <summary>Makes a clip, or marks the moment; false: not right now.</summary>
        readonly Func<bool> clip;
        readonly Action said;
        double last = double.NegativeInfinity;

        /// <summary>The newest one last</summary>
        public readonly List<ChatMessage> Messages = new List<ChatMessage>();
        /// <summary>The message that got a clip last</summary>
        public ChatMessage Clipped;
        /// <summary>Goes up with every change.</summary>
        public int Version { get; private set; }

        /// <param name="now">Seconds, from any moment on</param>
        /// <param name="said">Called with every message; null = nobody counts them</param>
        public ChatRoom(ChatOptions options, Func<double> now, Func<bool> clip, Action said = null)
        {
            this.said = said;
            this.options = options;
            this.now = now;
            this.clip = clip;
        }

        public void Said(ChatMessage m)
        {
            Version++;
            Messages.Add(m);
            if (said != null) said();
            if (Messages.Count > Most) Messages.RemoveAt(0);
            if (!TwitchChat.IsClip(m.Text) || !options.MayClip(m.Rank) || now() - last < Pause || !clip()) return;
            last = now();
            Clipped = m;
        }

        public void TakenAway(string id)
        {
            Remove(m => m.Id == id);
        }

        public void Banned(string userId)
        {
            Remove(m => m.UserId == userId);
        }

        public void Cleared()
        {
            Remove(m => true);
        }

        void Remove(Predicate<ChatMessage> which)
        {
            if (Messages.RemoveAll(which) > 0) Version++;
        }
    }

    /// <summary>
    /// The chat over the game, for who has only one display. Clicks go through it, and it is in no picture: viewers do not
    /// see it. It is as high as what stands in it, and grows away from its corner.
    /// </summary>
    sealed class ChatWindow : OverlayWindow
    {
        const double Wide = 340, High = 420, Lines = 3, LineHeight = 19;
        /// <summary>Seconds: so long a message is new, and so long the first word about the connection stays.</summary>
        const double Fresh = 25, Greeting = 6;

        readonly ChatOptions options;
        readonly TwitchChat chat;
        readonly ChatRoom room;
        readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        readonly StackPanel rows = new StackPanel();
        readonly TextBlock status = Ui.Text("", 13, FontWeights.Bold);
        readonly Border plate;
        readonly Dictionary<ChatMessage, FrameworkElement> shown = new Dictionary<ChatMessage, FrameworkElement>();
        readonly long begun = RecordingClock.Now;
        long opened;
        int version = -1;

        /// <param name="chat">Belongs to the window from now on.</param>
        /// <param name="clip">See ChatRoom</param>
        public ChatWindow(ChatOptions options, TwitchChat chat, Func<bool> clip, CaptureSource source, Action said = null) : base(Wide, High, source)
        {
            this.options = options;
            this.chat = chat;
            room = new ChatRoom(options, () => RecordingClock.Now / (double)RecordingClock.Second, clip, said);
            IsHitTestVisible = false;
            IsOnlySeen = Returns = true;
            Corner = 14;
            status.TextWrapping = TextWrapping.Wrap;
            Theme.Paint(status, TextBlock.ForegroundProperty, Theme.Text2);
            plate = new Border
            {
                CornerRadius = new CornerRadius(14), Padding = new Thickness(12, 8, 12, 9), Background = Theme.Brush(0xC809080B), Width = Wide,
                VerticalAlignment = options.Corner < 2 ? VerticalAlignment.Top : VerticalAlignment.Bottom, Child = Ui.Column(0, status, rows)
            };
            Content = plate;
            timer.Tick += delegate { Update(); };
            timer.Start();
            Update();
        }

        internal ChatRoom Room { get { return room; } }

        protected override Desktop.PointI Position(int width, int height)
        {
            // Below the sign in the upper right corner, and above what games have at the lower edge.
            int edge = (int)(10 * Scale), sign = (int)(48 * Scale);
            bool isRight = options.Corner % 2 == 1, isLow = options.Corner > 1;
            return new Desktop.PointI(isRight ? Area.Right - width - edge : Area.Left + edge, isLow ? Area.Bottom - height - sign : Area.Top + (isRight ? sign : edge));
        }

        protected override void OnClosed(EventArgs e)
        {
            timer.Stop();
            chat.Dispose();
            base.OnClosed(e);
        }

        internal void Update()
        {
            chat.Read(room);
            string text = About(chat.State);
            if (status.Text != text) status.Text = text;
            Ui.Show(status, text.Length > 0);
            if (version != room.Version) ShowMessages();
            version = room.Version;
            Ui.Show(plate, text.Length > 0 || rows.Children.Count > 0);
        }

        string About(ChatState state)
        {
            long now = RecordingClock.Now;
            if (state == ChatState.Open)
            {
                if (opened == 0) opened = now;
                return now - opened < Greeting * RecordingClock.Second && room.Messages.Count == 0 ? Text.Format("%@ sohbeti burada görünecek", options.Channel) : "";
            }
            opened = 0;
            return state == ChatState.Unknown ? Text.Format("Twitch'te %@ adında bir kanal bulunamadı", options.Channel)
                : state == ChatState.Reconnecting ? Text.Get("Sohbete yeniden bağlanılıyor…") : now - begun < RecordingClock.Second ? "" : Text.Get("Sohbete bağlanılıyor…");
        }

        void ShowMessages()
        {
            List<ChatMessage> gone = new List<ChatMessage>();
            foreach (ChatMessage m in shown.Keys) if (!room.Messages.Contains(m)) gone.Add(m);
            foreach (ChatMessage m in gone) Forget(m);
            foreach (ChatMessage m in room.Messages)
                if (!shown.ContainsKey(m))
                {
                    FrameworkElement row = RowOf(m, m == room.Clipped);
                    shown[m] = row;
                    rows.Children.Add(row);
                }
            // As many as have room, the newest ones.
            double free = High - plate.Padding.Top - plate.Padding.Bottom - (status.Visibility == Visibility.Visible ? 40 : 0), wide = Wide - plate.Padding.Left - plate.Padding.Right;
            for (int i = 0; i < room.Messages.Count - 1; i++)
            {
                rows.Measure(new Size(wide, double.PositiveInfinity));
                double high = 0;
                foreach (UIElement e in rows.Children) high += e.DesiredSize.Height;
                if (high <= free) break;
                ChatMessage oldest = room.Messages[i];
                FrameworkElement row;
                if (shown.TryGetValue(oldest, out row)) rows.Children.Remove(row);
            }
        }

        void Forget(ChatMessage m)
        {
            rows.Children.Remove(shown[m]);
            shown.Remove(m);
        }

        FrameworkElement RowOf(ChatMessage m, bool isClip)
        {
            TextBlock t = Ui.Text("", 14.5);
            t.TextWrapping = TextWrapping.Wrap;
            t.TextTrimming = TextTrimming.CharacterEllipsis;
            t.LineHeight = LineHeight;
            t.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            t.MaxHeight = Lines * LineHeight;
            t.Margin = new Thickness(0, 2, 0, 3);
            Brush color = new SolidColorBrush(Legible(m));
            color.Freeze();
            t.Inlines.Add(new Run(m.Name) { Foreground = color, FontWeight = FontWeights.Bold });
            t.Inlines.Add(new Run((m.IsAction ? " " : ": ") + m.Text) { FontStyle = m.IsAction ? FontStyles.Italic : FontStyles.Normal });
            FrameworkElement row = t;
            if (isClip)
            {
                TextBlock done = Ui.Text(Text.Get("Klip"), 12, FontWeights.Bold);
                Border sign = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(7, 1, 7, 2), Margin = new Thickness(0, 3, 7, 0), VerticalAlignment = VerticalAlignment.Top, Child = done };
                Theme.Paint(sign, Border.BackgroundProperty, Theme.Orange);
                done.Foreground = Theme.Brush(0xFF1A0D00);
                row = Ui.Row(0, sign, Ui.Stretch(t));
            }
            row.BeginAnimation(OpacityProperty, new DoubleAnimation(0.55, TimeSpan.FromSeconds(1.5)) { BeginTime = TimeSpan.FromSeconds(Fresh) });
            return row;
        }

        static readonly int[] colors = { 0xFF7F7F, 0x7FB2FF, 0x7FE08A, 0xFFC766, 0xC79BFF, 0x66DCD2, 0xFF9BD2, 0xE3E06A };

        /// <summary>The colour somebody has chosen, as light as it has to be on black. Who has none gets one by their name.</summary>
        internal static Color Legible(ChatMessage m)
        {
            int c = m.Color;
            if (c < 0)
            {
                uint sum = 0;
                foreach (char letter in m.Name) sum = sum * 31 + letter;
                c = colors[sum % colors.Length];
            }
            double r = c >> 16 & 255, g = c >> 8 & 255, b = c & 255;
            for (int i = 0; i < 20 && Light(r) * 0.2126 + Light(g) * 0.7152 + Light(b) * 0.0722 < 0.22; i++)
            {
                r += (255 - r) * 0.1;
                g += (255 - g) * 0.1;
                b += (255 - b) * 0.1;
            }
            return Color.FromRgb((byte)r, (byte)g, (byte)b);
        }

        static double Light(double v)
        {
            v /= 255;
            return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }
    }
}
