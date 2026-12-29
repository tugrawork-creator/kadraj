using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Kadraj.App;
using Kadraj.Capture;
using Kadraj.Characters;
using Kadraj.Direction;
using Kadraj.Interop;
using Kadraj.Live;
using Kadraj.Models;
using Kadraj.Rendering;
using Kadraj.Shield;

namespace Kadraj.Recorder
{
    sealed class RecordingOptions
    {
        /// <summary>What is recorded. With CameraOnly only the display on which the countdown and the bar appear.</summary>
        public CaptureSource Source;
        /// <summary>No screen: the film of the camera is the video.</summary>
        public bool CameraOnly;
        /// <summary>
        /// A game is recorded: nothing of Kadraj stands on the screen but a small sign, the pointer and the keys are left
        /// alone, and afterwards no window comes to the front by itself.
        /// </summary>
        public bool Game;
        /// <summary>
        /// Seconds; 0 = an ordinary recording. Otherwise nothing is written: so much of the game waits in memory until the
        /// user wants to have it, see RecordingSession.SaveLast. Only together with Game.
        /// </summary>
        public int Replay;
        /// <summary>A shout makes a clip of them as well, see RecordingSession.Reacted. Only together with Replay and a microphone.</summary>
        public bool Reactions;
        /// <summary>What is known about the voice of the user in this microphone.</summary>
        public VoiceLevel Voice;
        /// <summary>null = without</summary>
        public string CameraId, MicrophoneId;
        /// <summary>What the camera is called, for a recording of it alone.</summary>
        public string CameraName = "";
        /// <summary>
        /// Somebody who is seen in place of the camera and speaks with the voice of the microphone; null = nobody. Then no
        /// camera is needed, and none should be on.
        /// </summary>
        public CharacterStyle Character;
        public bool SystemAudio = true, Countdown = true;
        /// <summary>What each program plays is also kept by itself, see ProgramSounds. Only together with SystemAudio.</summary>
        public bool SeparateSounds;
        /// <summary>Notes keyboard shortcuts, to show them in the video.</summary>
        public bool Shortcuts;
        public int Fps = 60;
        /// <summary>null = not streamed. A stream is also a recording, as always.</summary>
        public LiveTarget Live;
        /// <summary>The chat of the stream, for the user alone; null = not shown</summary>
        public ChatOptions Chat;

        public RecordingOptions Copy()
        {
            return (RecordingOptions)MemberwiseClone();
        }
    }

    enum DeviceState
    {
        Off,
        On,
        /// <summary>Chosen, but nothing comes from it any more.</summary>
        Lost
    }

    /// <summary>What the control bar tells about the running recording.</summary>
    sealed class RecordingStatus
    {
        public DeviceState Camera, Microphone;
        /// <summary>The recorded display has left Windows, and nobody knows yet whether it comes back.</summary>
        public bool IsAway;
        public bool IsPaused;
        /// <summary>camera.mov (camera and microphone) cannot be written any more.</summary>
        public bool CameraFileFailed;
        public bool DiskLow;
        /// <summary>How many moments the user has marked.</summary>
        public int Marks;
        /// <summary>Seconds</summary>
        public double Elapsed;
        /// <summary>While only the last seconds are kept: how many there are by now.</summary>
        public double Kept;
        /// <summary>Only the last seconds are kept.</summary>
        public bool IsKeeping;
        /// <summary>How many clips were made of them, whether one is being saved, and whether the last one could not be.</summary>
        public int Clips;
        public bool IsSaving, ClipFailed;
        /// <summary>Seconds of the clip that gets longer if the user presses the shortcut again; 0: there is none.</summary>
        public double Growing;
        /// <summary>The loudest sample of the microphone since the last status, 0 ... 1.</summary>
        public float Peak;
        /// <summary>It runs, but is switched off in Windows; or nothing at all was heard of it for the whole first half minute.</summary>
        public bool IsMuted, IsSilent;
        /// <summary>Something was heard of it since the recording began.</summary>
        public bool WasHeard;
        /// <summary>What a look into the last clip has shown.</summary>
        public ClipHealth Health;
        /// <summary>null: not streamed. Failed also when the stream could not begin.</summary>
        public LiveState? Live;
        /// <summary>Of the service, for the user.</summary>
        public string LiveName = "";
        /// <summary>How it goes with each service.</summary>
        public LivePart[] LiveParts = new LivePart[0];
        /// <summary>Megabits a second, lately; and how many pictures did not go out in time.</summary>
        public double LiveRate;
        public int LiveDropped;
        /// <summary>The internet cannot carry all of it, so the picture is less sharp for now (LiveQuality).</summary>
        public bool LiveIsLowered;
        /// <summary>What the service said, or why the stream could not begin.</summary>
        public string LiveProblem;
        /// <summary>What the viewers do not get to see; null: the stream has no shield.</summary>
        public ShieldStatus Shield;
        /// <summary>Whether the viewers can be shown the last seconds once more (LiveReplay)</summary>
        public ReplayState Replay;
        /// <summary>The user has switched the microphone off for the viewers.</summary>
        public bool IsUnheard;
        /// <summary>See LiveSounds.IsSilent</summary>
        public bool IsComputerUnheard;

        /// <summary>One short line; null = all is well.</summary>
        public string Warning
        {
            get
            {
                if (ClipFailed) return Text.Get("Klip kaydedilemedi");
                if (DiskLow) return Text.Get("Diskte yer azalıyor");
                return DeviceWarning ?? LiveWarning ?? VoiceWarning ?? (IsComputerUnheard ? Text.Get("İzleyicin bilgisayarın sesini duymuyor: programlar ayrılamıyor") : null) ?? (Shield != null && Shield.CannotRead ? Text.Get("Özel yazılar kapatılamıyor: Windows yazıları okuyamıyor") : null);
            }
        }

        public bool WarnsOfLive { get { return !ClipFailed && !DiskLow && DeviceWarning == null && LiveWarning != null; } }
        /// <summary>That line is about the stream, and the sign of the stream says so as well: not if it only has trouble with one of several services.</summary>
        public bool WarnsOfLiveOnly { get { return WarnsOfLive && Live != LiveState.Live; } }

        string LiveWarning
        {
            get
            {
                if (Live == LiveState.Failed) return IsKeeping ? Text.Get("Yayın durdu, son anlar saklanıyor") : Text.Get("Yayın durdu, kayıt sürüyor");
                if (Live == LiveState.Reconnecting) return Text.Get("Yayın bağlantısı koptu, yeniden deneniyor");
                if (Live == LiveState.Connecting && LiveProblem != null) return Text.Get("Yayına bağlanılamıyor, yeniden deneniyor");
                string slow = Live == LiveState.Live && LiveIsLowered ? Text.Get("İnternet yavaş, yayın kalitesi düşürüldü") : null;
                if (Live != LiveState.Live || LiveParts.Length < 2) return slow;
                // Somebody sees the stream, but not everybody.
                string stopped = Names(LiveState.Failed), waits = string.Join(", ", LiveParts.Where(p => p.State == LiveState.Reconnecting || p.State == LiveState.Connecting && p.Problem != null).Select(p => p.Name));
                if (stopped.Length > 0) return Text.Format("%@ yayını durdu, %@ sürüyor", stopped, Names(LiveState.Live));
                if (waits.Length > 0) return Text.Format("%@ yayınına bağlanılamıyor, yeniden deneniyor", waits);
                return slow;
            }
        }

        string Names(LiveState state)
        {
            return string.Join(", ", LiveParts.Where(p => p.State == state).Select(p => p.Name));
        }

        /// <summary>
        /// Worth a sound as well: something is lost if nobody does anything about it. A stream mends itself, and whoever has
        /// spoken before has switched the microphone off on purpose. A display that is away has mostly just gone to sleep.
        /// </summary>
        public bool IsUrgent { get { return ClipFailed || DiskLow || !IsAway && DeviceWarning != null || Live == LiveState.Failed || IsMuted && !WasHeard; } }

        /// <summary>Everything runs, and yet the user is not heard. Many find that out only when they watch the recording.</summary>
        string VoiceWarning
        {
            get { return IsMuted ? Text.Get("Mikrofonun Windows'ta kapalı") : IsSilent ? Text.Get("Mikrofonundan henüz hiç ses gelmedi") : null; }
        }

        /// <summary>These come first: nothing else says that the display, the camera or the microphone is missing.</summary>
        string DeviceWarning
        {
            get
            {
                if (IsAway) return Text.Get("Kaydedilen ekran yok, gelmesi bekleniyor");
                bool camera = Camera == DeviceState.Lost, microphone = Microphone == DeviceState.Lost;
                if (camera && microphone) return CameraFileFailed ? Text.Get("Kamera ve sesin artık kaydedilmiyor") : Text.Get("Kamera ve mikrofon yanıt vermiyor");
                if (camera) return CameraFileFailed ? Text.Get("Kamera artık kaydedilmiyor") : Text.Get("Kameradan görüntü gelmiyor");
                if (microphone) return CameraFileFailed ? Text.Get("Sesin artık kaydedilmiyor") : Text.Get("Mikrofondan ses gelmiyor");
                return null;
            }
        }
    }

    /// <summary>Free space on the disk that holds the library.</summary>
    static class DiskSpace
    {
        /// <summary>With less than this a recording is not started.</summary>
        public const long NeededToStart = 1000000000;
        /// <summary>With less than this a running recording warns ...</summary>
        public const long Low = 2000000000;
        /// <summary>... and with less than this it is stopped, while there is still room to save it properly.</summary>
        public const long Critical = 500000000;
    }

    /// <summary>What became of a recording.</summary>
    sealed class RecordingResult
    {
        /// <summary>null: nothing that could be opened. It still has to be saved.</summary>
        public Project Project;
        /// <summary>Why the recording ended before the user wanted; or why there is no project. null = all went well</summary>
        public string Reason;
        /// <summary>The files stay where they are, the library offers to recover them.</summary>
        public bool IsKept;
        /// <summary>The chosen devices of which nothing is in the recording, or not all.</summary>
        public bool CameraMissing, SoundMissing, CameraCut, SoundCut;
        /// <summary>Why the stream did not go on to the end, or did not begin (LiveBegan); null: it went well, or there was none.</summary>
        public string LiveProblem;
        public bool LiveBegan;
        /// <summary>It had several services, and one of them got it to the end.</summary>
        public bool LiveGoesOn;
    }

    /// <summary>The last seconds of a game as a recording of their own, see RecordingSession.SaveLast.</summary>
    sealed class RecordingClip
    {
        /// <summary>Still has to be saved.</summary>
        public readonly Project Project;
        public readonly ClipHealth Health;
        readonly RecordingJournal journal;

        public RecordingClip(Project project, ClipHealth health, RecordingJournal journal)
        {
            Project = project;
            Health = health;
            this.journal = journal;
        }

        /// <summary>The project has been saved (or not): lets go of the folder.</summary>
        public void Close(bool saved)
        {
            journal.Close(saved);
        }
    }

    /// <summary>What was seen until a moment, as a film without sound, see RecordingSession.SavePast.</summary>
    sealed class PastFilm
    {
        public string Path;
        /// <summary>Seconds</summary>
        public double Length;
        /// <summary>Of its pictures</summary>
        public int Width, Height;
        /// <summary>What was recorded: where that is on the desktop (pixels), and where it lies in the pictures (fractions).</summary>
        public RectI Bounds;
        public Area Content;

        /// <summary>Where a part of the desktop is seen in the pictures. Empty if some of it is not, or if that cannot be told.</summary>
        public Area PlaceOf(RectI part)
        {
            const int most = 2;
            if (Bounds.Width <= 0 || Bounds.Height <= 0 || part.Width <= 0 || part.Height <= 0) return new Area();
            if (part.Left < Bounds.Left - most || part.Top < Bounds.Top - most || part.Right > Bounds.Right + most || part.Bottom > Bounds.Bottom + most) return new Area();
            // As wide as it is high, or else its size is another one by now.
            double x = Content.Width * Width / Bounds.Width, y = Content.Height * Height / Bounds.Height;
            if (Math.Abs(x - y) * Math.Max(Bounds.Width, Bounds.Height) > most) return new Area();
            Area place = new Area((part.Left - Bounds.Left) / (double)Bounds.Width, (part.Top - Bounds.Top) / (double)Bounds.Height,
                (part.Right - Bounds.Left) / (double)Bounds.Width, (part.Bottom - Bounds.Top) / (double)Bounds.Height).Intersect(Area.Unit);
            return new Area(Content.Left + place.Left * Content.Width, Content.Top + place.Top * Content.Height, Content.Left + place.Right * Content.Width, Content.Top + place.Bottom * Content.Height);
        }
    }

    /// <summary>
    /// One recording, from the opened devices to the finished project. Knows nothing of windows and buttons. MTA threads.
    /// </summary>
    sealed class RecordingSession : IDisposable
    {
        const long Second = RecordingClock.Second;
        /// <summary>A camera or microphone that gives nothing for so long is lost, for the stream as well (LiveSession).</summary>
        internal const long LostAfter = 3 * Second;
        internal static long SilentAfter = 30 * Second;
        /// <summary>Below that a sample is nothing.</summary>
        internal const float Heard = 0.0001f;
        /// <summary>
        /// The longest wait for a disk that does not take anything, in milliseconds: one that hangs must not block Kadraj
        /// forever. The automatic tests have less patience.
        /// </summary>
        internal static int ClosingLimit = 60000;

        public readonly Guid Id;
        public readonly Timestamp CreatedAt = Timestamp.Now;
        /// <summary>null: only the last seconds are kept, and every clip of them gets a folder of its own.</summary>
        public readonly string Folder;
        public readonly RecordingClock Clock = new RecordingClock();

        readonly RecordingOptions options;
        readonly Gpu gpu;
        /// <summary>For tests: while somebody holds its lock, this computer is a slow one.</summary>
        internal Gpu Card { get { return gpu; } }
        readonly CameraCapture camera;
        /// <summary>null: a recording of the camera alone</summary>
        readonly ScreenRecorder screen;
        /// <summary>Then the pictures of the camera are the video, and this is its file.</summary>
        readonly CameraRecorder film;
        /// <summary>camera.mov: the camera and the microphone beside a screen, or the microphone beside the film.</summary>
        readonly CameraRecorder cameraFile;
        readonly double scale;
        /// <summary>The recorded area in points, as the tracker of the mouse counts them.</summary>
        readonly double pointWidth, pointHeight;
        readonly object sync = new object();
        /// <summary>Held while a clip is being saved: what it reads must not go away.</summary>
        readonly object clipSync = new object();
        InputTracker input;
        RecordingJournal journal;
        RecordingStatus status = new RecordingStatus();
        /// <summary>The moments that the user has marked, seconds of the recording.</summary>
        readonly List<double> marks = new List<double>();
        /// <summary>See RecordingEvents.Chat</summary>
        readonly List<int> chat = new List<int>();
        long lastSpaceCheck;
        bool spaceIsCritical, ended, cameraIsGone;
        Action filmEnded;

        /// <summary>null: there is only the sound of all of them together.</summary>
        readonly ProgramSounds programs;
        /// <summary>For tests: which programs are listened to</summary>
        internal static Func<List<ProgramSounds.Program>> Listened;

        /// <summary>Opens everything; the recording does not begin yet. Throws UserException.</summary>
        /// <param name="folder">Exists and is empty. null when only the last seconds are kept (options.Replay)</param>
        /// <param name="camera">Already running; belongs to this recording from now on. null = without</param>
        public RecordingSession(Guid id, RecordingOptions options, string folder, CameraCapture camera)
        {
            Id = id;
            Folder = folder;
            this.options = options;
            this.camera = camera;
            try
            {
                if (options.CameraOnly)
                {
                    if (camera == null) throw new ArgumentNullException("camera");
                    scale = 1;
                    try
                    {
                        gpu = new Gpu();
                        film = new CameraRecorder(camera, null, Path.Combine(folder, RecordingFolder.ScreenFile), Clock);
                        // The voice has its own file as in every recording: that is where the text and the silences are looked for.
                        if (options.MicrophoneId != null) cameraFile = new CameraRecorder(null, options.MicrophoneId, Path.Combine(folder, RecordingFolder.CameraFile), Clock);
                    }
                    catch (Exception e)
                    {
                        throw new UserException(UserException.Describe(e, Text.Get("Kamera veya mikrofon başlatılamadı.")));
                    }
                    if (!camera.WaitForPicture(5000)) throw new UserException(Text.Get("Kameradan hiç görüntü alınamadı. Tekrar dene."));
                    return;
                }
                CheckSource(options.Source);
                // Whoever stands in for the camera in a stream has the time of the countdown to get ready.
                if (options.Live != null && options.Character != null) Cast.Of(options.Character, null).StartGettingReady();
                scale = options.Source.Scale;
                RectI area = options.Source.Bounds;
                options.Source.Locate(ref area);
                pointWidth = area.Width / scale;
                pointHeight = area.Height / scale;
                Keeping screenShare = null, cameraShare = null;
                if (IsKeeping) Divide(KeptLength, camera, out screenShare, out cameraShare);
                try
                {
                    gpu = new Gpu();
                    // Nobody follows the mouse in a game, so its film takes the pointer as the game shows it.
                    screen = new ScreenRecorder(gpu, options.Source, options.Fps, options.SystemAudio, IsKeeping ? null : Path.Combine(folder, RecordingFolder.ScreenFile), Clock,
                        options.Game, screenShare);
                    // The last seconds are kept until the user has enough of it, and nothing keeps the display from sleeping
                    // meanwhile. A stream does not wait: the shield follows the windows, and the last picture would not.
                    screen.Endures = options.Live != null ? 0 : IsKeeping ? long.MaxValue : 15 * Second;
                }
                catch (Exception e)
                {
                    throw new UserException(UserException.Describe(e, Text.Get("Ekran kaydı başlatılamadı.")));
                }
                if (camera != null || options.MicrophoneId != null)
                {
                    try
                    {
                        cameraFile = new CameraRecorder(camera, options.MicrophoneId, IsKeeping ? null : Path.Combine(folder, RecordingFolder.CameraFile), Clock, cameraShare);
                    }
                    catch (Exception e)
                    {
                        throw new UserException(UserException.Describe(e, Text.Get("Kamera veya mikrofon başlatılamadı.")));
                    }
                }
                if (options.SeparateSounds && (options.SystemAudio || Listened != null)) programs = new ProgramSounds(folder, Clock, IsKeeping ? new Keeping { Length = KeptLength * Second } : null, Listened);
                if (!screen.WaitForPicture(5000)) throw new UserException(Text.Get("Ekrandan hiç görüntü alınamadı. Tekrar dene."));
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        /// <summary>Who gets how much memory for the last seconds. The camera gets what it needs, the screen the rest.</summary>
        static void Divide(int seconds, CameraCapture camera, out Keeping screenShare, out Keeping cameraShare)
        {
            // Two minutes in 4K. A game must not go short of memory because of it.
            long all = 1L << 30, memory = Desktop.Memory;
            if (memory > 0) all = Math.Min(all, memory / 8);
            long face = camera != null ? Math.Min(all / 4, (long)(CameraRecorder.BitRateOf(camera) / 8 * (seconds + 3) * 1.2)) : 0;
            screenShare = new Keeping { Length = seconds * Second, Most = all - face };
            cameraShare = new Keeping { Length = seconds * Second, Most = face };
        }

        static void CheckSource(CaptureSource s)
        {
            if (s == null) throw new UserException(Text.Get("Seçilen ekran bulunamadı. Ekranın bağlı olduğundan emin ol ve listeyi yenile."));
            if (!s.IsWindow) return;
            if (!Desktop.IsWindow(s.Handle)) throw new UserException(Text.Get("Seçilen pencere artık mevcut değil. Pencere listesini yenileyip tekrar dene."));
            if (Desktop.IsIconic(s.Handle)) throw new UserException(Text.Get("Seçilen pencere simge durumunda. Görev çubuğundan geri getirip tekrar dene."));
        }

        /// <summary>The source is gone or nothing more can be recorded. Any thread.</summary>
        public event Action Ended
        {
            add { if (screen != null) screen.Ended += value; else filmEnded += value; }
            remove { if (screen != null) screen.Ended -= value; else filmEnded -= value; }
        }

        public CameraCapture Camera { get { return camera; } }
        public bool HasCamera { get { return camera != null; } }
        /// <summary>Nothing is written; the last seconds wait in memory for SaveLast.</summary>
        public bool IsKeeping { get { return options.Replay > 0; } }
        /// <summary>Of a clip, in seconds; 0: everything is recorded.</summary>
        public int ClipLength { get { return options.Replay; } }
        /// <summary>So many seconds are kept in memory: a clip can grow, see ClipOrder.</summary>
        public int KeptLength { get { return IsKeeping ? ClipOrder.Kept(options.Replay, ComputerMemory) : 0; } }
        /// <summary>And so many there are by now.</summary>
        public double KeptNow { get { return screen != null ? Math.Min(KeptLength, screen.Kept / (double)Second) : 0; } }
        /// <summary>Of the computer. For the automatic tests it can be less.</summary>
        internal static long ComputerMemory = Desktop.Memory;
        /// <summary>The recording ended because its file could not be written, not because the source is gone.</summary>
        public bool HasFailed { get { return screen != null ? screen.Failure != null : film.Failure != null; } }

        /// <summary>Waits until the camera and the microphone deliver, or not.</summary>
        public void WaitForDevices(int milliseconds)
        {
            long until = RecordingClock.Now + milliseconds * 10000L;
            if (camera != null) camera.WaitForPicture(milliseconds);
            if (cameraFile != null && cameraFile.Microphone != null) cameraFile.Microphone.WaitUntilOpen((int)Math.Max(0, (until - RecordingClock.Now) / 10000));
        }

        // ------------------------------------------------------------------ Shouts

        /// <summary>null: nobody listens for them.</summary>
        ReactionListener reactions;

        /// <summary>The user got loud, and it is over again: worth a clip. On a thread of the sound.</summary>
        public event Action<Reaction> Reacted;

        /// <summary>How loud the user speaks, as far as that was heard now.</summary>
        public VoiceLevel Voice { get { return reactions != null ? reactions.Voice : directedVoice; } }

        void ListenForReactions()
        {
            if (!options.Reactions || !IsKeeping || options.MicrophoneId == null) return;
            reactions = new ReactionListener(options.Replay, options.Voice);
            reactions.Reacted += delegate(Reaction r)
            {
                Action<Reaction> reacted = Reacted;
                if (reacted != null) reacted(r);
            };
            screen.Listener += reactions.HearComputer;
            cameraFile.Listener += reactions.HearMicrophone;
        }

        /// <summary>The user makes a clip that ends here. A shout that is in it needs none of its own. Any thread.</summary>
        public void NoteClip(long until)
        {
            if (reactions != null) reactions.Take(until);
        }

        // ------------------------------------------------------------------ Stream

        LiveSession live;
        /// <summary>The looks that the director has chosen for streams that are over (seconds of the recording), and how loud the user spoke.</summary>
        readonly List<LayoutPart> directed = new List<LayoutPart>();
        VoiceLevel directedVoice;
        /// <summary>What its shield has hidden; null: it has none.</summary>
        ShieldNotes hidden;
        long liveCounted, liveCountedAt;
        double liveRate;

        /// <summary>The running stream, null without one. Its Output tells how it goes.</summary>
        public LiveSession Live { get { return live; } }
        /// <summary>Why the stream could not begin; the recording goes on without it.</summary>
        public string LiveFailure { get; private set; }

        void StartLive()
        {
            LiveTarget target = options.Live;
            if (target == null || screen == null) return;
            StreamShield shield = null;
            try
            {
                // Behind a character nobody has to know what the camera sees: the stream does not even get it.
                CameraCapture seen = options.Character == null ? camera : null;
                CameraSource cameraLook = seen != null ? new CameraSource { HasVideo = true, HasAudio = false, PixelWidth = seen.Width, PixelHeight = seen.Height } : null;
                Project look = RecordingRebuilder.MakeProject(Id, CreatedAt, 1, ScreenSourceOf(), cameraLook, new RecordingEvents(), options.Character);
                ScreenRecorder s = screen;
                // Without a voice there is nobody to direct.
                target.Settings.Directs &= options.MicrophoneId != null;
                target.Settings.Voice = options.Voice;
                // A single window has nobody over it in the picture. What stands in it may be private nevertheless; a game is left in peace.
                bool isWindow = options.Source.IsWindow;
                if (target.Settings.Shield != null && (!isWindow || target.Settings.Shield.ReadsTexts && !options.Game))
                {
                    RectI place = options.Source.Bounds;
                    Func<List<SeenWindow>> only = delegate { return new List<SeenWindow> { new SeenWindow { Place = place, Program = Programs.TheSource } }; };
                    shield = new StreamShield(gpu, delegate
                    {
                        options.Source.Locate(ref place);
                        return place;
                    }, delegate { return s.Content; }, target.Settings.Shield, isWindow ? only : null, options.Source.Scale);
                    hidden = shield.Notes;
                    s.Wrote = hidden.AddPicture;
                    if (IsKeeping) hidden.Memory = (long)((KeptLength + 60.0) * Second);
                }
                live = new LiveSession(gpu, delegate { return s.Latest; }, s.Width, s.Height, seen, input != null ? (Func<double, RecordingEvents>)input.SnapshotSince : null, Clock, look, target.Settings,
                    target.All, shield, s.Times);
                screen.Listener += live.Mixer.Computer;
                screen.OthersListener = live.Mixer.Other;
                if (cameraFile != null) cameraFile.Listener += live.Mixer.Microphone;
                if (cameraFile != null && live.Character != null) cameraFile.Listener += live.Hear;
                if (live.Director != null)
                {
                    screen.Listener += live.Director.HearComputer;
                    if (cameraFile != null) cameraFile.Listener += live.Director.HearMicrophone;
                }
                if (programs != null && target.Settings.Sounds != null) programs.Listener = HearProgram;
            }
            catch (Exception e)
            {
                LiveFailure = e.Message;
                CrashLog.Write(e);
                if (live != null) live.Dispose();
                else if (shield != null) shield.Dispose();
                live = null;
                hidden = null;
            }
        }

        void HearProgram(object who, string key, string name, float[] samples, int frames, long position, bool isAudible)
        {
            LiveSession l = live;
            if (l == null) return;
            if (isAudible) options.Live.Settings.Sounds.Meet(key, name);
            l.Mixer.Program(who, key, samples, frames, position);
        }

        /// <summary>The stream is over, and this is how it went (the parts about it). What is recorded or kept goes on. Takes a moment.</summary>
        public RecordingResult EndLive()
        {
            RecordingResult result = new RecordingResult { LiveProblem = LiveFailure };
            LiveSession l = live;
            if (l != null)
            {
                // Nobody may have looked since its pictures stopped.
                l.Tend();
                LiveOutputs o = l.Output;
                result.LiveBegan = o.Began;
                result.LiveProblem = o.Failure;
                result.LiveGoesOn = o.GoesOn;
            }
            StopLive();
            return result;
        }

        void StopLive()
        {
            LiveSession l = live;
            if (l == null) return;
            if (programs != null) programs.Listener = null;
            live = null;
            if (screen != null)
            {
                screen.Listener -= l.Mixer.Computer;
                screen.OthersListener = null;
            }
            if (cameraFile != null) cameraFile.Listener -= l.Mixer.Microphone;
            if (cameraFile != null && l.Character != null) cameraFile.Listener -= l.Hear;
            if (l.Director != null)
            {
                if (screen != null) screen.Listener -= l.Director.HearComputer;
                if (cameraFile != null) cameraFile.Listener -= l.Director.HearMicrophone;
                lock (directed) directed.AddRange(l.Director.Parts());
                directedVoice = l.Director.Voice;
            }
            l.Dispose();
        }

        /// <summary>The recording, or a piece of it, looks as the stream did: what the director has chosen becomes parts of the video.</summary>
        /// <param name="from">Second of the recording where the piece begins</param>
        void Direct(Project p, double from)
        {
            if (!DirectorRules.CanDirect(p)) return;
            List<LayoutPart> parts = new List<LayoutPart>();
            LiveSession l = live;
            lock (directed) parts.AddRange(directed);
            if (l != null && l.Director != null) parts.AddRange(l.Director.Parts());
            LiveDirector.Keep(parts, p, from);
        }

        /// <summary>For the automatic tests: what happens while a recording begins, on that thread.</summary>
        internal static Action Beginning;

        /// <summary>From this moment on everything is recorded.</summary>
        public void Begin()
        {
            Clock.Start(RecordingClock.Now);
            if (Beginning != null) Beginning();
            if (film != null) film.Begin();
            if (cameraFile != null) cameraFile.Begin();
            // A game keeps its mouse and its keys to itself: nobody listens to them, which also costs nothing.
            if (screen != null && !options.Game) input = new InputTracker(options.Source, delegate { return screen.Content; }, options.Shortcuts, Clock);
            ListenForReactions();
            StartLive();
            if (IsKeeping) return;
            // Whatever happens to the user's list while this goes on
            OwnCharacters.Give(options.Character, Folder);
            journal = new RecordingJournal(Folder);
            try
            {
                journal.Begin(Marker(Id, CreatedAt), Events, hidden == null ? (Func<RecordingEvents>)null : delegate { return Shielded(new RecordingEvents()); });
            }
            catch (IOException) { }                     // a recording without a net is still a recording
            catch (UnauthorizedAccessException) { }
        }

        /// <summary>The mouse and the keys so far. A camera has neither, and in a game they are left alone: then only the size.</summary>
        RecordingEvents Events()
        {
            RecordingEvents e = input != null ? input.Snapshot()
                : film != null ? new RecordingEvents { CaptureWidth = film.Width, CaptureHeight = film.Height }
                : new RecordingEvents { CaptureWidth = pointWidth, CaptureHeight = pointHeight };
            lock (marks) e.Marks = new List<double>(marks);
            lock (chat) e.Chat = new List<int>(chat);
            return Shielded(e);
        }

        /// <summary>With what the stream has hidden so far. When it is over, nothing of that is missing any more.</summary>
        RecordingEvents Shielded(RecordingEvents e)
        {
            if (hidden == null) return e;
            e.Hidden = hidden.Of(Clock.Position, out e.ShieldedUntil);
            if (ended) e.ShieldedUntil = HiddenPlace.Forever;
            return e;
        }

        /// <summary>Notes this moment, so that it can be found again when editing. False while the recording waits. Any thread.</summary>
        public bool Mark()
        {
            bool isRunning;
            long position = Clock.Position(RecordingClock.Now, out isRunning);
            if (!isRunning || position < 0) return false;
            lock (marks) marks.Add(position / (double)Second);
            return true;
        }

        /// <summary>Somebody has written in the chat of the stream. How many do says when something was going on.</summary>
        public void CountChat()
        {
            bool isRunning;
            long position = Clock.Position(RecordingClock.Now, out isRunning);
            if (!isRunning || position < 0 || IsKeeping) return;
            int step = (int)(position / (double)Second / RecordingEvents.ChatStep);
            lock (chat)
            {
                while (chat.Count <= step) chat.Add(0);
                chat[step]++;
            }
        }

        public int MarkCount { get { lock (marks) return marks.Count; } }

        RecordingMarker Marker(Guid id, Timestamp createdAt)
        {
            if (film != null)
            {
                return new RecordingMarker
                {
                    Id = id, CreatedAt = createdAt, Kind = ScreenSource.CameraKind, Title = options.CameraName, Scale = 1,
                    PixelWidth = film.Width, PixelHeight = film.Height, PointWidth = film.Width, PointHeight = film.Height, Microphone = options.MicrophoneId != null
                };
            }
            CaptureSource s = options.Source;
            return new RecordingMarker
            {
                Id = id, CreatedAt = createdAt, Kind = s.IsWindow ? "window" : "display", Title = s.Title, Scale = scale,
                PixelWidth = screen.Width, PixelHeight = screen.Height,
                PointWidth = input != null ? input.Width : pointWidth, PointHeight = input != null ? input.Height : pointHeight,
                SystemAudio = options.SystemAudio, Camera = camera != null, Microphone = options.MicrophoneId != null, Game = options.Game, Shield = hidden != null,
                Character = options.Character
            };
        }

        // ------------------------------------------------------------------ While it runs

        /// <summary>Looks after the files and tells how things are going. Call about ten times a second.</summary>
        public RecordingStatus Poll()
        {
            lock (sync)
            {
                if (ended) return status;
                if (screen != null) screen.Tend();
                RecordingStatus s = new RecordingStatus { Elapsed = Clock.Length / (double)Second, DiskLow = status.DiskLow, Marks = MarkCount, IsKeeping = IsKeeping };
                if (film != null)
                {
                    bool isLost = film.Failure != null || camera.Failure != 0 || camera.Quiet > LostAfter;
                    s.Camera = isLost ? DeviceState.Lost : DeviceState.On;
                    if (isLost && !cameraIsGone)
                    {
                        // Without its camera this recording has nothing more to show: it ends, and what there is of it is kept.
                        cameraIsGone = true;
                        Action gone = filmEnded;
                        if (gone != null) gone();
                    }
                }
                // Some displays leave for a second and come back, again and again.
                long since = screen != null ? screen.AwaySince : 0;
                s.IsAway = since != 0 && RecordingClock.Now - since > 2 * Second;
                if (cameraFile != null)
                {
                    cameraFile.Tend();
                    s.CameraFileFailed = cameraFile.Failure != null;
                    if (camera != null && film == null) s.Camera = s.CameraFileFailed || camera.Failure != 0 || camera.Quiet > LostAfter ? DeviceState.Lost : DeviceState.On;
                    SoundCapture m = cameraFile.Microphone;
                    if (m != null)
                    {
                        s.Microphone = s.CameraFileFailed || m.Failure != 0 || m.Quiet > LostAfter ? DeviceState.Lost : DeviceState.On;
                        s.Peak = s.Microphone == DeviceState.On ? m.TakePeak() : 0;
                        s.IsMuted = s.Microphone == DeviceState.On && m.IsMuted;
                        s.WasHeard = cameraFile.Loudest >= Heard;
                        // Some microphones send nothing at all between two sentences.
                        s.IsSilent = s.Microphone == DeviceState.On && Clock.Length > SilentAfter && !s.WasHeard;
                    }
                }
                LiveSession l = live;
                if (l != null || LiveFailure != null)
                {
                    s.LiveName = options.Live.Names;
                    if (l == null)
                    {
                        s.Live = LiveState.Failed;
                        s.LiveProblem = LiveFailure;
                    }
                    else
                    {
                        l.Tend();
                        LiveOutputs o = l.Output;
                        s.Live = o.State;
                        s.LiveParts = o.Parts;
                        s.LiveProblem = o.Problem;
                        s.LiveDropped = o.DroppedPictures + l.Skipped;
                        s.LiveIsLowered = l.IsLowered;
                        if (l.Shield != null) s.Shield = l.Shield.Status;
                        s.Replay = l.Replay.IsBusy ? ReplayState.Runs : l.CanReplay ? ReplayState.Can : ReplayState.None;
                        LiveSounds heard = options.Live.Settings.Sounds;
                        if (heard != null)
                        {
                            heard.CannotSeparate = programs == null || programs.HasFailed;
                            s.IsUnheard = heard.IsMicrophoneOff && options.MicrophoneId != null;
                            s.IsComputerUnheard = heard.IsSilent && options.SystemAudio;
                        }
                        long now = RecordingClock.Now, sent = o.BytesSent;
                        if (now - liveCountedAt >= Second)
                        {
                            liveRate = liveCountedAt == 0 ? 0 : (sent - liveCounted) * 8.0 / ((now - liveCountedAt) / (double)Second) / 1e6;
                            liveCounted = sent;
                            liveCountedAt = now;
                        }
                        s.LiveRate = liveRate;
                    }
                }
                if (IsKeeping) s.Kept = Math.Min(options.Replay, screen.Kept / (double)Second);
                else if (RecordingClock.Now - lastSpaceCheck > 5 * Second)
                {
                    lastSpaceCheck = RecordingClock.Now;
                    long free = Desktop.FreeSpace(Folder);
                    s.DiskLow = free >= 0 && free < DiskSpace.Low;
                    spaceIsCritical = free >= 0 && free < DiskSpace.Critical;
                }
                return status = s;
            }
        }

        /// <summary>The recording has to be stopped now, while there is still room to save it.</summary>
        public bool IsSpaceCritical { get { return spaceIsCritical; } }

        // ------------------------------------------------------------------ The last seconds

        /// <summary>For the automatic tests: a disk that has to wake up before it takes anything, in milliseconds.</summary>
        internal static int DiskDelay;

        /// <summary>
        /// The user wants to have a clip of what is kept right now: that stays in memory until LetGo, whatever keeps SaveLast
        /// from taking it. Any thread.
        /// </summary>
        public void Hold()
        {
            screen.Hold();
            if (cameraFile != null) cameraFile.Hold();
            if (programs != null) programs.Hold();
        }

        public void LetGo()
        {
            screen.LetGo();
            if (cameraFile != null) cameraFile.LetGo();
            if (programs != null) programs.LetGo();
        }

        /// <summary>Where a clip begins that ends at a moment. Throws UserException when there is too little for one.</summary>
        /// <param name="isBegun">The clip is being made. If the recording ends meanwhile, it waits for that; see Dispose.</param>
        long BeginningOf(long until, double seconds, bool isBegun = false)
        {
            long from = ended && !isBegun ? -1 : screen.BeginningFor(until - (long)(seconds * Second));
            if (from >= 0 && cameraFile != null) from = Math.Max(from, cameraFile.EarliestSound);
            if (from < 0 || until - from < Second / 2) throw new UserException(Text.Get("Henüz saklanan bir şey yok. Birkaç saniye sonra yeniden dene."));
            // All of it would be the last picture of a display that is still away.
            long since = screen.AwaySince;
            if (since != 0 && Clock.Position(since) <= from) throw new UserException(Text.Get("Kaydedilen ekranın bağlantısı kesildi."));
            return from;
        }

        /// <summary>
        /// What was seen until a moment, for a screenshot that was taken a little too late: a film without sound. Takes a
        /// moment; see Hold. Null if there is nothing.
        /// </summary>
        /// <param name="seconds">At least so many of them, if there are as many</param>
        public PastFilm SavePast(string path, double seconds, long until)
        {
            RectI place = options.Source.Bounds;
            options.Source.Locate(ref place);
            // While the display is away, another one may lie where it was.
            if (!options.Source.Exists) return null;
            lock (clipSync)
            {
                if (ended || !IsKeeping) return null;
                screen.WaitFor(until, true);
                long from = screen.BeginningFor(until - (long)(seconds * Second));
                if (from < 0 || until - from < Second / 2) return null;
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                if (!screen.Save(path, from, until, true)) return null;
                return new PastFilm { Path = path, Length = (until - from) / (double)Second, Width = screen.Width, Height = screen.Height, Bounds = place, Content = screen.Content };
            }
        }

        /// <summary>
        /// Makes a recording of its own of what is kept in memory, while this one goes on. Takes a moment. Throws
        /// UserException; then the folder is gone again.
        /// </summary>
        /// <param name="folder">Exists and is empty</param>
        /// <param name="until">Where the clip ends: the moment in which the user asked for it</param>
        /// <param name="time">What the clock on the wall showed then</param>
        /// <param name="reaction">Why there is a clip without the user having asked for it</param>
        /// <param name="seconds">How long it is, if there is so much; 0: as long as all of them</param>
        public RecordingClip SaveLast(Guid id, string folder, long until, Timestamp time, Reaction reaction = null, double seconds = 0)
        {
            if (seconds <= 0) seconds = options.Replay;
            RecordingJournal own = new RecordingJournal(folder);
            try
            {
                lock (clipSync)
                {
                    BeginningOf(until, seconds);    // is there enough at all?
                    RecordingEvents events = Events();
                    if (DiskDelay > 0) Thread.Sleep(DiskDelay);
                    try
                    {
                        own.Begin(Marker(id, time), delegate { return events; });
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                    screen.WaitFor(until);
                    if (cameraFile != null) cameraFile.WaitFor(until);
                    // Only now: if all of this has taken very long, the oldest may be gone in spite of Hold.
                    long from = BeginningOf(until, seconds, true);
                    if (reaction != null) events.Reactions.Add(Math.Max(0, (reaction.From - from) / (double)Second));
                    if (hidden != null)
                    {
                        hidden.WaitFor(until, Clock.Position);
                        double known;
                        events.Hidden = hidden.Of(Clock.Position, out known, from);
                        if (known < (until - from) / (double)Second) events.Hidden.Add(new HiddenPlace { Kind = HiddenKind.Unread, Start = known, End = HiddenPlace.Forever, Width = 1, Height = 1 });
                        events.ShieldedUntil = HiddenPlace.Forever;
                        RecordingRebuilder.Trim(events, (until - from) / (double)Second);
                    }

                    bool hasFace = false;
                    string screenPath = Path.Combine(folder, RecordingFolder.ScreenFile), cameraPath = Path.Combine(folder, RecordingFolder.CameraFile);
                    ClipHealth health;
                    for (int attempt = 1; ; attempt++)
                    {
                        Task<Exception> first = Attempt(delegate { screen.Save(screenPath, from, until); });
                        Task<Exception> second = cameraFile != null ? Attempt(delegate { hasFace = cameraFile.Save(cameraPath, from, until); }) : Task.FromResult<Exception>(null);
                        if (!AreDone(first, second)) throw new UserException(Text.Get("Disk zamanında yanıt vermedi."));
                        if (first.Result != null || second.Result != null) throw new IOException((first.Result ?? second.Result).Message, first.Result ?? second.Result);
                        if (Spoil != null) Spoil(screenPath, attempt);
                        health = LookAside(folder, events.Hidden, (until - from) / (double)Second);
                        // The disk has not kept what it was given. In memory it still is.
                        if (health != ClipHealth.Broken || attempt == 2) break;
                        RecordingFolder.Remove(screenPath);
                        RecordingFolder.Remove(cameraPath);
                    }

                    CameraSource recorded = null;
                    if (cameraFile != null && (hasFace || cameraFile.HasSound))
                        recorded = new CameraSource { HasVideo = hasFace, HasAudio = cameraFile.HasSound, PixelWidth = cameraFile.Width, PixelHeight = cameraFile.Height };
                    else RecordingFolder.Remove(cameraPath);
                    Project p = RecordingRebuilder.MakeProject(id, time, (until - from) / (double)Second, ScreenSourceOf(), recorded, events, options.Character);
                    Direct(p, from / (double)Second);
                    if (programs != null) p.Sounds = programs.Save(folder, from, until);
                    // Two of them can easily fall into the same minute.
                    string when = time.Local.ToString("d MMM yyyy HH.mm.ss", Text.Culture);
                    p.Name = reaction != null ? Text.Format("Tepki %@", when) : Text.Format("Klip %@", when);
                    p.Screen.Clip = true;
                    LiveSession l = live;
                    p.Screen.Live = l != null && l.Output.Began;
                    own.Finish(events);
                    return new RecordingClip(p, health, own);
                }
            }
            catch (Exception e)
            {
                own.Close(false);
                RecordingFolder.RemoveFolder(folder);
                if (e is UserException) throw;
                throw new UserException(UserException.Describe(e, Text.Get("Klip kaydedilemedi.")));
            }
        }

        /// <summary>For the automatic tests: does something to the film of a clip before anybody has looked at it (path, which attempt).</summary>
        internal static Action<string, int> Spoil;

        /// <summary>
        /// Looks at a clip that has just been written, and makes its picture for the library. While the recording goes on and
        /// somebody is playing: with a device of its own, and after everybody else.
        /// </summary>
        ClipHealth LookAside(string folder, List<HiddenPlace> hidden, double length)
        {
            ThreadPriority before = Thread.CurrentThread.Priority;
            Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
            try
            {
                ClipHealth seen = LookWith(false, folder, hidden, length);
                // A graphics card that is full of the game may not open any film. The processor says whether it is this one.
                return seen == ClipHealth.Broken ? LookWith(true, folder, hidden, length) : seen;
            }
            catch (Exception e)
            {
                // The graphics card has no room for another device: the clip is complete, and only looks bare in the library.
                CrashLog.Write(e);
                return ClipHealth.Fine;
            }
            finally
            {
                Thread.CurrentThread.Priority = before;
            }
        }

        ClipHealth LookWith(bool processor, string folder, List<HiddenPlace> hidden, double length)
        {
            string path = Path.Combine(folder, RecordingFolder.ScreenFile);
            using (Gpu own = new Gpu(processor))
                try
                {
                    using (Media.VideoReader film = new Media.VideoReader(own, path))
                    {
                        RecordingRebuilder.WriteThumbnail(own, film, folder, hidden);
                        return ClipGuard.Look(own, film, path, length, options.SystemAudio);
                    }
                }
                catch (Exception e)
                {
                    if (!RecordingRebuilder.IsUnplayable(e)) throw;
                    return own.IsLost ? ClipHealth.Fine : ClipHealth.Broken;
                }
        }

        // ------------------------------------------------------------------ End

        /// <summary>Ends the recording and makes a project of it. Takes a moment.</summary>
        public RecordingResult Finish()
        {
            // If nobody has ended it already (RecordingCoordinator.Stop); saying goodbye to a streaming service may take a moment longer.
            Clock.Stop(RecordingClock.Now);
            // The shield looks at everything that gets into the film.
            if (live != null && live.Shield != null && screen != null) screen.WaitForLast(1000);
            RecordingResult result = EndLive();
            RecordingStatus devices;
            lock (sync)
            {
                ended = true;
                devices = status;
            }
            RecordingEvents events = Events();
            if (input != null) input.Dispose();
            double duration = Clock.Position(long.MaxValue) / (double)Second;
            if (spaceIsCritical) result.Reason = Text.Get("Diskte yer azaldı.");

            List<ProgramSound> sounds = new List<ProgramSound>();
            Task<Exception> separate = programs != null ? Attempt(delegate { sounds = programs.Finish(); }) : Task.FromResult<Exception>(null);
            Exception screenProblem, cameraProblem;
            if (!CloseFiles(out screenProblem, out cameraProblem))
            {
                journal.Finish(events);
                result.IsKept = true;
                result.Reason = Text.Get("Kayıt dosyası zamanında kapatılamadı. Dosyalar silinmedi; Kadraj'ı yeniden açınca kaydı kütüphaneden kurtarabilirsin.");
                return result;
            }
            screenProblem = screenProblem ?? (screen != null ? screen.Failure : film.Failure);
            if (screenProblem == null && film != null && !film.HasPictures) screenProblem = new UserException(Text.Get("Kameradan hiç görüntü alınamadı."));
            if (screenProblem == null)
            {
                RecordingRebuilder.Trim(events, duration);
                journal.Finish(events);
                CameraSource recorded = null;
                if (cameraProblem != null || cameraFile != null && cameraFile.Failure != null) recorded = Rescued();
                else if (cameraFile != null && (cameraFile.HasPictures || cameraFile.HasSound))
                    recorded = new CameraSource { HasVideo = cameraFile.HasPictures, HasAudio = cameraFile.HasSound, PixelWidth = cameraFile.Width, PixelHeight = cameraFile.Height };
                result.Project = RecordingRebuilder.MakeProject(Id, CreatedAt, duration, ScreenSourceOf(), recorded, events, options.Character);
                Direct(result.Project, 0);
                if (separate.Wait(5000) && separate.Result == null) result.Project.Sounds = sounds;
                WriteThumbnail(gpu, Folder, events.Hidden);
            }
            else
            {
                result.Reason = Sentence(UserException.Describe(screenProblem, Text.Get("Kayıt dosyası kaydedilemedi.")));
                journal.Finish(events);
                separate.Wait(5000);
                ReleaseFiles();
                try
                {
                    result.Project = RecordingRebuilder.Rebuild(Folder, Id, Marker(Id, CreatedAt), events);
                }
                catch (UserException e)
                {
                    result.IsKept = RecordingFolder.HoldsFootage(Folder);
                    if (result.IsKept && File.Exists(Media.Mp4Writer.IndexPath(Path.Combine(Folder, RecordingFolder.ScreenFile))))
                    {
                        // It can be repaired, only not now: e says what is in the way.
                        result.Reason = e.Message;
                        return result;
                    }
                    result.Reason += Text.Get(" Ekran kaydının oynatılabilir bir bölümü yok.");
                    if (result.IsKept) result.Reason += Text.Get(" Dosyalar silinmedi; Videolar klasöründeki Kadraj klasöründe duruyorlar.");
                    return result;
                }
            }
            result.Project.Screen.Live = result.LiveBegan;
            Judge(result, devices);
            return result;
        }

        ScreenSource ScreenSourceOf()
        {
            if (film != null)
                return new ScreenSource { PixelWidth = film.Width, PixelHeight = film.Height, Scale = 1, Kind = ScreenSource.CameraKind, Title = options.CameraName, HasSystemAudio = false };
            return new ScreenSource
            {
                PixelWidth = screen.Width, PixelHeight = screen.Height, Scale = scale, Kind = options.Source.IsWindow ? ScreenSource.WindowKind : "display",
                Title = options.Source.Title, HasSystemAudio = options.SystemAudio, Game = options.Game
            };
        }

        /// <summary>Tells what is missing compared to what was chosen.</summary>
        void Judge(RecordingResult result, RecordingStatus devices)
        {
            // A recording of the camera alone ends with its camera, and that is said where it ends.
            result.CameraMissing = film == null && camera != null && !result.Project.HasCameraFilm;
            result.SoundMissing = options.MicrophoneId != null && (!result.Project.HasMicAudio || cameraFile.Loudest < Heard);
            result.CameraCut = film == null && !result.CameraMissing && devices.Camera == DeviceState.Lost;
            result.SoundCut = !result.SoundMissing && devices.Microphone == DeviceState.Lost;
        }

        /// <summary>Throws UserException when that works only later, see RecordingRebuilder.Recover.</summary>
        CameraSource Rescued()
        {
            cameraFile.Dispose();
            RecordingRebuilder.Recover(Path.Combine(Folder, RecordingFolder.CameraFile));
            return RecordingRebuilder.CameraSourceOf(gpu, Folder);
        }

        static void WriteThumbnail(Gpu gpu, string folder, List<HiddenPlace> hidden)
        {
            try
            {
                using (Media.VideoReader r = new Media.VideoReader(gpu, Path.Combine(folder, RecordingFolder.ScreenFile)))
                    RecordingRebuilder.WriteThumbnail(gpu, r, folder, hidden);
            }
            catch (Exception e)
            {
                if (!RecordingRebuilder.IsUnplayable(e)) CrashLog.Write(e);
            }
        }

        /// <summary>Waits for both, and for a slow disk as long as it takes. False if the disk hangs.</summary>
        static bool AreDone(Task first, Task second)
        {
            Task[] both = { first, second };
            int before;
            do
            {
                before = Media.Mp4Writer.Progress;
                if (Task.WaitAll(both, ClosingLimit)) return true;
            }
            while (Media.Mp4Writer.Progress != before);
            return false;
        }

        /// <summary>Closes both files at the same time. False if the disk hangs.</summary>
        bool CloseFiles(out Exception screenProblem, out Exception cameraProblem)
        {
            Task<Exception> first = Attempt(screen != null ? (Action)screen.Finish : film.Finish);
            Task<Exception> second = cameraFile != null ? Attempt(cameraFile.Finish) : Task.FromResult<Exception>(null);
            bool inTime = AreDone(first, second);
            screenProblem = inTime ? first.Result : null;
            cameraProblem = inTime ? second.Result : null;
            return inTime;
        }

        static Task<Exception> Attempt(Action action)
        {
            return Task.Run(delegate
            {
                try
                {
                    action();
                    return null;
                }
                catch (Exception e)
                {
                    return e;
                }
            });
        }

        void ReleaseFiles()
        {
            if (programs != null) programs.Dispose();
            if (cameraFile != null) cameraFile.Dispose();
            if (film != null) film.Dispose();
            if (screen != null) screen.Dispose();
        }

        /// <summary>The project has been saved (or not): lets go of the folder.</summary>
        public void Close(bool saved)
        {
            Dispose();
            if (journal != null) journal.Close(saved);
            journal = null;
        }

        /// <summary>
        /// Throws the recording away: closes the files properly, because the recycle bin should hold something that can
        /// be used, and moves them there. Before the beginning there is nothing worth keeping, and of the last seconds in
        /// memory the user has what they wanted.
        /// </summary>
        public void Discard()
        {
            if (!Clock.HasStarted || IsKeeping)
            {
                Dispose();
                if (Folder != null) RecordingFolder.RemoveFolder(Folder);
                return;
            }
            StopLive();
            Clock.Stop(RecordingClock.Now);
            lock (sync) ended = true;
            RecordingEvents events = Events();
            if (input != null) input.Dispose();
            Exception a, b;
            if (programs != null) Attempt(delegate { programs.Finish(); }).Wait(5000);
            CloseFiles(out a, out b);
            journal.Finish(events);
            Close(false);
            // What the recycle bin cannot take stays in the library, as an unfinished recording.
            RecycleBin.Move(Folder);
        }

        public void Dispose()
        {
            lock (sync) ended = true;
            // A clip that is being saved is completed first.
            lock (clipSync)
            {
                StopLive();
                if (input != null) input.Dispose();
                if (programs != null) programs.Dispose();
                if (cameraFile != null) cameraFile.Dispose();
                if (film != null) film.Dispose();
                if (camera != null) camera.Dispose();
                if (screen != null) screen.Dispose();
                if (gpu != null) gpu.Dispose();
            }
        }

        /// <summary>Ends with a full stop, so that another sentence can follow.</summary>
        static string Sentence(string text)
        {
            return text.Length > 0 && ".!?…)".IndexOf(text[text.Length - 1]) < 0 ? text + "." : text;
        }
    }
}
