using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Threading;
using Kadraj.App;
using Kadraj.Capture;
using Kadraj.Characters;
using Kadraj.Design;
using Kadraj.Interop;
using Kadraj.Library;
using Kadraj.Live;
using Kadraj.Models;
using Kadraj.Shield;
using Kadraj.Shots;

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
        bool wantsToCancel, sourceIsGone, isAsking;
        /// <summary>Which device the recording goes without, although nobody was asked; null = none</summary>
        string leftOut;
        /// <summary>The clips that are being saved, see AskForClip. Never fails.</summary>
        Task saving = Task.FromResult(0);
        /// <summary>Those that come after it. Each of them holds what is kept, see RecordingSession.Hold.</summary>
        readonly Queue<ClipOrder> wanted = new Queue<ClipOrder>();
        /// <summary>The one that the user has asked for just now, as long as pressing again makes it longer.</summary>
        ClipOrder growing;
        /// <summary>When a clip was asked for last, in the time of the recording.</summary>
        long lastPress;
        int clips;
        bool isSaving, clipFailed;
        ClipHealth health;
        /// <summary>Whoever plays without sound does not want to hear of it with every clip.</summary>
        bool saidSilent;
        /// <summary>How this recording is streamed; null: it is not.</summary>
        LiveSettings stream;

        public RecordingPhase Phase { get; private set; }
        public RecordingStatus Status { get; private set; }
        /// <summary>For recording again with the shortcut.</summary>
        public RecordingOptions LastOptions { get; set; }
        /// <summary>The last recording that did not work out: whether it had begun at all.</summary>
        public bool HadBegun { get; private set; }

        public event Action PhaseChanged, StatusChanged;
        /// <summary>The user has allowed a program to be seen in the stream, or taken that back.</summary>
        public event Action ShieldChanged;
        /// <summary>The project is saved and can be opened.</summary>
        public event Action<RecordingResult> Finished;
        /// <summary>Why there is no recording.</summary>
        public event Action<string> Failed;
        /// <summary>The shortcut was pressed, but nothing is chosen yet.</summary>
        public event Action RecorderWanted;
        /// <summary>A game is in front, and what is recorded lacks the microphone or the camera, because these could not be opened. What, and why</summary>
        public event Action<string> LeftOut;
        /// <summary>Why there is no clip of the last seconds. They are still being kept.</summary>
        public event Action<string> ClipFailed;
        /// <summary>A clip that the user wanted, by the shortcut or by shouting, is in the library. Not for one that a viewer wanted.</summary>
        public event Action<Project> ClipSaved;
        /// <summary>The last seconds are not kept any more: how many clips were made, and why it ended if the user did not want it.</summary>
        public event Action<int, RecordingResult> KeepingEnded;

        RecordingCoordinator()
        {
            Status = new RecordingStatus();
        }

        public bool IsBusy { get { return Phase != RecordingPhase.Idle; } }
        public bool IsPaused { get { return Status.IsPaused; } }
        /// <summary>Not all of the game is recorded: its last seconds wait in memory until the user wants to have them.</summary>
        public bool IsKeeping { get { return Phase == RecordingPhase.Recording && session != null && session.IsKeeping; } }

        /// <summary>What the stream of this recording may show; null: there is no stream, or nothing is hidden from it.</summary>
        public ShieldRules Shield { get { return HasDesk ? stream.Shield : null; } }
        /// <summary>What the viewers hear; null: there is no stream.</summary>
        public LiveSounds Sounds { get { return HasDesk ? stream.Sounds : null; } }
        /// <summary>The picture of the stream; null: there is none.</summary>
        public LiveMirror Mirror { get { return HasDesk ? stream.Mirror : null; } }
        /// <summary>The camera of the stream comes forward and goes back by itself.</summary>
        public bool HasDirector { get { return HasDesk && stream.Directs && LastOptions != null && LastOptions.MicrophoneId != null && (LastOptions.CameraId != null || LastOptions.Character != null) && !LastOptions.CameraOnly; } }
        /// <summary>Only for this stream.</summary>
        public bool IsDirectorOff { get { return HasDesk && stream.IsDirectorOff; } set { if (stream != null) stream.IsDirectorOff = value; } }
        /// <summary>It is streamed, so there is something for the desk to show.</summary>
        public bool HasDesk { get { return Phase == RecordingPhase.Recording && stream != null; } }

        /// <summary>Counts at once, and for the next streams, too.</summary>
        /// <param name="key">See Programs.KeyOf</param>
        public void LetStreamShow(string key, string name, bool isShown)
        {
            if (stream != null && stream.Shield != null) stream.Shield.Set(key, isShown);
            Settings.Shared.LetStreamsShow(key, name, isShown);
            if (ShieldChanged != null) ShieldChanged();
        }

        /// <summary>The same for the ears.</summary>
        /// <param name="key">See LiveSounds.Set</param>
        public void LetStreamHear(string key, string name, bool isHeard)
        {
            if (stream != null && stream.Sounds != null) stream.Sounds.Set(key, isHeard);
            Settings.Shared.LetStreamsHear(key, name, isHeard);
        }

        /// <summary>
        /// Opens or closes the desk of the stream. It stands above the bar, or else on another display if there is one; whether
        /// the user wants to have it there is remembered for the next game.
        /// </summary>
        /// <param name="above">See DeskWindow</param>
        public void ToggleDesk(Desktop.PointI? above = null)
        {
            if (!HasDesk) return;
            CaptureSource other = above.HasValue ? null : OtherDisplay(LastOptions.Source);
            if (overlays.HasDesk && overlays.IsDeskElsewhere || !overlays.HasDesk && other != null)
            {
                Settings.Shared.LiveDesk = !overlays.HasDesk;
                Settings.Shared.Save();
            }
            overlays.ToggleDesk(this, other ?? LastOptions.Source, above, other != null);
        }

        /// <summary>One where the recorded window or display is not; null: there is only one.</summary>
        static CaptureSource OtherDisplay(CaptureSource recorded)
        {
            IntPtr monitor = recorded.Monitor;
            return CaptureSource.Displays().Find(d => d.Monitor != monitor);
        }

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
            // The shortcut and the tray start again with these, maybe a day later: never live then, nor is the key kept in
            // memory. A stream begins only where the user chooses it.
            LastOptions.Live = null;
            stream = options.Live != null ? options.Live.Settings : null;
            wantsToCancel = sourceIsGone = clipFailed = false;
            leftOut = null;
            clips = 0;
            growing = null;
            health = ClipHealth.Fine;
            saidSilent = false;
            lastPress = long.MinValue / 2;
            SetStatus(new RecordingStatus());
            SetPhase(RecordingPhase.Preparing);

            RecordingOptions o = options.Copy();
            o.Voice = Settings.Shared.VoiceIn(o.MicrophoneId);
            string problem = null;
            try
            {
                CheckSpace();
                o.Source = await Task.Run(delegate { return Find(o); });
                if (o.Source != null) LastOptions.Source = o.Source;
                RecordingDevices devices = await RecordingDevices.Open(o, running);
                running = devices.Camera;
                if (devices.HasProblem && !wantsToCancel)
                {
                    // Nobody answers a question in the middle of a game, and it would push the game out of the front. What can be
                    // recorded is recorded, and the player is told.
                    bool isPlaying = !o.CameraOnly && DesktopNow.GameInFront() != IntPtr.Zero;
                    RecordingDevices.Answer answer = RecordingDevices.Answer.RecordWithout;
                    if (isPlaying) leftOut = devices.Title;
                    else
                    {
                        isAsking = true;
                        try
                        {
                            answer = devices.Ask(delegate(string title, string text, string[] buttons) { return Dialog.Ask(null, title, text, buttons); }, o.CameraOnly);
                        }
                        finally
                        {
                            isAsking = false;
                        }
                    }
                    if (answer == RecordingDevices.Answer.OpenSettings) devices.OpenSettings();
                    if (answer != RecordingDevices.Answer.RecordWithout) wantsToCancel = true;
                    if (devices.CameraProblem != DeviceProblem.None) o.CameraId = null;
                    if (devices.MicrophoneProblem != DeviceProblem.None) o.MicrophoneId = null;
                }
                if (!wantsToCancel)
                {
                    Guid id = Guid.NewGuid();
                    string folder = o.Replay > 0 ? null : MakeFolder(ProjectStore.Shared.FolderOf(id));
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
            session.Reacted += delegate(Reaction r) { OnReacted(own, r); };
            try
            {
                await Lead(o);
                return;
            }
            catch (Exception e)
            {
                CrashLog.Write(e);
                problem = UserException.Describe(e, Text.Get("Ekran kaydı başlatılamadı."));
            }
            // Whatever it was: the windows of Kadraj have to come back, and the next recording has to be possible.
            session = null;
            Desktop.KeepAwake(false);
            await overlays.Hide();
            await CleanUp(own.Discard);
            Fail(problem, false);
        }

        /// <summary>From the opened devices over the countdown into the running recording.</summary>
        async Task Lead(RecordingOptions o)
        {
            if (!o.CameraOnly && o.Source.IsWindow) Desktop.SetForegroundWindow(o.Source.Handle);
            if (o.CameraOnly) await Show(delegate { return overlays.ShowStage(session.Camera, o.Source); });
            else if (o.Character != null && !o.Game) await Show(delegate
            {
                overlays.ShowBubble(o.Character, this, o.Source);
                return Task.FromResult(0);
            });
            else if (session.HasCamera && !o.Game) await Show(delegate { return overlays.ShowBubble(session.Camera, o.Source); });
            // Over a game nothing appears that could push it out of the front.
            if (!wantsToCancel && o.Countdown && !o.Game)
            {
                SetPhase(RecordingPhase.Countdown);
                if (!await overlays.Count(3, o.Source, o.CameraOnly, o.Live != null)) wantsToCancel = true;
            }
            else if (!wantsToCancel)
            {
                RecordingSession s = session;
                await Task.Run(delegate { s.WaitForDevices(500); });
            }
            if (wantsToCancel || sourceIsGone)
            {
                await CallOff(o);
                return;
            }

            RecordingSession begun = session;
            await Task.Run(delegate { begun.Begin(); });
            // That takes a moment, above all with a stream. What came meanwhile was only noted, and nobody looks at the notes later.
            if (wantsToCancel || sourceIsGone)
            {
                SetPhase(RecordingPhase.Finishing);
                await CallOff(o);
                return;
            }
            // Keeping the last seconds is something that may be forgotten: the computer may go to sleep over it. Not with viewers.
            if (!begun.IsKeeping || o.Live != null) Desktop.KeepAwake(true);
            SetPhase(RecordingPhase.Recording);
            await Show(delegate
            {
                if (o.Game) overlays.ShowSign(this, o.Source);
                else overlays.ShowBar(this, o.Source);
                return Task.FromResult(0);
            });
            if (o.Live != null && o.Chat != null) await Show(delegate
            {
                overlays.ShowChat(this, o.Source, o.Chat);
                return Task.FromResult(0);
            });
            if (o.Live != null && o.Game && Settings.Shared.LiveDesk && OtherDisplay(o.Source) != null) await Show(delegate
            {
                ToggleDesk();
                return Task.FromResult(0);
            });
            Watch(begun);
            Action<string> told = LeftOut;
            if (leftOut != null && told != null) told(leftOut);
        }

        /// <summary>The user does not want it after all, or there is nothing to record: before anybody could see that it runs.</summary>
        async Task CallOff(RecordingOptions o)
        {
            RecordingSession s = session;
            bool hasFailed = s.HasFailed;
            session = null;
            await overlays.Hide();
            await CleanUp(s.Discard);
            if (sourceIsGone && !wantsToCancel)
                Fail(hasFailed ? Text.Get("Ekran kaydı başlatılamadı.") : o.CameraOnly ? Text.Get("Kameranın bağlantısı kesildi.")
                    : o.Source.IsWindow ? Text.Get("Kaydedilecek pencere kapandı.") : Text.Get("Kaydedilecek ekranın bağlantısı kesildi."), false);
            else SetPhase(RecordingPhase.Idle);
        }

        /// <summary>A window that only shows something about the recording. If it cannot appear, the recording goes on without it.</summary>
        static async Task Show(Func<Task> window)
        {
            try
            {
                await window();
            }
            catch (Exception e)
            {
                CrashLog.Write(e);
            }
        }

        /// <summary>What is to be recorded, as it is now; null = it is gone.</summary>
        static CaptureSource Find(RecordingOptions o)
        {
            CaptureSource s = o.Source != null ? o.Source.Again() : null;
            if (s != null || !o.CameraOnly) return s;
            // Only for the windows around the recording: any display will do.
            List<CaptureSource> all = CaptureSource.Displays();
            return all.Count > 0 ? all[0] : o.Source;
        }

        static void CheckSpace()
        {
            long free = Desktop.FreeSpace(ProjectStore.Shared.Root);
            if (free < 0 || free >= DiskSpace.NeededToStart) return;
            throw new UserException(Text.Format("Kayıt için en az %@ boş yer gerekiyor; diskinde şu anda %@ var. Biraz yer açıp tekrar dene.",
                Format.Bytes(DiskSpace.NeededToStart), Format.Bytes(free)));
        }

        static string MakeFolder(string folder)
        {
            try
            {
                Directory.CreateDirectory(folder);
                return folder;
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
                status.IsSaving = isSaving;
                status.Growing = LengthOfGrowing(s);
                status.ClipFailed = clipFailed;
                status.Health = health;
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
            TryMark();
        }

        /// <summary>The same for a viewer who has written it in the chat.</summary>
        public bool MarkForChat()
        {
            return TryMark(true);
        }

        /// <returns>False: there is nothing to mark right now.</returns>
        bool TryMark(bool isOfChat = false)
        {
            if (Phase != RecordingPhase.Recording || session == null) return false;
            if (session.IsKeeping)
            {
                AskForClip(session, null, isOfChat);
                return true;
            }
            if (!session.Mark()) return false;
            Status.Marks = session.MarkCount;
            SetStatus(Status);
            return true;
        }

        /// <summary>Somebody has written in the chat.</summary>
        public void CountChat()
        {
            if (session != null) session.CountChat();
        }

        /// <summary>
        /// Shows the viewers the last seconds once more; or, while that goes on, what happens now. A moment that is worth a replay is
        /// worth finding again, so it is marked in the recording.
        /// </summary>
        public void ToggleReplay()
        {
            LiveSession live = HasDesk && session != null ? session.Live : null;
            if (live == null) return;
            bool runs = live.Replay.IsBusy;
            if (!live.PressReplay()) return;
            if (!runs && !session.IsKeeping && session.Mark()) Status.Marks = session.MarkCount;
            Status.Replay = runs ? ReplayState.None : ReplayState.Runs;
            SetStatus(Status);
        }

        /// <summary>The user got loud, and it is over again. Any thread.</summary>
        void OnReacted(RecordingSession s, Reaction reaction)
        {
            overlays.Dispatcher.BeginInvoke((Action)delegate
            {
                if (session == s && IsKeeping) AskForClip(s, reaction);
            });
        }

        /// <summary>
        /// A clip of the last seconds until now. While another one is being saved it waits for its turn, and nothing of it
        /// gets lost by that: what is kept now stays in memory until then.
        /// </summary>
        void AskForClip(RecordingSession s, Reaction reaction = null, bool isOfChat = false)
        {
            long clock = RecordingClock.Now, now = s.Clock.Position(clock);
            bool isPress = reaction == null && !isOfChat, isNew = ClipOrder.IsNew(isPress, now - lastPress);
            lastPress = now;
            if (isPress && growing != null && growing.IsOpen(clock))
            {
                growing.Grow(now, clock, Timestamp.Now);
                s.NoteClip(now);
                TellAboutClips(s);
                return;
            }
            if (!isNew) return;
            s.Hold();
            if (reaction == null) s.NoteClip(now);
            ClipOrder order = new ClipOrder(s.ClipLength, s.KeptLength, reaction != null ? reaction.Until : now, clock, Timestamp.Now) { Reaction = reaction, IsOfChat = isOfChat };
            if (isPress) growing = order;
            wanted.Enqueue(order);
            if (!isSaving) saving = SaveClips(s);
            else TellAboutClips(s);
        }

        /// <summary>Seconds; 0: pressing the shortcut makes a new clip.</summary>
        double LengthOfGrowing(RecordingSession s)
        {
            return growing != null && growing.IsOpen(RecordingClock.Now) ? Math.Min(growing.Reach, s.KeptNow) : 0;
        }

        /// <summary>What was seen until a moment, see RecordingSession.SavePast. Null if the last seconds are not kept.</summary>
        public Task<PastFilm> SavePast(string path, double seconds, long moment)
        {
            RecordingSession s = session;
            if (Phase != RecordingPhase.Recording || s == null || !s.IsKeeping) return Task.FromResult<PastFilm>(null);
            long until = s.Clock.Position(moment);
            s.Hold();
            return Task.Run(delegate
            {
                try
                {
                    return s.SavePast(path, seconds, until);
                }
                finally
                {
                    s.LetGo();
                }
            });
        }

        /// <summary>One after the other, until no more are wanted.</summary>
        async Task SaveClips(RecordingSession s)
        {
            isSaving = true;
            try
            {
                while (wanted.Count > 0)
                    try
                    {
                        await SaveClip(s, wanted.Dequeue());
                    }
                    finally
                    {
                        s.LetGo();
                    }
            }
            finally
            {
                isSaving = false;
                TellAboutClips(s);
            }
        }

        void TellAboutClips(RecordingSession s)
        {
            if (session != s || Phase != RecordingPhase.Recording) return;
            Status.Clips = clips;
            Status.IsSaving = isSaving;
            Status.Growing = LengthOfGrowing(s);
            Status.ClipFailed = clipFailed;
            Status.Health = health;
            SetStatus(Status);
        }

        async Task SaveClip(RecordingSession s, ClipOrder order)
        {
            string problem = null;
            RecordingClip clip = null;
            clipFailed = false;             // another try
            TellAboutClips(s);
            // Nobody waits for that when the recording ends.
            while (order.IsOpen(RecordingClock.Now) && session == s && Phase == RecordingPhase.Recording) await Task.Delay(50);
            if (growing == order) growing = null;
            TellAboutClips(s);
            try
            {
                Guid id = Guid.NewGuid();
                string folder = ProjectStore.Shared.FolderOf(id);
                // A disk that sleeps takes seconds to wake up, so even the folder is made elsewhere.
                clip = await Task.Run(delegate
                {
                    CheckSpace();
                    return s.SaveLast(id, MakeFolder(folder), order.Until, order.Time, order.Reaction, order.Length);
                });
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
            if (problem == null)
            {
                clips++;
                health = clip.Health == ClipHealth.Silent && saidSilent ? ClipHealth.Fine : clip.Health;
                saidSilent |= clip.Health == ClipHealth.Silent;
            }
            else if (wanted.Count == 0) lastPress = long.MinValue / 2;      // trying again at once is no hurry
            clipFailed = problem != null;
            TellAboutClips(s);
            Action<string> failed = ClipFailed;
            if (clipFailed && failed != null) failed(problem);
            Action<Project> saved = ClipSaved;
            if (!clipFailed && !order.IsOfChat && saved != null) saved(clip.Project);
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
            // The film ends here, like a pause begins, and not when a busy computer has found the time for the rest.
            if (!s.IsKeeping) s.Clock.Stop(RecordingClock.Now);
            SetPhase(RecordingPhase.Finishing);
            Desktop.KeepAwake(false);
            if (s.IsKeeping)
            {
                await overlays.Hide();
                RecordingResult end = new RecordingResult();
                if (stream != null)
                {
                    // The last clip needs to know what the shield has covered. But viewers must not wait for a disk.
                    await Task.WhenAny(saving, Task.Delay(1500));
                    await CleanUp(delegate { end = s.EndLive(); });
                }
                end.Reason = reason;
                await saving;
                Settings.Shared.KeepVoice(LastOptions.MicrophoneId, s.Voice);
                await CleanUp(s.Discard);
                session = null;
                SetPhase(RecordingPhase.Idle);
                Action<int, RecordingResult> ended = KeepingEnded;
                if (ended != null) ended(clips, end);
                return;
            }
            Task<RecordingResult> finishing = Task.Run(delegate { return s.Finish(); });
            await overlays.Hide();
            RecordingResult result = null;
            string problem = null;
            try
            {
                result = await finishing;
                Settings.Shared.KeepVoice(LastOptions.MicrophoneId, s.Voice);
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
            Task cleaning = CleanUp(delegate { s.Close(problem == null); });
            // It has to wait for the files. If the disk hangs, the user should hear of that now and not when it is over.
            if (problem == null) await cleaning;
            else await Task.WhenAny(cleaning, Task.Delay(3000));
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
                    // It waits for an answer to a question that nobody has any more.
                    if (isAsking) KadrajApp.CloseQuestions(new System.Windows.Window[0]);
                    break;
                case RecordingPhase.Countdown:
                    wantsToCancel = true;
                    overlays.CancelCountdown();
                    break;
                case RecordingPhase.Recording:
                    if (IsKeeping)
                    {
                        // Nothing of it is on the disk but the clips, and those were wanted.
                        await Stop();
                        break;
                    }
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
                case RecordingPhase.Preparing:
                    // Pressed twice in a hurry means nothing. But over a question it is an answer.
                    if (isAsking) task = Cancel();
                    break;
                case RecordingPhase.Idle:
                    CaptureSource source = LastOptions != null ? Find(LastOptions) : null;
                    if (source != null && source.Exists)
                    {
                        RecordingOptions o = LastOptions.Copy();
                        o.Source = source;
                        o.Countdown = true;     // the shortcut may have been meant for another program
                        TakeDevices(o, Settings.Shared);
                        task = Start(o, null);
                        break;
                    }
                    Action wanted = RecorderWanted;
                    if (wanted != null) wanted();
                    break;
            }
        }

        /// <summary>
        /// Who is seen and heard is as it was chosen last. Since that recording the user may have switched something off in the
        /// recorder, or put somebody in their own place, and closed it again.
        /// </summary>
        internal static void TakeDevices(RecordingOptions o, Settings chosen)
        {
            o.MicrophoneId = chosen.MicrophoneId.Length > 0 ? chosen.MicrophoneId : null;
            o.Reactions = o.Replay > 0 && chosen.Reactions;
            o.Shortcuts = !o.CameraOnly && !o.Game && chosen.Shortcuts;
            string camera = chosen.CameraId;
            if (o.CameraOnly)
            {
                // There the camera is the video, also when it is off otherwise.
                if (camera.Length == 0) return;
            }
            else
            {
                o.SystemAudio = chosen.SystemAudio;
                o.SeparateSounds = chosen.SeparateSounds;
                o.Character = Cast.Read(chosen.Character);
                // As in the recorder: whoever has put somebody in their own place is not seen, also when that one is gone.
                if (chosen.Character.Length > 0) camera = "";
            }
            o.CameraId = camera.Length > 0 ? camera : null;
            if (chosen.CameraName.Length > 0) o.CameraName = chosen.CameraName;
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
