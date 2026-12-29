using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using Kadraj.App;
using Kadraj.Capture;
using Kadraj.Characters;
using Kadraj.Direction;
using Kadraj.Media;
using Kadraj.Models;
using Kadraj.Rendering;
using Kadraj.Shield;

namespace Kadraj.Live
{
    /// <summary>
    /// The stream of a recording: while the films go to the disk as always, this draws the same picture the editor would
    /// (background, the screen with its corners and shadow, the camera, Kadraj's own pointer) at a steady rate, encodes it
    /// with a constant bit rate and sends it, together with the computer's sound and the microphone, to LiveOutput.
    ///
    /// The picture follows the newest one of the screen; the pointer is drawn from the last seconds of the mouse, as the
    /// editor draws it. Nobody knows where the next click will be, unless the stream is a moment behind (LiveSettings.Delay):
    /// then everything, screen, camera, sound and mouse, waits for the same time, and what comes next is known.
    /// Times of the stream are those of its own clock, so a paused recording does not stop the stream; its sound is
    /// silent then, because nothing is recorded. What waits when the user pauses is never sent.
    /// </summary>
    sealed class LiveSession : IDisposable
    {
        /// <summary>The pointer of so many seconds before is drawn, besides the newest.</summary>
        const double Memory = 4;
        const long Second = RecordingClock.Second;

        readonly Gpu gpu;
        /// <summary>The newest picture of the screen; called under gpu.Sync.</summary>
        readonly Func<Surface> latest;
        /// <summary>When that and the ones before it came to the screen; null: nobody knows.</summary>
        readonly PictureTimes times;
        /// <summary>What the mouse did from a second of the recording on (InputTracker.SnapshotSince); null: no pointer.</summary>
        readonly Func<double, RecordingEvents> mouse;
        readonly RecordingClock clock;
        readonly Project look;
        readonly LiveSettings settings;
        readonly SoundMixer mixer = new SoundMixer();
        readonly AudioEncoder audio;
        readonly LiveOutputs output;
        readonly VideoEncoder video;
        readonly LiveQuality quality;
        long lastQuality;
        readonly FrameRenderer renderer;
        readonly Surface canvas;
        /// <summary>So much later than it happened everything is sent, 100 ns.</summary>
        readonly long delay;
        /// <summary>The widest pictures that wait, if they may be enlarged: a stream is smaller than most displays, and there are many of them.</summary>
        const int WidestWaiting = 2560;
        /// <summary>What was there until then (RecordingClock) is never sent: it still waited when the user paused.</summary>
        long gone = long.MinValue;
        readonly PictureDelay screens, cameras;
        readonly SoundDelay voice = new SoundDelay();
        readonly int waitingWidth, waitingHeight;
        VideoPicture screenPicture;
        /// <summary>For tests: every picture as it is sent, its time in the stream and the moment it shows (100 ns). On the thread of the pictures.</summary>
        internal Action<Surface, long, long> Drawn;
        /// <summary>For tests: where those pictures are.</summary>
        internal Gpu Gpu { get { return gpu; } }
        /// <summary>For tests: the sound as it is sent, frames of it and the number of the first one. On the thread of the sound.</summary>
        internal Action<float[], int, long> Mixed;
        /// <summary>For tests: every packet of the encoder, on its thread. As long as this takes, the encoder hangs.</summary>
        internal Action<Packet> Encoded;
        readonly Stopwatch time = new Stopwatch();
        readonly Thread pictures, sound;
        readonly object cameraGate = new object();
        readonly LiveZooms zooms;
        /// <summary>Null: the stream has none.</summary>
        readonly CameraCapture camera;
        /// <summary>When the stream began to wait for its pictures, 100 ns (RecordingClock.Now)</summary>
        readonly long cameraSince;
        /// <summary>When its last picture came; the same before the first one. With cameraGate.</summary>
        long cameraAt;
        CameraPreview cameraFeed;
        VideoPicture cameraPicture;
        Surface cameraUpload;
        /// <summary>Shown instead of screen and camera while the recording is paused (LivePause).</summary>
        readonly VideoPicture pausePicture;
        /// <summary>Shown instead of the screen while nothing of it may be seen.</summary>
        readonly VideoPicture awayPicture;
        readonly Scene pauseScene;
        byte[] cameraPixels;
        int cameraWidth, cameraHeight;
        bool cameraFresh;
        volatile bool stopping;
        /// <summary>There will be no more pictures, see Tend.</summary>
        volatile bool isStuck;

        public LiveOutputs Output { get { return output; } }
        /// <summary>The computer's sound and the microphone go here (their Listener).</summary>
        public SoundMixer Mixer { get { return mixer; } }
        /// <summary>Who stands in for the camera; the microphone goes to its Hear as well. Null: nobody.</summary>
        public LiveCharacter Character { get; private set; }
        /// <summary>
        /// Who that is. Until they are ready, which takes a moment the first time, only their card is seen: the recording uses the
        /// same graphics card and would stand still meanwhile.
        /// </summary>
        readonly Figure figure;
        /// <summary>The pictures get fewer bits than the user wanted, because the internet cannot carry them.</summary>
        public bool IsLowered { get { return quality.IsLowered; } }
        /// <summary>Pictures the graphics card could not take in time.</summary>
        public int Skipped { get; private set; }
        /// <summary>Chooses the look from moment to moment; the computer's sound and the microphone go to it as well. Null: the user's look stays.</summary>
        public LiveDirector Director { get; private set; }
        /// <summary>The last seconds once more</summary>
        public LiveReplay Replay { get; private set; }
        /// <summary>What the user allows by now: whoever takes something back does not want to have it shown again.</summary>
        int withdrawn;
        string[] never;
        bool readsTexts;
        /// <summary>Lets only through what the user has allowed; null: everything goes out.</summary>
        public StreamShield Shield { get; private set; }

        /// <param name="gpu">That of the screen recorder: the newest picture is read from its texture</param>
        /// <param name="latest">The newest picture of the screen (ScreenRecorder.Latest), called under gpu.Sync</param>
        /// <param name="clock">That of the recording, for the pointer; null: no pointer</param>
        /// <param name="look">The project a fresh recording gets, for its style; its duration does not count</param>
        /// <param name="targets">Everybody gets the same stream. Throws FormatException if an address cannot be read.</param>
        /// <param name="shield">Whatever the screen shows passes through it. It goes with this stream.</param>
        /// <param name="times">When the pictures came to the screen (ScreenRecorder.Times); null: nobody knows</param>
        public LiveSession(Gpu gpu, Func<Surface> latest, int screenWidth, int screenHeight, CameraCapture camera, Func<double, RecordingEvents> mouse, RecordingClock clock,
            Project look, LiveSettings settings, IList<LiveTarget> targets, StreamShield shield = null, PictureTimes times = null)
        {
            Shield = shield;
            this.gpu = gpu;
            this.latest = latest;
            this.times = times;
            this.mouse = mouse;
            if (settings.Directs && DirectorRules.CanDirect(look)) Director = new LiveDirector(look, settings.Voice, mouse != null, settings.Sounds);
            double least = Math.Max(shield != null ? shield.Delay : 0, Director != null ? LiveDirector.Behind : 0);
            delay = (long)(Maths.Sane(settings.Delay, least, LiveSettings.LongestDelay, least) * Second);
            zooms = new LiveZooms(look.ZoomSettings, delay / (double)Second);
            mixer.Sounds = settings.Sounds;
            mixer.Clock = clock;
            this.clock = clock;
            this.look = look;
            this.settings = settings;
            if (look.Character != null)
            {
                Character = new LiveCharacter(look.Screen.HasPointer);
                mixer.VoiceDelay = LiveCharacter.Late;
                figure = Cast.Of(look.Character, Character.Folder);
                figure.StartGettingReady();
            }
            try
            {
                audio = new AudioEncoder(2, settings.AudioBitRate, delegate(byte[] data, long first)
                {
                    LiveOutputs o = output;
                    if (o != null) o.AddAudio(data, first);
                });
                output = new LiveOutputs(targets, settings, audio.Configuration);
                Replay = new LiveReplay(gpu, settings.Width, settings.Height, settings.Fps);
                quality = new LiveQuality(settings.VideoBitRate);
                video = new VideoEncoder(gpu, new VideoSettings
                {
                    Codec = VideoCodec.H264, Width = settings.Width, Height = settings.Height, Fps = settings.Fps,
                    BitRate = settings.VideoBitRate, Constant = true, KeyframeInterval = 2 * settings.Fps
                }, delegate(Packet p)
                {
                    output.AddVideo(p);
                    Replay.Keep(p);
                    if (Encoded != null) Encoded(p);
                });
                HasTakenBack();
                renderer = new FrameRenderer(gpu);
                canvas = gpu.CreateCanvas(settings.Width, settings.Height);
                // One more than are needed, and one for each time a picture comes too early or too late
                int waiting = delay == 0 ? 1 : (int)(delay * settings.Fps / Second) + 4;
                double part = delay == 0 ? 1 : Math.Min(1, (settings.ZoomOnClick && mouse != null ? Math.Max(WidestWaiting, settings.Width) : settings.Width) / (double)screenWidth);
                waitingWidth = Math.Max(2, (int)(screenWidth * part) & ~1);
                waitingHeight = Math.Max(2, (int)(screenHeight * part) & ~1);
                screens = new PictureDelay(gpu, waiting);
                cameras = new PictureDelay(gpu, waiting);
                // Made at once: when the user pauses, what comes next may be something nobody should see.
                int pw = Math.Max(2, Math.Min(1920, screenWidth) & ~1), ph = Math.Max(2, (int)((long)pw * screenHeight / Math.Max(1, screenWidth)) & ~1);
                pausePicture = Card(LivePause.Paint(pw, ph), pw, ph);
                if (shield != null) awayPicture = Card(LivePause.Paint(pw, ph, true), pw, ph);
                Project still = Piece(look, 2, 0, null);
                still.CameraStyle.Visible = false;
                pauseScene = new Scene(still, new RecordingEvents(), settings.Width, settings.Height);
                if (camera != null && look.ShowsCameraFilm)
                {
                    this.camera = camera;
                    cameraAt = cameraSince = RecordingClock.Now;
                    cameraFeed = new CameraPreview(camera, 720, OnCamera);
                }
            }
            catch
            {
                Dispose();
                throw;
            }
            time.Start();
            pictures = new Thread(DrawPictures) { IsBackground = true, Name = "Live pictures", Priority = ThreadPriority.AboveNormal };
            pictures.SetApartmentState(ApartmentState.MTA);
            pictures.Start();
            sound = new Thread(MixSound) { IsBackground = true, Name = "Live sound", Priority = ThreadPriority.AboveNormal };
            sound.Start();
        }

        VideoPicture Card(byte[] pixels, int width, int height)
        {
            VideoPicture p = new VideoPicture(gpu, width, height, targets: true) { Time = 0 };
            using (Surface s = gpu.CreatePicture(pixels, width, height))
                lock (gpu.Sync) FrameRenderer.ToNv12(gpu, s, p.LumaTarget, p.ChromaTarget);
            return p;
        }

        /// <summary>The user wants to have the last seconds shown once more, slowly; or, while that goes on, to be live again. Any thread.</summary>
        /// <returns>False: there is nothing to show yet</returns>
        public bool PressReplay()
        {
            return (clock == null || !clock.IsPaused) && output.State != LiveState.Failed && Replay.Press(StreamTime);
        }

        public bool CanReplay { get { return (clock == null || !clock.IsPaused) && output.State != LiveState.Failed && Replay.CanBegin(StreamTime); } }

        bool HasTakenBack()
        {
            ShieldRules r = settings.Shield;
            if (r == null || r.Withdrawn == withdrawn && r.Never == never && r.ReadsTexts == readsTexts) return false;
            withdrawn = r.Withdrawn;
            never = r.Never;
            readsTexts = r.ReadsTexts;
            return true;
        }

        /// <summary>What the microphone gives, for the character. On a thread of the sound.</summary>
        public void Hear(float[] samples, int frames, int channels, long position)
        {
            if (Character == null) return;
            // Nor does the mouth tell that there is something to hear.
            if (settings.Sounds != null && settings.Sounds.IsMicrophoneOff) samples = new float[frames * channels];
            if (delay == 0) Character.Hear(samples, frames, channels, position);
            else voice.Add(samples, frames, channels, position, StreamTime);
        }

        /// <summary>On a thread of the camera: the newest picture is kept until the next one of the stream.</summary>
        void OnCamera(byte[] bgra, int width, int height)
        {
            lock (cameraGate)
            {
                cameraPixels = bgra;
                cameraWidth = width;
                cameraHeight = height;
                cameraFresh = true;
                cameraAt = RecordingClock.Now;
            }
        }

        /// <summary>The camera has had nothing for this moment for a while, or has failed: its last picture would stay there like a frozen face.</summary>
        /// <param name="shown">Its picture that belongs to the moment; null: there is none, or no delay</param>
        bool IsCameraGone(long moment, PictureDelay.Moment shown)
        {
            if (camera == null) return false;
            // Asked first: it fails after its last picture.
            bool hasFailed = camera.Failure != 0;
            long last;
            lock (cameraGate) last = cameraAt;
            // With a delay, what came before it failed is still to be sent.
            if (hasFailed && moment > last) return true;
            if (delay > 0) last = shown != null ? shown.Time : cameraSince;
            return moment - last > Recorder.RecordingSession.LostAfter;
        }

        /// <summary>
        /// Ends the stream as failed if no more pictures can be made: the sound alone would keep it going, and the viewers would look
        /// at the last picture for good. Does not wait for the end. To be called now and then, but not on the thread of the pictures.
        /// </summary>
        public void Tend()
        {
            if (isStuck) output.Abandon(Text.Get("Kadraj yayının görüntüsünü hazırlayamadı."));
        }

        long StreamTime { get { return RecordingClock.Time(time.ElapsedTicks); } }

        void DrawPictures()
        {
            long interval = Second / settings.Fps;
            long next = 0, lastScene = long.MinValue, lastKey = -Second;
            Scene scene = null;
            RecordingEvents events = null;
            double start = 0;
            bool wasAway = false, wasCameraGone = false;
            long refusedAt = 0, refusedFor = 0;
            try
            {
                while (!stopping)
                {
                    if (output.State == LiveState.Failed)
                    {
                        // Nobody would see it: the recording goes on, the graphics card rests.
                        if (Shield != null) Shield.EndReading();
                        Thread.Sleep(250);
                        continue;
                    }
                    long now = StreamTime;
                    if (now < next)
                    {
                        Thread.Sleep((int)Math.Max(1, (next - now) / 10000));
                        continue;
                    }
                    // A computer that is too slow sends fewer pictures, not later ones; nor several at once after a pause.
                    next += interval;
                    if (next <= now) next = now + interval;

                    // From here on "now" is the moment that is sent, and what the screen shows by now only waits.
                    long moment = RecordingClock.Now - delay;
                    PictureDelay.Moment shown = null, face = null;
                    if (delay > 0)
                    {
                        if (clock != null && clock.IsPaused) Interlocked.Exchange(ref gone, moment + delay);
                        TakePictures(moment + delay);
                        now -= delay;
                        if (now < 0) continue;
                        shown = screens.At(moment + interval / 2);
                        face = cameras.At(moment + interval / 2);
                        cameraPicture = face == null ? null : face.Picture;
                        if (shown == null) continue;
                        screenPicture = shown.Picture;
                    }
                    bool isRunning = true;
                    double seconds = clock != null ? Math.Max(0, clock.Position(moment, out isRunning) / (double)Second) : now / (double)Second;
                    bool paused = clock != null && (clock.IsPaused || delay > 0 && (!isRunning || moment <= Interlocked.Read(ref gone)));
                    bool away = !paused && Shield != null && !Shield.Cover(shown.Picture, shown.Time);
                    if (paused && Shield != null && shown.IsRead) Shield.Pass(shown.Time);
                    bool isCameraGone = IsCameraGone(moment, face);
                    if (away != wasAway || isCameraGone != wasCameraGone) scene = null;
                    wasAway = away;
                    wasCameraGone = isCameraGone;
                    if (!paused && (scene == null || now - lastScene >= Second / 10))
                    {
                        start = Math.Max(0, seconds - Memory);
                        events = Events(start);
                        // What is covered is nothing to look at more closely.
                        double begins = start, shows = seconds;
                        if (settings.ZoomOnClick) zooms.Follow(events, start, c => Shield != null && Shield.IsHidden(c.X, c.Y, moment + (long)((begins + c.T - shows) * Second)));
                        if (Director != null)
                        {
                            Director.IsOff = settings.IsDirectorOff;
                            Director.Follow(events, start, seconds);
                        }
                        if (away) events = new RecordingEvents();
                        if (Character != null && figure.IsReady) events.Motion = Character;
                        Project piece = Piece(look, seconds - start + 1, start, away ? null : zooms);
                        // The director goes on for the recording. But the place of a camera that shows nothing would be empty.
                        if (isCameraGone) piece.CameraStyle.Visible = false;
                        else if (Director != null) Director.AddTo(piece, start, piece.Duration);
                        scene = new Scene(piece, events, settings.Width, settings.Height);
                        lastScene = now;
                    }

                    EncoderFrame f = video.Rent(false);
                    if (f == null)
                    {
                        Skipped++;
                        // The encoder has not been done with any picture for so long that it does not wait for its driver any longer
                        // itself. One long gap counts little: the computer may have slept in between.
                        if (refusedAt != 0) refusedFor += Math.Min(now - refusedAt, 2 * Second);
                        refusedAt = now;
                        if (refusedFor > VideoEncoder.Patience * 10000L) isStuck = true;
                        continue;
                    }
                    refusedAt = refusedFor = 0;
                    if (HasTakenBack() || paused || away)
                    {
                        // With a delay the end of a pause is known before it is sent.
                        long over = paused && delay > 0 ? Interlocked.Read(ref gone) : long.MinValue;
                        Replay.Forget(now, over == long.MinValue ? now : now + over - moment);
                    }
                    Replay.Step(now);
                    if (paused)
                    {
                        renderer.Draw(pauseScene, pausePicture, null, 1, canvas);
                        voice.Give(now, delegate { });
                    }
                    else
                    {
                        if (delay == 0)
                        {
                            TakePictures(moment);
                            screenPicture = Waiting(screens, long.MaxValue);
                            cameraPicture = Waiting(cameras, long.MaxValue);
                        }
                        if (Character != null)
                        {
                            voice.Give(now, Character.Hear);
                            Character.Advance(now / (double)Second, events, start, seconds - start);
                        }
                        if (!Replay.Covers(now)) renderer.Draw(scene, away ? awayPicture : screenPicture, cameraPicture, Math.Min(seconds - start, scene.Project.Duration), canvas);
                        Replay.Draw(canvas, now);
                    }
                    lock (gpu.Sync) FrameRenderer.ToNv12(gpu, canvas, f.Luma, f.Chroma);
                    if (Drawn != null) Drawn(canvas, now, moment);
                    if (settings.Mirror != null) settings.Mirror.Take(gpu, canvas);
                    if (now - lastQuality >= Second / 4)
                    {
                        lastQuality = now;
                        long most, least;
                        double carried;
                        output.Waiting(now, out most, out least, out carried);
                        if (quality.Follow(now, most, least, carried)) video.ChangeBitRate(quality.Rate);
                    }
                    bool key = output.WantsKey && now - lastKey >= Second;
                    if (key) lastKey = now;
                    video.Encode(f, now, key);
                }
            }
            catch (Exception e)
            {
                CrashLog.Write(e);
                if (stopping) return;
                isStuck = true;
                try
                {
                    // As with any stream that has failed: otherwise the recording would hide all that nobody looks at from now on.
                    if (Shield != null) Shield.EndReading();
                }
                catch (Exception again)
                {
                    CrashLog.Write(again);
                }
            }
        }

        static VideoPicture Waiting(PictureDelay pictures, long time)
        {
            PictureDelay.Moment m = pictures.At(time);
            return m == null ? null : m.Picture;
        }

        /// <summary>Takes the newest pictures of screen and camera in, as the renderer needs them.</summary>
        /// <param name="time">Of this moment (RecordingClock)</param>
        void TakePictures(long time)
        {
            TakeScreen(time);
            byte[] pixels = null;
            int w = 0, h = 0;
            lock (cameraGate)
            {
                if (cameraFresh)
                {
                    pixels = cameraPixels;
                    w = cameraWidth;
                    h = cameraHeight;
                    cameraFresh = false;
                }
            }
            if (pixels == null) return;
            if (cameraUpload != null) cameraUpload.Dispose();
            cameraUpload = gpu.CreatePicture(pixels, w, h);
            cameras.Add(cameraUpload, w & ~1, h & ~1, Math.Max(time, RecordingClock.Now));
        }

        void TakeScreen(long time)
        {
            if (Shield != null) Shield.TakeIn();
            lock (gpu.Sync)
            {
                Surface newest = latest();
                if (newest == null) return;
                // It may have taken a while until the graphics card was free, and this picture came in the meantime. Taken for an
                // older one, it would be judged by what was to be hidden before it was there.
                time = Math.Max(time, RecordingClock.Now);
                PictureDelay.Moment taken = screens.Add(newest, waitingWidth, waitingHeight, time);
                if (Shield == null || !IsRecorded(time, times == null ? time : times.Newest)) return;
                taken.IsRead = true;
                Shield.Look(newest, taken.Picture, time, times);
            }
        }

        /// <summary>
        /// Whether the recording has this picture. What is there while the user pauses is never sent, and nobody reads it. But
        /// what came right before that stays the newest one until it goes on: a moment later there is still time to look at it.
        /// </summary>
        bool IsRecorded(long time, long since)
        {
            long paused = clock == null ? long.MaxValue : clock.PausedSince;
            return paused == long.MaxValue || since < paused && time - paused < 3 * Second / 2;
        }

        /// <summary>The project of a piece of the stream: the style of "look", and the zooms that reach into it.</summary>
        /// <param name="start">Second of the recording where the piece begins</param>
        public static Project Piece(Project look, double duration, double start, LiveZooms zooms)
        {
            Project p = Json.Copy(look);
            p.Duration = duration;
            p.Clips.Clear();
            p.Clips.Add(new Clip { SourceStart = 0, SourceEnd = duration });
            p.Zooms.Clear();
            if (zooms != null) zooms.AddTo(p, start);
            return p;
        }

        /// <summary>The mouse of the last seconds, in times from the beginning of that piece.</summary>
        RecordingEvents Events(double start)
        {
            return mouse == null ? new RecordingEvents() : Rebase(mouse(start), start);
        }

        /// <summary>Times from the beginning of a piece that begins at "start", instead of from the beginning of the recording.</summary>
        public static RecordingEvents Rebase(RecordingEvents e, double start)
        {
            for (int i = 0; i < e.Cursor.Count; i++)
            {
                CursorSample s = e.Cursor[i];
                s.T = Math.Max(0, s.T - start);
                e.Cursor[i] = s;
            }
            for (int i = 0; i < e.Clicks.Count; i++)
            {
                ClickEvent c = e.Clicks[i];
                c.T -= start;
                e.Clicks[i] = c;
            }
            for (int i = 0; i < e.Keys.Count; i++)
            {
                KeyPress k = Json.Copy(e.Keys[i]);
                k.T -= start;
                e.Keys[i] = k;
            }
            return e;
        }

        /// <summary>Sends what the mixer has, a little behind, so that the sound of both sources has arrived.</summary>
        void MixSound()
        {
            const long Latency = Second / 5;
            long sent = 0;
            float[] buffer = new float[0], computer = new float[0];
            try
            {
                while (!stopping)
                {
                    Thread.Sleep(10);
                    long due = (StreamTime - Latency - delay) * AudioEncoder.Rate / Second;
                    if (due <= sent)
                    {
                        // What comes before the first sound is due needs its place as well.
                        mixer.Tell(StreamTime * AudioEncoder.Rate / Second);
                        continue;
                    }
                    int frames = (int)Math.Min(due - sent, AudioEncoder.Rate);
                    if (buffer.Length < frames * 2)
                    {
                        buffer = new float[frames * 2];
                        computer = new float[frames * 2];
                    }
                    mixer.Read(sent, frames, buffer, StreamTime * AudioEncoder.Rate / Second, computer);
                    Replay.Mix(buffer, computer, frames, sent);
                    if (delay > 0 && clock != null)
                    {
                        // What was said right before a pause goes the way of its pictures.
                        long wall = RecordingClock.Now, began = StreamTime;
                        if (clock.IsPaused) Interlocked.Exchange(ref gone, wall);
                        if (sent * Second / AudioEncoder.Rate + wall - began <= Interlocked.Read(ref gone)) Array.Clear(buffer, 0, frames * 2);
                    }
                    if (Mixed != null) Mixed(buffer, frames, sent);
                    audio.Write(buffer, frames);
                    sent += frames;
                }
            }
            catch (Exception e)
            {
                CrashLog.Write(e);
            }
        }

        /// <summary>Ends the stream; the recording goes on to its own end.</summary>
        public void Finish()
        {
            if (stopping) return;
            stopping = true;
            if (pictures != null) pictures.Join(3000);
            if (sound != null) sound.Join(3000);
            if (pictures != null && Shield != null) LookAtLast();
            if (cameraFeed != null) { cameraFeed.Dispose(); cameraFeed = null; }
            try
            {
                if (video != null) video.Finish();
                if (audio != null) audio.Finish();
            }
            catch (Exception e)
            {
                CrashLog.Write(e);
            }
            if (output != null) output.Finish();
        }

        /// <summary>The last picture is never sent, but the recording has it: somebody has to look at it for that.</summary>
        void LookAtLast()
        {
            try
            {
                Shield.Settle();
                TakeScreen(RecordingClock.Now);
            }
            catch (Exception e)
            {
                CrashLog.Write(e);
            }
        }

        public void Dispose()
        {
            Finish();
            if (video != null) video.Dispose();
            if (Replay != null) Replay.Dispose();
            if (audio != null) audio.Dispose();
            if (output != null) output.Dispose();
            if (renderer != null) renderer.Dispose();
            if (settings.Mirror != null) settings.Mirror.Release();
            if (canvas != null) canvas.Dispose();
            if (screens != null) screens.Dispose();
            if (cameras != null) cameras.Dispose();
            if (cameraUpload != null) cameraUpload.Dispose();
            if (pausePicture != null) pausePicture.Dispose();
            if (awayPicture != null) awayPicture.Dispose();
            if (Shield != null) Shield.Dispose();
        }
    }

    /// <summary>
    /// The zooms of a stream, in seconds of the recording. A zoom begins with its click, or before it as in the editor if the
    /// stream is far enough behind to know the click by then; and what has been sent cannot change, so a zoom only becomes
    /// longer while it has not begun to go back.
    /// </summary>
    sealed class LiveZooms
    {
        /// <summary>After the last click of a zoom it stays so long; and it lasts at least so long.</summary>
        const double Hold = 1.8, Shortest = 2;
        /// <summary>In the editor a zoom begins so much before its click. And so old may a click be by the time it is looked at.</summary>
        const double LeadIn = 0.6, Slowness = 0.25;
        /// <summary>So much before its click a zoom begins, and so much of the future is known when a picture is drawn.</summary>
        readonly double lead, known;
        readonly List<Zoom> zooms = new List<Zoom>();
        readonly double transition, scale;
        double lastClick = -1;

        /// <param name="delay">So far the stream is behind (seconds)</param>
        public LiveZooms(ZoomSettings settings, double delay = 0)
        {
            known = Math.Max(0, delay - Slowness);
            lead = Math.Min(LeadIn, known);
            transition = Maths.Sane(settings.TransitionDuration, 0.05, 5, 0.8);
            scale = Maths.Sane(settings.DefaultScale, 1.1, 5, 2);
        }

        public int Count { get { return zooms.Count; } }

        /// <summary>Takes the new clicks of a piece that begins at "start" (its times are from there) into the zooms.</summary>
        /// <param name="ignores">Clicks that do not count; may be null</param>
        public void Follow(RecordingEvents piece, double start, Predicate<ClickEvent> ignores = null)
        {
            foreach (ClickEvent c in piece.Clicks)
            {
                double t = c.T + start;
                if (t <= lastClick) continue;
                lastClick = t;
                // Clicks beside the recorded area have nothing to zoom to.
                if (c.Button != 0 || c.X < 0 || c.X > 1 || c.Y < 0 || c.Y > 1 || ignores != null && ignores(c)) continue;
                Zoom last = zooms.Count > 0 ? zooms[zooms.Count - 1] : null;
                if (last != null && t - known <= last.End - transition) last.End = Math.Max(last.End, t + Hold);
                else zooms.Add(new Zoom { Start = t - lead, End = t - lead + Math.Max(Shortest, Hold + lead), Scale = scale, IsAuto = true });
            }
            zooms.RemoveAll(delegate(Zoom z) { return z.End < start - 1; });
        }

        /// <summary>Puts them into the project of a piece that begins at "start".</summary>
        public void AddTo(Project p, double start)
        {
            foreach (Zoom z in zooms) p.Zooms.Add(new Zoom { Start = z.Start - start, End = z.End - start, Scale = z.Scale, IsAuto = true });
        }
    }

    /// <summary>
    /// Mixes the computer's sound and the microphone for a stream. Each source writes where its sound belongs in the time
    /// of the stream, as it arrives, one piece after the other; a source that comes back after a pause starts again where
    /// the stream is. What is read is cleared, so that a silent source stays silent.
    /// </summary>
    sealed class SoundMixer
    {
        const int Frames = AudioEncoder.Rate * 4;
        /// <summary>
        /// A sound card counts time by a clock of its own, a little faster or slower than the computer's: a tenth of a second
        /// in a quarter of an hour is possible. A source further off than Near gives a piece one sample less or one more, at
        /// most one in Spacing, spread over the whole piece: nobody hears that, unlike a jump of a tenth of a second or a
        /// sample that is left out at once, which clicks.
        /// </summary>
        const int Near = AudioEncoder.Rate / 100, Spacing = AudioEncoder.Rate / 100;
        /// <summary>The voice, and everything that the computer plays</summary>
        readonly float[] ring = new float[Frames * 2], others = new float[Frames * 2];
        readonly object gate = new object();
        readonly Source computer = new Source(), microphone = new Source();
        /// <summary>By what they are called with, see Program and Other.</summary>
        readonly Dictionary<object, Source> programs = new Dictionary<object, Source>();
        long read;
        /// <summary>Where the stream is, in samples; given with every Read.</summary>
        long streamNow;
        /// <summary>When that was, in samples of the computer's clock: whoever mixes may be late as well.</summary>
        long told = long.MaxValue;

        sealed class Source
        {
            /// <summary>Where its next sample goes, in samples of the stream; -1: not known yet.</summary>
            public long At = -1;
            /// <summary>How far it is ahead of the stream, in samples, over about a second.</summary>
            public double Ahead;
            /// <summary>Samples since a piece was last made longer or shorter, up to Spacing: no more is saved up.</summary>
            public int Since;
            /// <summary>So much later than it came it is heard, in samples.</summary>
            public int Delay;
            /// <summary>How loud it is right now; -1: it has not been heard yet.</summary>
            public float Loud = -1;
            /// <summary>Up to here it has written: it is never heard twice at once.</summary>
            public long Filled;
            /// <summary>So long after it was over a piece of it comes if nothing holds it up, in samples; and when the last one came.</summary>
            public long Late, Came;
        }

        /// <summary>What is switched on or off takes so many samples for it: a step would click.</summary>
        const int Turning = AudioEncoder.Rate / 100;

        /// <summary>What comes so much later than usual was held up: the computer had no time for it.</summary>
        const int Held = AudioEncoder.Rate / 20;

        /// <summary>Who is heard; null: everybody. Before the first sound.</summary>
        public LiveSounds Sounds;

        /// <summary>That of the recording, by which the sound says when it was heard; null: nobody knows. Before the first sound.</summary>
        public RecordingClock Clock;
        /// <summary>For tests, in which time passes as they like</summary>
        internal Func<long> Now = () => RecordingClock.Now;

        /// <summary>The voice waits so long for somebody whose mouth can only move after it was heard (seconds). Before the first sound.</summary>
        public double VoiceDelay { set { lock (gate) microphone.Delay = (int)(value * AudioEncoder.Rate); } }

        /// <summary>All that the computer plays: heard as long as no program is left out.</summary>
        public void Computer(float[] samples, int frames, int channels, long position)
        {
            Add(samples, frames, channels, position, computer, Sounds == null || !Sounds.IsApart);
        }

        /// <summary>What it plays on another output (OtherOutputs): heard together with Computer.</summary>
        /// <param name="who">Always the same one for the same source</param>
        public void Other(object who, float[] samples, int frames, int channels, long position)
        {
            Add(samples, frames, channels, position, Of(who), Sounds == null || !Sounds.IsApart);
        }

        Source Of(object who)
        {
            Source s;
            lock (gate) if (!programs.TryGetValue(who, out s)) programs[who] = s = new Source();
            return s;
        }

        /// <summary>One program by itself: heard in place of all of them, if it may be.</summary>
        /// <param name="who">Always the same one for the same source</param>
        /// <param name="key">See LiveSounds.Hears</param>
        public void Program(object who, string key, float[] samples, int frames, long position)
        {
            Add(samples, frames, 2, position, Of(who), Sounds != null && Sounds.IsApart && Sounds.Hears(key));
        }

        public void Microphone(float[] samples, int frames, int channels, long position)
        {
            Add(samples, frames, channels, position, microphone, Sounds == null || !Sounds.IsMicrophoneOff);
        }

        /// <summary>How far the computer's sound and the microphone are ahead of the stream, in milliseconds.</summary>
        public double ComputerAhead { get { lock (gate) return computer.Ahead * 1000 / AudioEncoder.Rate; } }
        public double MicrophoneAhead { get { lock (gate) return microphone.Ahead * 1000 / AudioEncoder.Rate; } }

        /// <summary>100 ns in samples</summary>
        static long Samples(long time) { return time * 3 / 625; }

        /// <param name="position">When it began to sound, by Clock; 0 or less: nobody knows</param>
        void Add(float[] samples, int frames, int channels, long position, Source s, bool isHeard)
        {
            float loud = isHeard ? 1 : 0;
            float[] ring = s == microphone ? this.ring : others;
            lock (gate)
            {
                if (s.Loud < 0) s.Loud = loud;
                if (s.Loud == 0 && loud == 0)
                {
                    // Nothing of it goes out. Where it belongs is found out again when it is heard.
                    s.At = -1;
                    return;
                }
                long now = streamNow, held = 0;
                if (Clock != null)
                {
                    // The stream goes on while nobody mixes.
                    long time = Now(), wall = Samples(time);
                    if (wall - told > Held) now += wall - told;
                    if (position > 0)
                    {
                        // After a moment without time for it, everything that waited comes at once: each piece belongs where
                        // it sounded. What is late again and again, at its usual pace, was not held up: such is its device.
                        long late = Samples(Clock.Position(time) - position) - frames;
                        s.Late = Math.Min(late, s.Late + (wall - s.Came < frames ? 0 : frames));
                        s.Came = wall;
                        if (late - s.Late > Held) held = late - s.Late;
                    }
                }
                // A piece arrives when it is over; it began this much before.
                long due = now - held - frames + s.Delay, ahead = s.At - due;
                if (s.At < 0 || Math.Abs(ahead) > AudioEncoder.Rate / 10)
                {
                    s.At = due;
                    s.Ahead = 0;
                }
                else s.Ahead += (ahead - s.Ahead) * Math.Min(1, frames / (double)AudioEncoder.Rate);
                s.Since = Math.Min(s.Since + frames, Spacing);
                int more = 0;
                if (Math.Abs(s.Ahead) > Near && s.Since >= Spacing && frames >= 64)
                {
                    int can = Math.Max(1, frames / Spacing), need = (int)Math.Ceiling(Math.Abs(s.Ahead) - Near);
                    more = Math.Min(can, need) * (s.Ahead > 0 ? -1 : 1);
                    s.Ahead += more;
                    s.Since = 0;
                }
                // With "more", the piece is played a little faster or slower: its first and last sample stay where they are, so
                // that it joins the next one without a step.
                int count = frames + more;
                double pace = more == 0 ? 1 : (frames - 1) / (double)(count - 1);
                for (int j = 0; j < count; j++, s.At++)
                {
                    // Too late: that part was sent already. Or it is there already.
                    if (s.At < read || s.At < s.Filled || s.At >= read + Frames) continue;
                    float left, right;
                    if (more == 0)
                    {
                        left = samples[j * channels];
                        right = channels > 1 ? samples[j * channels + 1] : left;
                    }
                    else
                    {
                        double p = j * pace;
                        int i = Math.Min((int)p, frames - 1), next = Math.Min(i + 1, frames - 1);
                        float f = (float)(p - i);
                        left = samples[i * channels] + (samples[next * channels] - samples[i * channels]) * f;
                        right = channels > 1 ? samples[i * channels + 1] + (samples[next * channels + 1] - samples[i * channels + 1]) * f : left;
                    }
                    if (s.Loud != loud) s.Loud = loud > s.Loud ? Math.Min(loud, s.Loud + 1f / Turning) : Math.Max(loud, s.Loud - 1f / Turning);
                    left *= s.Loud;
                    right *= s.Loud;
                    int slot = (int)(s.At % Frames) * 2;
                    ring[slot] += left;
                    ring[slot + 1] += right;
                    s.Filled = s.At + 1;
                }
            }
        }

        /// <summary>Where the stream is, while nothing is read yet.</summary>
        public void Tell(long streamSample)
        {
            lock (gate)
            {
                streamNow = streamSample;
                told = Samples(Now());
            }
        }

        /// <summary>Takes frames from "from" on, interleaved stereo, and clears them.</summary>
        /// <param name="computer">Gets what the computer plays, and target only the voice; null: target gets both</param>
        public void Read(long from, int frames, float[] target, long streamSample, float[] computer = null)
        {
            lock (gate)
            {
                streamNow = streamSample;
                told = Samples(Now());
                for (int i = 0; i < frames; i++)
                {
                    int slot = (int)((from + i) % Frames) * 2;
                    float l = ring[slot], r = ring[slot + 1];
                    if (computer != null)
                    {
                        computer[2 * i] = others[slot];
                        computer[2 * i + 1] = others[slot + 1];
                    }
                    else
                    {
                        l += others[slot];
                        r += others[slot + 1];
                    }
                    others[slot] = others[slot + 1] = 0;
                    // Two loud sources must not wrap around.
                    target[2 * i] = l > 1 ? 1 : l < -1 ? -1 : l;
                    target[2 * i + 1] = r > 1 ? 1 : r < -1 ? -1 : r;
                    ring[slot] = ring[slot + 1] = 0;
                }
                read = from + frames;
            }
        }
    }
}
