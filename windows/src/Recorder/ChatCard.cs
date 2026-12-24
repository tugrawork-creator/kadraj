using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Interop;
using Kadraj.Live;

namespace Kadraj.Recorder
{
    /// <summary>Whether the chat of the stream is seen over the game: whose, in which corner, and who may ask for clips there.</summary>
    sealed class ChatCard : FoldCard
    {
        static Settings Settings { get { return Settings.Shared; } }

        readonly Window window;
        readonly ToggleButton power;
        readonly TextBox channel = new TextBox { MaxLength = 200, Height = 44, Padding = new Thickness(40, 0, 44, 0) };
        readonly TextBlock note = Ui.Note("", 13);
        readonly Button page;

        public ChatCard(Window window) : this(window, Ui.Column(0), Ui.Switch(Text.Get("Twitch sohbetini göster"), Settings.Shared.Chat, null)) { }

        ChatCard(Window window, Stack rows, ToggleButton power) : base(Glyph.Chat, Text.Get("Twitch Sohbeti"), power, false, rows)
        {
            this.window = window;
            this.power = power;
            power.Content = null;
            power.Click += delegate { Switch(power.IsChecked == true); };
            rows.Margin = new Thickness(14, 0, 14, 12);

            AutomationProperties.SetName(channel, Text.Get("Twitch kanalının adı"));
            Look.SetPlaceholder(channel, Text.Get("Twitch kanalının adı"));
            channel.Text = Settings.ChatChannel;
            channel.TextChanged += delegate { Describe(); };
            channel.LostKeyboardFocus += delegate { Keep(); };
            channel.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                // Not to the button of the window: that would begin.
                if (e.Key != Key.Enter) return;
                e.Handled = true;
                Keep();
            };
            TextBlock at = Ui.Margin(Ui.Text("@", 16, FontWeights.Bold), 15, 0, 0, 1);
            Theme.Paint(at, TextBlock.ForegroundProperty, Theme.Text2);
            at.HorizontalAlignment = HorizontalAlignment.Left;
            at.VerticalAlignment = VerticalAlignment.Center;
            at.IsHitTestVisible = false;
            Grid name = new Grid();
            name.Children.Add(channel);
            name.Children.Add(at);
            // What strangers write there is not Kadraj's, and whoever wants to report it does so where it was written.
            page = Ui.IconButton(Glyph.Outside, Text.Get("Sohbeti Twitch'te aç, uygunsuz mesajı orada bildir"), OpenPage);
            page.HorizontalAlignment = HorizontalAlignment.Right;
            page.VerticalAlignment = VerticalAlignment.Center;
            name.Children.Add(Ui.Margin(page, 0, 0, 6, 0));

            Segments corner = new Segments(new[] { Text.Get("Sol üst"), Text.Get("Sağ üst"), Text.Get("Sol alt"), Text.Get("Sağ alt") }, Math.Max(0, Math.Min(3, Settings.ChatCorner))) { Width = 184, Height = 40 };
            for (int i = 0; i < 4; i++) corner.ShowCorner(i, i);
            corner.Changed += delegate(int i) { Settings.ChatCorner = i; };

            Picker clips = new Picker(true) { HorizontalAlignment = HorizontalAlignment.Right };
            clips.Items.Add(Text.Get("Kimse"));
            clips.Items.Add(Text.Get("Yetkililer"));
            clips.Items.Add(Text.Get("Aboneler"));
            clips.Items.Add(Text.Get("Herkes"));
            clips.SelectedIndex = Math.Max(0, Array.IndexOf(ChatOptions.Clippers, Settings.ChatClips));
            clips.SelectionChanged += delegate { if (clips.SelectedIndex >= 0) Settings.ChatClips = ChatOptions.Clippers[clips.SelectedIndex]; };
            AutomationProperties.SetName(clips, Text.Get("!klip yazabilenler"));
            Stack who = Ui.Row(8, Ui.Stretch(Ui.Middle(Ui.Text(Text.Get("!klip yazabilenler"), 14.5, FontWeights.Bold))), clips);
            Ui.Explain(who, Text.Get("Biri sohbete !klip yazınca o an kaydında işaretlenir ya da klip olur, en fazla 30 saniyede bir. Yetkililer: sen, moderatörlerin ve VIP'lerin."));

            note.LineHeight = 18;
            rows.Children.Add(name);
            rows.Children.Add(Ui.Margin(Ui.Row(8, Ui.Stretch(Ui.Middle(Ui.Text(Text.Get("Yeri"), 14.5, FontWeights.Bold))), corner), 3, 10, 0, 0));
            rows.Children.Add(Ui.Margin(who, 3, 6, 0, 0));
            rows.Children.Add(Ui.Margin(note, 3, 5, 3, 0));
            note.Text = Text.Get("Sen görürsün, izleyicin görmez. Oyun “kenarlıksız pencere” kipinde olmalı. Mesajları Twitch kullanıcıları yazar, Kadraj süzmez.");
            Describe();
        }

        void Keep()
        {
            string name = TwitchChat.ChannelOf(channel.Text);
            // What is no name stays in the field, so that the user can put it right.
            if (name == null && channel.Text.Trim().Length > 0) return;
            Settings.ChatChannel = name ?? "";
            if (channel.Text != Settings.ChatChannel) channel.Text = Settings.ChatChannel;
            Describe();
        }

        void Switch(bool on)
        {
            Settings.Chat = on;
            power.IsChecked = on;
            IsOpen = on;
            Describe();
            if (on && channel.Text.Length == 0 && !KadrajWindow.IsTest) channel.Focus();
        }

        void OpenPage()
        {
            string name = TwitchChat.ChannelOf(channel.Text);
            if (name == null) return;
            string wanted = TwitchChat.Page(name);
            try
            {
                Outside.Open(wanted);
            }
            catch (Win32Exception e)
            {
                Dialog.Tell(window, Text.Get("Tarayıcı açılamadı"), e.Message + "\n\n" + wanted);
            }
        }

        protected override void OnHeader()
        {
            if (Settings.Chat) IsOpen = !IsOpen;
            else Switch(true);
        }

        /// <param name="isStreaming">Whether the stream goes to Twitch</param>
        public void Show(bool isStreaming)
        {
            Ui.Show(this, isStreaming);
            if (!isStreaming) IsOpen = false;
        }

        protected override void Describe()
        {
            string name = TwitchChat.ChannelOf(channel.Text);
            if (page != null) page.IsEnabled = name != null;
            Second.Text = !Settings.Chat ? Text.Get("Oyunun üstünde, yalnızca sana") : name != null ? "@" + name : channel.Text.Trim().Length > 0 ? Text.Get("Bu bir kanal adı değil") : Text.Get("Kanal adını yaz");
            if (Settings.Chat && !IsOpen) Second.Inlines.Add(new Run("  " + Glyph.ChevronDown) { FontFamily = Theme.Icons, FontSize = 9 });
        }

        /// <summary>False after telling the user that it is not known whose chat they want to see.</summary>
        public bool IsReady()
        {
            Keep();
            if (!Settings.Chat || Visibility != Visibility.Visible || TwitchChat.ChannelOf(channel.Text) != null) return true;
            Dialog.Tell(window, Text.Get("Kimin sohbeti görünsün?"), Text.Get("Twitch sohbeti açık, ama kanalının adı eksik. Adını yaz ya da sohbeti kapat."));
            IsOpen = true;
            channel.Focus();
            return false;
        }

        /// <summary>What was chosen here, for one stream; null: no chat.</summary>
        public ChatOptions Chosen()
        {
            if (!Settings.Chat || Visibility != Visibility.Visible) return null;
            string name = TwitchChat.ChannelOf(Settings.ChatChannel);
            return name == null ? null : new ChatOptions { Channel = name, Corner = Math.Max(0, Math.Min(3, Settings.ChatCorner)), Clips = Settings.ChatClips };
        }
    }
}
