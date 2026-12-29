using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Kadraj.Attempts;
using Kadraj.Capture;
using Kadraj.Design;
using Kadraj.Editor;
using Kadraj.Highlights;
using Kadraj.Interop;
using Kadraj.Library;
using Kadraj.Models;
using Kadraj.Recorder;
using Kadraj.Shots;
using Microsoft.Win32;

namespace Kadraj.App
{
    /// <summary>
    /// The program as a whole: its windows, the icon beside the clock, the shortcuts, and what happens between them when
    /// a recording begins and ends. Goes on running when all windows are closed.
    /// </summary>
    static class KadrajApp
    {
        static LibraryWindow library;
        static RecorderWindow recorder;
        static readonly Dictionary<Guid, EditorWindow> editors = new Dictionary<Guid, EditorWindow>();
        static readonly Dictionary<Guid, HighlightsWindow> highlights = new Dictionary<Guid, HighlightsWindow>();
        static readonly Dictionary<Guid, AttemptsWindow> attempts = new Dictionary<Guid, AttemptsWindow>();
        static readonly List<ShotWindow> shots = new List<ShotWindow>();
        static TrayIcon tray;
        static HotKeys hotKeys;
        /// <summary>Hidden while something is recorded.</summary>
        static readonly List<Window> hidden = new List<Window>();
        static bool wasInFront, isQuitting;
        /// <summary>The windows are closed for that, and nothing goes on behind them.</summary>
        public static bool IsQuitting { get { return isQuitting; } }
        /// <summary>Counts the recordings, to tell one from the next.</summary>
        static int session;
        /// <summary>Counts the unexpected errors. When they come again and again it is better to give up.</summary>
        static int errors;

        static RecordingCoordinator Coordinator { get { return RecordingCoordinator.Shared; } }

        /// <summary>What one Kadraj knows the other by. Copies with another library (tests) don't count.</summary>
        static string Name { get { return @"Local\Kadraj." + ((uint)ProjectStore.Shared.Root.ToUpperInvariant().GetHashCode()).ToString("x8"); } }

        /// <summary>Runs until the user quits. On the thread of the interface.</summary>
        /// <param name="startedBy">The process that has started this one and is about to end; null = the user did</param>
        public static int Run(string startedBy)
        {
            if (startedBy != null) Setup.WaitFor(startedBy);
            if (!Requirements.AreMet()) return 1;
            if (Setup.IsDue && Setup.Begin()) return 0;
            // A second start only brings the first one to the front. An older Kadraj makes room, unless the user lets it stay.
            if (!Setup.IsLeftOpen && IsRunning && IsOlderOneOpen()) Setup.CloseRunning();
            bool isFirst;
            int code;
            using (Mutex mutex = Mark(out isFirst))
            using (EventWaitHandle knock = Signal(".open"))
            using (EventWaitHandle leave = Signal(".quit"))
            {
                if (!isFirst)
                {
                    // The right to come to the front is with the one that the user has started, not with the one that waits.
                    Desktop.AllowSetForegroundWindow(-1);
                    knock.Set();
                    return 0;
                }
                Application app = Create();
                hotKeys = new HotKeys();
                hotKeys.RecordPressed += Record;
                hotKeys.PausePressed += Coordinator.TogglePause;
                hotKeys.MarkPressed += Coordinator.Mark;
                hotKeys.ReplayPressed += Coordinator.ToggleReplay;
                hotKeys.ShotPressed += ShotTaker.Shared.Press;
                ShotTaker.Shared.Failed += delegate(string problem) { if (tray != null) tray.Tell(Text.Get("Ekran görüntüsü alınamadı"), problem); };
                ShotTaker.Shared.Start();
                RegisteredWaitHandle knocking = ThreadPool.RegisterWaitForSingleObject(knock, delegate { app.Dispatcher.BeginInvoke((Action)OpenLibrary); }, null, -1, false);
                RegisteredWaitHandle leaving = ThreadPool.RegisterWaitForSingleObject(leave, delegate
                {
                    // Not in the middle of a recording: whoever asked will be told that Kadraj is still open.
                    app.Dispatcher.BeginInvoke((Action)delegate { if (!Coordinator.IsBusy) Quit(); });
                }, null, -1, false);
                tray = new TrayIcon();
                UpdateChecker.Shared.Start();
                // An older Kadraj that came the other way may be on this computer, too, and still need that key.
                if (StorePackage.IsOurs ? !File.Exists(Setup.InstalledFile) : Setup.IsInstalled && !Setup.IsInStoreToo) Kadraj.Assistant.Accounts.ForgetWiro();
                ThreadPool.QueueUserWorkItem(delegate { Kadraj.Speech.Recognizer.CleanUp(); });
                OpenLibrary();
                code = app.Run();
                knocking.Unregister(null);
                leaving.Unregister(null);
                tray.Dispose();
                hotKeys.Dispose();
                ShotTaker.Shared.Stop();
            }
            // What was cancelled may still have something to put away, or to tell somebody. Another Kadraj may begin meanwhile.
            Job.WaitForAll(20000);
            return code;
        }

        // One that was started as administrator would otherwise be out of reach for those that were not.

        static Mutex Mark(out bool isFirst)
        {
            MutexSecurity rights = new MutexSecurity();
            rights.AddAccessRule(new MutexAccessRule(WindowsIdentity.GetCurrent().User, MutexRights.FullControl, AccessControlType.Allow));
            return new Mutex(false, Name, out isFirst, rights);
        }

        static EventWaitHandle Signal(string what)
        {
            bool isNew;
            EventWaitHandleSecurity rights = new EventWaitHandleSecurity();
            rights.AddAccessRule(new EventWaitHandleAccessRule(WindowsIdentity.GetCurrent().User, EventWaitHandleRights.FullControl, AccessControlType.Allow));
            return new EventWaitHandle(false, EventResetMode.AutoReset, Name + what, out isNew, rights);
        }

        /// <summary>Another Kadraj waits beside the clock, or has windows open.</summary>
        public static bool IsRunning
        {
            get
            {
                Mutex mutex;
                if (!Mutex.TryOpenExisting(Name, out mutex)) return false;
                mutex.Dispose();
                return true;
            }
        }

        /// <summary>The newer file was opened while an older one waits beside the clock. What runs is told by its file.</summary>
        static bool IsOlderOneOpen()
        {
            using (Process me = Process.GetCurrentProcess())
                foreach (Process p in Process.GetProcesses())
                    using (p)
                        try
                        {
                            if (p.Id == me.Id || p.SessionId != me.SessionId || !p.ProcessName.StartsWith("Kadraj", StringComparison.OrdinalIgnoreCase)) continue;
                            if (Claude.McpServer.IsServer(p.Id)) continue;
                            // Also if it was renamed since, or started as administrator.
                            string file = Desktop.ProgramOf((uint)p.Id);
                            if (file != null && UpdateChecker.IsNewer(UpdateChecker.CurrentVersion, FileVersionInfo.GetVersionInfo(file).FileVersion ?? "")) return true;
                        }
                        catch (System.ComponentModel.Win32Exception) { }        // just beginning or ending
                        catch (InvalidOperationException) { }
                        catch (IOException) { }                                 // its file is gone
                        catch (UnauthorizedAccessException) { }
            return false;
        }

        /// <summary>Asks the other Kadraj to quit, and waits until it is gone. False = it is still there.</summary>
        public static bool QuitOther(int milliseconds)
        {
            EventWaitHandle leave;
            if (!EventWaitHandle.TryOpenExisting(Name + ".quit", out leave)) return true;
            leave.Set();
            leave.Dispose();
            for (Stopwatch waited = Stopwatch.StartNew(); waited.ElapsedMilliseconds < milliseconds; Thread.Sleep(50)) if (!IsRunning) return true;
            return false;
        }

        /// <summary>The application without any window; also for the developer commands.</summary>
        public static Application Create()
        {
            if (Application.Current != null) return Application.Current;
            Application app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            // So that "await" comes back to this thread, also in windows that are opened before the application runs.
            SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(app.Dispatcher));
            Theme.Install(app);
            // A tooltip is a window of its own. While recording it must be in no recording, as the control bar is not. Where Windows
            // does not hide such windows there are no tooltips for that time.
            EventManager.RegisterClassHandler(typeof(FrameworkElement), ToolTipService.ToolTipOpeningEvent, new ToolTipEventHandler(delegate(object sender, ToolTipEventArgs e)
            {
                if (Coordinator.IsBusy && !Desktop.CanHideLayered) e.Handled = true;
            }));
            EventManager.RegisterClassHandler(typeof(ToolTip), ToolTip.OpenedEvent, new RoutedEventHandler(delegate(object sender, RoutedEventArgs e)
            {
                if (!Coordinator.IsBusy) return;
                System.Windows.Interop.HwndSource own = PresentationSource.FromVisual((System.Windows.Media.Visual)sender) as System.Windows.Interop.HwndSource;
                if (own != null) Desktop.HideFromCapture(own.Handle);
            }));
            Coordinator.PhaseChanged += OnPhase;
            Coordinator.Finished += OnFinished;
            Coordinator.Failed += OnFailed;
            Coordinator.LeftOut += delegate(string what) { TellPlayer(what, Text.Get("Oyununu bölmemek için sormadık; kayıt böyle sürüyor.")); };
            Coordinator.RecorderWanted += OpenRecorder;
            Coordinator.ClipFailed += delegate(string problem)
            {
                if (tray != null) tray.Tell(Text.Get("Klip kaydedilemedi"), Coordinator.IsKeeping ? problem + " " + Text.Get("Son saniyeler saklanmaya devam ediyor.") : problem);
            };
            Coordinator.ClipSaved += delegate(Project p) { if (Settings.Shared.CopyClips) ChatCopy.Shared.Start(p, Settings.Shared.ChatLimit, true); };
            Coordinator.KeepingEnded += OnKeepingEnded;
            ProjectStore.Shared.Deleted += delegate(Project p) { streamMoments.Forget(p.Id); };
            ChatCopy.Ended += OnCopyEnded;
            app.SessionEnding += delegate
            {
                List<Task> exports = new List<Task>();
                // This first: it needs the network, and goes on while the rest is done.
                foreach (EditorWindow e in editors.Values)
                {
                    e.StopTexts();
                    e.Inspector.Assistant.Cancel();
                    // Without a question: nobody may be there to answer it. The unfinished file would stay on the disk for good.
                    Task export = e.Export != null ? e.Export.StopSoon() : null;
                    if (export != null) exports.Add(export);
                }
                FilmQueue.Shared.Cancel();
                ChatCopy.Shared.Cancel();
                Coordinator.FinishInAHurry();
                foreach (EditorWindow e in editors.Values) e.SaveNow();
                foreach (ShotWindow w in shots) w.SaveInAHurry();
                // Both have to share the few seconds that Windows leaves. The exports come first: they were cancelled long ago and need
                // only a moment, and a job, which may take all the time there is, goes on meanwhile.
                Stopwatch clock = Stopwatch.StartNew();
                try
                {
                    Task.WaitAll(exports.ToArray(), 1500);
                }
                catch (AggregateException) { }
                Job.WaitForAll(3000 - (int)clock.ElapsedMilliseconds);
            };
            SystemEvents.PowerModeChanged += delegate(object sender, PowerModeChangedEventArgs e)
            {
                // Nothing but a still picture would be recorded while the computer sleeps.
                if (e.Mode == PowerModes.Suspend) app.Dispatcher.Invoke((Action)delegate { if (!Coordinator.IsPaused) Coordinator.TogglePause(); });
                // A recording waits until the user wants it to go on. The last seconds are kept on and on.
                if (e.Mode == PowerModes.Resume) app.Dispatcher.BeginInvoke((Action)delegate { if (Coordinator.IsKeeping && Coordinator.IsPaused) Coordinator.TogglePause(); });
            };
            app.DispatcherUnhandledException += delegate(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
            {
                if (KadrajWindow.IsTest) return;
                // WPF asks for the size of a display that has just gone off, whenever one of its windows changes then. Nothing is
                // lost by it, and a display that sleeps may do that all night.
                const int invalidMonitorHandle = 1461;
                System.ComponentModel.Win32Exception problem = e.Exception as System.ComponentModel.Win32Exception;
                if (problem != null && problem.NativeErrorCode == invalidMonitorHandle)
                {
                    CrashLog.Write(e.Exception);
                    e.Handled = true;
                    return;
                }
                // Better a message than a program that is gone, perhaps in the middle of a recording.
                CrashLog.Write(e.Exception);
                e.Handled = ++errors <= 20;
                if (e.Handled && Coordinator.Phase != RecordingPhase.Recording)
                    Dialog.Tell(null, Text.Get("Beklenmedik bir sorun oluştu"), Text.Format("Kadraj çalışmaya devam ediyor. Sorun sürerse yeniden başlat.\n\n%@", e.Exception.Message));
            };
            // On other threads nothing can be saved any more, but at least the reason can be looked up.
            AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e) { CrashLog.Write(e.ExceptionObject as Exception); };
            TaskScheduler.UnobservedTaskException += delegate(object sender, UnobservedTaskExceptionEventArgs e) { CrashLog.Write(e.Exception); };
            return app;
        }

        // ------------------------------------------------------------------ Windows

        public static void OpenLibrary()
        {
            if (Coordinator.IsBusy || hidden.Count > 0) return;     // not into a running recording
            if (library == null)
            {
                library = new LibraryWindow();
                library.Closed += delegate
                {
                    library = null;
                    TellAboutTray();
                };
            }
            library.Reveal();
        }

        public static void OpenRecorder()
        {
            if (Coordinator.IsBusy) return;
            if (recorder == null)
            {
                if (hotKeys != null) hotKeys.LookForMark();
                recorder = new RecorderWindow();
                recorder.Closed += delegate { recorder = null; };
            }
            recorder.Reveal();
        }

        /// <summary>Null: not now, something is being recorded.</summary>
        public static EditorWindow OpenEditor(Project p)
        {
            if (Coordinator.IsBusy) return null;
            EditorWindow editor;
            if (!editors.TryGetValue(p.Id, out editor))
            {
                Guid id = p.Id;
                editor = editors[id] = new EditorWindow(ProjectStore.Shared.Latest(p));
                editor.Closed += delegate
                {
                    editors.Remove(id);
                    TellAboutTray();
                };
            }
            editor.Reveal();
            return editor;
        }

        /// <summary>What is done in an editor is written down half a second later. This is for whoever needs it now.</summary>
        public static void SaveEditors()
        {
            foreach (EditorWindow e in editors.Values) e.SaveDone();
        }

        /// <summary>For something that has no window any more</summary>
        public static void Tell(string title, string text)
        {
            if (KadrajWindow.IsTest) Told = title;
            if (tray != null) tray.Tell(title, text);
        }

        /// <summary>For the automatic tests: what was told last</summary>
        public static string Told;

        /// <summary>
        /// Somebody waits for a video that they want to paste into a chat. The window that says that it is there may be closed by
        /// now. During a recording the message would be in it: then the library says it later.
        /// </summary>
        static void OnCopyEnded()
        {
            if (library != null || Coordinator.IsBusy || highlights.Values.Any(w => w.TellsOfCopy)) return;
            string title, text;
            // Windows cuts a title after 63 letters.
            ChatCopy.Shared.Describe(out title, out text, 63);
            Tell(title, text);
        }

        /// <summary>The best moments of the stream that has just ended</summary>
        static readonly StreamMoments streamMoments = new StreamMoments(OnStreamMoments);

        static void OnStreamMoments(Guid id, int count)
        {
            if (tray == null || isQuitting || Coordinator.IsBusy) return;
            if (count > 0) tray.Tell(Text.Get("Yayının klipleri hazır"), Text.Format("%lld güzel an bulundu. Seçip paylaşmak için buraya tıkla.", count), delegate { OpenHighlights(id); });
            else tray.Tell(Text.Get("Yayının kütüphanede"), Text.Get("Öne çıkan bir an bulunamadı. Kaydın tamamı için buraya tıkla."), OpenLibrary);
        }

        /// <summary>The best moments of a recording</summary>
        public static void OpenHighlights(Project p)
        {
            if (Coordinator.IsBusy) return;
            streamMoments.Forget(p.Id);
            HighlightsWindow window;
            if (!highlights.TryGetValue(p.Id, out window))
            {
                Guid id = p.Id;
                window = highlights[id] = new HighlightsWindow(ProjectStore.Shared.Latest(p));
                window.Closed += delegate
                {
                    highlights.Remove(id);
                    TellAboutTray();
                };
            }
            window.Reveal();
        }

        /// <summary>Many tries at the same thing, out of which one film is made</summary>
        public static void OpenAttempts(Project p)
        {
            if (Coordinator.IsBusy) return;
            AttemptsWindow window;
            if (!attempts.TryGetValue(p.Id, out window))
            {
                Guid id = p.Id;
                window = attempts[id] = new AttemptsWindow(ProjectStore.Shared.Latest(p));
                window.Closed += delegate
                {
                    attempts.Remove(id);
                    TellAboutTray();
                };
            }
            window.Reveal();
        }

        /// <summary>From a message that may be some minutes old: the recording may have been deleted or cut meanwhile.</summary>
        static void OpenHighlights(Guid id)
        {
            Project p = ProjectStore.Shared.Projects.Find(r => r.Id == id);
            if (p != null && HighlightsWindow.CanOpen(p)) OpenHighlights(p);
            else OpenLibrary();
        }

        /// <summary>Kadraj opens no windows into a recording. Whoever only keeps the last seconds is not making a film.</summary>
        public static bool CanOpenShots { get { return !Coordinator.IsBusy || Coordinator.IsKeeping; } }

        /// <summary>A screenshot to draw on.</summary>
        /// <param name="name">Of its file, without folder and ending</param>
        public static void OpenShot(Shot shot, string name)
        {
            if (!CanOpenShots || IsShotOpen(name)) return;
            ShotWindow window = new ShotWindow(shot, name);
            shots.Add(window);
            // What was made of it is a screenshot, too.
            window.Saved += delegate { if (library != null) library.RefreshShots(); };
            window.Closed += delegate
            {
                shots.Remove(window);
                TellAboutTray();
            };
            window.Reveal();
        }

        /// <summary>One that lies in the folder of the screenshots.</summary>
        public static async void OpenShot(string path)
        {
            string name = Path.GetFileNameWithoutExtension(path), problem = null;
            if (!CanOpenShots || IsShotOpen(name)) return;
            Shot shot = null;
            try
            {
                shot = await Task.Run(delegate { return ShotStore.Open(path); });
            }
            catch (Exception e)
            {
                if (!(e is UserException)) CrashLog.Write(e);
                problem = UserException.Describe(e, Text.Get("Dosya açılamıyor; silinmiş ya da bozulmuş olabilir."));
            }
            if (problem != null) Dialog.Tell(ActiveWindow, Text.Get("Görüntü açılamadı"), problem);
            else OpenShot(shot, name);
        }

        /// <summary>Brings its window to the front if there is one: what is drawn there is not to be begun a second time.</summary>
        static bool IsShotOpen(string name)
        {
            ShotWindow window = shots.Find(w => w.Title.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (window == null) return false;
            window.Reveal();
            return true;
        }

        /// <summary>The first time the last window is closed: Kadraj is still there.</summary>
        static void TellAboutTray()
        {
            if (tray == null || isQuitting || Settings.Shared.ToldAboutTray || library != null || recorder != null || editors.Count > 0 || highlights.Count > 0 || attempts.Count > 0 || shots.Count > 0
                || Coordinator.IsBusy) return;
            Settings.Shared.ToldAboutTray = true;
            Settings.Shared.Save();
            tray.Tell(Text.Get("Kadraj burada bekliyor"), HotKeys.IsAvailable
                ? Text.Format("Kayıt için istediğin an %@ tuşlarına bas. Kapatmak için simgeye tıkla.", HotKeys.RecordName)
                : Text.Get("Buradan istediğin an kayıt başlatabilirsin. Kapatmak için simgeye tıkla."));
        }

        /// <summary>A screenshot, on the page of the library where they all are</summary>
        public static void ShowShot(string path)
        {
            OpenLibrary();
            if (library != null) library.ShowShot(path);
        }

        public static MenuItem ShotItem()
        {
            return Ui.MenuItem(Text.Get("Ekran Görüntüsü Al"), ShotTaker.Shared.Begin, Glyph.Shot, HotKeys.ShotName);
        }

        /// <summary>Which shortcut takes screenshots</summary>
        public static MenuItem ShotKeyItem(Window owner)
        {
            MenuItem all = new MenuItem { Header = Text.Get("Ekran Görüntüsü Kısayolu"), Icon = Ui.Icon(Glyph.Keyboard, 13, Theme.Text2) };
            foreach (string choice in HotKeys.ShotChoices)
            {
                string wish = choice;
                bool isChosen = Settings.Shared.ShotKey == wish;
                string title = wish == HotKeys.NoShotKey ? Text.Get("Kapalı") : wish.Length > 0 ? wish
                    : isChosen && HotKeys.ShotName != null ? HotKeys.ShotName : Text.Get("Ctrl+Alt ve boş bir harf");
                MenuItem item = Ui.MenuItem(title, delegate { ChooseShotKey(owner, wish); });
                item.IsChecked = isChosen;
                all.Items.Add(item);
            }
            return all;
        }

        static void ChooseShotKey(Window owner, string wish)
        {
            Settings.Shared.ShotKey = wish;
            Settings.Shared.Save();
            if (hotKeys == null || hotKeys.TakeShotKey(wish)) return;
            string until = HotKeys.ShotName != null ? "\n\n" + Text.Format("O zamana kadar kısayolun: %@", HotKeys.ShotName) : "";
            if (wish != HotKeys.Print)
            {
                Dialog.Tell(owner, Text.Format("%@ dolu", wish), Text.Get("Bu kısayolu başka bir program kullanıyor. Orada değiştir, sonra burada yeniden seç.") + until);
                return;
            }
            // Windows 11 opens its own tool with that key, and keeps it for that.
            int answer = Dialog.Ask(owner, Text.Format("%@ dolu", wish), Text.Get("Bu tuşu Windows ya da başka bir program kullanıyor. Windows kullanıyorsa: Ayarlar > Erişilebilirlik > Klavye bölümünde “Print Screen” tuşunun ekran yakalamayı açmasını kapat, sonra burada yeniden seç.") + until,
                new[] { Text.Get("Tamam"), Text.Get("Klavye Ayarlarını Aç") }, 0);
            if (answer == 1) Outside.Open("ms-settings:easeofaccess-keyboard");
        }

        /// <summary>Nothing in the Kadraj of the Store: there it is Windows that installs and updates.</summary>
        public static void AddUpdateItems(ContextMenu menu)
        {
            if (StorePackage.IsOurs) return;
            menu.Items.Add(new Separator());
            MenuItem check = Ui.MenuItem(Text.Get("Güncellemeleri Denetle…"), delegate { UpdateChecker.Shared.CheckNow(ActiveWindow); }, Glyph.Refresh);
            check.IsEnabled = !UpdateChecker.Shared.IsChecking && !Coordinator.IsBusy;
            menu.Items.Add(check);
            MenuItem automatic = Ui.MenuItem(Text.Get("Güncellemeleri Otomatik Denetle"), delegate
            {
                Settings.Shared.AutomaticUpdates = !Settings.Shared.AutomaticUpdates;
                Settings.Shared.Save();
            });
            automatic.IsChecked = Settings.Shared.AutomaticUpdates;
            menu.Items.Add(automatic);
            if (Setup.IsInstalled) return;
            MenuItem install = Ui.MenuItem(Text.Get("Kadraj'ı Bilgisayara Kur…"), delegate { Setup.AskToInstall(ActiveWindow); }, Glyph.Display);
            install.IsEnabled = !Coordinator.IsBusy;
            menu.Items.Add(install);
        }

        static Window ActiveWindow
        {
            get
            {
                foreach (Window w in Application.Current.Windows) if (w.IsActive && w is KadrajWindow) return w;
                return tray == null ? null : tray.Former;
            }
        }

        public static void ShowAbout(Window owner)
        {
            int answer = Dialog.Ask(owner, "Kadraj " + UpdateChecker.CurrentVersion, Text.Get("Ekran kaydı ve düzenleme. Ücretsiz, açık kaynak; sen istemedikçe hiçbir kaydın bilgisayarından çıkmaz."),
                new[] { Text.Get("Tamam"), "kadraj.space", Text.Get("Lisanslar") }, 0);
            if (answer == 1) UpdateChecker.OpenDownloadPage();
            else if (answer == 2) ShowLicenses(owner);
        }

        /// <summary>Whose fonts and models these are. Their licences ask for being shown, and they are only valid as they were written.</summary>
        public static void ShowLicenses(Window owner)
        {
            Dialog.Present(owner, Text.Get("Lisanslar"), delegate
            {
                TextBlock text = Ui.Note(Rendering.Resources.Text("licenses.txt"), 12);
                text.Width = 520;
                text.HorizontalAlignment = HorizontalAlignment.Left;
                // With the keyboard, too: there is nothing else in it that could be reached.
                ScrollViewer all = new ScrollViewer { Content = text, Height = 380, Width = 536, Focusable = true };
                System.Windows.Automation.AutomationProperties.SetName(all, Text.Get("Lisanslar"));
                return Ui.Column(14, Ui.Text(Text.Get("Lisanslar"), 20, FontWeights.ExtraBold), all);
            }, new[] { Text.Get("Tamam") });
        }

        public static void Quit()
        {
            Quit(null);
        }

        /// <summary>Never loses a recording: it is finished and saved before Kadraj quits.</summary>
        /// <param name="last">To be done when everything is closed</param>
        public static async void Quit(Action last)
        {
            if (isQuitting) return;
            isQuitting = true;
            bool isOver = false;
            try
            {
                if (!await CloseAll()) return;
                if (last != null) last();
                isOver = true;
            }
            finally
            {
                // Whatever has come in between: it must be possible to try once more.
                if (!isOver) isQuitting = false;
            }
            Application.Current.Shutdown();
        }

        /// <returns>False: something stays open.</returns>
        static async Task<bool> CloseAll()
        {
            await TakeQuestionsBack();
            if (Coordinator.Phase == RecordingPhase.Recording) await Coordinator.Stop();
            else if (Coordinator.Phase != RecordingPhase.Finishing) await Coordinator.Cancel();
            while (true)
            {
                if (Coordinator.IsBusy || shots.Any(w => w.IsWorking) || HighlightsWindow.IsAnyMaking)
                {
                    await Task.Delay(100);
                    continue;
                }
                // Again, too: the windows can be used while Kadraj waits.
                if (await TakeQuestionsBack()) continue;
                // Looked for anew each time: while one of them asks, another one may be opened, and be drawn in.
                KadrajWindow next = editors.Values.Concat<KadrajWindow>(highlights.Values).Concat(attempts.Values).Concat(shots).FirstOrDefault(w => w.Handle != IntPtr.Zero);
                if (next == null) break;
                next.Close();
                // An export shall go on, or something is not saved yet. If a recording has begun instead of an answer, the window
                // is only hidden.
                if (next.Handle != IntPtr.Zero) return false;
            }
            FilmQueue.Shared.Cancel();
            ChatCopy.Shared.Cancel();
            streamMoments.Stop();
            if (recorder != null) recorder.Close();
            if (library != null) library.Close();
            return true;
        }

        /// <summary>A window that asks something while it closes cannot be closed once more. The question goes, and that window asks again.</summary>
        /// <returns>False: there was none.</returns>
        static async Task<bool> TakeQuestionsBack()
        {
            if (!Application.Current.Windows.OfType<Dialog>().Any()) return false;
            CloseQuestions(new Window[0]);
            await Task.Delay(50);
            return true;
        }

        // ------------------------------------------------------------------ Recording

        /// <summary>As long as it is open, the shortcut begins what is chosen there.</summary>
        public static bool IsRecorderOpen { get { return recorder != null; } }

        /// <summary>The shortcut.</summary>
        static void Record()
        {
            if (Coordinator.Phase == RecordingPhase.Idle && recorder != null)
            {
                ShotTaker.Shared.Abandon();
                recorder.StartByShortcut();
            }
            else RecordAgain();
        }

        /// <summary>Begins once more what was recorded last, or ends what is running. The camera may be in use for the preview in the recorder window.</summary>
        public static async void RecordAgain()
        {
            ShotTaker.Shared.Abandon();
            if (Coordinator.Phase == RecordingPhase.Idle && recorder != null)
            {
                if (recorder.IsStarting) return;        // it begins in a moment
                Capture.CameraCapture camera = await recorder.GiveCamera();
                if (camera != null) await Task.Run(delegate { camera.Dispose(); });
            }
            Coordinator.Toggle();
            if (Coordinator.Phase == RecordingPhase.Idle && recorder != null) recorder.ResumePreview();
        }

        static void OnPhase()
        {
            bool isBusy = Coordinator.IsBusy;
            if (isBusy && hidden.Count == 0 && Coordinator.Phase == RecordingPhase.Preparing)
            {
                session++;
                streamMoments.Rest(true);
                wasInFront = ActiveWindow != null;
                foreach (Window w in Application.Current.Windows)
                    if (w is KadrajWindow && !(w is Dialog) && w.IsVisible) hidden.Add(w);
                CloseQuestions(hidden);
                foreach (Window w in hidden) w.Hide();
            }
            if (hotKeys != null) hotKeys.ListenWhileRecording(Coordinator.Phase == RecordingPhase.Recording, !Coordinator.IsKeeping, Coordinator.HasDesk);
            if (tray != null) tray.Update();
            if (tray != null && Coordinator.IsKeeping && !HotKeys.CanMark)
                tray.Tell(Text.Get("Klip tuşu başka bir programda"), Text.Get("Klipleri görev çubuğundaki Kadraj simgesinin menüsünden kaydedebilirsin."));
            if (isBusy) return;
            ShowWindows();
            streamMoments.Rest(false);
            // Not at once: after a recording that worked out the window is closed, and the camera would light up for nothing.
            Application.Current.Dispatcher.BeginInvoke((Action)delegate { if (!Coordinator.IsBusy && recorder != null) recorder.ResumePreview(); }, System.Windows.Threading.DispatcherPriority.Background);
        }

        /// <summary>
        /// A question that is still open would stay on the desktop, and be in the recording. So would a window of Windows in which
        /// files are chosen. Whoever begins to record has thought better of it.
        /// </summary>
        /// <param name="windows">Those above which there may be one</param>
        internal static void CloseQuestions(IEnumerable<Window> windows)
        {
            foreach (Dialog d in Application.Current.Windows.OfType<Dialog>().Reverse().ToList()) d.Close();
            foreach (Window w in windows)
            {
                IntPtr own = new WindowInteropHelper(w).Handle, above = Desktop.GetLastActivePopup(own);
                if (above != own && !Desktop.IsWindowEnabled(own)) Desktop.AskToClose(above);
            }
        }

        /// <summary>For a screenshot from a button or a menu, which shall not show Kadraj itself. The result brings the windows back; to do so once more changes nothing.</summary>
        public static Action MakeRoom()
        {
            bool isInFront = ActiveWindow != null;
            int before = session;
            List<Window> windows = Application.Current.Windows.OfType<Window>().Where(delegate(Window w) { return w is KadrajWindow && !(w is Dialog) && w.IsVisible; }).ToList();
            foreach (Window w in windows) w.Hide();
            return delegate
            {
                windows.RemoveAll(delegate(Window w) { return new WindowInteropHelper(w).Handle == IntPtr.Zero; });         // closed
                if (session != before && Coordinator.IsBusy)
                {
                    // A recording has begun in the meantime. They are back after it.
                    hidden.AddRange(windows);
                    windows.Clear();
                    return;
                }
                foreach (Window w in windows) KadrajWindow.ShowAgain(w, isInFront);
                windows.Clear();
            };
        }

        static void ShowWindows()
        {
            if (hidden.Count == 0) return;
            List<Window> windows = new List<Window>(hidden);
            hidden.Clear();
            // After a recording that worked out, the window that began it has done its duty. And nothing comes to the front of a game.
            foreach (Window w in windows) KadrajWindow.ShowAgain(w, wasInFront && !(Coordinator.LastOptions != null && Coordinator.LastOptions.Game));
        }

        static async void OnFinished(RecordingResult result)
        {
            if (recorder != null) recorder.Close();
            string title, text;
            bool hasNews = RecordingAlerts.Describe(result, out title, out text);
            bool looks = result.LiveBegan && tray != null && HighlightsWindow.CanOpen(result.Project);
            if (looks) streamMoments.Look(result.Project);
            if (Coordinator.LastOptions != null && Coordinator.LastOptions.Game)
            {
                // Whoever is playing does not want a window in front of the game: the recording waits in the library.
                if (tray == null) return;
                if (hasNews) tray.Tell(title, text);
                else if (!HighlightsWindow.CanOpen(result.Project)) tray.Tell(Text.Get("Kayıt kütüphanede"), result.Project.Name);
                // They are told of in a moment.
                else if (!looks) tray.Tell(Text.Get("Kayıt kütüphanede"), Text.Get("En iyi anlarını görmek için buraya tıkla."), delegate { OpenHighlights(result.Project.Id); });
                return;
            }
            OpenEditor(result.Project);
            if (!hasNews) return;
            int mine = session;
            await Task.Delay(600);          // the editor is open by then
            EditorWindow editor;
            if (session == mine) Dialog.Tell(editors.TryGetValue(result.Project.Id, out editor) ? editor : null, title, text);
        }

        static void OnKeepingEnded(int clips, RecordingResult end)
        {
            string reason = end.Reason;
            // As after a recording: the window that began it has done its duty.
            if (recorder != null && (clips > 0 || end.LiveBegan)) recorder.Close();
            if (tray == null) return;
            if (clips == 0 && reason == null && end.LiveProblem == null)
            {
                // The stream was what it was about.
                if (end.LiveBegan) return;
                // Whoever looks for a clip now did not find the key for it.
                if (!isQuitting && HotKeys.CanMark) tray.Tell(Text.Get("Hiç klip almadın"), Text.Format("Bir anı klip yapmak için hemen ardından %@ tuşlarına bas.", HotKeys.MarkName));
                return;
            }
            string made = clips > 0 ? Text.Format("%lld klip kütüphanede", clips) : null;
            if (reason == null && end.LiveProblem != null)
                tray.Tell(RecordingAlerts.OfStream(end), RecordingAlerts.Sentence(end.LiveProblem) + (made != null ? " " + made + "." : ""));
            else if (reason == null) tray.Tell(made, Text.Get("Kütüphaneyi açmak için buraya tıkla."));
            else tray.Tell(Text.Get("Son saniyeler artık saklanmıyor"), made != null ? reason + " " + made + "." : reason);
        }

        static void OnFailed(string message)
        {
            string title = Coordinator.HadBegun ? Text.Get("Kayıt kaydedilemedi") : Text.Get("Kayıt başlatılamadı");
            if (!TellPlayer(title, message)) Dialog.Tell(wasInFront ? ActiveWindow ?? recorder : null, title, message);
        }

        /// <summary>
        /// Somebody who is playing gets no window in front of the game: a small sign there for a moment, and the rest from the icon
        /// beside the clock.
        /// </summary>
        /// <returns>False: nobody is playing.</returns>
        static bool TellPlayer(string title, string text)
        {
            IntPtr game = DesktopNow.GameInFront();
            if (game == IntPtr.Zero) return false;
            if (tray != null) tray.Tell(title, text);
            IntPtr monitor = Desktop.MonitorFromWindow(game, 2);
            CaptureSource display = CaptureSource.Displays().Find(d => d.Monitor == monitor);
            bool isLower = Coordinator.Phase == RecordingPhase.Recording && Coordinator.LastOptions.Game;
            if (display != null) new ShotSignWindow(title, false, display, isLower).Show();
            return true;
        }

        /// <summary>From the menu beside the clock: asks first. The recording goes on meanwhile.</summary>
        public static void AskToDiscard()
        {
            int mine = session;
            int answer = Dialog.Ask(null, Text.Get("Kayıt silinsin mi?"), Text.Get("Kayıt durdurulur ve Geri Dönüşüm Kutusu'na taşınır; oradan geri alabilirsin. Sen yanıtlayana kadar kayıt sürer."),
                new[] { Text.Get("Sil"), Text.Get("Vazgeç") }, 1, 0);
            if (answer != 0) return;
            if (session == mine && Coordinator.Phase == RecordingPhase.Recording)
            {
                Task task = Coordinator.Cancel();
                return;
            }
            Dialog.Tell(null, Text.Get("Bu kayıt zaten bitti"), Text.Get("Kütüphanede duruyorsa oradan silebilirsin."));
        }
    }

    /// <summary>What the user must know about a recording that is not quite what was wanted.</summary>
    static class RecordingAlerts
    {
        public static string Sentence(string s)
        {
            s = s.Trim();
            return s.EndsWith(".") || s.EndsWith("!") || s.EndsWith("?") ? s : s + ".";
        }

        /// <summary>What happened to the stream, as a title.</summary>
        public static string OfStream(RecordingResult r)
        {
            return r.LiveGoesOn ? Text.Get("Yayın her servise ulaşmadı") : r.LiveBegan ? Text.Get("Yayın yarıda kaldı") : Text.Get("Yayın başlamadı");
        }

        public static bool Describe(RecordingResult r, out string title, out string text)
        {
            title = text = null;
            string rest = Text.Get(" Kaydın geri kalanı tamam.");
            if (r.Reason != null)
            {
                title = Text.Get("Kayıt erken durdu");
                text = Text.Format("%@ İlk %@ kaydedildi ve kütüphanende.", r.Reason, Format.Words(r.Project.Duration));
                return true;
            }
            if (r.CameraMissing && r.SoundMissing) { title = Text.Get("Kamera ve mikrofon kaydedilmedi"); text = Text.Get("İkisinden de bir şey alınamadı.") + rest; }
            else if (r.CameraMissing) { title = Text.Get("Kamera görüntün kaydedilmedi"); text = Text.Get("Kameradan hiç görüntü alınamadı.") + rest; }
            else if (r.SoundMissing) { title = Text.Get("Sesin kaydedilmedi"); text = Text.Get("Mikrofondan hiç ses alınamadı.") + rest; }
            else if (r.CameraCut && r.SoundCut) { title = Text.Get("Kameran ve sesin sonuna kadar kaydedilmedi"); text = Text.Get("Kamera ve mikrofon kayıt sırasında kesildi.") + rest; }
            else if (r.CameraCut) { title = Text.Get("Kamera görüntün sonuna kadar kaydedilmedi"); text = Text.Get("Kamera kayıt sırasında kesildi.") + rest; }
            else if (r.SoundCut) { title = Text.Get("Sesin sonuna kadar kaydedilmedi"); text = Text.Get("Mikrofon kayıt sırasında kesildi.") + rest; }
            if (r.LiveProblem != null)
            {
                // The stream is what has to be put right before the next one. What the recording lacks is told as well.
                text = title == null ? Text.Format("%@ Kayıt tamam ve kütüphanende.", Sentence(r.LiveProblem)) : Sentence(r.LiveProblem) + " " + Sentence(title) + " " + text;
                title = OfStream(r);
            }
            return title != null;
        }
    }
}
