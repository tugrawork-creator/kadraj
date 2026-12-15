using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Threading;
using Kadraj.App;
using Kadraj.Capture;
using Kadraj.Design;
using Kadraj.Interop;
using Kadraj.Library;
using Kadraj.Models;

namespace Kadraj.Recorder
{
    enum RecordingPhase
    {
        Idle,
        /// <summary>Devices and files are being opened.</summary>
        Preparing,
        Countdown,
        Recording,
        /// <summary>The files are being closed, the project is being saved.</summary>
        Finishing
    }

    /// <summary>
    /// Leads a recording from the click on "Start" to the saved project, and tells everybody how far it is. Lives on the
    /// thread of the interface; the work itself happens elsewhere, see RecordingSession.
    /// </summary>
    sealed class RecordingCoordinator
    {
        public static readonly RecordingCoordinator Shared = new RecordingCoordinator();

        readonly RecordingOverlays overlays = new RecordingOverlays();
        RecordingSession session;
        bool wantsToCancel, sourceIsGone;
        /// <summary>The clip that is being saved, see Mark. Never fails.</summary>
        Task saving = Task.FromResult(0);
        int clips;
        bool clipFailed;

        public RecordingPhase Phase { get; private set; }
        public RecordingStatus Status { get; private set; }
        /// <summary>For recording again with the shortcut.</summary>
        public RecordingOptions LastOptions { get; set; }
        /// <summary>The last recording that did not work out: whether it had begun at all.</summary>
        public bool HadBegun { get; private set; }

        public event Action PhaseChanged, StatusChanged;
        /// <summary>The project is saved and can be opened.</summary>
        public event Action<RecordingResult> Finished;
        /// <summary>Why there is no recording.</summary>
        public event Action<string> Failed;
        /// <summary>The shortcut was pressed, but nothing is chosen yet.</summary>
        public event Action RecorderWanted;
        /// <summary>Why there is no clip of the last seconds. They are still being kept.</summary>
        public event Action<string> ClipFailed;
        /// <summary>The last seconds are not kept any more: how many clips were made, and why it ended if the user did not want it.</summary>
        public event Action<int, string> KeepingEnded;

        RecordingCoordinator()
        {
            Status = new RecordingStatus();
        }

        public bool IsBusy { get { return Phase != RecordingPhase.Idle; } }
        public bool IsPaused { get { return Status.IsPaused; } }
        /// <summary>Not all of the game is recorded: its last seconds wait in memory until the user wants to have them.</summary>
        public bool IsKeeping { get { return Phase == RecordingPhase.Recording && session != null && session.IsKeeping; } }

        void SetPhase(RecordingPhase phase)
        {
            if (Phase == phase) return;
            Phase = phase;
            Dialog.IsHiddenFromCapture = IsBusy;
            Action changed = PhaseChanged;
            if (changed != null) changed();
        }

        void SetStatus(RecordingStatus status)
        {
            Status = status;
            Action changed = StatusChanged;
            if (changed != null) changed();
        }

        void Fail(string message, bool hadBegun)
        {
            HadBegun = hadBegun;
            SetPhase(RecordingPhase.Idle);
            Action<string> failed = Failed;
            if (failed != null) failed(message);
        }

        // ------------------------------------------------------------------ Start

        /// <param name="running">The camera of the preview; belongs to the recording from now on. May be null.</param>
        public async Task Start(RecordingOptions options, CameraCapture running)
        {
            if (IsBusy)
            {
                if (running != null) await Task.Run(delegate { running.Dispose(); });
                return;
            }
            LastOptions = options.Copy();
            wantsToCancel = sourceIsGone = clipFailed = false;
            clips = 0;
            SetStatus(new RecordingStatus());
            SetPhase(RecordingPhase.Preparing);

            RecordingOptions o = options.Copy();
            string problem = null;
            try
            {
                CheckSpace();
                RecordingDevices devices = await RecordingDevices.Open(o, running);
                running = devices.Camera;
                if (devices.HasProblem && !wantsToCancel)
                {
                    RecordingDevices.Answer answer = devices.Ask(delegate(string title, string text, string[] buttons) { return Dialog.Ask(null, title, text, buttons); }, o.CameraOnly);
                    if (answer == RecordingDevices.Answer.OpenSettings) devices.OpenSettings();
                    if (answer != RecordingDevices.Answer.RecordWithout) wantsToCancel = true;
                    if (devices.CameraProblem != DeviceProblem.None) o.CameraId = null;
                    if (devices.MicrophoneProblem != DeviceProblem.None) o.MicrophoneId = null;
                }
                if (!wantsToCancel)
                {
                    Guid id = Guid.NewGuid();
                    string folder = o.Replay > 0 ? null : MakeFolder(id);
                    CameraCapture camera = running;
                    running = null;
                    try
                    {
                        session = await Task.Run(delegate { return new RecordingSession(id, o, folder, camera); });
                    }
                    finally
                    {
                        if (session == null && folder != null) RecordingFolder.RemoveFolder(folder);
                    }
                }
            }
            catch (Exception e)
            {
                if (!(e is UserException)) CrashLog.Write(e);
                problem = UserException.Describe(e, Text.Get("Ekran kaydı başlatılamadı."));
            }
            if (running != null) await Task.Run(delegate { running.Dispose(); });
            if (problem != null)
            {
                Fail(problem, false);
                return;
            }
            if (session == null)
            {
                SetPhase(RecordingPhase.Idle);
                return;
            }

            RecordingSession own = session;
            session.Ended += delegate { OnEnded(own); };
            if (!o.CameraOnly && o.Source.IsWindow) Desktop.SetForegroundWindow(o.Source.Handle);
            if (o.CameraOnly) await overlays.ShowStage(session.Camera, o.Source);
            else if (session.HasCamera && !o.Game) await overlays.ShowBubble(session.Camera, o.Source);
            // Over a game nothing appears that could push it out of the front.
            if (!wantsToCancel && o.Countdown && !o.Game)
            {
                SetPhase(RecordingPhase.Countdown);
                if (!await overlays.Count(3, o.Source, o.CameraOnly)) wantsToCancel = true;
            }
            else if (!wantsToCancel)
            {
                RecordingSession s = session;
                await Task.Run(delegate { s.WaitForDevices(500); });
            }
            if (wantsToCancel || sourceIsGone)
            {
                RecordingSession s = session;
                session = null;
                await overlays.Hide();
                await Task.Run(delegate { s.Discard(); });
                if (sourceIsGone && !wantsToCancel)
                    Fail(o.CameraOnly ? Text.Get("Kameranın bağlantısı kesildi.") : o.Source.IsWindow ? Text.Get("Kaydedilecek pencere kapandı.") : Text.Get("Kaydedilecek ekranın bağlantısı kesildi."), false);
                else SetPhase(RecordingPhase.Idle);
                return;
            }

            RecordingSession begun = session;
            await Task.Run(delegate { begun.Begin(); });
            // Keeping the last seconds is something that may be forgotten: the computer may go to sleep over it.
            if (!begun.IsKeeping) Desktop.KeepAwake(true);
            SetPhase(RecordingPhase.Recording);
            if (o.Game) overlays.ShowSign(this, o.Source);
            else overlays.ShowBar(this, o.Source);
            Watch(begun);
        }

        static void CheckSpace()
        {
            long free = Desktop.FreeSpace(ProjectStore.Shared.Root);
            if (free < 0 || free >= DiskSpace.NeededToStart) return;
            throw new UserException(Text.Format("Kayıt için en az %@ boş yer gerekiyor; diskinde şu anda %@ var. Biraz yer açıp tekrar dene.",
                Format.Bytes(DiskSpace.NeededToStart), Format.Bytes(free)));
        }

        static string MakeFolder(Guid id)
        {
            try
            {
                return ProjectStore.Shared.MakeFolder(id);
            }
            catch (IOException e)
            {
                throw new UserException(Text.Get("Kayıt klasörü oluşturulamadı.") + " " + e.Message);
            }
            catch (UnauthorizedAccessException e)
            {
                throw new UserException(Text.Get("Kayıt klasörü oluşturulamadı.") + " " + e.Message);
            }
        }

        /// <summary>The source is gone, or the file cannot be written any more. Any thread.</summary>
        void OnEnded(RecordingSession s)
        {
            overlays.Dispatcher.BeginInvoke((Action)delegate
            {
                if (session != s) return;       // the news of an earlier recording must not end the next one
                sourceIsGone = true;
                if (Phase == RecordingPhase.Countdown) overlays.CancelCountdown();
                if (Phase != RecordingPhase.Recording) return;
                string reason = s.HasFailed ? s.IsKeeping ? Text.Get("Ekran kaydı kesildi.") : null : LastOptions.CameraOnly ? Text.Get("Kameranın bağlantısı kesildi.")
                    : LastOptions.Source.IsWindow ? Text.Get("Kaydedilen pencere kapandı.") : Text.Get("Kaydedilen ekranın bağlantısı kesildi.");
                Task stopping = Stop(reason);
            });
        }

        // ------------------------------------------------------------------ While it runs

        async void Watch(RecordingSession s)
        {
            while (session == s && Phase == RecordingPhase.Recording)
            {
                RecordingStatus status = await Task.Run(delegate { return s.Poll(); });
                if (session != s || Phase != RecordingPhase.Recording) return;
                status.IsPaused = s.Clock.IsPaused;
                status.Clips = clips;
                status.ClipFailed = clipFailed;
                SetStatus(status);
                if (s.IsSpaceCritical)
                {
                    await Stop(null);
                    return;
                }
                await Task.Delay(100);
            }
        }

        /// <summary>
        /// The shortcut for a moment worth finding again: notes where the recording is now. When only the last seconds are
        /// kept, it makes a clip of them.
        /// </summary>
        public void Mark()
        {
            if (Phase != RecordingPhase.Recording || session == null) return;
            if (session.IsKeeping)
            {
                // While one is being saved, another press would only bring the same once more.
                if (saving.IsCompleted) saving = SaveClip(session, session.Clock.Position(RecordingClock.Now));
                return;
            }
            if (!session.Mark()) return;
            Status.Marks = session.MarkCount;
            SetStatus(Status);
        }

        async Task SaveClip(RecordingSession s, long until)
        {
            string problem = null;
            RecordingClip clip = null;
            Status.ClipFailed = clipFailed = false;     // another try
            SetStatus(Status);
            try
            {
                CheckSpace();
                Guid id = Guid.NewGuid();
                string folder = MakeFolder(id);
                clip = await Task.Run(delegate { return s.SaveLast(id, folder, until); });
                Exception notSaved = ProjectStore.Shared.Save(clip.Project);
                if (notSaved != null)
                {
                    problem = RecordingRecovery.NotSaved(notSaved);
                    ProjectStore.Shared.Reload();
                }
            }
            catch (Exception e)
            {
                if (!(e is UserException)) CrashLog.Write(e);
                problem = UserException.Describe(e, Text.Get("Klip kaydedilemedi."));
            }
            if (clip != null) await CleanUp(delegate { clip.Close(problem == null); });
            if (problem == null) clips++;
            clipFailed = problem != null;
            Status.Clips = clips;
            Status.ClipFailed = clipFailed;
            if (session == s && Phase == RecordingPhase.Recording) SetStatus(Status);
            Action<string> failed = ClipFailed;
            if (clipFailed && failed != null) failed(problem);
        }

        public void TogglePause()
        {
            if (Phase != RecordingPhase.Recording || session == null) return;
            long now = RecordingClock.Now;
            if (session.Clock.IsPaused) session.Clock.Resume(now);
            else session.Clock.Pause(now);
            Status.IsPaused = session.Clock.IsPaused;
            SetStatus(Status);
        }

        // ------------------------------------------------------------------ End

        /// <param name="reason">Why it ends although the user did not want it; null = the user did</param>
        public async Task Stop(string reason = null)
        {
            if (Phase != RecordingPhase.Recording || session == null) return;
            RecordingSession s = session;
            SetPhase(RecordingPhase.Finishing);
            if (s.IsKeeping)
            {
                await overlays.Hide();
                await saving;
                await CleanUp(s.Discard);
                session = null;
                SetPhase(RecordingPhase.Idle);
                Action<int, string> ended = KeepingEnded;
                if (ended != null) ended(clips, reason);
                return;
            }
            Desktop.KeepAwake(false);
            Task<RecordingResult> finishing = Task.Run(delegate { return s.Finish(); });
            await overlays.Hide();
            RecordingResult result = null;
            string problem = null;
            try
            {
                result = await finishing;
                if (result.Reason == null && reason != null) result.Reason = reason;
            }
            catch (Exception e)
            {
                if (!(e is UserException)) CrashLog.Write(e);
                problem = UserException.Describe(e, Text.Get("Kayıt dosyası kaydedilemedi."));
            }
            if (result != null && result.Project == null) problem = result.Reason ?? Text.Get("Kayıt dosyası kaydedilemedi.");
            if (problem == null)
            {
                Exception notSaved = ProjectStore.Shared.Save(result.Project);
                if (notSaved != null)
                {
                    problem = RecordingRecovery.NotSaved(notSaved);
                    ProjectStore.Shared.Reload();
                }
            }
            await CleanUp(delegate { s.Close(problem == null); });
            session = null;
            if (problem != null)
            {
                Fail(problem, true);
                return;
            }
            SetPhase(RecordingPhase.Idle);
            Action<RecordingResult> finished = Finished;
            if (finished != null) finished(result);
        }

        /// <summary>Whatever goes wrong there, Kadraj has to be ready for the next recording afterwards.</summary>
        static Task CleanUp(Action action)
        {
            return Task.Run(delegate
            {
                try
                {
                    action();
                }
                catch (Exception e)
                {
                    CrashLog.Write(e);
                }
            });
        }

        /// <summary>Calls the recording off. One that has begun goes to the recycle bin.</summary>
        public async Task Cancel()
        {
            switch (Phase)
            {
                case RecordingPhase.Preparing:
                    wantsToCancel = true;
                    break;
                case RecordingPhase.Countdown:
                    wantsToCancel = true;
                    overlays.CancelCountdown();
                    break;
                case RecordingPhase.Recording:
                    RecordingSession s = session;
                    session = null;
                    SetPhase(RecordingPhase.Finishing);
                    Desktop.KeepAwake(false);
                    await overlays.Hide();
                    await CleanUp(s.Discard);
                    SetPhase(RecordingPhase.Idle);
                    break;
            }
        }

        /// <summary>The shortcut: starts, stops or calls off the countdown.</summary>
        public void Toggle()
        {
            Task task;
            switch (Phase)
            {
                case RecordingPhase.Recording:
                    task = Stop();
                    break;
                case RecordingPhase.Countdown:
                    task = Cancel();
                    break;
                case RecordingPhase.Idle:
                    if (LastOptions != null && LastOptions.Source != null && LastOptions.Source.Exists)
                    {
                        RecordingOptions o = LastOptions.Copy();
                        o.Countdown = true;     // the shortcut may have been meant for another program
                        task = Start(o, null);
                        break;
                    }
                    Action wanted = RecorderWanted;
                    if (wanted != null) wanted();
                    break;
            }
        }

        /// <summary>Windows is shutting down, there are only seconds: what is not saved by then is recovered next time.</summary>
        public void FinishInAHurry()
        {
            RecordingSession s = session;
            if (Phase != RecordingPhase.Recording || s == null) return;
            session = null;
            Task.Run(delegate
            {
                if (s.IsKeeping)
                {
                    s.Discard();
                    return;
                }
                RecordingResult r = s.Finish();
                s.Close(r.Project != null && ProjectStore.Write(r.Project, s.Folder) == null);
            }).Wait(4000);
        }
    }
}
