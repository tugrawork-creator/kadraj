using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Kadraj.App;
using Kadraj.Capture;
using Kadraj.Design;
using Kadraj.Interop;
using Kadraj.Recorder;

namespace Kadraj.Shots
{
    /// <summary>
    /// Leads a screenshot from the shortcut to the clipboard and into the folder. In a game the whole display is taken at once,
    /// and nothing comes to the front; otherwise the desktop stands still, and the user chooses. Thread of the interface.
    /// </summary>
    sealed class ShotTaker
    {
        static ShotTaker shared;

        public static ShotTaker Shared
        {
            get { return shared ?? (shared = new ShotTaker()); }
        }

        readonly ShotCamera camera = new ShotCamera();
        ShotPicker picker;
        /// <summary>While the user is choosing; otherwise null.</summary>
        public ShotPicker Picker { get { return picker; } }
        OverlayWindow news;
        bool isTaking;

        /// <summary>For the automatic tests, which never look at the desktop of the user: a made-up one, and pictures of its displays.</summary>
        public static Func<DesktopNow> RobotLook;
        public static Func<List<CaptureSource>, List<Shot>> RobotCamera;

        /// <summary>Why there is no picture.</summary>
        public event Action<string> Failed;
        /// <summary>There is a new one, in this file.</summary>
        public event Action<string> Saved;

        /// <summary>The shortcut. Pressed again while the user is choosing, it takes the whole display.</summary>
        public void Press()
        {
            if (picker != null) picker.TakeDisplay();
            else if (!isTaking) Begin(true);
        }

        /// <summary>The user does something else, for example a recording. Nothing is chosen any more.</summary>
        public void Abandon()
        {
            if (picker == null) return;
            // The windows would come back for a moment, only to go again.
            picker.ComeBack = null;
            picker.Cancel();
        }

        /// <summary>Whatever happens, the user hears of it: nobody waits for this task.</summary>
        async void Begin(bool isAtOnce)
        {
            await Lead(isAtOnce, null);
        }

        /// <summary>From a menu or a button</summary>
        public async void Begin()
        {
            await Choose();
        }

        /// <summary>The windows of Kadraj make room, and the user chooses. It ends when the picture is saved, or there is none.</summary>
        public async Task Choose()
        {
            if (picker != null || isTaking) return;
            isTaking = true;
            Action comeBack = KadrajApp.MakeRoom();
            // Until Windows has faded them and the menu out
            await Task.Delay(300);
            await Lead(false, comeBack);
            comeBack();
        }

        /// <param name="comeBack">Brings back what has made room for this; null = nothing has. May be called twice.</param>
        async Task Lead(bool isAtOnce, Action comeBack)
        {
            isTaking = true;
            // For whoever pressed too late: what was seen until now, if somebody keeps that
            Task<PastFilm> past = ShotPast.Save(RecordingClock.Now);
            CaptureSource game = null;
            string problem = null;
            try
            {
                DateTime time = DateTime.Now;
                DesktopNow now = null;
                List<Shot> shots = await Task.Run(delegate
                {
                    now = Look();
                    if (isAtOnce) game = now.GameDisplay;
                    return Shoot(game != null ? new List<CaptureSource> { game } : now.Displays);
                });
                Shot chosen = shots[0];
                if (game == null)
                {
                    picker = new ShotPicker(shots, now) { ComeBack = comeBack };
                    try
                    {
                        picker.Show();
                        chosen = await picker.Choice;
                    }
                    finally
                    {
                        picker = null;
                    }
                }
                shots = null;
                if (chosen != null)
                {
                    Task<PastFilm> its = past;
                    past = null;
                    await Keep(chosen, now, game, time, its);
                }
            }
            catch (Exception e)
            {
                if (!(e is UserException)) CrashLog.Write(e);
                problem = UserException.Describe(e, Text.Get("Ekran görüntüsü alınamadı."));
            }
            finally
            {
                isTaking = false;
                if (past != null) ShotPast.Drop(past);
            }
            if (problem == null) return;
            if (game != null) Show(new ShotSignWindow(Text.Get("Ekran görüntüsü alınamadı"), false, game, IsSignThere));
            Action<string> failed = Failed;
            if (failed != null) failed(problem);
        }

        static DesktopNow Look()
        {
            if (RobotLook != null) return RobotLook();
            if (KadrajWindow.IsTest) throw new InvalidOperationException("A test must not look at the desktop of the user.");
            return DesktopNow.Look();
        }

        List<Shot> Shoot(List<CaptureSource> displays)
        {
            return RobotCamera != null ? RobotCamera(displays) : camera.Take(displays);
        }

        /// <summary>First the clipboard, because that is what one waits for.</summary>
        /// <param name="game">The display that was taken at once; null = the user has chosen</param>
        async Task Keep(Shot shot, DesktopNow now, CaptureSource game, DateTime time, Task<PastFilm> past)
        {
            byte[] png = null, bitmap = null;
            BitmapSource small = null;
            string name = null;
            await Task.Run(delegate
            {
                Parallel.Invoke(
                    delegate { png = ShotStore.Png(shot); },
                    delegate { bitmap = ShotStore.Bitmap(shot); },
                    delegate { if (game == null) small = ShotStore.Small(shot, 2 * 272, 2 * 170); },
                    delegate { name = ShotStore.NameFor(game != null ? now.Game.Program : now.ProgramIn(shot.Bounds), time); });
            });
            bool isCopied = Ui.CopyPicture(png, bitmap, shot.Width + "x" + shot.Height);
            string path = null, problem = null;
            try
            {
                path = await Task.Run(delegate { return ShotStore.Save(png, name); });
            }
            catch (UserException e)
            {
                problem = e.Message;
            }
            Task settled = ShotPast.Settle(past, shot, path);
            Action edit = game != null || !KadrajApp.CanOpenShots ? null : EditorFor(shot, path != null ? System.IO.Path.GetFileNameWithoutExtension(path) : name, settled);
            if (game == null) Show(new ShotCardWindow(small, path, isCopied, problem, shot.Source, edit));
            else Show(new ShotSignWindow(isCopied ? Text.Get("Görüntü panoda") : path != null ? Text.Get("Görüntü kaydedildi") : Text.Get("Ekran görüntüsü alınamadı"), isCopied || path != null, game, IsSignThere));
            Action<string> saved = Saved;
            if (path != null && saved != null) saved(path);
        }

        /// <summary>Holds nothing but the picture, as long as the card is there.</summary>
        static Action EditorFor(Shot shot, string name, Task settled)
        {
            return async delegate
            {
                await settled;
                KadrajApp.OpenShot(shot, name);
            };
        }

        /// <summary>Whether the sign of a recording is in the corner already.</summary>
        static bool IsSignThere
        {
            get
            {
                RecordingCoordinator c = RecordingCoordinator.Shared;
                return c.Phase == RecordingPhase.Recording && c.LastOptions != null && c.LastOptions.Game;
            }
        }

        void Show(OverlayWindow window)
        {
            if (news != null) news.Close();
            news = window;
            window.Closed += delegate { if (news == window) news = null; };
            window.Show();
        }

        // ------------------------------------------------------------------ Being ready

        /// <summary>As long as a game is in front the camera is ready, so that the picture is the one that was there when the key went down.</summary>
        Desktop.WindowEvent watching;
        IntPtr watch;
        readonly DispatcherTimer again = new DispatcherTimer();
        long lastGame;
        bool isChanging;

        /// <summary>Begins to look out for games.</summary>
        public void Start()
        {
            // Not while the library opens. Without this the first picture would come half a second late.
            Task.Delay(4000).ContinueWith(delegate
            {
                ShotCamera.WarmUp();
                ShotPast.Tidy(true);
            });
            again.Tick += delegate { GetReady(); };
            watching = delegate { LookAgain(3); };      // a game needs a moment until it covers the display
            watch = Desktop.WatchForeground(watching);
        }

        public void Stop()
        {
            if (watch != IntPtr.Zero) Desktop.UnhookWinEvent(watch);
            watch = IntPtr.Zero;
            again.Stop();
            Task.Run(delegate { camera.Dispose(); }).Wait(2000);
        }

        void LookAgain(double seconds)
        {
            again.Stop();
            again.Interval = TimeSpan.FromSeconds(seconds);
            again.Start();
        }

        async void GetReady()
        {
            again.Stop();
            const double patience = 60;
            bool isPlaying = HotKeys.ShotName != null && DesktopNow.GameInFront() != IntPtr.Zero;
            long now = RecordingClock.Now;
            if (isPlaying) lastGame = now;
            bool isWanted = isPlaying || now - lastGame < patience * RecordingClock.Second;
            // Some games open in a window first, and cover the display only when they have loaded.
            if (isWanted || camera.IsReady) LookAgain(20);
            if (isWanted == camera.IsReady || isChanging || isTaking) return;
            isChanging = true;
            try
            {
                await Task.Run(delegate
                {
                    if (isWanted) camera.GetReady();
                    else camera.Dispose();
                });
            }
            catch (Exception e)
            {
                CrashLog.Write(e);          // told when a picture is wanted
            }
            isChanging = false;
        }
    }
}
