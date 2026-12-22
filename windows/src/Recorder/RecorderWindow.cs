using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Kadraj.App;
using Kadraj.Capture;
using Kadraj.Design;
using Kadraj.Editor;
using Kadraj.Interop;
using Kadraj.Live;
using Microsoft.Win32;

namespace Kadraj.Recorder
{
    /// <summary>"New recording": what to record, with which devices, and the big red button.</summary>
    sealed class RecorderWindow : KadrajWindow
    {
        /// <summary>One line of a list that opens.</summary>
        sealed class Option
        {
            public string Id, Name;
            public CaptureSource Source;

            public override string ToString()
            {
                return Name;
            }
        }

        static Settings Settings { get { return Settings.Shared; } }

        /// <summary>Where the lists come from. Tests put their own in.</summary>
        public static Func<List<CaptureSource>> DisplayList = CaptureSource.Displays, WindowList = CaptureSource.Windows;
        public static Func<List<CaptureDevice>> CameraList = CameraCapture.Devices, MicrophoneList = SoundCapture.Microphones;
        /// <summary>For tests: a display that has so many free points from top to bottom. 0 = the one there is</summary>
        public static double LowDisplay;

        readonly RecordingCoordinator coordinator = RecordingCoordinator.Shared;
        readonly Segments mode;
        readonly Stack displayList = Ui.Column(6), windowRow;
        readonly ComboBox windowPicker = Picker(), cameraPicker = Picker(), microphonePicker = Picker();
        readonly TextBlock noWindows = Ui.Note(Text.Get("Kaydedilebilecek açık pencere bulunamadı."), 13);
        readonly TextBlock cameraNote = Ui.Note("", 13);
        readonly TextBlock gameNote, stopHint;
        readonly FrameworkElement countdown, shortcuts, replay, replayLength, reactions;
        /// <summary>Seconds of a game that can be kept.</summary>
        static readonly int[] Lengths = { 15, 30, 60, 120 };
        /// <summary>What a recording of the camera alone has no use for.</summary>
        readonly List<FrameworkElement> forScreens = new List<FrameworkElement>();
        readonly CameraPreviewCircle preview;
        readonly Stack cameraDenied, microphoneDenied;
        readonly Button start;
        // The stream
        readonly Border liveCard;
        readonly Segments liveService;
        readonly Stack liveRows, liveAddressRow, liveKeyRow, liveKeptRow, livePlainRow;
        readonly TextBox liveAddress = new TextBox { MaxLength = 400 };
        readonly SecretField liveKey = new SecretField(Text.Get("Yayın anahtarı"), Text.Get("Yayın anahtarını yapıştır"));
        readonly TextBlock liveWhere = Ui.Note("", 12);
        /// <summary>The service whose address is in the field; what is typed there is kept for it when the field is left.</summary>
        string shownService;
        readonly DispatcherTimer deviceTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(0.7) };

        List<CaptureSource> displays = new List<CaptureSource>(), windows = new List<CaptureSource>();
        List<CaptureDevice> cameras = new List<CaptureDevice>(), microphones = new List<CaptureDevice>();
        string selectedDisplay;
        IntPtr selectedWindow;
        bool isRefreshing, isFilling, isStarting, devicesListed;

        public RecorderWindow() : base(Text.Get("Yeni Kayıt"), ResizeMode.CanMinimize, 0.5)
        {
            Width = 480;
            SizeToContent = SizeToContent.Height;

            StackPanel header = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(20, 0, 20, 2) };
            header.Children.Add(Ui.Glass(Ui.Icon(Glyph.Record, 22, Theme.Record), 23, 11));
            header.Children.Add(Ui.Margin(Ui.Column(1, Ui.Text(Text.Get("Yeni Kayıt"), 20, FontWeights.Bold),
                Ui.Text(Text.Get("Ekranını, kameranı ve sesini aynı anda kaydet."), 13, null, Theme.Text2)), 13, 0, 0, 0));

            mode = new Segments(new[] { Text.Get("Tüm Ekran"), Text.Get("Pencere"), Text.Get("Kamera") }, Settings.CameraOnly ? CameraMode : 0);
            mode.Changed += delegate
            {
                Settings.CameraOnly = IsCameraOnly;
                ShowMode();
            };
            windowPicker.SelectionChanged += delegate
            {
                Option o = windowPicker.SelectedItem as Option;
                if (!isFilling && o != null) selectedWindow = o.Source.Handle;
                UpdateButton();
            };
            windowRow = Ui.Row(8, Ui.Stretch(windowPicker), Ui.Stretch(noWindows),
                Ui.IconButton(Glyph.Refresh, Text.Get("Pencere listesini yenile"), delegate { Refresh(); }, "RoundButton"));

            preview = new CameraPreviewCircle(this);
            preview.ProblemChanged += UpdateDenied;
            cameraPicker.SelectionChanged += delegate { ChooseCamera(); };
            microphonePicker.SelectionChanged += delegate { ChooseMicrophone(); };
            cameraDenied = Denied(Text.Get("Kamera izni yok"), false);
            microphoneDenied = Denied(Text.Get("Mikrofon izni yok"), true);
            Stack devices = Ui.Row(16, Ui.Middle(preview), Ui.Stretch(Ui.Middle(Ui.Column(9,
                DeviceRow(Glyph.Video, cameraPicker, Text.Get("Kamera")), cameraDenied,
                DeviceRow(Glyph.Microphone, microphonePicker, Text.Get("Mikrofon")), microphoneDenied,
                ForScreens(Ui.Switch(Text.Get("Sistem sesini kaydet"), Settings.SystemAudio, delegate(bool on) { Settings.SystemAudio = on; }, Glyph.Speaker))))));

            Segments fps = new Segments(new[] { "30 fps", "60 fps" }, Settings.Fps == 30 ? 0 : 1);
            fps.Width = 150;
            fps.Changed += delegate(int i) { Settings.Fps = i == 0 ? 30 : 60; };
            // A row of its own: every switch of the card ends at the same edge.
            FrameworkElement frameRate = ForScreens(Ui.Row(16, Ui.Stretch(Ui.Row(8, new Border { Width = 18, Child = Ui.Icon(Glyph.Film, 14, Theme.Text2) },
                Ui.Text(Text.Get("Kare hızı")))), fps));
            shortcuts = Ui.Switch(Text.Get("Klavye kısayollarını kaydet"), Settings.Shortcuts, delegate(bool on) { Settings.Shortcuts = on; }, Glyph.Keyboard);
            shortcuts.ToolTip = Text.Get("Ctrl+C gibi kısayollar videoda gösterilebilir. Yazdığın metinler hiçbir zaman kaydedilmez.");
            countdown = Ui.Switch(Text.Get("3 sn geri sayım"), Settings.Countdown, delegate(bool on) { Settings.Countdown = on; }, Glyph.Timer);
            FrameworkElement game = ForScreens(Ui.Switch(Text.Get("Oyun kaydı"), Settings.Game, delegate(bool on)
            {
                Settings.Game = on;
                ShowMode();
                if (on) ShowNote();
            }, Glyph.Game));
            replay = Ui.Switch(Text.Get("Yalnızca son saniyeleri sakla"), Settings.Replay, delegate(bool on)
            {
                Settings.Replay = on;
                ShowMode();
                if (on) ShowNote();
            }, Glyph.History);
            string[] names = Array.ConvertAll(Lengths, delegate(int seconds) { return Format.Roughly(seconds); });
            Segments length = new Segments(names, Math.Max(0, Array.IndexOf(Lengths, Settings.ReplayLength)));
            length.Width = 236;
            length.Changed += delegate(int i)
            {
                Settings.ReplayLength = Lengths[i];
                ShowMode();
            };
            replayLength = Ui.Row(16, Ui.Stretch(Ui.Margin(Ui.Text(Text.Get("Saklanacak süre")), 26, 0, 0, 0)), length);
            reactions = Ui.Switch(Text.Get("Bağırınca kendiliğinden klip al"), Settings.Reactions, delegate(bool on)
            {
                Settings.Reactions = on;
                ShowMode();
                if (on) ShowNote();
            }, Glyph.Microphone);
            gameNote = Ui.Note("", 12);

            start = Ui.Button("", Start, "RecordButton", Glyph.Record);
            start.Height = 44;
            start.FontSize = 15;
            start.IsDefault = true;
            Look.SetRadius(start, new CornerRadius(22));
            SetStartTitle();
            TextBlock hint = stopHint = Ui.Note(HotKeys.IsAvailable
                ? Text.Format("Kaydı durdurmak için ekrandaki kontrol çubuğunu, görev çubuğundaki Kadraj simgesini ya da %@ kısayolunu kullan.", HotKeys.RecordName)
                : Text.Get("Kaydı durdurmak için ekrandaki kontrol çubuğunu ya da görev çubuğundaki Kadraj simgesini kullan."), 11.5);
            hint.TextAlignment = TextAlignment.Center;

            ToggleButton liveSwitch = Ui.Switch(Text.Get("Kaydederken canlı yayın yap"), Settings.Live, delegate(bool on)
            {
                Settings.Live = on;
                ShowLive();
                SetStartTitle();
            });
            // It is the heading of its card, which is this one row while it is off. Its name says what it does.
            liveSwitch.Content = Ui.Heading(Text.Get("Canlı Yayın"), Glyph.Live);
            liveService = new Segments(Array.ConvertAll(LiveServices.All, LiveServices.Name), Math.Max(0, Array.IndexOf(LiveServices.All, Settings.LiveService)));
            liveService.Changed += delegate(int i)
            {
                Settings.LiveService = LiveServices.All[i];
                ShowLive();
            };
            TextBlock addressHint = Ui.Text(Text.Get("Sunucu adresi (rtmp:// ya da rtmps://)"), 13, null, Theme.Text3);
            addressHint.Margin = new Thickness(12, 0, 10, 0);
            addressHint.IsHitTestVisible = false;
            System.Windows.Automation.AutomationProperties.SetName(liveAddress, Text.Get("Sunucu adresi"));
            liveAddress.TextChanged += delegate
            {
                addressHint.Visibility = liveAddress.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden;
                if (livePlainRow != null) Ui.Show(livePlainRow, LiveServices.IsPlain(liveAddress.Text));
            };
            // Not with every letter: a key at the end of what is pasted must reach neither the settings nor the screen. When the
            // field is left, and right after something is pasted (once it is in the field).
            liveAddress.LostKeyboardFocus += delegate { KeepAddress(); };
            DataObject.AddPastingHandler(liveAddress, delegate
            {
                Dispatcher.BeginInvoke(new Action(delegate { KeepAddress(); }), System.Windows.Threading.DispatcherPriority.Input);
            });
            Grid addressField = new Grid();
            addressField.Children.Add(liveAddress);
            addressField.Children.Add(addressHint);
            liveAddressRow = Ui.Row(8, new Border { Width = 18, Child = Ui.Icon(Glyph.Globe, 14, Theme.Text2) }, Ui.Stretch(addressField));
            livePlainRow = Ui.Row(8, new Border { Width = 18, Child = Ui.Icon(Glyph.Warning, 14, Theme.Orange) },
                Ui.Stretch(Ui.Note(Text.Get("Bu adres şifresiz: yayın anahtarın aynı ağdaki biri tarafından görülebilir. Servis rtmps:// ile başlayan bir adres veriyorsa onu kullan."), 12)));
            liveKeyRow = Ui.Row(8, new Border { Width = 18, Child = Ui.Icon(Glyph.Lock, 14, Theme.Text2) }, Ui.Stretch(liveKey));
            liveKey.Entered += delegate { KeepKey(); };
            Button change = Ui.Button(Text.Get("Değiştir"), delegate
            {
                Ui.Show(liveKeptRow, false);
                Ui.Show(liveKeyRow, true);
                liveKey.Focus();
            });
            change.Height = 24;
            change.FontSize = 12;
            change.Padding = new Thickness(10, 0, 10, 0);
            Look.SetRadius(change, new CornerRadius(12));
            Button forget = Ui.IconButton(Glyph.Delete, Text.Get("Anahtarı bu bilgisayardan sil"), delegate
            {
                LiveServices.ForgetKey(Settings.LiveService);
                ShowLive();
            }, "RoundButton");
            liveKeptRow = Ui.Row(8, new Border { Width = 18, Child = Ui.Icon(Glyph.Lock, 14, Theme.Accent) },
                Ui.Stretch(Ui.Note(Text.Get("Yayın anahtarı Windows'un kimlik kasasında saklı."), 12.5)), change, forget);
            FrameworkElement liveZoom = Ui.Switch(Text.Get("Tıkladığın yere yakınlaştır"), Settings.LiveZoom, delegate(bool on) { Settings.LiveZoom = on; }, Glyph.ZoomIn);
            liveRows = Ui.Column(9, liveService, liveAddressRow, livePlainRow, liveKeyRow, liveKeptRow, liveWhere, liveZoom,
                Ui.Note(Text.Get("Yayın 1080p olarak gider; kayıt her zamanki gibi diske de yazılır, sonra düzenleyebilirsin."), 12));
            liveCard = Ui.Glass(Ui.Column(12, liveSwitch, liveRows));

            Stack cards = Ui.Column(12,
                Ui.Card(Text.Get("Kaynak"), Glyph.Display, mode, displayList, windowRow, cameraNote),
                Ui.Card(Text.Get("Kamera ve Ses"), Glyph.Camera, devices),
                Ui.Card(Text.Get("Seçenekler"), Glyph.Sliders, frameRate, countdown, shortcuts, game, replay, replayLength, reactions, gameNote),
                liveCard);
            ScrollViewer middle = new ScrollViewer { Content = Ui.Margin(cards, 20, 0, 20, 0), Background = Brushes.Transparent };
            // Where the display is too low for all of it, what is between the title and the button scrolls.
            Stack all = Ui.Column(12, header, Ui.Stretch(middle), Ui.Margin(Ui.Column(9, start, hint), 24, 4, 24, 0));
            Root.Children.Add(Ui.Margin(all, 0, 16, 0, 20));
            // The whole background moves the window.
            MouseLeftButtonDown += delegate { if (Mouse.LeftButton == MouseButtonState.Pressed) DragMove(); };

            ShowMode();
            ShowDevices();
            SizeChanged += delegate(object sender, SizeChangedEventArgs e) { StayOnDisplay(e.NewSize.Height); };
            Activated += delegate { Refresh(); };
            // Meanwhile a recording may have hidden it. And after a game it comes back without being activated.
            IsVisibleChanged += delegate { if (IsVisible) Refresh(); };
            coordinator.PhaseChanged += UpdateButton;
            deviceTimer.Tick += delegate
            {
                deviceTimer.Stop();
                if (IsVisible) Refresh();
            };
            Closed += delegate
            {
                KeepAddress(true);
                coordinator.PhaseChanged -= UpdateButton;
                deviceTimer.Stop();
                preview.CameraId = "";
                Settings.Save();
            };
            PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.F5) Refresh();
                else if (e.Key == Key.Escape) Close();
                else return;
                e.Handled = true;
            };
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            HwndSource.FromHwnd(Handle).AddHook(delegate(IntPtr window, int message, IntPtr w, IntPtr l, ref bool handled)
            {
                const int deviceChange = 0x219, moved = 0x232, displayChange = 0x7E, settingChange = 0x1A;
                if (message == deviceChange || message == displayChange)
                {
                    // Comes in bursts. And displays have other handles afterwards, see CaptureSource.Again.
                    deviceTimer.Stop();
                    deviceTimer.Start();
                }
                // Perhaps it is on another display now, or the taskbar is at another edge.
                if (message == moved || message == displayChange || message == settingChange) FitToDisplay();
                return IntPtr.Zero;
            });
            FitToDisplay();
        }

        // ------------------------------------------------------------------ Where it stands

        /// <summary>The part of its display that the taskbar leaves free, and how many pixels a point has there.</summary>
        bool FindRoom(out RectI area, out double scale)
        {
            Desktop.MonitorInfo info = new Desktop.MonitorInfo();
            info.Size = Marshal.SizeOf(typeof(Desktop.MonitorInfo));
            bool isKnown = Desktop.GetMonitorInfo(Desktop.MonitorFromWindow(Handle, 2), ref info);
            area = info.WorkArea;
            scale = Math.Max(96, Desktop.GetDpiForWindow(Handle)) / 96.0;
            if (LowDisplay > 0) area.Bottom = area.Top + (int)(LowDisplay * scale);
            return isKnown;
        }

        /// <summary>A laptop can be lower than all that can be chosen here. The button that starts must not lie behind the taskbar.</summary>
        void FitToDisplay()
        {
            RectI area;
            double scale;
            if (FindRoom(out area, out scale)) MaxHeight = area.Height / scale;
        }

        /// <summary>Below what has just been switched on stands what it does, and with which keys. On a low display that is out of sight.</summary>
        void ShowNote()
        {
            Dispatcher.BeginInvoke((Action)gameNote.BringIntoView, DispatcherPriority.Loaded);
        }

        /// <summary>It grows downwards with what is chosen. Where the display ends it moves up for that.</summary>
        void StayOnDisplay(double height)
        {
            RectI area, rect;
            double scale;
            if (Handle == IntPtr.Zero || !FindRoom(out area, out scale) || !Desktop.GetWindowRect(Handle, out rect)) return;
            int top = Math.Max(area.Top, Math.Min(rect.Top, area.Bottom - (int)Math.Ceiling(height * scale)));
            const uint noSize = 1, noOrder = 4, noActivate = 0x10;
            if (top != rect.Top) Desktop.SetWindowPos(Handle, IntPtr.Zero, rect.Left, top, 0, 0, noSize | noOrder | noActivate);
        }

        // ------------------------------------------------------------------ Parts

        const int CameraMode = 2;

        /// <summary>Not the screen: the camera alone, whose film is the video then.</summary>
        bool IsCameraOnly { get { return mode.Selected == CameraMode; } }

        bool HasCamera { get { return Settings.CameraId.Length > 0 && IsConnected(cameras, Settings.CameraId); } }

        /// <summary>A screen or a window is recorded as games are, see RecordingOptions.</summary>
        bool IsGame { get { return !IsCameraOnly && Settings.Game; } }

        /// <summary>Of the game only the last seconds are kept, see RecordingOptions.Replay.</summary>
        bool IsKeeping { get { return IsGame && Settings.Replay; } }
        bool HasMicrophone { get { return Settings.MicrophoneId.Length > 0; } }

        FrameworkElement ForScreens(FrameworkElement element)
        {
            forScreens.Add(element);
            return element;
        }

        static ComboBox Picker()
        {
            return new ComboBox { ItemTemplate = (DataTemplate)Theme.Styles["Trimmed"] };
        }

        static Stack DeviceRow(string glyph, ComboBox picker, string name)
        {
            System.Windows.Automation.AutomationProperties.SetName(picker, name);
            return Ui.Row(8, new Border { Width = 18, Child = Ui.Icon(glyph, 14, Theme.Text2) }, Ui.Stretch(picker));
        }

        /// <summary>Below the list of a device that Kadraj may not use: says so, and leads to where that can be changed.</summary>
        static Stack Denied(string title, bool microphone)
        {
            Button open = Ui.Button(Text.Get("Ayarları Aç"), delegate { RecordingDevices.OpenSettings(microphone); });
            open.Height = 24;
            open.FontSize = 12;
            open.Padding = new Thickness(10, 0, 10, 0);
            Look.SetRadius(open, new CornerRadius(12));
            Stack row = Ui.Row(8, new Border { Width = 18, Child = Ui.Icon(Glyph.Lock, 12, Theme.Orange) }, Ui.Stretch(Ui.Text(title, 12.5, null, Theme.Text2)), open);
            Ui.Show(row, false);
            return row;
        }

        // ------------------------------------------------------------------ What can be recorded

        public async void Refresh()
        {
            if (isRefreshing) return;
            isRefreshing = true;
            List<CaptureSource> newDisplays = null, newWindows = null;
            List<CaptureDevice> newCameras = null, newMicrophones = null;
            try
            {
                await Task.Run(delegate
                {
                    newDisplays = DisplayList();
                    newWindows = WindowList();
                    newCameras = CameraList();
                    newMicrophones = MicrophoneList();
                });
            }
            finally
            {
                isRefreshing = false;
            }
            displays = newDisplays;
            windows = newWindows;
            cameras = newCameras;
            microphones = newMicrophones;
            devicesListed = true;
            if (!Settings.DidPickDefaults && microphones.Count > 0)
            {
                // Talking along is what most people want; the camera is never chosen for them.
                Settings.MicrophoneId = microphones[0].Id;
                Settings.MicrophoneName = microphones[0].Name;
                Settings.DidPickDefaults = true;
            }
            ShowDisplays();
            ShowWindows();
            ShowDevices();
        }

        void ShowMode()
        {
            Ui.Show(displayList, mode.Selected == 0);
            Ui.Show(windowRow, mode.Selected == 1);
            Ui.Show(cameraNote, IsCameraOnly);
            foreach (FrameworkElement e in forScreens) Ui.Show(e, !IsCameraOnly);
            // A game has no countdown in front of it, and nobody listens to its keys.
            Ui.Show(gameNote, IsGame);
            gameNote.Text = IsKeeping ? KeepingNote() : HotKeys.IsAvailable
                ? Text.Format("Oyunun üstünde yalnızca küçük bir kayıt işareti durur. İmleç oyundaki hâliyle kaydedilir, tuşlar izlenmez, kamera balonsuz kaydedilir. Kaydı %@ ile durdur; sonra kütüphanede bekler.", HotKeys.RecordName)
                : Text.Get("Oyunun üstünde yalnızca küçük bir kayıt işareti durur. İmleç oyundaki hâliyle kaydedilir, tuşlar izlenmez, kamera balonsuz kaydedilir. Kaydı görev çubuğundaki Kadraj simgesinden durdur; sonra kütüphanede bekler.");
            Ui.Show(replay, IsGame);
            Ui.Show(replayLength, IsKeeping);
            Ui.Show(reactions, IsKeeping);
            reactions.IsEnabled = HasMicrophone;
            Ui.Explain(reactions, HasMicrophone ? null : Text.Get("Bunun için bir mikrofon seç"));
            // It speaks of a bar that a game does not get; the note above says how that one is stopped.
            Ui.Show(stopHint, !IsGame);
            Ui.Show(shortcuts, !IsCameraOnly && !IsGame);
            Ui.Show(countdown, !IsGame);
            ShowLive();
            SetStartTitle();
            UpdateButton();
        }

        /// <summary>Only a screen can be streamed, and not while only the last seconds are kept.</summary>
        bool CanStream { get { return !IsCameraOnly && !IsKeeping; } }
        bool IsStreaming { get { return CanStream && Settings.Live; } }

        void ShowLive()
        {
            if (liveCard == null) return;
            KeepAddress(true);
            Ui.Show(liveCard, CanStream);
            Ui.Show(liveRows, Settings.Live);
            string service = Settings.LiveService;
            string address = LiveServices.NeedsAddress(service) ? LiveServices.Address(Settings, service) : "", stored = address;
            // One kept before Kadraj took keys off addresses, or YouTube's without encryption.
            try
            {
                LiveServices.TakeKey(service, ref address);
                address = LiveServices.Encrypted(address);
                if (address != stored) LiveServices.SetAddress(Settings, service, address);
            }
            catch (System.ComponentModel.Win32Exception)
            {
                // The key could not be kept: the settings stay as they are, and starting tells why.
            }
            shownService = service;
            liveAddress.Text = address;
            Ui.Show(liveAddressRow, LiveServices.NeedsAddress(service));
            Ui.Show(livePlainRow, LiveServices.NeedsAddress(service) && LiveServices.IsPlain(address));
            bool kept = LiveServices.Key(service) != null;
            Ui.Show(liveKeptRow, kept);
            Ui.Show(liveKeyRow, !kept);
            liveKey.Value = "";
            liveWhere.Text = LiveServices.Where(service);
        }

        /// <summary>
        /// Keeps the address in the field for the service it belongs to. A key at its end goes to Windows' store of passwords
        /// instead (LiveServices.TakeKey), and YouTube's address without encryption becomes the one with it. False when the key
        /// could not be kept (and after saying why, unless quiet): then the address is kept nowhere, for the key is in it.
        /// </summary>
        bool KeepAddress(bool quiet = false)
        {
            string service = shownService;
            if (service == null || !LiveServices.NeedsAddress(service)) return true;
            string address = liveAddress.Text.Trim(), typed = address;
            bool tookKey;
            try
            {
                tookKey = LiveServices.TakeKey(service, ref address);
            }
            catch (System.ComponentModel.Win32Exception e)
            {
                if (!quiet) Dialog.Tell(this, Text.Get("Yayın anahtarı saklanamadı"), e.Message);
                return false;
            }
            address = LiveServices.Encrypted(address);
            LiveServices.SetAddress(Settings, service, address);
            if (address == typed) return true;
            liveAddress.Text = address;
            bool kept = LiveServices.Key(service) != null;
            Ui.Show(liveKeptRow, kept);
            Ui.Show(liveKeyRow, !kept);
            liveWhere.Text = tookKey ? Text.Get("Adresin sonundaki yayın anahtarı ayrılıp Windows'un kimlik kasasına konuldu.")
                : Text.Get("YouTube'un şifreli adresi kullanılıyor: yayın anahtarın ağda açık gitmez.");
            return true;
        }

        /// <summary>Puts what was typed into Windows' store of passwords. False after telling why it could not.</summary>
        bool KeepKey()
        {
            string key = liveKey.Value.Trim();
            if (key.Length == 0) return true;
            try
            {
                LiveServices.SaveKey(Settings.LiveService, key);
            }
            catch (System.ComponentModel.Win32Exception e)
            {
                Dialog.Tell(this, Text.Get("Yayın anahtarı saklanamadı"), e.Message);
                return false;
            }
            ShowLive();
            return true;
        }

        /// <summary>Where the recording is streamed to; null after telling the user what is missing.</summary>
        LiveTarget ChosenLive()
        {
            if (!KeepKey() || !KeepAddress()) return null;
            string service = Settings.LiveService;
            string address = LiveServices.Address(Settings, service), key = LiveServices.Key(service), pastedAddress, pastedKey;
            // Some services give the address with the key at its end.
            if (key == null && LiveServices.Split(address, out pastedAddress, out pastedKey))
            {
                address = pastedAddress;
                key = pastedKey;
            }
            if (string.IsNullOrEmpty(address))
            {
                Dialog.Tell(this, Text.Get("Yayın adresi eksik"), LiveServices.Where(service));
                return null;
            }
            RtmpAddress server;
            try
            {
                server = RtmpAddress.Parse(address);
            }
            catch (FormatException)
            {
                Dialog.Tell(this, Text.Get("Bu bir yayın adresi değil"), Text.Get("Adres rtmp:// ya da rtmps:// ile başlamalı.") + "\n\n" + LiveServices.Where(service));
                return null;
            }
            if (key == null)
            {
                Dialog.Tell(this, Text.Get("Yayın anahtarı eksik"), LiveServices.Where(service));
                return null;
            }
            // The bar says where it streams to: another service by its server, not by the name of its button.
            LiveTarget target = new LiveTarget { Url = address, Key = key, Name = service == LiveServices.Other ? server.Host : LiveServices.Name(service) };
            target.Settings.Fps = Settings.Fps;
            target.Settings.ZoomOnClick = Settings.LiveZoom;
            return target;
        }

        static string KeepingNote()
        {
            string length = Format.Roughly(Settings.ReplayLength);
            if (Settings.Reactions && Settings.MicrophoneId.Length > 0)
                return HotKeys.IsAvailable
                    ? Text.Format("Oyun baştan sona kaydedilmez: son %@ bellekte bekler. %@ tuşlarına basınca ya da sesin her zamankinden çok yükselince o an klip olarak kütüphaneye kaydedilir, saklama sürer. Kadraj bunun için yalnızca sesinin yüksekliğine bakar, ne dediğine değil. Bitirmek için %@.", length, HotKeys.MarkName, HotKeys.RecordName)
                    : Text.Format("Oyun baştan sona kaydedilmez: son %@ bellekte bekler. %@ tuşlarına basınca ya da sesin her zamankinden çok yükselince o an klip olarak kütüphaneye kaydedilir, saklama sürer. Kadraj bunun için yalnızca sesinin yüksekliğine bakar, ne dediğine değil. Bitirmek için görev çubuğundaki Kadraj simgesini kullan.", length, HotKeys.MarkName);
            return HotKeys.IsAvailable
                ? Text.Format("Oyun baştan sona kaydedilmez: son %@ bellekte bekler, sen istemeden diske bir şey yazılmaz. %@ o anı klip olarak kütüphaneye kaydeder, saklama sürer. Bitirmek için %@.", length, HotKeys.MarkName, HotKeys.RecordName)
                : Text.Format("Oyun baştan sona kaydedilmez: son %@ bellekte bekler, sen istemeden diske bir şey yazılmaz. %@ o anı klip olarak kütüphaneye kaydeder, saklama sürer. Bitirmek için görev çubuğundaki Kadraj simgesini kullan.", length, HotKeys.MarkName);
        }

        CaptureSource ChosenDisplay
        {
            get { return displays.Find(delegate(CaptureSource s) { return s.Device == selectedDisplay; }) ?? (displays.Count > 0 ? displays[0] : null); }
        }

        void ShowDisplays()
        {
            displayList.Children.Clear();
            if (displays.Count == 0) displayList.Children.Add(Ui.Note(Text.Get("Ekran bulunamadı."), 13));
            CaptureSource chosen = ChosenDisplay;
            foreach (CaptureSource s in displays)
            {
                CaptureSource display = s;
                RadioButton r = new RadioButton { Style = Theme.Style("Choice"), GroupName = "Display", IsChecked = s == chosen };
                r.Content = Ui.Row(9, Ui.Icon(Glyph.Display, 14, Theme.Text2), Ui.Stretch(Ui.Text(s.Title)), Ui.Text(s.Bounds.Width + " × " + s.Bounds.Height, 12.5, null, Theme.Text2));
                r.Checked += delegate { selectedDisplay = display.Device; };
                displayList.Children.Add(r);
            }
            UpdateButton();
        }

        void ShowWindows()
        {
            isFilling = true;
            windowPicker.Items.Clear();
            Option chosen = null;
            foreach (CaptureSource s in windows)
            {
                Option o = new Option { Source = s, Name = s.Name };
                windowPicker.Items.Add(o);
                if (s.Handle == selectedWindow || selectedWindow == IntPtr.Zero && chosen == null) chosen = o;
            }
            // A window that is minimized just now: rather none than one that the user did not choose.
            windowPicker.SelectedItem = chosen;
            isFilling = false;
            Ui.Show(windowPicker, windows.Count > 0);
            Ui.Show(noWindows, windows.Count == 0);
            UpdateButton();
        }

        // ------------------------------------------------------------------ Devices

        void ShowDevices()
        {
            isFilling = true;
            FillDevices(cameraPicker, Text.Get("Kamera kapalı"), Text.Get("Seçtiğin kamera"), cameras, Settings.CameraId, Settings.CameraName);
            FillDevices(microphonePicker, Text.Get("Mikrofon kapalı"), Text.Get("Seçtiğin mikrofon"), microphones, Settings.MicrophoneId, Settings.MicrophoneName);
            isFilling = false;
            bool connected = IsConnected(cameras, Settings.CameraId);
            preview.IsMissing = devicesListed && Settings.CameraId.Length > 0 && !connected;
            preview.CameraId = connected ? Settings.CameraId : "";
            preview.Update();
            UpdateDenied();
            UpdateButton();
        }

        static bool IsConnected(List<CaptureDevice> devices, string id)
        {
            return devices.Exists(delegate(CaptureDevice d) { return d.Id == id; });
        }

        /// <summary>A chosen device that is not connected stays in the list: it is only unplugged, not forgotten.</summary>
        void FillDevices(ComboBox picker, string none, string unnamed, List<CaptureDevice> devices, string id, string name)
        {
            picker.Items.Clear();
            picker.Items.Add(new Option { Id = "", Name = none });
            picker.SelectedIndex = 0;
            if (id.Length > 0 && !IsConnected(devices, id))
            {
                if (name.Length == 0) name = unnamed;
                picker.Items.Add(new Option { Id = id, Name = devicesListed ? Text.Format("%@ (bağlı değil)", name) : name });
                picker.SelectedIndex = 1;
            }
            foreach (CaptureDevice d in devices)
            {
                picker.Items.Add(new Option { Id = d.Id, Name = d.Name });
                if (d.Id == id) picker.SelectedIndex = picker.Items.Count - 1;
            }
        }

        void ChooseCamera()
        {
            Option o = cameraPicker.SelectedItem as Option;
            if (isFilling || o == null) return;
            CaptureDevice d = cameras.Find(delegate(CaptureDevice c) { return c.Id == o.Id; });
            Settings.CameraId = o.Id;
            if (d != null) Settings.CameraName = d.Name;
            preview.IsMissing = o.Id.Length > 0 && d == null;
            preview.CameraId = d != null ? o.Id : "";
            preview.Update();
            UpdateDenied();
            UpdateButton();
        }

        void ChooseMicrophone()
        {
            Option o = microphonePicker.SelectedItem as Option;
            if (isFilling || o == null) return;
            CaptureDevice d = microphones.Find(delegate(CaptureDevice c) { return c.Id == o.Id; });
            Settings.MicrophoneId = o.Id;
            Settings.DidPickDefaults = true;
            if (d != null) Settings.MicrophoneName = d.Name;
            UpdateDenied();
            ShowMode();             // without one nobody can be heard shouting
        }

        void UpdateDenied()
        {
            Ui.Show(cameraDenied, Settings.CameraId.Length > 0 && (preview.Problem == DeviceProblem.NoPermission || IsDenied("webcam")));
            Ui.Show(microphoneDenied, Settings.MicrophoneId.Length > 0 && IsDenied("microphone"));
        }

        /// <summary>What the privacy settings of Windows say, without touching the device: that would turn its light on.</summary>
        static bool IsDenied(string device)
        {
            const string store = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\";
            try
            {
                return Says(Registry.LocalMachine, store + device) || Says(Registry.CurrentUser, store + device) || Says(Registry.CurrentUser, store + device + @"\NonPackaged");
            }
            catch (System.Security.SecurityException)
            {
                return false;
            }
        }

        static bool Says(RegistryKey root, string path)
        {
            using (RegistryKey key = root.OpenSubKey(path)) return key != null && "Deny".Equals(key.GetValue("Value") as string, StringComparison.OrdinalIgnoreCase);
        }

        // ------------------------------------------------------------------ The button

        CaptureSource Chosen
        {
            get
            {
                // For the camera alone: only where the countdown and the bar appear.
                if (mode.Selected != 1) return ChosenDisplay;
                Option o = windowPicker.SelectedItem as Option;
                return o != null ? o.Source : null;
            }
        }

        void UpdateButton()
        {
            if (start == null) return;
            start.IsEnabled = !isStarting && !coordinator.IsBusy && Chosen != null && (!IsCameraOnly || HasCamera);
            cameraNote.Text = HasCamera || !devicesListed ? Text.Get("Ekran kaydedilmez. Video, kameranın gördüğü olur.") : Text.Get("Önce aşağıdan bir kamera seç. Ekran kaydedilmez.");
        }

        void SetStartTitle()
        {
            Ui.SetContent(start, isStarting ? Text.Get("Hazırlanıyor…") : IsKeeping ? Text.Get("Saklamaya Başla") : IsStreaming ? Text.Get("Kayda ve Yayına Başla") : Text.Get("Kaydı Başlat"),
                IsKeeping ? Glyph.History : IsStreaming ? Glyph.Live : Glyph.Record);
        }

        async void Start()
        {
            CaptureSource source = Chosen;
            bool cameraOnly = IsCameraOnly;
            if (isStarting || coordinator.IsBusy || source == null || cameraOnly && !HasCamera) return;
            LiveTarget live = null;
            if (IsStreaming && (live = ChosenLive()) == null) return;
            isStarting = true;
            SetStartTitle();
            UpdateButton();
            Settings.Save();
            RecordingOptions o = new RecordingOptions
            {
                Source = source, CameraOnly = cameraOnly, CameraName = Settings.CameraName.Length > 0 ? Settings.CameraName : Text.Get("Kamera"),
                Game = IsGame, Replay = IsKeeping ? Settings.ReplayLength : 0, Reactions = IsKeeping && Settings.Reactions, SystemAudio = !cameraOnly && Settings.SystemAudio, Countdown = Settings.Countdown, Shortcuts = !cameraOnly && !IsGame && Settings.Shortcuts,
                Fps = Settings.Fps, Live = live,
                CameraId = Settings.CameraId.Length > 0 ? Settings.CameraId : null, MicrophoneId = Settings.MicrophoneId.Length > 0 ? Settings.MicrophoneId : null
            };
            CameraCapture running = await preview.Give();
            await coordinator.Start(o, running);
            isStarting = false;
            SetStartTitle();
            UpdateButton();
            if (!coordinator.IsBusy) preview.Resume();
        }

        /// <summary>The camera is free again.</summary>
        public void ResumePreview()
        {
            preview.Resume();
        }

        /// <summary>Started with the shortcut: the recording needs the camera.</summary>
        public Task<CameraCapture> GiveCamera()
        {
            return preview.Give();
        }
    }
}
