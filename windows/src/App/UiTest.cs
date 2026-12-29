using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Kadraj.Capture;
using Kadraj.Characters;
using Kadraj.Claude;
using Kadraj.Design;
using Kadraj.Interop;
using Kadraj.Library;
using Kadraj.Models;
using Kadraj.Recorder;

namespace Kadraj.App
{
    /// <summary>
    /// Opens the windows of Kadraj beyond the edge of the desktop, presses their buttons and takes pictures of them.
    /// Nobody's work is disturbed, and no camera or microphone is switched on. STA thread.
    /// </summary>
    static partial class UiTest
    {
        static string folder;

        static void Start(string output)
        {
            folder = Path.GetFullPath(output);
            Directory.CreateDirectory(folder);
            // Never the library and the settings of the user.
            Default("KADRAJ_LIBRARY", "Kadraj");
            Default("KADRAJ_SETTINGS", "settings.json");
            Default("KADRAJ_SHOTS", "Resimler");
            if (ProjectStore.IsOpen) throw new InvalidOperationException("Kütüphane denemeden önce açılmış; kullanıcının kütüphanesi olabilir.");
            KadrajWindow.IsTest = true;
            RecycleBin.IsBypassed = true;
            Shield.Programs.Open = MadeUpPrograms;
            KadrajApp.Create();
            HotKeys.IsAvailable = true;
            if (File.Exists(CrashLog.FileName)) File.Delete(CrashLog.FileName);
        }

        /// <summary>The end of a test. Errors that nobody has seen are in the log.</summary>
        static int Finish()
        {
            // Tasks tell about an error that nobody asked for when they are collected.
            GC.Collect();
            GC.WaitForPendingFinalizers();
            if (File.Exists(CrashLog.FileName)) Check(false, "hata kaydı: " + File.ReadAllText(CrashLog.FileName));
            Console.WriteLine(problems == 0 ? "TÜMÜ GEÇTİ" : problems + " SORUN");
            return problems == 0 ? 0 : 1;
        }

        static void Default(string variable, string name)
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(variable))) Environment.SetEnvironmentVariable(variable, Path.Combine(folder, name));
        }

        // ------------------------------------------------------------------ Tools

        /// <summary>Lets the interface run for a while.</summary>
        public static void Wait(int milliseconds)
        {
            DispatcherFrame frame = new DispatcherFrame();
            DispatcherTimer timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(milliseconds) };
            timer.Tick += delegate
            {
                timer.Stop();
                frame.Continue = false;
            };
            timer.Start();
            Dispatcher.PushFrame(frame);
        }

        /// <summary>Until something is as it should be; false after the time is over.</summary>
        public static bool WaitFor(Func<bool> condition, int milliseconds)
        {
            long end = RecordingClock.Now + milliseconds * 10000L;
            while (!condition())
            {
                if (RecordingClock.Now > end) return false;
                Wait(20);
            }
            return true;
        }

        /// <summary>A picture of a window or of one of its parts.</summary>
        public static void Shoot(FrameworkElement element, string name, double scale = 1)
        {
            element.UpdateLayout();
            int w = (int)Math.Ceiling(element.ActualWidth * scale), h = (int)Math.Ceiling(element.ActualHeight * scale);
            if (w < 1 || h < 1) throw new InvalidOperationException(name + ": boş");
            RenderTargetBitmap b = new RenderTargetBitmap(w, h, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            b.Render(element);
            PngBitmapEncoder encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(b));
            using (FileStream f = File.Create(Path.Combine(folder, name + ".png"))) encoder.Save(f);
            Console.WriteLine(name + ".png  " + w + "x" + h);
        }

        /// <summary>The sizes of all elements, for finding out why something is too large.</summary>
        public static void Dump(UIElement element, int depth, int indent = 0)
        {
            FrameworkElement f = element as FrameworkElement;
            TextBlock t = element as TextBlock;
            Console.WriteLine(new string(' ', indent * 2) + element.GetType().Name + " " + Math.Round(element.RenderSize.Width) + "x" + Math.Round(element.RenderSize.Height)
                + " ister " + Math.Round(element.DesiredSize.Width) + "x" + Math.Round(element.DesiredSize.Height) + (t != null ? " \"" + t.Text + "\"" : ""));
            if (depth > 0)
                for (int i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
                {
                    UIElement child = VisualTreeHelper.GetChild(element, i) as UIElement;
                    if (child != null && child.Visibility != Visibility.Collapsed) Dump(child, depth - 1, indent + 1);
                }
        }

        public static IEnumerable<T> All<T>(DependencyObject root) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(root, i);
                if (child is T) yield return (T)child;
                foreach (T t in All<T>(child)) yield return t;
            }
        }

        static string TextOf(DependencyObject element)
        {
            string name = AutomationProperties.GetName(element);
            if (!string.IsNullOrEmpty(name)) return name;
            foreach (TextBlock t in All<TextBlock>(element)) if (t.FontFamily != Theme.Icons && t.Text.Length > 0) return t.Text;
            return "";
        }

        /// <summary>The button with this text or tip.</summary>
        public static ButtonBase Button(DependencyObject root, string turkish)
        {
            string name = Text.Get(turkish).Replace("%@", HotKeys.RecordName);
            foreach (ButtonBase b in All<ButtonBase>(root)) if (b.IsVisible && TextOf(b) == name) return b;
            throw new InvalidOperationException("Düğme yok: " + name);
        }

        public static void Press(ButtonBase button)
        {
            if (!button.IsEnabled) throw new InvalidOperationException("Düğme kapalı: " + TextOf(button));
            AutomationPeer peer = UIElementAutomationPeer.CreatePeerForElement(button);
            IToggleProvider toggle = peer.GetPattern(PatternInterface.Toggle) as IToggleProvider;
            ISelectionItemProvider choice = peer.GetPattern(PatternInterface.SelectionItem) as ISelectionItemProvider;
            if (toggle != null) toggle.Toggle();
            else if (choice != null) choice.Select();
            else ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
            Wait(30);
        }

        static T Open<T>() where T : Window
        {
            foreach (Window w in Application.Current.Windows) if (w is T) return (T)w;
            return null;
        }

        // ------------------------------------------------------------------ Pictures of everything

        /// <summary>"--ui-shots": the windows with made-up devices, for the eye.</summary>
        public static int Shots(string output, string video)
        {
            Start(output);
            Glyphs();
            Pretend(video);

            KadrajApp.OpenLibrary();
            LibraryWindow library = Open<LibraryWindow>();
            Wait(900);
            Shoot(library, "library");
            library.Width = 760;
            library.Height = 520;
            Wait(200);
            Shoot(library, "library-small");

            Settings.Shared.CameraId = "file:" + video;
            Settings.Shared.CameraName = "Web kamerası";
            KadrajApp.OpenRecorder();
            RecorderWindow recorder = Open<RecorderWindow>();
            recorder.Refresh();
            Wait(2500);
            Shoot(recorder, "recorder", 2);
            foreach (ComboBox box in All<ComboBox>(recorder).Where(b => b.IsVisible).ToList()) ShootList(box, "list-" + box.Items.Count);
            Shoot(Laid(recorder.BuildSources()), "menu-displays");
            if (Environment.GetEnvironmentVariable("KADRAJ_DUMP") != null) Dump(recorder, 9);
            Press(Button(recorder, "Ayarlar"));
            Wait(400);
            Shoot(recorder, "recorder-options");
            Press(Button(recorder, "Ayarlar"));
            Settings.Shared.Character = "cat 2";
            recorder.Refresh();
            Wait(1500);
            Shoot(recorder, "recorder-character");
            CameraPicker people = All<CameraPicker>(recorder).First();
            OpenUnseen(people);
            ShootUnseen(people.Board, "list-with-characters");
            people.Close();
            Settings.Shared.Character = "";
            recorder.Refresh();
            // The other kinds of recordings, one after the other.
            Press(Button(recorder, "Pencere"));
            Wait(900);
            Shoot(recorder, "recorder-window");
            Settings.Shared.CameraId = Settings.Shared.MicrophoneId = "";
            RecorderWindow.WindowList = delegate { return PaintedSources.Windows(8); };
            recorder.Refresh();
            Wait(1200);
            Shoot(recorder, "recorder-windows");
            RecorderWindow.WindowList = delegate { return new List<CaptureSource>(); };
            recorder.Refresh();
            Wait(600);
            Shoot(recorder, "recorder-window-none");
            Pretend(video);
            Press(Button(recorder, "Oyun"));
            Press(Button(recorder, "Kamerayı kaydet"));
            Press(Button(recorder, "Mikrofonu kaydet"));
            recorder.Refresh();
            Wait(1500);
            Shoot(recorder, "recorder-game");
            Shoot(Laid(recorder.BuildSources()), "menu-sources");
            Press(Button(recorder, "Yalnızca son saniyeler"));
            Wait(400);
            Shoot(recorder, "recorder-game-keeping");
            Press(Button(recorder, "Oyunun tamamı"));
            Press(Button(recorder, "Yalnızca Kamera"));
            Wait(1500);
            Shoot(recorder, "recorder-camera");
            RecorderWindow.CameraList = delegate { return new List<CaptureDevice>(); };
            Settings.Shared.CameraId = "";
            recorder.Refresh();
            Wait(600);
            Shoot(recorder, "recorder-camera-none");
            Pretend(video);
            Press(Button(recorder, "Ekran"));
            recorder.Close();
            // A laptop whose taskbar leaves little room: then everything is smaller.
            RecorderWindow.LowDisplay = 560;
            KadrajApp.OpenRecorder();
            recorder = Open<RecorderWindow>();
            recorder.Refresh();
            Wait(1200);
            Shoot(recorder, "recorder-low");
            recorder.Close();
            RecorderWindow.LowDisplay = 0;

            Shoot(Laid(library.MenuFor(ProjectStore.Shared.Projects[0])), "menu-recording");
            Shoot(Laid(library.BuildMenu(library)), "menu-library");
            Shoot(Laid(TrayIcon.BuildMenu()), "menu-tray");
            RecordingStatus status = new RecordingStatus { Elapsed = 754, Kept = 42 };
            Shoot(Laid(TrayIcon.BuildMenu(RecordingPhase.Recording, false, status)), "menu-tray-recording");
            Shoot(Laid(TrayIcon.BuildMenu(RecordingPhase.Recording, true, status)), "menu-tray-keeping");
            status.IsPaused = true;
            Shoot(Laid(TrayIcon.BuildMenu(RecordingPhase.Recording, false, status)), "menu-tray-paused");
            Shoot(Laid(TrayIcon.BuildMenu(RecordingPhase.Countdown, false, status)), "menu-tray-countdown");
            Shoot(Laid(TrayIcon.BuildMenu(RecordingPhase.Finishing, false, status)), "menu-tray-saving");
            ShootDialog("dialog-message", delegate { Dialog.Tell(library, "Kamera ve mikrofon kaydedilmedi", "İkisinden de bir şey alınamadı. Kaydın geri kalanı tamam."); });
            // As much text as there is anywhere, and three buttons.
            ShootDialog("dialog-long", delegate { Introduction.Choose(library); });
            ShootDialog("dialog-delete", delegate { library.Delete(ProjectStore.Shared.Projects[0]); });
            ShootDialog("dialog-rename", delegate { library.Rename(ProjectStore.Shared.Projects[0]); });
            library.Close();
            Wait(500);
            return 0;
        }

        /// <summary>The way to Claude from the menu of the library. Neither Claude nor the folder with the extension is opened.</summary>
        public static int Introduce(string output)
        {
            Start(output);
            KadrajApp.OpenLibrary();
            LibraryWindow library = Open<LibraryWindow>();
            Wait(500);
            Shoot(Laid(library.BuildMenu(library)), "menu-library");
            Introduction.IsAppThere = false;
            ShootDialog("claude-setup", delegate { Introduction.Begin(library); });
            ShootDialog("claude-choice", delegate { Introduction.Choose(library); });
            ShootDialog("claude-app", delegate { Introduction.GiveExtension(library); });
            bool wantsFolder = true;
            ShootDialog("claude-confirm", delegate { wantsFolder = Introduction.WantsFolder(library); });
            Check(!wantsFolder && Outside.Opened.Count == 0, "yanıtlanmadan kapanan soru klasör açmıyor");
            ShootDialog("claude-code", delegate { Introduction.GiveCommand(library); });

            List<string> asked = new List<string>();
            int[] answers = null;
            Dialog.Robot = delegate(string title, string[] buttons)
            {
                asked.Add(title + ": " + buttons[answers[asked.Count]]);
                return answers[asked.Count - 1];
            };
            answers = new[] { 2 };
            Ui.Copied = null;
            Introduction.Choose(library);
            Check(asked.Count == 1 && Ui.Copied == null, "vazgeçince bir şey olmuyor");
            asked.Clear();
            answers = new[] { 1, 0 };
            Introduction.Choose(library);
            Check(asked.Count == 2 && Ui.Copied == Introduction.CommandLine, "Claude Code: komut kopyalandı");
            // Without and with a Claude app, and what is answered then: only whoever wants the folder gets to see it.
            string way = "", file = Introduction.ExtensionFile;
            foreach (int[] one in new[] { new[] { 0, 1 }, new[] { 0, 0 }, new[] { 1, 0 }, new[] { 1, 1 } })
            {
                asked.Clear();
                Outside.Opened.Clear();
                Introduction.IsAppThere = one[0] == 1;
                answers = new[] { 0, one[1] };
                File.Delete(file);
                Introduction.Choose(library);
                way += asked.Count + (File.Exists(file) ? "+" : "-") + string.Concat(Outside.Opened.Select(o => !o.Contains(file) ? "?" : o.Contains("explorer.exe /select") ? "klasör" : o.Contains("claude-desktop.exe") ? "Claude " : "?")) + ", ";
            }
            Check(way == "2+, 2+klasör, 2+Claude , 2+Claude klasör, ", "Claude uygulaması: uzantı hazır, klasör yalnızca istenince açılıyor: " + way);
            Introduction.IsAppThere = null;
            Dialog.Robot = null;
            library.Close();

            // A version that Claude has made with 2.6.0, and the print beside it, made by that program. Whoever adds a field to a
            // project sees here that it has to be left out of the print as long as nobody uses it (Versions.PrintOf).
            const string id = "6F1A2C3D-0000-4000-8000-00000000000";
            Project version = Project.FromText(("{'id':'" + id + "1','name':'Kesilmiş','duration':12.5,'screen':{'file':'screen.mp4','pixelWidth':1920,'pixelHeight':1080,'game':true},"
                + "'camera':{'file':'camera.mp4'},'clips':[{'id':'" + id + "2','sourceStart':1,'sourceEnd':9}],'zooms':[{'id':'" + id + "3','start':2,'end':4}],"
                + "'masks':[{'id':'" + id + "4','start':2,'end':4,'x':0.1,'y':0.1,'width':0.2,'height':0.2}],'layouts':[{'id':'" + id + "5','start':5,'end':7}],"
                + "'crop':{'width':0.9},'face':{'width':0.2,'height':0.2}}").Replace('\'', '"'));
            const string print = "rmkroIh6dK39PQjj0g8xiSxEwiqg079LryR+uRqi1rg=";
            Check(Kadraj.Claude.Versions.PrintOf(version) == print, "2.6.0'da yapılan sürüm değişmemiş sayılıyor");
            version.Name = "Başka ad";
            Check(Kadraj.Claude.Versions.PrintOf(version) == print, "adı değişince de");
            version.Export.SizeLimit = 20;
            string limited = Kadraj.Claude.Versions.PrintOf(version);
            version.Export.SizeLimit = 0;
            version.Zooms[0].End = 5;
            Check(limited != print && Kadraj.Claude.Versions.PrintOf(version) != print, "kullanıcının değiştirdiği fark ediliyor");
            return Finish();
        }

        static FrameworkElement Laid(FrameworkElement e)
        {
            // A text in it that has changed since tells its new size only now.
            e.UpdateLayout();
            e.Measure(new Size(2000, 5000));
            e.Arrange(new Rect(e.DesiredSize));
            return e;
        }

        static void ShootList(ComboBox box, string name)
        {
            FrameworkElement list = (FrameworkElement)((Popup)box.Template.FindName("PART_Popup", box)).Child;
            list.Opacity = 0;
            box.IsDropDownOpen = true;
            Wait(400);
            ShootUnseen(list, name);
            box.IsDropDownOpen = false;
            Wait(200);
            list.Opacity = 1;
        }

        /// <summary>
        /// A picture of what a pop-up shows. Windows brings pop-ups onto the desktop although their windows are beyond its edge,
        /// so they have an opacity of 0 as long as they are open, and only the picture gets to see them.
        /// </summary>
        static void ShootUnseen(FrameworkElement content, string name)
        {
            FrameworkElement all = content;
            for (FrameworkElement e = content; e != null; e = VisualTreeHelper.GetParent(e) as FrameworkElement) all = e;
            content.Opacity = 1;
            Shoot(all, name);
            content.Opacity = 0;
        }

        /// <summary>Opens the cameras and whoever stands in for them, unseen.</summary>
        static void OpenUnseen(CameraPicker picker)
        {
            picker.Board.Opacity = 0;
            picker.Open();
            Wait(200);
            WaitFor(() => All<CharacterView>(picker.Board).All(v => !v.IsVisible || v.HasPicture), 15000);
        }

        static void ShootDialog(string name, Action open)
        {
            DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            timer.Tick += delegate
            {
                timer.Stop();
                Dialog d = Open<Dialog>();
                Shoot(d, name);
                d.Close();
            };
            timer.Start();
            open();
        }

        // ------------------------------------------------------------------ Whole recordings

        static int problems;

        static void Check(bool fine, string what)
        {
            if (!fine) problems++;
            Console.WriteLine((fine ? "  tamam  " : "  HATA   ") + what);
        }

        static RecordingCoordinator Coordinator { get { return RecordingCoordinator.Shared; } }

        static bool Reaches(RecordingPhase phase, int milliseconds = 15000)
        {
            bool reached = WaitFor(delegate { return Coordinator.Phase == phase; }, milliseconds);
            Check(reached, "aşama: " + phase + (reached ? "" : ", ama " + Coordinator.Phase));
            return reached;
        }

        /// <summary>"--ui-test": records a window of its own through the buttons that a user would press.</summary>
        public static int Flow(string output, string video)
        {
            Start(output);
            Pretend(video);
            List<string> questions = new List<string>();
            int answer = 0;
            Dialog.Robot = delegate(string title, string[] buttons)
            {
                questions.Add(title);
                return Math.Min(answer, buttons.Length - 1);
            };
            TestWindow window = TestWindow.Open(0);
            Media.SoundOutput tone = System.Threading.Tasks.Task.Run(delegate { return SessionTest.Tone(); }).Result;
            bool audible = System.Threading.Tasks.Task.Run(delegate { return tone.WaitUntilOpen(2000); }).Result;
            if (!audible) Console.WriteLine("Bu bilgisayarda ses çıkışı yok; mikrofonsuz kaydediliyor");
            RecorderWindow.WindowList = delegate { return new List<CaptureSource> { CaptureSource.Window(window.Window) }; };
            Settings.Shared.CameraId = "file:" + video;
            Settings.Shared.MicrophoneId = audible ? SoundCapture.LoopbackId : "";
            Settings.Shared.DidPickDefaults = true;
            ProjectStore store = ProjectStore.Shared;
            int before = store.Projects.Count;

            string unknown = "";
            foreach (System.Reflection.FieldInfo f in typeof(Glyph).GetFields()) if (!Glyph.Exists((string)f.GetValue(null))) unknown += " " + f.Name;
            Check(unknown == "", "bu Windows bütün simgeleri tanıyor" + unknown);

            Console.WriteLine("Baştan sona bir kayıt");
            KadrajApp.OpenLibrary();
            LibraryWindow library = Open<LibraryWindow>();
            Wait(500);
            Shoot(library, "empty");
            Press(Button(library, "İlk Kaydını Başlat"));
            RecorderWindow recorder = Open<RecorderWindow>();
            Check(recorder != null, "kayıt penceresi açıldı");
            Press(Button(recorder, "Pencere"));
            recorder.Refresh();
            Check(WaitFor(delegate { return Button(recorder, "Kaydı Başlat").IsEnabled; }, 5000), "kayıt başlatılabilir");
            Wait(1200);
            Press(Button(recorder, "Kaydı Başlat"));
            if (!Reaches(RecordingPhase.Countdown)) return 1;
            Check(!library.IsVisible && !recorder.IsVisible, "pencereler gizlendi");
            Wait(700);
            Shoot(Open<CountdownWindow>(), "countdown", 2);
            Reaches(RecordingPhase.Recording);
            Wait(1500);
            ControlBarWindow bar = Open<ControlBarWindow>();
            Shoot(bar, "bar", 2);
            Shoot(Open<CameraBubbleWindow>(), "bubble", 2);
            Check(Coordinator.Status.Camera == DeviceState.On, "kamera kaydediliyor");
            Press(Button(bar, "Duraklat"));
            Check(Coordinator.IsPaused, "duraklatıldı");
            Wait(400);
            Shoot(bar, "bar-paused", 2);
            double paused = Coordinator.Status.Elapsed;
            Wait(800);
            Check(Math.Abs(Coordinator.Status.Elapsed - paused) < 0.02, "süre duruyor");
            Press(Button(bar, "Devam Et"));
            Press(Button(bar, "Kaydı sil"));
            Wait(200);
            Shoot(bar, "bar-question", 2);
            Press(Button(bar, "Vazgeç"));
            Wait(2600);
            // A computer that has something else to do right then
            Action busy = delegate { if (Coordinator.Phase == RecordingPhase.Finishing) System.Threading.Thread.Sleep(700); };
            Coordinator.PhaseChanged += busy;
            RecordingClock clock = ((RecordingSession)Field(Coordinator, "session")).Clock;
            ButtonBase stop = Button(bar, "Durdur");
            double pressed = 0;
            // The click waits for its turn, see Press. This one's turn comes right before it: until then the film rightly goes on.
            stop.Dispatcher.BeginInvoke(DispatcherPriority.Input, (Action)delegate { if (!clock.HasStopped) pressed = clock.Length / (double)RecordingClock.Second; });
            Press(stop);
            Reaches(RecordingPhase.Idle);
            Coordinator.PhaseChanged -= busy;
            Wait(1200);
            Check(store.Projects.Count == before + 1, "kayıt kütüphanede");
            Check(Open<ControlBarWindow>() == null && Open<CameraBubbleWindow>() == null && Open<CountdownWindow>() == null, "kayıt pencereleri kapandı");
            Check(Open<RecorderWindow>() == null, "kayıt paneli kapandı");
            Check(library.IsVisible, "kütüphane geri geldi");
            Kadraj.Editor.EditorWindow editor = Open<Kadraj.Editor.EditorWindow>();
            Check(editor != null, "düzenleyici açıldı");
            Check(questions.Count == 0, "soru sorulmadı " + string.Join(", ", questions));
            if (store.Projects.Count > 0)
            {
                Project p = store.Projects[0];
                Check(p.HasCameraVideo && p.Duration > 4 && p.Duration < 7, "süre " + p.Duration.ToString("0.00"));
                Check(p.Duration - pressed < 0.5, "film, Durdur'a basılınca bitiyor: " + (p.Duration - pressed).ToString("0.00") + " sn sonra");
            }
            if (editor != null) Edit(editor, i => answer = i, questions);
            Check(store.Projects.Count == before, "kayıt silindi");
            questions.Clear();

            Console.WriteLine("Kısayolla başlat, geri sayımda vazgeç");
            int folders = store.Folders().Count;
            Coordinator.Toggle();
            Reaches(RecordingPhase.Countdown);
            Wait(300);
            Coordinator.Toggle();
            Reaches(RecordingPhase.Idle);
            Check(store.Folders().Count == folders, "geride klasör kalmadı");
            Check(library.IsVisible, "kütüphane geri geldi");

            Console.WriteLine("Kısayolla başlat, geri sayım biterken vazgeç");
            bool wasRecording = false;
            Action watch = delegate { wasRecording |= Coordinator.Phase == RecordingPhase.Recording; };
            Coordinator.PhaseChanged += watch;
            RecordingSession.Beginning = delegate { library.Dispatcher.Invoke((Action)Coordinator.Toggle); };
            Coordinator.Toggle();
            Reaches(RecordingPhase.Countdown);
            Reaches(RecordingPhase.Idle);
            RecordingSession.Beginning = null;
            Coordinator.PhaseChanged -= watch;
            Check(!wasRecording, "kayıt başlamadı");
            Check(store.Folders().Count == folders, "geride klasör kalmadı");
            Check(library.IsVisible, "kütüphane geri geldi");

            Console.WriteLine("Kısayolla başlat, kaydı sil");
            Coordinator.Toggle();
            Reaches(RecordingPhase.Recording);
            Wait(800);
            bar = Open<ControlBarWindow>();
            Press(Button(bar, "Kaydı sil"));
            Press(Button(bar, "Sil"));
            Reaches(RecordingPhase.Idle);
            Wait(300);
            Check(store.Folders().Count == folders, "geride klasör kalmadı");

            Console.WriteLine("Olmayan mikrofon: sorulur, onsuz kaydedilir");
            RecordingOptions o = Coordinator.LastOptions.Copy();
            o.MicrophoneId = "{0.0.1.00000000}.{00000000-0000-0000-0000-000000000000}";
            o.CameraId = null;
            o.Countdown = false;
            questions.Clear();
            System.Threading.Tasks.Task t = Coordinator.Start(o, null);
            Reaches(RecordingPhase.Recording);
            Check(questions.Count == 1 && questions[0] == Text.Get("Mikrofon bağlı değil"), "soru: " + string.Join(", ", questions));
            Wait(700);
            Check(Coordinator.Status.Microphone == DeviceState.Off, "mikrofonsuz");

            Console.WriteLine("Kaydedilen pencere kapanır");
            questions.Clear();
            window.End();
            Reaches(RecordingPhase.Idle);
            Wait(1200);
            Check(questions.Count == 1 && questions[0] == Text.Get("Kayıt erken durdu"), "bildirim: " + string.Join(", ", questions));
            Check(store.Projects.Count == before + 1, "kayıt kütüphanede");
            editor = Open<Kadraj.Editor.EditorWindow>();
            if (editor != null) editor.Close();

            Console.WriteLine("Kaybolan pencereyle kayıt başlamaz");
            questions.Clear();
            t = Coordinator.Start(o, null);
            Reaches(RecordingPhase.Idle);
            WaitFor(delegate { return questions.Contains(Text.Get("Kayıt başlatılamadı")); }, 3000);
            Check(questions.Contains(Text.Get("Kayıt başlatılamadı")), "bildirim: " + string.Join(", ", questions));

            Console.WriteLine("Kütüphane");
            questions.Clear();
            Dialog.RobotText = "Yeni ad";
            library.Rename(store.Projects[0]);
            Check(store.Projects[0].Name == "Yeni ad" && new ProjectStore(store.Root).Projects[0].Name == "Yeni ad", "yeniden adlandırıldı");
            Wait(300);
            Shoot(library, "library-after");
            library.Delete(store.Projects[0]);
            Check(store.Projects.Count == before && new ProjectStore(store.Root).Projects.Count == before, "silindi");
            library.Close();
            System.Threading.Tasks.Task.Run(delegate { tone.Dispose(); }).Wait();
            Wait(300);
            return Finish();
        }

        static void Pretend(string video)
        {
            RecorderWindow.CameraList = delegate { return new List<CaptureDevice> { new CaptureDevice { Id = "file:" + video, Name = "Web kamerası" } }; };
            RecorderWindow.MicrophoneList = delegate
            {
                return new List<CaptureDevice> { new CaptureDevice { Id = SoundCapture.LoopbackId, Name = "Mikrofon (USB Audio)" }, new CaptureDevice { Id = "other", Name = "Kulaklıklı Mikrofon (Bluetooth)" } };
            };
            RecorderWindow.DisplayList = PaintedSources.Displays;
            RecorderWindow.WindowList = delegate { return PaintedSources.Windows(4); };
            SourceViews.Painter = PaintedSources.Paint;
            // Somebody speaks, and music plays quietly.
            SoundLevels.Pretended = delegate(string microphone) { return microphone == null ? 0.02f : 0.2f; };
        }

        /// <summary>All signs with their names: a wrong number shows at once.</summary>
        static void Glyphs()
        {
            foreach (string font in new[] { "Segoe Fluent Icons", "Segoe MDL2 Assets" })
            {
                UniformGrid grid = new UniformGrid { Columns = 10, Background = Theme.Ground, Width = 1100 };
                foreach (System.Reflection.FieldInfo f in typeof(Glyph).GetFields())
                {
                    TextBlock sign = Ui.Icon((string)f.GetValue(null), 26);
                    sign.FontFamily = new FontFamily(font);
                    TextBlock name = Ui.Text(f.Name, 11, null, Theme.Text2);
                    name.HorizontalAlignment = HorizontalAlignment.Center;
                    grid.Children.Add(Ui.Margin(Ui.Column(6, sign, name), 6, 12, 6, 12));
                }
                grid.Measure(new Size(1100, 4000));
                grid.Arrange(new Rect(grid.DesiredSize));
                Shoot(grid, "glyphs-" + (font.Contains("Fluent") ? "11" : "10"));
            }
        }
    }
}
