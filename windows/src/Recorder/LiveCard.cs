using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Editor;
using Kadraj.Live;

namespace Kadraj.Recorder
{
    /// <summary>Whether a recording is streamed as well, and where to: the service, its address and the key.</summary>
    sealed class LiveCard : FoldCard
    {
        static Settings Settings { get { return Settings.Shared; } }

        readonly Window window;
        readonly ToggleButton power;
        readonly Segments service;
        readonly TextBox address = new TextBox { MaxLength = 400, Height = 44, Padding = new Thickness(40, 0, 11, 0) };
        readonly SecretField key = new SecretField(Text.Get("Yayın anahtarı"), Text.Get("Yayın anahtarını yapıştır"), true);
        readonly Grid addressRow;
        readonly Border keptRow;
        readonly TextBlock note = Ui.Note("", 13);
        readonly Button page;
        /// <summary>The service whose address is in the field; what is typed there is kept for it when the field is left.</summary>
        string shownService;
        /// <summary>What has just been done with something that was pasted.</summary>
        string news;
        string forbidden;

        /// <summary>It was switched on or off, or goes somewhere else.</summary>
        public event Action Changed;

        public LiveCard(Window window) : this(window, Ui.Column(0)) { }

        LiveCard(Window window, Stack rows) : this(window, rows, Ui.Switch(Text.Get("Kaydederken canlı yayın yap"), Settings.Shared.Live, null)) { }

        LiveCard(Window window, Stack rows, ToggleButton power) : base(Glyph.Live, Text.Get("Canlı Yayın"), power, false, rows)
        {
            this.window = window;
            this.power = power;
            power.Content = null;
            power.Click += delegate { Switch(power.IsChecked == true); };
            rows.Margin = new Thickness(14, 0, 14, 12);

            service = new Segments(Array.ConvertAll(LiveServices.All, LiveServices.Name), Math.Max(0, Array.IndexOf(LiveServices.All, Settings.LiveService))) { Height = 40 };
            service.Explain(LiveServices.All.Length - 1, Text.Get("Başka bir yayın servisi ya da kendi sunucun"));
            service.Changed += delegate(int i)
            {
                Settings.LiveService = LiveServices.All[i];
                Show();
                if (Changed != null) Changed();
            };

            AutomationProperties.SetName(address, Text.Get("Sunucu adresi"));
            Look.SetPlaceholder(address, Text.Get("Sunucu adresini yapıştır"));
            address.TextChanged += delegate { ShowNote(); };
            // Not with every letter: a key at the end of what is pasted must reach neither the settings nor the screen. When the
            // field is left, and right after something is pasted (once it is in the field).
            address.LostKeyboardFocus += delegate { KeepAddress(); };
            DataObject.AddPastingHandler(address, delegate
            {
                Dispatcher.BeginInvoke(new Action(delegate { KeepAddress(); }), DispatcherPriority.Input);
            });
            // On to the key, and not to the button of the window: that would begin.
            address.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key != Key.Enter) return;
                e.Handled = true;
                if (KeepAddress() && key.Visibility == Visibility.Visible) key.Focus();
            };
            TextBlock globe = Ui.Margin(Ui.Icon(Glyph.Globe, 16, Theme.Text2), 14, 0, 0, 0);
            globe.HorizontalAlignment = HorizontalAlignment.Left;
            globe.IsHitTestVisible = false;
            addressRow = new Grid();
            addressRow.Children.Add(address);
            addressRow.Children.Add(globe);

            Ui.Explain(key, Text.Get("Yayın anahtarı, yayını senin kanalına bağlayan gizli şifredir. Kimseyle paylaşma."));
            key.Entered += delegate { KeepKey(); };
            // A key is never typed by hand. What was pasted is kept, also when the window is closed right after it.
            DataObject.AddPastingHandler(key, delegate
            {
                Dispatcher.BeginInvoke(new Action(delegate { KeepKey(); }), DispatcherPriority.Input);
            });
            Button change = Ui.Button(Text.Get("Değiştir"), delegate
            {
                Ui.Show(keptRow, false);
                Ui.Show(key, true);
                key.Focus();
            });
            change.Height = 40;
            change.FontSize = 13.5;
            change.Padding = new Thickness(12, 0, 12, 0);
            Look.SetRadius(change, new CornerRadius(10));
            Button forget = Ui.IconButton(Glyph.Delete, Text.Get("Anahtarı bu bilgisayardan sil"), delegate
            {
                LiveServices.ForgetKey(Settings.LiveService);
                Show();
                if (Changed != null) Changed();
            });
            forget.Width = forget.Height = 40;
            keptRow = new Border { Height = 48, CornerRadius = new CornerRadius(13), Padding = new Thickness(12, 0, 4, 0) };
            keptRow.Child = Ui.Row(8, Ui.Icon(Glyph.Lock, 16, Theme.Good), Ui.Stretch(Ui.Text(Text.Get("Anahtar kayıtlı"), 13.5, FontWeights.Bold)), Ui.Row(2, change, forget));
            Theme.Paint(keptRow, BackgroundProperty, Theme.Fill);

            page = Ui.Button("", OpenPage, "PlainButton");
            page.Height = 32;
            page.Padding = new Thickness(8, 0, 8, 0);
            page.FontWeight = FontWeights.Bold;
            page.HorizontalAlignment = HorizontalAlignment.Left;
            note.LineHeight = 18;

            rows.Children.Add(service);
            rows.Children.Add(Ui.Margin(addressRow, 0, 10, 0, 0));
            rows.Children.Add(Ui.Margin(key, 0, 10, 0, 0));
            rows.Children.Add(Ui.Margin(keptRow, 0, 10, 0, 0));
            rows.Children.Add(Ui.Margin(note, 3, 7, 3, 0));
            rows.Children.Add(Ui.Margin(page, -5, 3, 0, 0));
            Show();
        }

        // ------------------------------------------------------------------ On and off

        /// <summary>Why what is chosen cannot be streamed; null when it can.</summary>
        public string Forbidden
        {
            get { return forbidden; }
            set
            {
                forbidden = value;
                power.IsEnabled = IsPossible = value == null;
                power.IsChecked = IsOn;
                if (value != null) IsOpen = false;
                Describe();
            }
        }

        public bool IsOn { get { return forbidden == null && Settings.Live; } }

        void Switch(bool on)
        {
            Settings.Live = on;
            power.IsChecked = on;
            Show();
            IsOpen = on;
            Describe();
            if (Changed != null) Changed();
        }

        /// <summary>The whole card is the name of its switch, until there is something to open.</summary>
        protected override void OnHeader()
        {
            if (Settings.Live) IsOpen = !IsOpen;
            else Switch(true);
        }

        protected override void Describe()
        {
            string name = LiveServices.Name(Settings.LiveService);
            Second.Text = forbidden ?? (!Settings.Live ? "Twitch, YouTube, Kick" : IsOpen ? Text.Get("Kayıt diske de yazılır")
                : LiveServices.Key(Settings.LiveService) != null ? Text.Format("%@ · anahtar kayıtlı", name) : Text.Format("%@ · anahtar eksik", name));
            // It can be opened again.
            if (IsOn && !IsOpen) Second.Inlines.Add(new System.Windows.Documents.Run("  " + Glyph.ChevronDown) { FontFamily = Theme.Icons, FontSize = 9 });
        }

        // ------------------------------------------------------------------ Address and key

        void Show()
        {
            KeepAddress(true);
            string chosen = Settings.LiveService;
            string stored = LiveServices.NeedsAddress(chosen) ? LiveServices.Address(Settings, chosen) : "", now = stored;
            // One kept before Kadraj took keys off addresses, or YouTube's without encryption.
            try
            {
                LiveServices.TakeKey(chosen, ref now);
                now = LiveServices.Encrypted(now);
                if (now != stored) LiveServices.SetAddress(Settings, chosen, now);
            }
            catch (Win32Exception)
            {
                // The key could not be kept: the settings stay as they are, and starting tells why.
            }
            shownService = chosen;
            news = null;
            address.Text = now;
            Ui.Show(addressRow, LiveServices.NeedsAddress(chosen));
            key.Value = "";
            ShowKept();
            ShowNote();
            Describe();
        }

        void ShowKept()
        {
            bool kept = LiveServices.Key(shownService) != null;
            Ui.Show(keptRow, kept);
            Ui.Show(key, !kept);
        }

        void ShowNote()
        {
            if (shownService == null) return;
            bool isPlain = LiveServices.NeedsAddress(shownService) && LiveServices.IsPlain(address.Text), kept = keptRow.Visibility == Visibility.Visible;
            Theme.Paint(note, TextBlock.ForegroundProperty, isPlain ? Theme.Warning : Theme.Text2);
            if (isPlain) note.Text = Text.Get("Şifresiz adres: anahtarın ağda görülebilir. Servis veriyorsa rtmps:// ile başlayanı kullan.");
            else if (news != null) note.Text = news;
            else if (kept) note.Text = Text.Get("Windows'un kimlik kasasında saklı.");
            else
                switch (shownService)
                {
                    case LiveServices.Twitch: note.Text = Text.Get("Anahtar, yayını kanalına bağlayan gizli şifre."); break;
                    case LiveServices.Other: note.Text = Text.Get("Adresi ve gizli anahtarı yayın servisin verir."); break;
                    default: note.Text = Text.Format("Adresi ve gizli anahtarı %@ verir.", LiveServices.Name(shownService)); break;
                }
            string title = shownService == LiveServices.YouTube ? Text.Get("YouTube Studio'yu Aç") : Text.Format("Anahtarı %@'te Göster", LiveServices.Name(shownService));
            if (AutomationProperties.GetName(page) != title)
            {
                Ui.SetContent(page, title, Glyph.Outside);
                Ui.Explain(page, LiveServices.Page(shownService));
            }
            Ui.Show(page, !kept && LiveServices.Page(shownService) != null);
        }

        void OpenPage()
        {
            string wanted = LiveServices.Page(shownService);
            if (wanted == null || KadrajWindow.IsTest) return;
            try
            {
                Process.Start(wanted);
            }
            catch (Win32Exception e)
            {
                Dialog.Tell(window, Text.Get("Tarayıcı açılamadı"), e.Message + "\n\n" + wanted);
            }
        }

        /// <summary>
        /// Keeps the address in the field for the service it belongs to. A key at its end goes to Windows' store of passwords
        /// instead (LiveServices.TakeKey), and YouTube's address without encryption becomes the one with it. False when the key
        /// could not be kept (and after saying why, unless quiet): then the address is kept nowhere, for the key is in it.
        /// </summary>
        public bool KeepAddress(bool quiet = false)
        {
            string owner = shownService;
            if (owner == null || !LiveServices.NeedsAddress(owner)) return true;
            string now = address.Text.Trim(), typed = now;
            bool tookKey;
            try
            {
                tookKey = LiveServices.TakeKey(owner, ref now);
            }
            catch (Win32Exception e)
            {
                if (!quiet) Dialog.Tell(window, Text.Get("Yayın anahtarı saklanamadı"), e.Message);
                return false;
            }
            now = LiveServices.Encrypted(now);
            LiveServices.SetAddress(Settings, owner, now);
            if (now == typed) return true;
            news = tookKey ? Text.Get("Adresin sonundaki yayın anahtarı ayrılıp Windows'un kimlik kasasına konuldu.")
                : Text.Get("YouTube'un şifreli adresi kullanılıyor: yayın anahtarın ağda açık gitmez.");
            address.Text = now;
            ShowKept();
            ShowNote();
            Describe();
            return true;
        }

        /// <summary>Puts what was typed into Windows' store of passwords. False after telling why it could not.</summary>
        bool KeepKey()
        {
            string typed = key.Value.Trim();
            if (typed.Length == 0) return true;
            try
            {
                LiveServices.SaveKey(Settings.LiveService, typed);
            }
            catch (Win32Exception e)
            {
                Dialog.Tell(window, Text.Get("Yayın anahtarı saklanamadı"), e.Message);
                return false;
            }
            Show();
            if (Changed != null) Changed();
            return true;
        }

        /// <summary>Where the recording is streamed to; null after telling the user what is missing.</summary>
        public LiveTarget Chosen()
        {
            if (!KeepKey() || !KeepAddress()) return null;
            string chosen = Settings.LiveService;
            string url = LiveServices.Address(Settings, chosen), secret = LiveServices.Key(chosen), pastedAddress, pastedKey;
            // Some services give the address with the key at its end.
            if (secret == null && LiveServices.Split(url, out pastedAddress, out pastedKey))
            {
                url = pastedAddress;
                secret = pastedKey;
            }
            if (string.IsNullOrEmpty(url)) return Missing(Text.Get("Yayın adresi eksik"), LiveServices.Where(chosen));
            RtmpAddress server;
            try
            {
                server = RtmpAddress.Parse(url);
            }
            catch (FormatException)
            {
                return Missing(Text.Get("Bu bir yayın adresi değil"), Text.Get("Adres rtmp:// ya da rtmps:// ile başlamalı.") + "\n\n" + LiveServices.Where(chosen));
            }
            if (secret == null) return Missing(Text.Get("Yayın anahtarı eksik"), LiveServices.Where(chosen));
            // The bar says where it streams to: another service by its server, not by the name of its button.
            LiveTarget target = new LiveTarget { Url = url, Key = secret, Name = chosen == LiveServices.Other ? server.Host : LiveServices.Name(chosen) };
            target.Settings.Fps = Settings.Fps;
            target.Settings.ZoomOnClick = Settings.LiveZoom;
            return target;
        }

        LiveTarget Missing(string title, string text)
        {
            Dialog.Tell(window, title, text);
            // There it can be filled in.
            IsOpen = true;
            return null;
        }
    }
}
