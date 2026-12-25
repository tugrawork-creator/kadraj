using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Kadraj.Design;
using Kadraj.Editor;
using Kadraj.Interop;
using Kadraj.Library;
using Kadraj.Media;
using Kadraj.Models;
using Kadraj.Recorder;
using Kadraj.Rendering;
using Kadraj.Shots;

namespace Kadraj.App
{
    /// <summary>The search for parts in which nothing happens, with a recording made for it.</summary>
    static partial class UiTest
    {
        /// <summary>
        /// A sign that something takes a while turns in the window. What is not urgent gets its turn all the same, and as soon as
        /// the sign is gone the window has nothing to draw any more.
        /// </summary>
        static void Waiting()
        {
            Console.WriteLine("Bekleme işareti");
            StackPanel all = new StackPanel();
            for (int i = 0; i < 4; i++) all.Children.Add(new Spinner(24));
            KadrajWindow w = new KadrajWindow("Deneme", System.Windows.ResizeMode.NoResize) { Width = 300, Height = 200, Content = all };
            w.Show();
            PropertyInfo name = typeof(DispatcherOperation).GetProperty("Name", BindingFlags.Instance | BindingFlags.NonPublic);
            int drawn = 0, turns = 0;
            DispatcherHookEventHandler count = delegate(object sender, DispatcherHookEventArgs e)
            {
                if (((string)name.GetValue(e.Operation, null)).Contains("RenderMessageHandler")) drawn++;
            };
            DispatcherTimer patient = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(50) };
            patient.Tick += delegate { turns++; };
            // Counts for a second, with a timer that nothing holds up.
            Action<double> second = delegate(double seconds)
            {
                drawn = turns = 0;
                DispatcherFrame frame = new DispatcherFrame();
                DispatcherTimer end = new DispatcherTimer(DispatcherPriority.Send) { Interval = TimeSpan.FromSeconds(seconds) };
                end.Tick += delegate
                {
                    end.Stop();
                    frame.Continue = false;
                };
                end.Start();
                Dispatcher.PushFrame(frame);
            };
            w.Dispatcher.Hooks.OperationCompleted += count;
            patient.Start();
            second(0.3);
            second(1);
            Check(drawn >= 5 && turns >= 5, "dönerken: " + drawn + " resim, acelesi olmayana " + turns + " kez sıra geldi");
            for (int i = 0; i < 3; i++)
            {
                Ui.Show(all, false);
                second(0.1);
                Ui.Show(all, true);
                second(0.1);
            }
            Ui.Show(all, false);
            second(0.3);
            second(1);
            Check(drawn <= 3 && turns >= 10, "gidince: " + drawn + " resim, acelesi olmayana " + turns + " kez sıra geldi");
            patient.Stop();
            w.Dispatcher.Hooks.OperationCompleted -= count;
            w.Close();
        }

        /// <summary>
        /// Pictures that take the place of each other are let go: a window that is open for a night changes its size again and
        /// again when the displays sleep, and each light is as large as the window.
        /// </summary>
        static void Replacing()
        {
            Console.WriteLine("Resimler birbirinin yerini alıyor");
            LitGround ground = new LitGround();
            FadingPicture small = new FadingPicture(6) { Width = 160, Height = 90 };
            Grid all = new Grid();
            all.Children.Add(ground);
            all.Children.Add(small);
            KadrajWindow w = new KadrajWindow("Deneme", System.Windows.ResizeMode.NoResize) { Width = 480, Height = 320, Content = all };
            w.Show();
            Motion.IsTried = true;
            try
            {
                // Once each one has all the time it needs, and once the next one is there before the last one is.
                foreach (int pause in new[] { 480, 0 })
                {
                    List<WeakReference> lights = new List<WeakReference>(), pictures = new List<WeakReference>();
                    int most = 0;
                    double thinnest = 1;
                    // How much of the ground what lies on it covers
                    Func<Panel, double> cover = p => 1 - p.Children.Cast<System.Windows.UIElement>().Aggregate(1.0, (open, e) => open * (1 - e.Opacity));
                    for (int i = 0; i < 12; i++)
                    {
                        w.Width = 480 + i % 2 * 40;
                        Wait(30);
                        Replace(ground, small, i, lights, pictures);
                        most = Math.Max(most, Math.Max(ground.Children.Count, small.Children.Count));
                        thinnest = Math.Min(thinnest, Math.Min(cover(ground), cover(small)));
                        Wait(pause);
                    }
                    // The window is still open: closed, it would let go of everything.
                    Func<List<WeakReference>, int> alive = delegate(List<WeakReference> all12)
                    {
                        GC.Collect();
                        GC.WaitForPendingFinalizers();
                        GC.Collect();
                        return all12.Count(x => x.IsAlive);
                    };
                    WaitFor(() => ground.Children.Count == 1 && small.Children.Count == 1, 3000);
                    WaitFor(() => alive(lights) <= 2 && alive(pictures) <= 2, 3000);
                    int light = alive(lights), picture = alive(pictures);
                    Check(lights.Count == 12 && light >= 1 && light <= 2, "12 ışıktan " + light + " tanesi bellekte");
                    Check(picture >= 1 && picture <= 2, "12 küçük resimden " + picture + " tanesi bellekte");
                    Check(thinnest > 0.99, "aradan zemin görünmüyor: " + thinnest.ToString("0.00"));
                    Check(most <= 3 && ground.Children.Count == 1 && small.Children.Count == 1, "üst üste en çok " + most + ", sonunda " + ground.Children.Count + " ve " + small.Children.Count);
                }
                ground.Take(null, new System.Windows.Rect());
                small.Source = null;
                Check(WaitFor(() => ground.Children.Count == 0 && small.Children.Count == 0, 3000), "resim gidince geriye bir şey kalmıyor");
            }
            finally
            {
                Motion.IsTried = false;
            }
            w.Close();
        }

        [DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr window, int message, IntPtr w, IntPtr l);

        /// <summary>A window that fills the screen finds its edges again after a display was away. It is never shown here.</summary>
        static void DisplayReturns()
        {
            Console.WriteLine("Ekran gidip geliyor");
            const int displayChange = 0x7E, settingChange = 0x1A, workArea = 0x2F, otherSetting = 0x10, beyond = 8;
            KadrajWindow w = new KadrajWindow("Deneme", System.Windows.ResizeMode.CanResize) { Width = 500, Height = 400 };
            IntPtr handle = new System.Windows.Interop.WindowInteropHelper(w).EnsureHandle();
            Border frame = (Border)w.Content;
            Desktop.MonitorInfo info = new Desktop.MonitorInfo { Size = Marshal.SizeOf(typeof(Desktop.MonitorInfo)) };
            Desktop.GetMonitorInfo(Desktop.MonitorFromWindow(IntPtr.Zero, 1), ref info);
            RectI area = info.WorkArea;
            // As Windows places a window that fills the display: larger than the room that there is.
            Action<int> place = delegate(int right)
            {
                const uint noOrder = 4, noActivate = 0x10;
                Desktop.SetWindowPos(handle, IntPtr.Zero, area.Left - beyond + right, area.Top - beyond, area.Width + 2 * beyond, area.Height + 2 * beyond, noOrder | noActivate);
            };
            Action<int, int> say = delegate(int message, int part) { SendMessage(handle, message, new IntPtr(part), IntPtr.Zero); };
            System.Windows.Thickness wrong = new System.Windows.Thickness(7777);
            Func<bool> isRight = delegate
            {
                double scale = Math.Max(96, Desktop.GetDpiForWindow(handle)) / 96.0;
                System.Windows.Thickness m = frame.Margin;
                return new[] { m.Left, m.Top, m.Right, m.Bottom }.All(x => Near(x, beyond / scale, 0.01));
            };
            place(0);
            Wait(50);
            frame.Margin = wrong;
            say(displayChange, 32);
            place(1);
            place(0);
            Wait(50);
            Check(frame.Margin == wrong, "küçük pencerenin kenarına dokunulmuyor");
            w.WindowState = System.Windows.WindowState.Maximized;
            foreach (int[] news in new[] { new[] { displayChange, 32 }, new[] { settingChange, workArea } })
            {
                frame.Margin = wrong;
                say(news[0], news[1]);
                Wait(50);
                Check(!w.IsVisible && isRight(), "ekranı kaplayan pencere yeniden yerleşiyor: " + frame.Margin);
            }
            frame.Margin = wrong;
            say(settingChange, otherSetting);
            Wait(50);
            Check(frame.Margin == wrong, "başka ayarlarda değil");
            // The news comes first, and only then does Windows put the window where it belongs.
            place(700);
            say(displayChange, 32);
            Wait(50);
            bool wasWrong = !isRight();
            place(0);
            Wait(50);
            Check(wasWrong && isRight(), "Windows pencereyi sonradan yerine koyunca da: " + frame.Margin);
            w.Close();
        }

        /// <summary>The window manager is found at once, and it is the right one.</summary>
        static void WhoDraws()
        {
            Console.WriteLine("Ekranı çizen program");
            int byName = GraphicsCapture.PainterByName(), byWindow = GraphicsCapture.PainterByWindow();
            System.Diagnostics.Stopwatch s = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 20; i++) GraphicsCapture.PainterByWindow();
            Check(byWindow == byName || byWindow == 0, (byWindow == 0 ? "penceresi yok, adından bulunuyor" : "penceresinden de adından da aynı") + ", " + (s.Elapsed.TotalMilliseconds / 20).ToString("0.00") + " ms");
            Check(GraphicsCapture.Painter() == byName && (byName == 0 || !Desktop.IsGone((uint)byName)), "çalıştığı biliniyor");
        }

        /// <summary>The pictures of windows that are not there any more are let go while the recorder stays open.</summary>
        static void ClosedWindows()
        {
            Console.WriteLine("Kapanan pencereler");
            Func<Capture.CaptureSource, int, BitmapSource> painter = SourceViews.Painter;
            SourceViews.Painter = delegate
            {
                BitmapSource b = BitmapSource.Create(2, 2, 96, 96, System.Windows.Media.PixelFormats.Bgr32, null, new byte[16], 8);
                b.Freeze();
                return b;
            };
            SourceViews views = new SourceViews();
            List<Capture.CaptureSource> displays = PaintedSources.Displays(), first = PaintedSources.Windows(4), then = PaintedSources.Windows(4);
            for (int i = 1; i < then.Count; i++) then[i].Handle = new IntPtr(100 + i);
            views.Take(displays);
            Check(WaitFor(() => views.Of(displays[1]) != null, 3000), "ekranların resmi var");
            views.Take(first);
            Check(WaitFor(() => first.All(s => views.Of(s) != null), 3000), "dört pencerenin resmi var");
            views.Take(then);
            Check(first.Skip(1).All(s => views.Of(s) == null) && views.Of(first[0]) != null, "üçü kapanınca resimleri gidiyor, kalanınki duruyor");
            Check(WaitFor(() => then.All(s => views.Of(s) != null), 3000) && displays.All(s => views.Of(s) != null), "yenileri geliyor, ekranlarınki duruyor");
            views.Take(displays.Concat(then.Take(1)));
            Wait(100);
            Check(then.All(s => views.Of(s) != null), "oyunda öbür pencerelerin resmi silinmiyor");
            views.Close();
            SourceViews.Painter = painter;
        }

        /// <summary>Apart from the rest, so that nothing but the window can still hold a picture.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        static void Replace(LitGround ground, FadingPicture small, int number, List<WeakReference> lights, List<WeakReference> pictures)
        {
            byte[] pixels = new byte[64 * 36 * 4];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = (byte)(i * (number + 3));
            BitmapSource picture = BitmapSource.Create(64, 36, 96, 96, System.Windows.Media.PixelFormats.Bgr32, null, pixels, 64 * 4);
            picture.Freeze();
            Func<object> top = () => ground.Children.Count == 0 ? null : ((Image)ground.Children[ground.Children.Count - 1]).Source;
            object before = top();
            ground.Take(picture, new System.Windows.Rect(40, 40, 200, 112));
            if (WaitFor(() => top() != before, 5000)) lights.Add(new WeakReference(top()));
            small.Source = picture;
            pictures.Add(new WeakReference(picture));
        }

        /// <summary>The menu of the icon beside the clock belongs to no window. It has closed by itself as soon as it was open.</summary>
        static void MenuStays()
        {
            Console.WriteLine("Saatin yanındaki simgenin menüsü");
            // On a desktop that nobody sees no menu gets the keyboard, and only one that had it has ever closed: this tells something on GitHub's machines.
            bool isSeen = Environment.GetEnvironmentVariable("CI") == "true";
            // Whoever clicks there has Kadraj in front with that click. Here a window has to see to it.
            System.Windows.Window window = new System.Windows.Window { Width = 200, Height = 100, Left = 40, Top = 40 };
            window.Show();
            window.Activate();
            Wait(300);
            using (HwndSource front = new HwndSource(new HwndSourceParameters("Kadraj") { WindowStyle = unchecked((int)0x80000000), ExtendedWindowStyle = (int)Desktop.ToolWindow, Width = 0, Height = 0 }))
                for (int i = 1; i <= 3; i++)
                {
                    ContextMenu menu = TrayIcon.BuildMenu();
                    bool hasClosed = false;
                    menu.Closed += delegate { hasClosed = true; };
                    TrayIcon.Open(menu, front.Handle);
                    Wait(500);
                    Check(menu.IsOpen && !hasClosed && (menu.IsKeyboardFocusWithin || !isSeen), i + ". kez açıldı, açık kaldı" + (menu.IsKeyboardFocusWithin ? ", klavye onda" : ""));
                    menu.IsOpen = false;
                    Wait(200);
                    Check(hasClosed, "kapanıyor");
                }
            window.Close();
        }

        /// <summary>While something is recorded, the menu is in no recording, also where Windows does not hide what lets something shine through.</summary>
        static void MenuIsHidden()
        {
            FieldInfo phase = typeof(RecordingCoordinator).GetField("<Phase>k__BackingField", BindingFlags.NonPublic | BindingFlags.Instance);
            Func<RecordingPhase, bool, string> look = delegate(RecordingPhase now, bool isShot)
            {
                phase.SetValue(RecordingCoordinator.Shared, now);
                ContextMenu menu = TrayIcon.BuildMenu();
                using (HwndSource front = new HwndSource(new HwndSourceParameters("Kadraj") { WindowStyle = unchecked((int)0x80000000), ExtendedWindowStyle = (int)Desktop.ToolWindow, Width = 0, Height = 0 }))
                {
                    TrayIcon.Open(menu, front.Handle);
                    Wait(400);
                    HwndSource own = System.Windows.PresentationSource.FromVisual(menu) as HwndSource;
                    uint affinity = 0;
                    bool isRead = own != null && Desktop.GetWindowDisplayAffinity(own.Handle, out affinity);
                    if (isShot && isRead) Shoot((System.Windows.FrameworkElement)own.RootVisual, "tray-menu");
                    menu.IsOpen = false;
                    Wait(100);
                    phase.SetValue(RecordingCoordinator.Shared, RecordingPhase.Idle);
                    return isRead ? affinity.ToString() : "yok";
                }
            };
            string idle = look(RecordingPhase.Idle, false), busy = look(RecordingPhase.Recording, true);
            Check(idle == "0" && busy == "17", "yalnızca kayıt sürerken kayda girmiyor" + (Desktop.CanHideLayered ? "" : ", saydam olmadan") + ": " + idle + ", " + busy);
        }

        /// <summary>A recording fails in the middle of a game: no window comes in front of it, a small sign tells.</summary>
        static void FailsInAGame()
        {
            Func<string, string[], int> usual = Dialog.Robot;
            List<string> asked = new List<string>();
            Dialog.Robot = delegate(string title, string[] buttons)
            {
                asked.Add(title);
                return 0;
            };
            MethodInfo fail = typeof(RecordingCoordinator).GetMethod("Fail", BindingFlags.NonPublic | BindingFlags.Instance);
            string text = Text.Get("Kayıt başlatılamadı");
            using (HwndSource game = new HwndSource(new HwndSourceParameters("Oyun") { WindowStyle = unchecked((int)0x80000000), ExtendedWindowStyle = (int)Desktop.ToolWindow, Width = 0, Height = 0 }))
            {
                DesktopNow.RobotGame = game.Handle;
                fail.Invoke(RecordingCoordinator.Shared, new object[] { "Diskte yer yok.", false });
                Wait(200);
                ShotSignWindow sign = Open<ShotSignWindow>();
                Check(asked.Count == 0 && sign != null && All<TextBlock>(sign).Any(t => t.Text == text), "oyunda kayıt başlayamayınca pencere açılmıyor, küçük işaret söylüyor");
                if (sign != null) Shoot(sign, "game-failed", 3);
                if (sign != null) sign.Close();
                DesktopNow.RobotGame = IntPtr.Zero;
            }
            fail.Invoke(RecordingCoordinator.Shared, new object[] { "Diskte yer yok.", false });
            Wait(100);
            Check(asked.Count == 1 && asked[0] == text && Open<ShotSignWindow>() == null, "oyun yokken pencere söylüyor");
            Dialog.Robot = usual;
        }

        /// <summary>"--ui-idle"</summary>
        public static int Idle(string output)
        {
            Start(output);
            Waiting();
            Replacing();
            DisplayReturns();
            ClosedWindows();
            WhoDraws();
            MenuStays();
            MenuIsHidden();
            FailsInAGame();
            const double length = 14;
            string screen = Path.Combine(folder, "bos-ekran.mp4"), camera = Path.Combine(folder, "bos-ses.mp4");
            Task.Run(delegate
            {
                using (Gpu gpu = new Gpu()) WriteQuietScreen(gpu, screen, length);
                WriteQuietRoom(camera, length);
            }).Wait();
            RecordingEvents events = new RecordingEvents { CaptureWidth = 1280, CaptureHeight = 720 };
            // The mouse moves for three seconds; later it only trembles.
            for (double t = 0; t < length; t += 1 / 60.0)
                events.Cursor.Add(new CursorSample { T = t, X = 0.2 + Math.Min(t, 3) * 0.1 + (t > 4 ? Math.Sin(t * 40) * 0.0008 : 0), Y = 0.5 });
            events.Clicks.Add(new ClickEvent { T = 12.5, X = 0.5, Y = 0.5 });
            Project p = Project.New("Boş", length, new ScreenSource { File = Path.GetFileName(screen), PixelWidth = 1280, PixelHeight = 720 },
                new CameraSource { File = Path.GetFileName(camera), HasVideo = false, HasAudio = true });

            Console.WriteLine("Arama");
            using (IdleParts parts = new IdleParts(folder, events))
            {
                long begin = Capture.RecordingClock.Now;
                parts.Look(p);
                Check(parts.Parts == null, "aranıyor");
                Check(WaitFor(() => parts.Parts != null, 20000), "bulundu, " + (Capture.RecordingClock.Now - begin) / 10000 + " ms");
                Expect(parts.Parts, 3.35, 5.2, 9.8, 12.2);
                p.Audio.MicMuted = true;
                parts.Look(p);
                WaitFor(() => parts.Parts != null, 20000);
                Expect(parts.Parts, 3.35, 6.9, 9.8, 12.2);
                p.Audio.MicMuted = false;
                parts.Look(p);
                Check(parts.Parts != null && parts.Parts.Count == 2 && Near(parts.Parts[0].End, 5.2, 0.11), "ilk sonuç hatırlanıyor");

                Console.WriteLine("Uygulama");
                List<Clip> clips = IdleRules.Apply(p.Clips, parts.Parts, 4);
                Check(clips.Count == 5 && clips[0].Id == p.Clips[0].Id && clips.Select(c => c.Id).Distinct().Count() == 5, "beş klip");
                Check(clips.Select(c => c.Speed).SequenceEqual(new double[] { 1, 4, 1, 4, 1 }), "hızlar " + string.Join(" ", clips.Select(c => c.Speed)));
                bool isWhole = clips[0].SourceStart == 0 && Near(clips[4].SourceEnd, length);
                for (int i = 1; i < clips.Count; i++) isWhole &= clips[i].SourceStart == clips[i - 1].SourceEnd;
                Check(isWhole, "boşluk yok");
                Check(IdleRules.Within(clips, parts.Parts, 4).Count == 0 && IdleRules.Within(clips, parts.Parts, 5).Count == 2, "hızlananlar bir daha sayılmıyor");
                Check(IdleRules.Apply(clips, parts.Parts, 4).Count == 5, "ikinci kez bir şey değişmiyor");
                clips = IdleRules.Apply(clips, parts.Parts, 0);
                double left = clips.Sum(c => c.OutputDuration), idle = parts.Parts.Sum(x => x.Length);
                Check(clips.Count == 3 && Near(left, length - idle, 0.001), "kesildi, kalan " + left.ToString("0.00"));
                clips = IdleRules.Apply(new List<Clip> { new Clip { SourceStart = 3.35, SourceEnd = 5 } }, parts.Parts, 0);
                Check(clips.Count == 0, "yalnızca boşluktan geriye bir şey kalmıyor");
            }
            Talk(screen);
            InEditor(p, events, screen, camera);
            TalkInEditor(screen, Path.Combine(folder, "konusma.mp4"));
            return Finish();
        }

        /// <summary>The pauses of the voice with the card of the editor: how long a pause has to be, and the cut.</summary>
        static void TalkInEditor(string screen, string voice)
        {
            Console.WriteLine("Yalnızca sesten, düzenleyicide");
            Project p = Project.New("Konuşma", 10, new ScreenSource { File = Path.GetFileName(screen), PixelWidth = 1280, PixelHeight = 720, Scale = 1, Kind = ScreenSource.CameraKind, HasSystemAudio = false },
                new CameraSource { File = Path.GetFileName(voice), HasVideo = false, HasAudio = true });
            string place = ProjectStore.Shared.MakeFolder(p.Id);
            File.Copy(screen, Path.Combine(place, p.Screen.File));
            File.Copy(voice, Path.Combine(place, p.Camera.File));
            File.WriteAllText(Path.Combine(place, Project.EventsFileName), Json.Write(Json.From(new RecordingEvents { CaptureWidth = 1280, CaptureHeight = 720 })));
            ProjectStore.Shared.Save(p);
            KadrajApp.OpenEditor(p);
            EditorWindow w = Open<EditorWindow>();
            EditorModel m = w.Model;
            Wait(800);
            w.Inspector.Tab = InspectorTab.Clip;
            Wait(30);
            Check(WaitFor(() => m.Idle.Parts != null, 20000) && Says(w, "Sessiz Bölümler") && Says(w, Text.Format("%lld bölüm", 2), true), "kutunun adı Sessiz Bölümler, iki bölüm yazıyor");
            ValueSlider pause = All<ValueSlider>(w.Inspector).FirstOrDefault(s => s.IsVisible && s.Low == IdleRules.TightestPause && s.High == IdleRules.CalmestPause);
            Check(pause != null && Near(pause.Value, IdleRules.StandardPause, 0.001), "en kısa susma 0,8 sn'de");
            Wait(50);
            ShootPage(w, "clip-silent");
            if (pause != null)
            {
                pause.Choose(0.6);
                Check(WaitFor(() => Says(w, Text.Format("%lld bölüm", 3), true), 3000) && m.Project.Clips.Count == 1 && !m.CanUndo, "sıkı ayarda üç bölüm; video da geri alınacaklar da değişmedi");
                Press(Button(w.Inspector, "Kes"));
                Check(m.Project.Clips.Count == 3 && Near(m.Duration, 6.47, 0.15) && Says(w, "Yok"), "kesildi, süre " + m.Duration.ToString("0.00"));
                m.Undo();
                Wait(30);
                Check(m.Project.Clips.Count == 1 && Near(pause.Value, 0.6, 0.001), "tek adımda geri alındı, ayar yerinde");
                pause.Choose(IdleRules.CalmestPause);
                Check(WaitFor(() => Says(w, "Yok"), 3000) && !Button(w.Inspector, "Kes").IsEnabled, "en sakin ayarda kesilecek yer yok");
                pause.Choose(IdleRules.StandardPause);
            }
            // The same with one button, on the page of the assistant. No account is needed for it.
            w.Inspector.Tab = InspectorTab.Assistant;
            Wait(50);
            Press(Button(w.Inspector, "Boş Yerleri Kes"));
            Check(WaitFor(() => m.Project.Clips.Count > 1, 20000) && m.Duration < 9 && Has(w.Inspector, "Geri Al") && Kadraj.Assistant.Accounts.Current == Kadraj.Assistant.Way.None, "tek düğmeyle, hesapsız: süre " + m.Duration.ToString("0.00"));
            ShootPage(w, "assistant-idle");
            Press(Button(w.Inspector, "Geri Al"));
            Wait(50);
            Check(m.Project.Clips.Count == 1 && !Has(w.Inspector, "Geri Al"), "geri alındı");
            Project latest = ProjectStore.Shared.Projects.Find(x => x.Id == p.Id);
            ProjectStore.Shared.Delete(latest ?? p);
            Wait(100);
            Check(Open<EditorWindow>() == null && !Directory.Exists(place), "silindi, dosyalar bırakıldı");
        }

        /// <summary>A recording of the camera alone: there the pauses of the voice are looked for, and the pictures not at all.</summary>
        static void Talk(string screen)
        {
            Console.WriteLine("Yalnızca sesten");
            const double length = 10;
            string voice = Path.Combine(folder, "konusma.mp4");
            Task.Run(delegate { WriteTalk(voice, length); }).Wait();
            Project p = Project.New("Konuşma", length, new ScreenSource { File = Path.GetFileName(screen), PixelWidth = 1280, PixelHeight = 720, Scale = 1, Kind = ScreenSource.CameraKind, HasSystemAudio = false },
                new CameraSource { File = Path.GetFileName(voice), HasVideo = false, HasAudio = true });
            using (IdleParts parts = new IdleParts(folder, new RecordingEvents { CaptureWidth = 1280, CaptureHeight = 720 }))
            {
                parts.Look(p);
                Check(WaitFor(() => parts.Parts != null, 20000), "bulundu");
                List<IdlePart> pauses = parts.Parts ?? new List<IdlePart>();
                // Behind a word 0.2 s of a pause stay, before the next one 0.1 s.
                Check(AreAt(pauses, 2.2, 3.4, 8.2, 10), "uzun susmalar bulundu, kısası değil: " + List(pauses));
                parts.Look(p, 0.6);
                Check(parts.Parts != null && AreAt(parts.Parts, 2.16, 3.42, 6.16, 6.62, 8.16, 10), "sıkı ayarda kısası da, paylar daha dar: " + List(parts.Parts));
                parts.Look(p, 1.5);
                Check(parts.Parts != null && AreAt(parts.Parts, 8.34, 10), "sakin ayarda yalnızca en uzunu: " + List(parts.Parts));
                parts.Look(p);
                Check(parts.Parts != null && AreAt(parts.Parts, 2.2, 3.4, 8.2, 10), "ayar geri alınınca ilk sonuç");
                List<Clip> clips = IdleRules.Apply(p.Clips, pauses, 0, IdleRules.WorthIn(p));
                Check(clips.Count == 2 && Near(clips.Sum(c => c.OutputDuration), length - pauses.Sum(x => x.Length), 0.001), "kesince " + clips.Sum(c => c.OutputDuration).ToString("0.00") + " sn kalıyor");
                p.Audio.MicMuted = true;
                parts.Look(p);
                Check(WaitFor(() => parts.Parts != null, 20000) && parts.Parts.Count == 0, "mikrofon kapalıyken hiçbir yer susma sayılmıyor");
            }
        }

        static string List(List<IdlePart> parts)
        {
            return string.Join(", ", parts.Select(x => x.Start.ToString("0.00") + "–" + x.End.ToString("0.00")));
        }

        /// <summary>Speech begins and ends within some hundredths of a second, and the encoder blurs that a little.</summary>
        static bool AreAt(List<IdlePart> parts, params double[] edges)
        {
            bool isRight = parts.Count == edges.Length / 2;
            for (int i = 0; i < parts.Count && isRight; i++) isRight = Near(parts[i].Start, edges[i * 2], 0.06) && Near(parts[i].End, edges[i * 2 + 1], 0.06);
            return isRight;
        }

        /// <summary>Somebody speaks three times. The pauses between are 1.5 s and 0.7 s long, and the last two seconds are silent.</summary>
        static void WriteTalk(string path, double length)
        {
            int frames = (int)(length * 48000);
            float[] samples = new float[frames];
            Random random = new Random(5);
            for (int i = 0; i < frames; i++)
            {
                double t = i / 48000.0;
                bool isSpoken = t < 2 || t >= 3.5 && t < 6 || t >= 6.7 && t < 8;
                samples[i] = (float)((random.NextDouble() - 0.5) * 0.004 + (isSpoken ? Math.Sin(i * 0.03) * 0.15 : 0));
            }
            using (Mp4Writer file = Mp4Writer.Export(path, length, 60, 60, true))
            {
                Mp4Writer.Track track = null;
                using (AudioEncoder encoder = new AudioEncoder(1, 128000, delegate(byte[] data, long first) { file.WriteAudio(track, data, first); }))
                {
                    track = file.AddAudio(AudioEncoder.Rate, 1, encoder.Configuration, AudioEncoder.Priming);
                    encoder.Write(samples, frames);
                    encoder.Finish();
                }
                file.Finish(length);
            }
        }

        /// <summary>The same with the buttons of the editor.</summary>
        static void InEditor(Project p, RecordingEvents events, string screen, string camera)
        {
            Console.WriteLine("Düzenleyici");
            p = Json.Copy(p);
            string place = ProjectStore.Shared.MakeFolder(p.Id);
            File.Copy(screen, Path.Combine(place, p.Screen.File));
            File.Copy(camera, Path.Combine(place, p.Camera.File));
            File.WriteAllText(Path.Combine(place, Project.EventsFileName), Json.Write(Json.From(events)));
            ProjectStore.Shared.Save(p);
            KadrajApp.OpenEditor(p);
            EditorWindow w = Open<EditorWindow>();
            EditorModel m = w.Model;
            Wait(800);
            Check(m.Idle.Parts == null, "sormadan aranmıyor");
            w.Inspector.Tab = InspectorTab.Clip;
            Wait(30);
            Check(Says(w, "Aranıyor…") || m.Idle.Parts != null, "aranıyor");
            Check(WaitFor(() => m.Idle.Parts != null, 20000) && Says(w, Text.Format("%lld bölüm", 2), true), "iki bölüm yazıyor");
            Wait(50);
            ShootPage(w, "clip-idle");
            Press(Button(w.Inspector, "4× Hızlandır"));
            Check(m.Project.Clips.Count == 5 && m.Duration < 11.6, "hızlandırıldı, süre " + m.Duration.ToString("0.00"));
            Check(!Button(w.Inspector, "4× Hızlandır").IsEnabled && Button(w.Inspector, "Kes").IsEnabled, "ikinci kez hızlandırılamıyor, kesilebiliyor");
            Shoot(w, "editor-idle");
            m.Undo();
            Wait(30);
            Check(m.Project.Clips.Count == 1 && Button(w.Inspector, "4× Hızlandır").IsEnabled, "tek adımda geri alındı");
            Press(Button(w.Inspector, "Kes"));
            Check(m.Project.Clips.Count == 3 && m.Duration < 10.8 && Says(w, "Yok"), "kesildi, süre " + m.Duration.ToString("0.00"));
            Check(!Button(w.Inspector, "Kes").IsEnabled, "kesilecek bir şey kalmadı");
            m.Update("a", x => x.Audio.MicMuted = true, false);
            Check(WaitFor(() => m.Idle.Parts != null && !Says(w, "Yok"), 20000), "mikrofon kapanınca söz de boşluk sayılıyor");
            // Closing while it is looking must not keep the files.
            m.Update("a", x => x.Audio.MicMuted = false, false);
            Project latest = ProjectStore.Shared.Projects.Find(x => x.Id == p.Id);
            ProjectStore.Shared.Delete(latest ?? p);
            Wait(100);
            Check(Open<EditorWindow>() == null && !Directory.Exists(place), "silindi, dosyalar bırakıldı");
        }

        static bool Says(EditorWindow w, string text, bool isBeginning = false)
        {
            string wanted = isBeginning ? text : Text.Get(text);
            return All<TextBlock>(w.Inspector.Page).Any(t => isBeginning ? t.Text.StartsWith(wanted) : t.Text == wanted);
        }

        static void Expect(List<IdlePart> parts, params double[] edges)
        {
            // Pictures are compared every half second only, and slow writing is noticed after the second letter.
            const double tolerance = 0.55;
            bool fine = parts.Count == edges.Length / 2;
            for (int i = 0; i < parts.Count && fine; i++) fine = Near(parts[i].Start, edges[i * 2], tolerance) && Near(parts[i].End, edges[i * 2 + 1], tolerance);
            Check(fine, "bölümler: " + string.Join(", ", parts.Select(x => x.Start.ToString("0.00") + "–" + x.End.ToString("0.00"))));
        }

        /// <summary>
        /// Like a recording: pictures only when something changes. Until 3 s a window moves, from 7 s to 9.5 s somebody types,
        /// and from then on only the cursor in the text blinks.
        /// </summary>
        static void WriteQuietScreen(Gpu gpu, string path, double length)
        {
            const int w = 1280, h = 720;
            byte[] page = new byte[w * h * 4];
            for (int i = 0; i < page.Length; i++) page[i] = 245;
            using (Mp4Writer file = Mp4Writer.Export(path, length, 60, 60, false))
            {
                Mp4Writer.Track track = file.AddVideo(VideoCodec.H264, w, h);
                object gate = new object();
                VideoSettings s = new VideoSettings { Codec = VideoCodec.H264, Width = w, Height = h, BitRate = w * h * 8.0, Quality = 75 };
                using (FrameRenderer renderer = new FrameRenderer(gpu))
                using (VideoEncoder encoder = new VideoEncoder(gpu, s, delegate(Packet p) { lock (gate) file.WriteVideo(track, p); }))
                {
                    for (int n = 0; n < length * 20; n++)
                    {
                        double t = n / 20.0;
                        bool moves = t < 3, types = t > 7.01 && t < 9.5 && n % 12 == 0, blinks = t >= 9.5 && n % 10 == 0;
                        if (moves) Block(page, w, 100 + n * 8, 100, 200, 150, (byte)(60 + n));
                        if (types) Block(page, w, 300 + (n - 140) * 3 / 4, 500, 7, 15, 30);
                        if (blinks) Block(page, w, 420, 498, 2, 20, (byte)(n % 20 == 0 ? 20 : 245));
                        if (!moves && !types && !blinks && n % 20 != 0) continue;
                        using (Surface picture = gpu.CreatePicture(page, w, h))
                        {
                            EncoderFrame f = encoder.Rent(true);
                            lock (gpu.Sync) FrameRenderer.ToNv12(gpu, picture, f.Luma, f.Chroma);
                            encoder.Encode(f, (long)(t * 1e7));
                        }
                    }
                    encoder.Finish();
                }
                file.Finish(length);
            }
        }

        static void Block(byte[] page, int width, int x, int y, int w, int h, byte value)
        {
            for (int row = y; row < y + h; row++)
                for (int i = (row * width + x) * 4; i < (row * width + x + w) * 4; i++) page[i] = value;
        }

        /// <summary>A little noise all the time, and one word at 5.5 s.</summary>
        static void WriteQuietRoom(string path, double length)
        {
            int frames = (int)(length * 48000);
            float[] samples = new float[frames];
            Random random = new Random(3);
            for (int i = 0; i < frames; i++)
            {
                double t = i / 48000.0;
                samples[i] = (float)((random.NextDouble() - 0.5) * 0.004 + (t >= 5.5 && t < 5.7 ? Math.Sin(i * 0.03) * 0.15 : 0));
            }
            using (Mp4Writer file = Mp4Writer.Export(path, length, 60, 60, true))
            {
                Mp4Writer.Track track = null;
                using (AudioEncoder encoder = new AudioEncoder(1, 128000, delegate(byte[] data, long first) { file.WriteAudio(track, data, first); }))
                {
                    track = file.AddAudio(AudioEncoder.Rate, 1, encoder.Configuration, AudioEncoder.Priming);
                    encoder.Write(samples, frames);
                    encoder.Finish();
                }
                file.Finish(length);
            }
        }
    }
}
