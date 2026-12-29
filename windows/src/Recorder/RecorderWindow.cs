using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Kadraj.App;
using Kadraj.Capture;
using Kadraj.Characters;
using Kadraj.Design;
using Kadraj.Interop;
using Kadraj.Live;
using Kadraj.Models;
using Microsoft.Win32;

namespace Kadraj.Recorder
{
    /// <summary>
    /// "New recording". Like a camera: a viewfinder that shows what will be recorded, above it what kind of recording it
    /// is, below it the devices, and beside it the button that starts. What is seldom changed waits in two cards.
    /// </summary>
    sealed class RecorderWindow : KadrajWindow
    {
        const double Wide = 1120, High = 668, TitleRow = 60, Edge = 20;
        /// <summary>The cards beside the viewfinder.</summary>
        const double SideLeft = 792, SideWidth = 308;

        static Settings Settings { get { return Settings.Shared; } }

        /// <summary>Where the lists come from. Tests put their own in.</summary>
        public static Func<List<CaptureSource>> DisplayList = CaptureSource.Displays, WindowList = CaptureSource.Windows;
        public static Func<List<CaptureDevice>> CameraList = CameraCapture.Devices, MicrophoneList = SoundCapture.Microphones;
        /// <summary>For tests: a display that has so many free points from top to bottom. 0 = the one there is</summary>
        public static double LowDisplay;
        /// <summary>Whether Windows keeps the "webcam" or the "microphone" from programs. Tests put their own in.</summary>
        public static Func<string, bool> Denies = IsDenied;

        readonly RecordingCoordinator coordinator = RecordingCoordinator.Shared;
        readonly SourceViews views = new SourceViews();
        readonly SoundLevels levels;
        readonly CameraWatch camera;

        readonly LitGround ground = new LitGround();
        readonly KindRow kinds;
        readonly SourceButton sourceButton = new SourceButton();
        readonly Viewfinder finder;
        readonly CameraFace face;
        readonly DeviceCard cameraCard, microphoneCard, computerCard;
        readonly CameraPicker cameraPicker;
        readonly LiveCard live;
        readonly ShieldCard shield;
        readonly ChatCard chat;
        readonly FoldCard[] cards;
        readonly OptionsCard options = new OptionsCard();
        readonly StartButton start = new StartButton();
        readonly TextBlock sentence = Ui.Note("", 14), hint = Ui.Note("", 13.5);
        readonly DispatcherTimer deviceTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(0.7) };

        List<CaptureSource> displays = new List<CaptureSource>(), windows = new List<CaptureSource>();
        List<CaptureDevice> cameras = new List<CaptureDevice>(), microphones = new List<CaptureDevice>();
        /// <summary>As it was when the user chose it; see CaptureSource.Among. null = the main one</summary>
        CaptureSource selectedDisplay;
        /// <summary>The window that is recorded; and that of a game, zero when a whole display is recorded for it.</summary>
        IntPtr selectedWindow, gameWindow;
        /// <summary>As the settings say, looked up once: the user's own are in a file.</summary>
        CharacterStyle standIn;
        /// <summary>What the sentence last said of them, and the card of the microphone.</summary>
        bool saidCamera;
        DeviceProblem saidMicrophone, shownMicrophone;
        bool isRefreshing, isOutdated, isStarting, isClosed, devicesListed;
        /// <summary>The microphone was heard, or at least listened to, the last time.</summary>
        bool isListening;
        /// <summary>As far as one can tell the voice will be in the recording.</summary>
        bool hasVoice;
        double zoom = 1;
        BitmapSource shining;
        Rect shiningFrom;
        /// <summary>When the microphone was last heard at all.</summary>
        DateTime lastHeard = DateTime.UtcNow;

        public RecorderWindow() : base(Text.Get("Yeni Kayıt"), ResizeMode.CanMinimize, null, TitleRow)
        {
            Width = Wide;
            Height = High;
            Root.Width = Wide;
            Root.Height = High;
            camera = new CameraWatch(this);
            levels = new SoundLevels(this);

            // The title row
            kinds = new KindRow(Settings.CameraOnly ? RecordingKind.Camera : Settings.Game ? RecordingKind.Game : RecordingKind.Screen) { VerticalAlignment = VerticalAlignment.Center };
            kinds.Changed += ChooseKind;
            sourceButton.HorizontalAlignment = HorizontalAlignment.Right;
            sourceButton.Click += delegate { OpenSources(); };
            Stack above = Ui.Row(10, Clickable(kinds), Ui.Stretch(Clickable(sourceButton)));
            LibraryButton library = Clickable(new LibraryButton(this) { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top });
            library.Margin = new Thickness(0, 6, CaptionWidth + 8, 0);

            // The viewfinder and what belongs to it
            finder = new Viewfinder(views, camera);
            finder.Picked += delegate(CaptureSource s)
            {
                selectedWindow = s.Handle;
                ShowSource();
            };
            finder.Reload += Refresh;
            finder.KeepingChanged += delegate
            {
                ShowLive();
                ShowStart();
            };
            finder.Lit += Shine;
            Border shadow = new Border { CornerRadius = new CornerRadius(24), Margin = new Thickness(1), Background = Brushes.Black, Effect = new DropShadowEffect { BlurRadius = 34, ShadowDepth = 10, Direction = 270, Opacity = Theme.IsLight ? 0.22 : 0.45 } };
            // Drawn once and not with every picture of the camera above it. An effect is only kept in the cache of a parent.
            Grid shade = new Grid { CacheMode = new BitmapCache(), IsHitTestVisible = false };
            shade.Children.Add(shadow);

            face = Ui.At(new CameraFace(camera), 12, 18, 52, 52);
            cameraPicker = new CameraPicker(Text.Get("Kamera"));
            cameraPicker.Picked += PickCamera;
            cameraPicker.CharacterPicked += PickCharacter;
            cameraCard = new DeviceCard(face, 74, Text.Get("Kamera"), Text.Get("Kamerayı kaydet"), false, SwitchCamera, cameraPicker);
            microphoneCard = new DeviceCard(Ui.At(Ui.Icon(Glyph.Microphone, 21), 16, 19), 48, Text.Get("Mikrofon"), Text.Get("Mikrofonu kaydet"), true, SwitchMicrophone);
            microphoneCard.Picked += PickMicrophone;
            computerCard = new DeviceCard(Ui.At(Ui.Icon(Glyph.Speaker, 21), 16, 19), 48, Text.Get("Bilgisayar sesi"), Text.Get("Bilgisayar sesini kaydet"), false, delegate(bool on)
            {
                Settings.SystemAudio = on;
                ShowDevices();
                ShowStreaming();
            });

            // Beside it
            live = new LiveCard(this);
            shield = new ShieldCard(this);
            chat = new ChatCard(this);
            cards = new FoldCard[] { live, shield, chat, options };
            foreach (FoldCard card in cards)
            {
                FoldCard opened = card;
                card.Opens += delegate { foreach (FoldCard c in cards) if (c != opened) c.IsOpen = false; };
                card.Folded += ShareRoom;
            }
            live.Changed += delegate
            {
                ShowStreaming();
                ShowStart();
            };
            start.Click += delegate { Start(false); };
            start.IsDefault = true;
            sentence.TextAlignment = hint.TextAlignment = TextAlignment.Center;
            sentence.LineHeight = 21;
            sentence.IsHitTestVisible = false;
            sentence.Margin = new Thickness(14, 0, 14, 0);
            SideColumn side = new SideColumn(Ui.Column(Theme.Gap, live, shield, chat, options), sentence, start, hint);

            Root.Children.Add(ground);
            Root.Children.Add(Ui.At(new Mark(24), 28, 18));
            Root.Children.Add(Ui.At(above, 66, 8, Edge + Viewfinder.Wide + 12 - 66, 44));
            Root.Children.Add(library);
            Root.Children.Add(Ui.At(shade, Edge, 64, Viewfinder.Wide, Viewfinder.High));
            Root.Children.Add(Ui.At(finder, Edge, 64, Viewfinder.Wide, Viewfinder.High));
            foreach (DeviceCard c in new[] { cameraCard, microphoneCard, computerCard }) Root.Children.Add(c);
            Root.Children.Add(Ui.At(side, SideLeft, 64, SideWidth, High - 64 - 18));

            // The whole ground moves the window.
            MouseLeftButtonDown += delegate { if (Mouse.LeftButton == MouseButtonState.Pressed) DragMove(); };
            camera.Changed += ShowCamera;
            levels.Heard += Hear;
            ShowKind();

            // When it opens it has just begun to look.
            Activated += delegate { if (!isRefreshing) Refresh(); };
            // Meanwhile a recording may have hidden it. And after a game it comes back without being activated.
            IsVisibleChanged += delegate { if (IsVisible) Refresh(); };
            coordinator.PhaseChanged += ShowStart;
            deviceTimer.Tick += delegate
            {
                deviceTimer.Stop();
                if (IsVisible) Refresh();
            };
            Action themeChanged = delegate
            {
                ((DropShadowEffect)shadow.Effect).Opacity = Theme.IsLight ? 0.22 : 0.45;
                ground.Take(shining, shiningFrom);
            };
            Theme.Changed += themeChanged;
            // One of the user's own has another name or other pictures now, or is gone.
            Action castChanged = delegate { if (IsVisible) ShowDevices(); };
            OwnCharacters.Changed += castChanged;
            Closed += delegate
            {
                isClosed = true;
                live.KeepAddress(true);
                cameraPicker.Forget();
                OwnCharacters.Changed -= castChanged;
                Theme.Changed -= themeChanged;
                coordinator.PhaseChanged -= ShowStart;
                deviceTimer.Stop();
                views.Close();
                Settings.Save();
            };
            PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key != Key.F5) return;
                Refresh();
                e.Handled = true;
            };
            // A list that is open takes this key for itself, and whoever goes on holding it has closed enough.
            KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key != Key.Escape || IsHeld(e)) return;
                e.Handled = true;
                Close();
            };
        }

        // ------------------------------------------------------------------ Where it stands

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
                if (message == moved || message == displayChange || message == settingChange) FitToDisplay(false);
                return IntPtr.Zero;
            });
            FitToDisplay(true);
        }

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

        /// <summary>On a display that is too small for it, everything in the window is smaller. Nothing has to be scrolled to.</summary>
        void FitToDisplay(bool isFirst)
        {
            RectI area, rect;
            double scale;
            if (!FindRoom(out area, out scale)) return;
            double wanted = Math.Min(1, Math.Min(area.Width / scale / Wide, area.Height / scale / High));
            if (Math.Abs(wanted - zoom) > 0.004)
            {
                zoom = wanted;
                Zoom(zoom);
                Width = Math.Floor(Wide * zoom);
                Height = Math.Floor(High * zoom);
            }
            else if (!isFirst) return;
            if (IsTest || !Desktop.GetWindowRect(Handle, out rect)) return;
            int width = (int)(Width * scale), height = (int)(Height * scale);
            int left = isFirst ? area.Left + (area.Width - width) / 2 : rect.Left, top = isFirst ? area.Top + (area.Height - height) / 2 : rect.Top;
            left = Math.Max(area.Left, Math.Min(left, area.Right - width));
            top = Math.Max(area.Top, Math.Min(top, area.Bottom - height));
            const uint noSize = 1, noOrder = 4, noActivate = 0x10;
            if (left != rect.Left || top != rect.Top) Desktop.SetWindowPos(Handle, IntPtr.Zero, left, top, 0, 0, noSize | noOrder | noActivate);
        }

        void Shine(BitmapSource picture, Rect place)
        {
            if (!place.IsEmpty) place.Offset(Edge, 64);
            if (picture == shining && place == shiningFrom) return;
            shining = picture;
            shiningFrom = place;
            ground.Take(picture, place);
        }

        // ------------------------------------------------------------------ What can be recorded

        public async void Refresh()
        {
            // Something has changed while the lists are being made: they may not have it yet.
            isOutdated = true;
            if (isRefreshing) return;
            isRefreshing = true;
            List<CaptureSource> newDisplays = null, newWindows = null;
            List<CaptureDevice> newCameras = null, newMicrophones = null;
            try
            {
                while (isOutdated)
                {
                    isOutdated = false;
                    await Task.Run(delegate
                    {
                        newDisplays = DisplayList();
                        newWindows = WindowList();
                        newCameras = CameraList();
                        newMicrophones = MicrophoneList();
                    });
                    displays = newDisplays;
                    windows = newWindows;
                    cameras = newCameras;
                    microphones = newMicrophones;
                    ShowLists();
                }
            }
            finally
            {
                isRefreshing = false;
            }
            TakePictures();
        }

        void ShowLists()
        {
            devicesListed = true;
            if (!Settings.DidPickDefaults && microphones.Count > 0)
            {
                // Talking along is what most people want; the camera is never chosen for them.
                Settings.MicrophoneId = microphones[0].Id;
                Settings.MicrophoneName = microphones[0].Name;
                Settings.DidPickDefaults = true;
            }
            ShowDevices();
            ShowSource();
        }

        /// <summary>Only of what the viewfinder shows.</summary>
        void TakePictures()
        {
            if (Kind == RecordingKind.Window) views.Take(windows);
            else if (Kind != RecordingKind.Camera)
            {
                List<CaptureSource> all = new List<CaptureSource>(displays);
                if (Kind == RecordingKind.Game && gameWindow != IntPtr.Zero && Chosen != null) all.Add(Chosen);
                views.Take(all);
            }
        }

        RecordingKind Kind { get { return kinds.Selected; } }
        bool IsCameraOnly { get { return Kind == RecordingKind.Camera; } }
        bool IsGame { get { return Kind == RecordingKind.Game; } }
        /// <summary>Of the game only the last seconds are kept, see RecordingOptions.Replay.</summary>
        bool IsKeeping { get { return IsGame && Settings.Replay; } }
        bool IsStreaming { get { return live.IsOn; } }

        CaptureSource ChosenDisplay
        {
            // While it is away it is another one, but it stays the choice of the user: Windows may give its name to that one.
            get { return (selectedDisplay != null ? selectedDisplay.Among(displays) : null) ?? (displays.Count > 0 ? displays[0] : null); }
        }

        CaptureSource Chosen
        {
            get
            {
                IntPtr window = Kind == RecordingKind.Window ? selectedWindow : Kind == RecordingKind.Game ? gameWindow : IntPtr.Zero;
                // For the camera alone: only where the countdown and the bar appear.
                if (Kind != RecordingKind.Window && window == IntPtr.Zero) return ChosenDisplay;
                // One that is gone, or minimized just now: rather none than one that the user did not choose.
                return windows.Find(delegate(CaptureSource s) { return s.Handle == window; });
            }
        }

        void ChooseKind()
        {
            Settings.CameraOnly = IsCameraOnly;
            Settings.Game = IsGame;
            ShowKind();
            TakePictures();
        }

        void ShowKind()
        {
            double y = 64 + Viewfinder.High + 14, wide = IsCameraOnly ? (Viewfinder.Wide - Theme.Gap) / 2 : (Viewfinder.Wide - 2 * Theme.Gap) / 3;
            Ui.At(cameraCard, Edge, y, wide, DeviceCard.High);
            Ui.At(microphoneCard, Edge + wide + Theme.Gap, y, wide, DeviceCard.High);
            Ui.At(computerCard, Edge + 2 * (wide + Theme.Gap), y, wide, DeviceCard.High);
            Ui.Show(computerCard, !IsCameraOnly);
            cameraCard.ShowPower(!IsCameraOnly);
            ShowLive();
            ShowDevices();
            ShowSource();
        }

        /// <summary>Only a screen can be streamed.</summary>
        void ShowLive()
        {
            live.Forbidden = IsCameraOnly ? Text.Get("Yalnızca kamerada kullanılamaz") : null;
            live.IsKeeping = IsKeeping;
            ShowStreaming();
        }

        void ShowStreaming()
        {
            options.Show(Kind, IsStreaming);
            shield.Show(Kind, IsStreaming);
            chat.Show(IsStreaming && LiveCard.GoesTo(LiveServices.Twitch));
            ShareRoom();
            finder.IsStreaming = IsStreaming;
        }

        /// <summary>All four cards have room beside the button only if those that are closed say no more than their titles while one is open.</summary>
        void ShareRoom()
        {
            bool isTight = cards.Count(c => c.Visibility == Visibility.Visible) == cards.Length && cards.Any(c => c.IsOpen);
            foreach (FoldCard c in cards) c.IsSlim = isTight && !c.IsOpen;
        }

        void ShowSource()
        {
            // Until the user has chosen one it is the uppermost, which was used last. From the moment on in which one sees that, it
            // stays this one.
            if (Kind == RecordingKind.Window && selectedWindow == IntPtr.Zero && windows.Count > 0) selectedWindow = windows[0].Handle;
            CaptureSource s = Chosen;
            finder.Show(Kind, s, windows, cameras.Count > 0, devicesListed, s == null && IsGame && Desktop.IsWindow(gameWindow) && Desktop.IsIconic(gameWindow));
            ShowTitle();
            ShowStart();
        }

        static string SizeOf(CaptureSource s)
        {
            return s.Bounds.Width > 0 ? s.Bounds.Width + " × " + s.Bounds.Height : null;
        }

        /// <summary>Above the viewfinder: the name of what it shows.</summary>
        void ShowTitle()
        {
            CaptureSource s = Chosen;
            if (IsCameraOnly) sourceButton.Show(CameraId.Length > 0 ? CameraName : "", camera.Width > 0 ? camera.Width + " × " + camera.Height : null, false);
            else if (Kind == RecordingKind.Window) sourceButton.Show(s != null ? s.Title : "", s != null ? SizeOf(s) : null, false);
            else if (s == null && IsGame) sourceButton.Show(Text.Get("Kaynak seç"), null, true);
            else sourceButton.Show(s != null ? s.Title : "", s != null ? SizeOf(s) : null, displays.Count > 1 || IsGame && windows.Count > 0);
        }

        void OpenSources()
        {
            ContextMenu menu = BuildSources();
            menu.PlacementTarget = sourceButton;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }

        /// <summary>The displays; for a game also the windows, for many are played in one.</summary>
        public ContextMenu BuildSources()
        {
            ContextMenu menu = new ContextMenu();
            foreach (CaptureSource each in displays) menu.Items.Add(SourceItem(each, Glyph.Display, delegate(CaptureSource s)
            {
                selectedDisplay = s;
                gameWindow = IntPtr.Zero;
            }));
            if (!IsGame || windows.Count == 0) return menu;
            menu.Items.Add(new Separator());
            foreach (CaptureSource each in windows) menu.Items.Add(SourceItem(each, Glyph.Window, delegate(CaptureSource s) { gameWindow = s.Handle; }));
            return menu;
        }

        MenuItem SourceItem(CaptureSource source, string glyph, Action<CaptureSource> choose)
        {
            MenuItem item = Ui.MenuItem("", delegate
            {
                choose(source);
                ShowSource();
                TakePictures();
            }, glyph, SizeOf(source));
            // As it is: an underscore in the name of a window is no shortcut.
            TextBlock name = new TextBlock { Text = source.IsWindow ? source.Name : source.Title, MaxWidth = 340, TextTrimming = TextTrimming.CharacterEllipsis };
            item.Header = name;
            System.Windows.Automation.AutomationProperties.SetName(item, name.Text);
            CaptureSource now = Chosen;
            item.IsChecked = now != null && now.IsWindow == source.IsWindow && now.Handle == source.Handle && now.Device == source.Device;
            return item;
        }

        // ------------------------------------------------------------------ Devices

        static bool IsConnected(List<CaptureDevice> devices, string id)
        {
            return devices.Exists(delegate(CaptureDevice d) { return d.Id == id; });
        }

        /// <summary>The one that was used last, or simply the first.</summary>
        static CaptureDevice Remembered(List<CaptureDevice> devices, string id, string name)
        {
            return devices.Find(delegate(CaptureDevice d) { return d.Id == id; }) ?? devices.Find(delegate(CaptureDevice d) { return d.Name == name; }) ?? (devices.Count > 0 ? devices[0] : null);
        }

        /// <summary>Who stands in for the camera; null: nobody. In what the camera alone sees there is no place for anybody else.</summary>
        CharacterStyle Character { get { return IsCameraOnly ? null : standIn; } }

        /// <summary>
        /// The camera that is recorded; empty when it is off, or when somebody stands in for it. Whoever wants the camera alone
        /// gets one also when it is off otherwise. It is off again with the next kind.
        /// </summary>
        string CameraId
        {
            get
            {
                // Whoever has put somebody in their own place is not seen, also when that one is gone from the list of the user's own
                // or nobody knows it: a camera never goes on by itself.
                if (!IsCameraOnly && Settings.Character.Length > 0) return "";
                if (Settings.CameraId.Length > 0 || !IsCameraOnly) return Settings.CameraId;
                CaptureDevice d = Remembered(cameras, Settings.LastCamera, Settings.CameraName);
                return d != null ? d.Id : "";
            }
        }

        /// <summary>What that camera is called.</summary>
        string CameraName
        {
            get
            {
                string id = CameraId;
                CaptureDevice d = id.Length > 0 ? cameras.Find(delegate(CaptureDevice c) { return c.Id == id; }) : null;
                return d != null ? d.Name : Settings.CameraName;
            }
        }

        bool HasCamera { get { return CameraId.Length > 0 && IsConnected(cameras, CameraId); } }

        /// <summary>How it is with the camera. What Windows forbids is known before it was tried.</summary>
        CameraState CameraNow { get { return CameraId.Length > 0 && camera.State != CameraState.Showing && Denies("webcam") ? CameraState.NoPermission : camera.State; } }

        /// <summary>Whether it will be in the recording, as far as one can tell before.</summary>
        bool CameraWorks
        {
            get
            {
                CameraState now = CameraNow;
                return HasCamera && now != CameraState.NoPermission && now != CameraState.NotConnected && now != CameraState.Busy;
            }
        }

        /// <summary>Why the chosen microphone will not be in the recording, as far as one can tell before.</summary>
        DeviceProblem MicrophoneProblem
        {
            get
            {
                if (Settings.MicrophoneId.Length == 0) return DeviceProblem.None;
                if (devicesListed && !IsConnected(microphones, Settings.MicrophoneId)) return DeviceProblem.NotConnected;
                return Denies("microphone") ? DeviceProblem.NoPermission : levels.Problem;
            }
        }

        void SwitchCamera(bool on)
        {
            if (!on)
            {
                if (Settings.CameraId.Length > 0) Settings.LastCamera = Settings.CameraId;
                Settings.LastCharacter = Settings.Character;
            }
            // Whoever was seen last is seen again.
            Settings.Character = on && Cast.Read(Settings.LastCharacter) != null ? Settings.LastCharacter : "";
            CaptureDevice d = on && Settings.Character.Length == 0 ? Remembered(cameras, Settings.LastCamera, Settings.CameraName) : null;
            Settings.CameraId = d != null ? d.Id : "";
            if (d != null) Settings.CameraName = d.Name;
            ShowDevices();
            ShowSource();
        }

        void PickCharacter(CharacterStyle who)
        {
            Settings.Character = Cast.Write(who);
            // Making one ready takes a moment, and meanwhile a recording may have begun. When this window comes back the camera
            // must not light up first.
            if (!IsVisible)
            {
                Watch();
                return;
            }
            ShowDevices();
            ShowSource();
        }

        /// <summary>Says which camera has to be on while somebody looks at this window.</summary>
        void Watch()
        {
            string id = CameraId;
            bool isMissing = devicesListed && id.Length > 0 && !IsConnected(cameras, id);
            camera.Choose(isMissing || !devicesListed ? "" : id, isMissing);
        }

        void PickCamera(string id)
        {
            CaptureDevice d = cameras.Find(delegate(CaptureDevice c) { return c.Id == id; });
            if (d == null) return;
            // Chosen for the camera alone while it is off otherwise: that it stays.
            if (Settings.CameraId.Length > 0 || !IsCameraOnly) Settings.CameraId = id;
            // And whoever stands in for it otherwise goes on doing so.
            if (!IsCameraOnly) Settings.Character = Settings.LastCharacter = "";
            Settings.LastCamera = id;
            Settings.CameraName = d.Name;
            ShowDevices();
            ShowSource();
        }

        void SwitchMicrophone(bool on)
        {
            if (!on) Settings.LastMicrophone = Settings.MicrophoneId;
            CaptureDevice d = on ? Remembered(microphones, Settings.LastMicrophone, Settings.MicrophoneName) : null;
            Settings.MicrophoneId = d != null ? d.Id : "";
            if (d != null) Settings.MicrophoneName = d.Name;
            Settings.DidPickDefaults = true;
            ShowDevices();
        }

        void PickMicrophone(string id)
        {
            CaptureDevice d = microphones.Find(delegate(CaptureDevice c) { return c.Id == id; });
            if (d == null) return;
            Settings.MicrophoneId = id;
            Settings.MicrophoneName = d.Name;
            Settings.DidPickDefaults = true;
            ShowDevices();
        }

        void ShowDevices()
        {
            standIn = Cast.Read(Settings.Character);
            string id = CameraId;
            CharacterStyle who = Character;
            cameraCard.Call(Text.Get(who != null ? "Karakter" : "Kamera"), Text.Get(who != null ? "Karakteri göster" : "Kamerayı kaydet"));
            cameraCard.Power.IsChecked = id.Length > 0 || who != null;
            cameraCard.Power.IsEnabled = id.Length > 0 || who != null || cameras.Count > 0 || Cast.Read(Settings.LastCharacter) != null;
            string noCamera = devicesListed && cameras.Count == 0 ? Text.Get("Bulunamadı") : Text.Get("Kapalı");
            cameraPicker.Show(cameras, id, id.Length == 0 ? noCamera : CameraName.Length > 0 ? CameraName : Text.Get("Seçtiğin kamera"), !IsCameraOnly, who);
            cameraCard.ShowPicker();
            Watch();
            ShowCamera();

            string microphone = Settings.MicrophoneId;
            bool isHere = IsConnected(microphones, microphone);
            microphoneCard.Power.IsChecked = microphone.Length > 0;
            microphoneCard.Power.IsEnabled = microphone.Length > 0 || microphones.Count > 0;
            if (microphone.Length > 0) microphoneCard.List(microphones, microphone, Settings.MicrophoneName.Length > 0 ? Settings.MicrophoneName : Text.Get("Seçtiğin mikrofon"));
            else if (microphones.Count > 0) microphoneCard.List(microphones, "", Text.Get("Kapalı"));
            else microphoneCard.Say(devicesListed ? Text.Get("Bulunamadı") : Text.Get("Kapalı"));
            lastHeard = DateTime.UtcNow;
            levels.Choose(isHere ? microphone : "", Settings.SystemAudio && !IsCameraOnly);
            ShowMicrophone();
            finder.HasMicrophone = microphone.Length > 0;

            computerCard.Power.IsChecked = Settings.SystemAudio;
            computerCard.Say(Settings.SystemAudio ? Text.Get("Oyun, müzik, video") : Text.Get("Kapalı"));
            computerCard.Rest(Settings.SystemAudio);
            ShowStart();
        }

        /// <summary>Whoever stands in for the camera speaks with the voice of the microphone.</summary>
        void ShowVoice()
        {
            cameraPicker.HasVoice = hasVoice;
            if (Character == null) return;
            bool speaks = CameraPicker.Speaks(Character);
            if (speaks && !hasVoice) cameraCard.Report(DeviceCard.Condition.Fails, Text.Get("Sesini duymuyor"));
            else cameraCard.Report(DeviceCard.Condition.Works, Text.Get(IsGame ? "Oyunu örtmez" : speaks ? "Sesinle konuşuyor" : "Sessiz duruyor"));
        }

        void ShowCamera()
        {
            CameraState state = CameraNow;
            face.IsShown = state == CameraState.Showing;
            face.Character = finder.Character = Character;
            switch (state)
            {
                case CameraState.Off:
                    if (Character != null) ShowVoice();
                    // Whoever does not want to be seen, or has no camera, would not look for somebody behind its name.
                    else if (devicesListed && !IsCameraOnly) cameraCard.Report(DeviceCard.Condition.Hint, Text.Get("Karakter Seç"));
                    else cameraCard.Rest(false);
                    break;
                case CameraState.Missing:
                case CameraState.NotConnected: cameraCard.Report(DeviceCard.Condition.Fails, Text.Get("Bağlı değil")); break;
                case CameraState.NoPermission: cameraCard.Report(DeviceCard.Condition.IsForbidden, Text.Get("İzin kapalı")); break;
                case CameraState.Busy: cameraCard.Report(DeviceCard.Condition.Fails, Text.Get("Açılamadı")); break;
                case CameraState.Paused: cameraCard.Report(DeviceCard.Condition.Waits, Text.Get("Duraklatıldı")); break;
                case CameraState.Opening: cameraCard.Report(DeviceCard.Condition.Waits, Text.Get("Açılıyor…")); break;
                // During a game there is no bubble: it is recorded beside the game.
                case CameraState.Showing: cameraCard.Report(DeviceCard.Condition.Works, IsGame ? Text.Get("Oyunu örtmez") : Text.Get("Görüntü geliyor")); break;
            }
            if (IsCameraOnly) ShowTitle();
            if (CameraWorks != saidCamera) ShowStart();
        }

        void ShowMicrophone()
        {
            DeviceProblem problem = shownMicrophone = MicrophoneProblem;
            bool isSilent = (DateTime.UtcNow - lastHeard).TotalSeconds > 4;
            hasVoice = Settings.MicrophoneId.Length > 0 && problem == DeviceProblem.None && !isSilent;
            if (Settings.MicrophoneId.Length == 0) microphoneCard.Rest(false);
            else if (problem == DeviceProblem.NotConnected) microphoneCard.Report(DeviceCard.Condition.Fails, Text.Get("Bağlı değil"));
            else if (problem == DeviceProblem.NoPermission) microphoneCard.Report(DeviceCard.Condition.IsForbidden, Text.Get("İzin kapalı"));
            else if (problem == DeviceProblem.Busy) microphoneCard.Report(DeviceCard.Condition.Fails, Text.Get("Açılamadı"));
            // Even a quiet room is heard. Nothing at all means that it is muted, at the headset for example.
            else if (isSilent) microphoneCard.Report(DeviceCard.Condition.Fails, Text.Get("Hiç ses gelmiyor"));
            else microphoneCard.Rest(true);
            ShowVoice();
            if (problem != saidMicrophone) ShowStart();
        }

        void Hear(float microphone, float computer)
        {
            bool wasSilent = (DateTime.UtcNow - lastHeard).TotalSeconds > 4;
            // It has only just begun to listen: the first sound takes a moment.
            if (microphone < 0 || microphone > 0.0001f || !isListening) lastHeard = DateTime.UtcNow;
            isListening = microphone >= 0;
            face.Hear(microphone);
            finder.Hear(microphone);
            cameraPicker.Hear(microphone);
            microphoneCard.Levels.Feed(microphone);
            computerCard.Levels.Feed(computer);
            bool isSilent = (DateTime.UtcNow - lastHeard).TotalSeconds > 4;
            if (isSilent != wasSilent || isSilent && microphoneCard.Levels.IsVisible || MicrophoneProblem != shownMicrophone) ShowMicrophone();
        }

        /// <summary>What the privacy settings of Windows say, without touching the device: that would turn its light on.</summary>
        static bool IsDenied(string device)
        {
            const string store = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\";
            // There is one switch for all programs from elsewhere, and one for each from the Store.
            string mine = "\\" + (StorePackage.Family ?? "NonPackaged");
            try
            {
                return Says(Registry.LocalMachine, store + device) || Says(Registry.CurrentUser, store + device) || Says(Registry.CurrentUser, store + device + mine);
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

        void ShowStart()
        {
            CaptureSource source = Chosen;
            // Where there is no window, none can be chosen. A game that is gone leaves at least the display to choose.
            string missing = null;
            if (source == null)
                missing = IsGame ? Text.Get("Önce bir kaynak seç") : Kind != RecordingKind.Window ? Text.Get("Ekran bulunamadı.")
                    : windows.Count > 0 ? Text.Get("Önce bir pencere seç") : Text.Get("Önce bir pencere aç");
            else if (IsCameraOnly && !HasCamera) missing = cameras.Count > 0 ? Text.Get("Önce bir kamera seç") : Text.Get("Önce bir kamera bağla");
            start.IsWorking = isStarting || coordinator.IsBusy;
            start.IsEnabled = !start.IsWorking && missing == null;
            start.Title = isStarting ? Text.Get("Hazırlanıyor…") : IsKeeping ? IsStreaming ? Text.Get("Yayına Başla") : Text.Get("Son Anları Sakla") : IsStreaming ? Text.Get("Kayda ve Yayına Başla") : Text.Get("Kaydı Başlat");
            sentence.Text = devicesListed && missing == null ? Sentence() : "";

            string stop = HotKeys.RecordName;
            if (devicesListed && missing != null) hint.Text = missing;
            else if (HotKeys.IsAvailable) Ui.Emphasize(hint, Text.Format(IsStreaming ? "Durdurmak için %@" : "%@ başlatır ve durdurur", stop), stop);
            else hint.Text = IsGame ? Text.Get("Görev çubuğundaki Kadraj simgesi durdurur") : Text.Get("Ekrandaki kontrol çubuğu durdurur");
        }

        /// <summary>In words what will be in the recording: "Ekran, kamera, mikrofon ve bilgisayar sesi kaydedilecek."</summary>
        string Sentence()
        {
            saidCamera = CameraWorks;
            saidMicrophone = MicrophoneProblem;
            // Then the viewfinder says what is wrong with it, in large letters.
            if (IsCameraOnly && !saidCamera) return "";
            bool hasSound = !IsCameraOnly && Settings.SystemAudio, isOn = Settings.MicrophoneId.Length > 0, hasMicrophone = isOn && saidMicrophone == DeviceProblem.None;
            List<string> parts = new List<string>();
            if (!IsCameraOnly) parts.Add(IsGame ? Text.Get("oyun") : Kind == RecordingKind.Window ? Text.Get("pencere") : Text.Get("ekran"));
            if (saidCamera) parts.Add(Text.Get("kamera"));
            if (hasMicrophone) parts.Add(Text.Get("mikrofon"));
            if (hasSound) parts.Add(Text.Get("bilgisayar sesi"));
            string all = parts[0];
            for (int i = 1; i < parts.Count; i++) all = i == parts.Count - 1 ? Text.Format("%@ ve %@", all, parts[i]) : all + ", " + parts[i];
            all = IsKeeping ? Text.Format(IsStreaming ? "Yayında ve kliplerde %@ olacak." : "Klipte %@ olacak.", all) : IsStreaming ? Text.Format("%@ kaydedilecek ve yayınlanacak.", all) : Text.Format("%@ kaydedilecek.", all);
            string silent = null;
            if (!isOn) silent = hasSound ? Text.Get("Mikrofon kapalı.") : Text.Get("Ses kaydedilmez.");
            else if (saidMicrophone == DeviceProblem.NoPermission) silent = Text.Get("Mikrofon izni yok") + ".";
            else if (saidMicrophone == DeviceProblem.NotConnected) silent = Text.Get("Mikrofon bağlı değil") + ".";
            else if (saidMicrophone == DeviceProblem.Busy) silent = Text.Get("Mikrofon açılamadı") + ".";
            CharacterStyle who = Character;
            string stands = who == null ? null : who.Own != null ? Text.Format("Kameranın yerine %@ görünecek.", Cast.NameOf(who)) : Text.Format("Kameranın yerini %@ alacak.", Cast.NameOf(who).ToLower(Text.Culture));
            return char.ToUpper(all[0], Text.Culture) + all.Substring(1) + (silent != null ? " " + silent : "") + (stands != null ? " " + stands : "");
        }

        /// <summary>It is about to begin, and waits for the camera.</summary>
        public bool IsStarting { get { return isStarting; } }

        /// <summary>
        /// The shortcut while this window is open: begins what is chosen here. What cannot begin is shown instead, and so is a
        /// stream: that begins only with the button.
        /// </summary>
        public void StartByShortcut()
        {
            if (isStarting) return;
            if (start.IsEnabled && !IsStreaming) Start(true);
            else Reveal();
        }

        /// <param name="byShortcut">Then it always counts down: the keys may have been meant for another program.</param>
        async void Start(bool byShortcut)
        {
            CaptureSource source = Chosen;
            bool cameraOnly = IsCameraOnly;
            if (isStarting || coordinator.IsBusy || source == null || cameraOnly && !HasCamera) return;
            LiveTarget target = null;
            if (IsStreaming && ((target = live.Chosen()) == null || !shield.IsReady() || !chat.IsReady())) return;
            if (target != null)
            {
                target.Settings.Shield = shield.Rules();
                target.Settings.Sounds = new LiveSounds(Settings.LiveQuiet.Select(p => new LiveSounds.Heard { Key = p.Key, Name = p.Name }));
                target.Settings.Mirror = new LiveMirror();
            }
            isStarting = true;
            ShowStart();
            Settings.Save();
            RecordingOptions o = Wanted(source, target, byShortcut);
            // From where they stand here, the corners go to the edges of what is recorded.
            RecordingFrame.Origin = OnDesktop(finder.Place);
            levels.Suspend();
            CameraCapture running = await camera.Give();
            if (isClosed)
            {
                // The user thought better of it while the camera was still opening.
                RecordingFrame.Origin = new RectI();
                if (running != null) await Task.Run((Action)running.Dispose);
                return;
            }
            await coordinator.Start(o, running);
            RecordingFrame.Origin = new RectI();
            isStarting = false;
            ShowStart();
            if (!coordinator.IsBusy) ResumePreview();
        }

        /// <summary>What is chosen in this window.</summary>
        RecordingOptions Wanted(CaptureSource source, LiveTarget target, bool byShortcut)
        {
            string cameraId = CameraId;
            return new RecordingOptions
            {
                Source = source, CameraOnly = IsCameraOnly, CameraName = CameraName.Length > 0 ? CameraName : Text.Get("Kamera"),
                Game = IsGame, Replay = IsKeeping ? Settings.ReplayLength : 0, Reactions = IsKeeping && Settings.Reactions, SystemAudio = !IsCameraOnly && Settings.SystemAudio,
                SeparateSounds = Settings.SeparateSounds, Countdown = Settings.Countdown || byShortcut, Shortcuts = !IsCameraOnly && !IsGame && Settings.Shortcuts, Fps = Settings.Fps, Live = target, Chat = target != null ? chat.Chosen() : null,
                CameraId = cameraId.Length > 0 ? cameraId : null, MicrophoneId = Settings.MicrophoneId.Length > 0 ? Settings.MicrophoneId : null, Character = Character
            };
        }

        /// <summary>In pixels of the desktop where a part of the viewfinder is.</summary>
        RectI OnDesktop(Rect place)
        {
            if (place.IsEmpty || !finder.IsVisible) return new RectI();
            Point a = finder.PointToScreen(place.TopLeft), b = finder.PointToScreen(place.BottomRight);
            return new RectI { Left = (int)a.X, Top = (int)a.Y, Right = (int)b.X, Bottom = (int)b.Y };
        }

        /// <summary>The devices are free again.</summary>
        public void ResumePreview()
        {
            camera.Resume();
            levels.Resume();
        }

        /// <summary>Started from the menu beside the clock: the recording needs the devices.</summary>
        public Task<CameraCapture> GiveCamera()
        {
            levels.Suspend();
            return camera.Give();
        }
    }
}
