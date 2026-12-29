using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using Kadraj.Capture;
using Kadraj.Interop;
using Kadraj.Library;
using Kadraj.Media;
using Kadraj.Models;
using Kadraj.Recorder;
using Kadraj.Rendering;

namespace Kadraj.App
{
    /// <summary>
    /// --session-test: whole recordings of a window of its own, from the options to the project in the library. The
    /// camera is a video file, the microphone hears the test tones. Also what happens when things go wrong: a camera that
    /// is unplugged, a window that is closed, a program that crashes.
    /// </summary>
    sealed class SessionTest
    {
        /// <summary>The processor alone cannot draw, decode and encode as much as a graphics card can.</summary>
        static bool weak;
        static int CameraWidth { get { return weak ? 640 : 1280; } }
        static int CameraHeight { get { return weak ? 360 : 720; } }
        static int CameraFps { get { return weak ? 30 : 60; } }
        readonly string folder;
        readonly ProjectStore store;
        int problems;

        SessionTest(string folder)
        {
            this.folder = folder;
            store = new ProjectStore(Path.Combine(folder, "Kadraj"));
        }

        void Check(bool fine, string what)
        {
            if (!fine) problems++;
            Console.WriteLine((fine ? "  tamam  " : "  HATA   ") + what);
        }

        public static int Run(string folder)
        {
            Directory.CreateDirectory(folder);
            SessionTest t = new SessionTest(folder);
            string camera = Path.Combine(folder, "kamera.mp4"), shortCamera = Path.Combine(folder, "kisa-kamera.mp4");
            using (Gpu gpu = new Gpu())
            {
                weak = gpu.IsSoftware;
                Console.WriteLine(gpu.Name + (weak ? " (yazılım)" : ""));
                MediaTest.WriteNumbered(gpu, camera, CameraWidth, CameraHeight, CameraFps, 15 * CameraFps);
                MediaTest.WriteNumbered(gpu, shortCamera, CameraWidth, CameraHeight, CameraFps, 5 * CameraFps / 2);
            }
            t.Whole(camera);
            t.Unplugged(shortCamera);
            t.Closed();
            t.Discarded();
            t.Crashed("");
            t.Game(camera);
            t.Kept(camera);
            t.Alone(camera, true);
            t.AloneUnplugged(shortCamera);
            t.Crashed("alone");
            Console.WriteLine(t.problems == 0 ? "TÜMÜ GEÇTİ" : t.problems + " SORUN");
            return t.problems == 0 ? 0 : 1;
        }

        /// <summary>
        /// --camera-test: only the recordings of the camera alone, and without a microphone. Nothing of it can be seen or
        /// heard, so it may run on a computer that somebody is working with.
        /// </summary>
        public static int RunAlone(string folder)
        {
            Directory.CreateDirectory(folder);
            SessionTest t = new SessionTest(folder);
            string camera = Path.Combine(folder, "kamera.mp4"), shortCamera = Path.Combine(folder, "kisa-kamera.mp4");
            using (Gpu gpu = new Gpu())
            {
                weak = gpu.IsSoftware;
                Console.WriteLine(gpu.Name + (weak ? " (yazılım)" : ""));
                MediaTest.WriteNumbered(gpu, camera, CameraWidth, CameraHeight, CameraFps, 15 * CameraFps);
                MediaTest.WriteNumbered(gpu, shortCamera, CameraWidth, CameraHeight, CameraFps, 5 * CameraFps / 2);
            }
            t.Alone(camera, false);
            t.AloneUnplugged(shortCamera);
            t.SlowDisk(camera);
            t.Crashed("alone-quiet");
            Console.WriteLine(t.problems == 0 ? "TÜMÜ GEÇTİ" : t.problems + " SORUN");
            return t.problems == 0 ? 0 : 1;
        }

        RecordingSession Open(TestWindow window, string camera, bool sound)
        {
            RecordingOptions o = new RecordingOptions { Source = CaptureSource.Window(window.Window), SystemAudio = sound };
            if (camera != null) o.MicrophoneId = SoundCapture.LoopbackId;
            Guid id = Guid.NewGuid();
            capture = camera != null ? new CameraCapture("file:" + camera, CameraFps) : null;
            RecordingSession s = new RecordingSession(id, o, store.MakeFolder(id), capture);
            s.WaitForDevices(3000);
            return s;
        }

        /// <summary>The "camera" of the recording that Open has made last. It belongs to that.</summary>
        CameraCapture capture;

        /// <summary>A recording without a screen: the film of the "camera" is the video.</summary>
        RecordingSession OpenAlone(string camera, bool sound)
        {
            RecordingOptions o = new RecordingOptions { CameraOnly = true, CameraName = "Deneme kamerası", SystemAudio = false };
            if (sound) o.MicrophoneId = SoundCapture.LoopbackId;
            Guid id = Guid.NewGuid();
            RecordingSession s = new RecordingSession(id, o, store.MakeFolder(id), new CameraCapture("file:" + camera, CameraFps));
            s.WaitForDevices(3000);
            return s;
        }

        static void Wait(RecordingSession s, double until)
        {
            while (s.Clock.Length < until * RecordingClock.Second)
            {
                s.Poll();
                Thread.Sleep(50);
            }
        }

        Project Save(RecordingSession s)
        {
            Stopwatch clock = Stopwatch.StartNew();
            // As RecordingCoordinator.Stop does it
            s.Clock.Stop(RecordingClock.Now);
            length = s.Clock.Length / (double)RecordingClock.Second;
            RecordingResult r = s.Finish();
            Exception problem = r.Project == null ? null : store.Save(r.Project);
            s.Close(r.Project != null && problem == null);
            Console.WriteLine("  bitti: " + clock.ElapsedMilliseconds + " ms" + (r.Reason != null ? ", " + r.Reason : ""));
            Check(r.Project != null && problem == null, "proje kaydedildi " + problem);
            last = r;
            return r.Project;
        }

        RecordingResult last;
        /// <summary>How long the last recording had been running when it was ended; a busy machine takes its time.</summary>
        double length;

        /// <summary>Something to hear for the loopback "microphone": very quiet and high, so that nobody is disturbed.</summary>
        public static SoundOutput Tone()
        {
            long played = 0;
            return new SoundOutput(delegate(float[] samples, int frames)
            {
                for (int i = 0; i < frames; i++, played++) samples[i * 2] = samples[i * 2 + 1] = (float)(0.01 * Math.Sin(2 * Math.PI * 16000 * played / 48000));
            });
        }

        // ------------------------------------------------------------------ A normal recording

        void Whole(string cameraFile)
        {
            Console.WriteLine("Ekran, kamera, mikrofon ve sistem sesi, ortada duraklatma");
            TestWindow window = TestWindow.Open(0);
            SoundOutput output = Tone();
            bool audible = output.WaitUntilOpen(2000);
            RecordingSession s = Open(window, cameraFile, true);
            long paused, resumed;
            s.Begin();
            Wait(s, 2);
            paused = RecordingClock.Now;
            s.Clock.Pause(paused);
            Thread.Sleep(1200);
            resumed = RecordingClock.Now;
            s.Clock.Resume(resumed);
            Wait(s, 4);
            RecordingStatus status = s.Poll();
            Check(status.Camera == DeviceState.On, "kamera çalışıyor");
            if (audible) Check(status.Microphone == DeviceState.On, "mikrofon çalışıyor");
            Check(status.Warning == null || !audible, "uyarı yok " + status.Warning);
            Check(RecordingFolder.IsInUse(s.Folder), "klasör kullanımda görünüyor");
            bool undecided;
            Check(RecordingRecovery.Find(store.Folders(), out undecided).Count == 0 && undecided, "süren kayıt kurtarılacaklar arasında değil");
            Check(File.Exists(Path.Combine(s.Folder, RecordingMarker.FileName)), "recording.json var");
            Project p = Save(s);
            output.Dispose();
            window.End();
            if (p == null) return;
            Check(Math.Abs(p.Duration - length) < 0.2, "süre " + p.Duration.ToString("0.000") + " / " + length.ToString("0.000"));
            Check(p.Name.StartsWith(Text.IsTurkish ? "Kayıt " : "Recording "), "ad: " + p.Name);
            Check(p.HasCameraVideo && p.Camera.PixelWidth == CameraWidth && p.Camera.PixelHeight == CameraHeight && (p.HasMicAudio || !audible), "kamera ve ses projede");
            string[] expected = { "camera.mov", "events.json", "project.json", "screen.mov", "thumbnail.jpg" };
            List<string> names = new List<string>();
            foreach (string f in Directory.GetFiles(s.Folder)) names.Add(Path.GetFileName(f).ToLowerInvariant());
            names.Sort(StringComparer.Ordinal);
            Check(string.Join(" ", names) == string.Join(" ", expected), "dosyalar: " + string.Join(" ", names));
            CameraTimes(Path.Combine(s.Folder, "camera.mov"), p.Duration, s.Clock.Position(paused) / 1e7, (resumed - paused) / 1e7);
            ProjectStore again = new ProjectStore(store.Root);
            Check(again.Projects.Count == 1 && Json.Same(again.Projects[0].Screen, p.Screen) && again.Projects[0].Id == p.Id, "kütüphane yeniden okundu");
            Check(again.EventsOf(p).CaptureWidth == 640, "events.json okundu");
        }

        /// <summary>The numbers in the pictures of the camera say when they were "taken", also during the pause.</summary>
        void CameraTimes(string path, double duration, double pausedAt, double pause)
        {
            using (Gpu gpu = new Gpu())
            using (VideoReader reader = new VideoReader(gpu, path))
            using (Resampler resampler = new Resampler(gpu))
            using (Surface canvas = gpu.CreateCanvas(CameraWidth, CameraHeight))
            {
                Check(Math.Abs(reader.Duration - duration) < 0.05, "kamera süresi " + reader.Duration.ToString("0.000"));
                List<double> before = new List<double>(), after = new List<double>();
                double shown = -1;
                int count = 0;
                for (double t = 0; t < duration; t += 0.004)
                {
                    VideoPicture picture = reader.At(t);
                    if (picture == null || picture.Time == shown) continue;
                    shown = picture.Time;
                    count++;
                    resampler.Draw(picture, canvas);
                    double taken = MediaTest.NumberIn(gpu.ReadPixels(canvas), CameraWidth, CameraHeight) / (double)CameraFps;
                    if (shown == 0) continue;
                    (shown < pausedAt ? before : after).Add(taken - shown);
                }
                before.Sort();
                after.Sort();
                if (before.Count < 20 || after.Count < 20)
                {
                    Check(false, "yalnızca " + count + " kamera karesi");
                    return;
                }
                double spreadBefore = before[before.Count - 2] - before[1], spreadAfter = after[after.Count - 2] - after[1];
                double gap = after[after.Count / 2] - before[before.Count / 2];
                Check(count > duration * CameraFps * (weak ? 0.5 : 0.8), count + " kamera karesi");
                double allowed = weak ? 0.2 : 0.05;
                Check(spreadBefore < allowed && spreadAfter < allowed, "kamera kareleri eşit akıyor, sapma " + (spreadBefore * 1000).ToString("0") + " / " + (spreadAfter * 1000).ToString("0") + " ms");
                Check(Math.Abs(gap - pause) < (weak ? 0.1 : 0.04), "duraklatma kamerada da atlandı: " + gap.ToString("0.000") + " / " + pause.ToString("0.000") + " sn");
            }
        }

        // ------------------------------------------------------------------ A game

        void Game(string cameraFile)
        {
            Console.WriteLine("Oyun kaydı: imleç izlenmiyor, kamera kaydediliyor");
            TestWindow window = TestWindow.Open(0);
            RecordingOptions o = new RecordingOptions { Source = CaptureSource.Window(window.Window), SystemAudio = false, Shortcuts = true, Game = true, Character = new CharacterStyle { Look = 2 } };
            Guid id = Guid.NewGuid();
            RecordingSession s = new RecordingSession(id, o, store.MakeFolder(id), new CameraCapture("file:" + cameraFile, CameraFps));
            s.WaitForDevices(3000);
            s.Begin();
            Wait(s, 2);
            RecordingMarker marker = RecordingMarker.Load(s.Folder);
            Check(marker != null && marker.Game && marker.PointWidth == 640 && marker.Camera && marker.Character != null && marker.Character.Look == 2, "recording.json oyun olduğunu, boyutu ve karakteri yazıyor");
            Check(s.Poll().Camera == DeviceState.On, "kamera çalışıyor");
            Project p = Save(s);
            window.End();
            if (p == null) return;
            Check(p.Screen.Game && !p.Screen.HasPointer && !p.Screen.IsCamera && p.Screen.Kind == "window", "proje bir oyun kaydı");
            Check(p.HasCameraFilm && p.CameraStyle.Visible, "kamera kaydedildi");
            Check(p.Character != null && p.Character.Look == 2 && !p.ShowsCameraFilm, "görünen karakter");
            Check(p.Style.Padding == 0 && p.Style.Background.Kind == BackgroundKind.None && p.Zooms.Count == 0, "yalın görünüm, zoom yok");
            RecordingEvents events = new ProjectStore(store.Root).EventsOf(p);
            Check(events.Cursor.Count == 0 && events.Clicks.Count == 0 && events.Keys.Count == 0 && events.CaptureWidth == 640, "imleç ve tuşlar izlenmedi; events.json yalnızca boyutu taşıyor");
            Project read = new ProjectStore(store.Root).Projects.Find(delegate(Project other) { return other.Id == p.Id; });
            Check(read != null && read.Screen.Game, "kütüphaneden okununca da oyun kaydı");
        }

        /// <summary>Only the last seconds wait in memory: two clips of them while the recording goes on.</summary>
        void Kept(string cameraFile)
        {
            const int length = 3;
            Console.WriteLine("Yalnızca son " + length + " saniye, iki klip");
            TestWindow window = TestWindow.Open(0);
            SoundOutput output = Tone();
            bool audible = output.WaitUntilOpen(2000);
            RecordingOptions o = new RecordingOptions { Source = CaptureSource.Window(window.Window), SystemAudio = true, Game = true, Replay = length, MicrophoneId = SoundCapture.LoopbackId, Character = new CharacterStyle { Look = 1, HasCard = false } };
            RecordingSession s = new RecordingSession(Guid.NewGuid(), o, null, new CameraCapture("file:" + cameraFile, CameraFps));
            s.WaitForDevices(3000);
            List<string> before = store.Folders();
            string told = null;
            Guid early = Guid.NewGuid();
            string earlyFolder = store.MakeFolder(early);
            try
            {
                s.SaveLast(early, earlyFolder, s.Clock.Position(RecordingClock.Now), Timestamp.Now);
            }
            catch (UserException e)
            {
                told = e.Message;
            }
            Check(told != null && !Directory.Exists(earlyFolder), "başlamadan klip yok, klasör de kalmadı: " + told);
            s.Begin();
            Wait(s, 4.5);
            Check(store.Folders().Count == before.Count, "kendiliğinden diske bir şey yazılmadı");
            RecordingStatus status = s.Poll();
            Check(status.Kept > length - 0.2 && status.Kept <= length && (status.Warning == null || !audible), "saklanan " + status.Kept.ToString("0.0") + " sn, uyarı yok " + status.Warning);
            string[] folders = new string[2];
            double[] ends = new double[2];
            RecordingClip first = Clip(s, out folders[0], out ends[0]);
            Wait(s, 6.5);
            RecordingClip second = Clip(s, out folders[1], out ends[1]);
            status = s.Poll();
            Check(status.Camera == DeviceState.On && status.Kept > length - 0.2 && !s.HasFailed, "saklama sürüyor");
            Stopwatch clock = Stopwatch.StartNew();
            s.Discard();
            Console.WriteLine("  bitti: " + clock.ElapsedMilliseconds + " ms");
            output.Dispose();
            window.End();
            if (first == null || second == null) return;

            bool undecided;
            Check(RecordingRecovery.Find(store.Folders(), out undecided).Count == 0 && undecided, "kaydedilirken yarım kalmış sayılmıyor");
            Exception problem = store.Save(first.Project);
            first.Close(problem == null);
            // The other one could not be saved: it has to be found again, as after a crash.
            second.Close(false);
            List<UnfinishedRecording> found = RecordingRecovery.Find(store.Folders(), out undecided);
            Check(problem == null && found.Count == 1 && found[0].Folder == folders[1], "kaydedilemeyen klip kurtarılacaklar arasında");
            Project saved = second.Project, recovered = found.Count == 1 ? RecordingRecovery.Recover(found[0], store.Root) : saved;
            Check(Math.Abs(recovered.Duration - saved.Duration) < 0.1 && recovered.Screen.Game && recovered.HasCameraFilm && recovered.IsCutOut && recovered.Character.Look == 1, "karakteriyle kurtarıldı, süre " + recovered.Duration.ToString("0.000") + " / " + saved.Duration.ToString("0.000"));

            double[] taken = new double[2];
            for (int i = 0; i < 2; i++)
            {
                Project p = i == 0 ? first.Project : saved;
                string name = (i + 1) + ". klip: ";
                double most = ReplayTest.LongestClip(Path.Combine(folders[i], RecordingFolder.ScreenFile), length + 1.06);
                Check(p.Duration >= length && p.Duration < most, name + p.Duration.ToString("0.000") + " sn, en çok " + most.ToString("0.00"));
                Check(p.Name.StartsWith(Text.IsTurkish ? "Klip " : "Clip ") && p.Screen.Game && p.Screen.Kind == "window" && p.Style.Padding == 0 && p.Zooms.Count == 0, name + p.Name);
                Check(p.HasCameraFilm && p.IsCutOut && p.Character.Look == 1 && (p.HasMicAudio && p.Screen.HasSystemAudio || !audible), name + "kamera, ses ve karakter projede");
                List<string> names = new List<string>();
                foreach (string f in Directory.GetFiles(folders[i])) names.Add(Path.GetFileName(f).ToLowerInvariant());
                names.Sort(StringComparer.Ordinal);
                Check(string.Join(" ", names) == "camera.mov events.json project.json screen.mov thumbnail.jpg", name + string.Join(" ", names));
                taken[i] = Films(folders[i], p.Duration, name);
            }
            // Usually two seconds; but each of them begins with a whole second, and a busy machine asks for them a little later.
            double later = ends[1] - saved.Duration - (ends[0] - first.Project.Duration);
            Check(taken[1] - taken[0] > later - 0.5 && taken[1] - taken[0] < later + 2.5, "ikinci klip sonraki saniyelerden: " + (taken[1] - taken[0]).ToString("0.00") + " / " + later.ToString("0.00") + " sn sonra başlıyor");
            Project read = new ProjectStore(store.Root).Projects.Find(delegate(Project other) { return other.Id == first.Project.Id; });
            Check(read != null && read.Name == first.Project.Name && new ProjectStore(store.Root).EventsOf(read).CaptureWidth == 640, "klip kütüphaneden okundu");
        }

        /// <param name="end">The moment until which it was wanted, in seconds of the recording</param>
        RecordingClip Clip(RecordingSession s, out string path, out double end)
        {
            Guid id = Guid.NewGuid();
            path = store.MakeFolder(id);
            Stopwatch clock = Stopwatch.StartNew();
            s.Hold();
            long until = s.Clock.Position(RecordingClock.Now);
            end = until / (double)RecordingClock.Second;
            try
            {
                RecordingClip c = s.SaveLast(id, path, until, Timestamp.Now);
                Console.WriteLine("  klip: " + clock.ElapsedMilliseconds + " ms");
                return c;
            }
            catch (UserException e)
            {
                Check(false, "klip: " + e.Message);
                return null;
            }
            finally
            {
                s.LetGo();
            }
        }

        /// <summary>Both films of a clip are as long as it is. Returns when the first picture of the camera was "taken".</summary>
        double Films(string path, double duration, string name)
        {
            using (Gpu gpu = new Gpu())
            using (VideoReader screen = new VideoReader(gpu, Path.Combine(path, "screen.mov")))
            using (VideoReader face = new VideoReader(gpu, Path.Combine(path, "camera.mov")))
            using (Resampler resampler = new Resampler(gpu))
            using (Surface canvas = gpu.CreateCanvas(CameraWidth, CameraHeight))
            {
                double allowed = weak ? 0.2 : 0.1;
                Check(Math.Abs(screen.Duration - duration) < allowed && Math.Abs(face.Duration - duration) < allowed,
                    name + "filmler " + screen.Duration.ToString("0.000") + " ve " + face.Duration.ToString("0.000") + " sn");
                resampler.Draw(face.At(0), canvas);
                return MediaTest.NumberIn(gpu.ReadPixels(canvas), CameraWidth, CameraHeight) / (double)CameraFps;
            }
        }

        // ------------------------------------------------------------------ The camera alone

        void Alone(string cameraFile, bool sound)
        {
            Console.WriteLine("Yalnızca kamera" + (sound ? " ve mikrofon" : "") + ", ortada duraklatma");
            SoundOutput output = sound ? Tone() : null;
            bool audible = output != null && output.WaitUntilOpen(2000);
            RecordingSession s = OpenAlone(cameraFile, sound);
            s.Begin();
            Wait(s, 2);
            long paused = RecordingClock.Now;
            s.Clock.Pause(paused);
            Thread.Sleep(1200);
            long resumed = RecordingClock.Now;
            s.Clock.Resume(resumed);
            Wait(s, 4);
            RecordingStatus status = s.Poll();
            Check(status.Camera == DeviceState.On && (status.Warning == null || !audible && sound), "kamera çalışıyor, uyarı yok " + status.Warning);
            if (audible) Check(status.Microphone == DeviceState.On, "mikrofon çalışıyor");
            Check(RecordingFolder.IsInUse(s.Folder) && File.Exists(Path.Combine(s.Folder, RecordingMarker.FileName)), "klasör kullanımda görünüyor, recording.json var");
            Project p = Save(s);
            if (output != null) output.Dispose();
            if (p == null) return;
            Check(p.Screen.IsCamera && p.Screen.Title == "Deneme kamerası" && p.Screen.PixelWidth == CameraWidth && p.Screen.PixelHeight == CameraHeight && p.Screen.Scale == 1 && !p.Screen.HasSystemAudio,
                "video kameranın filmi: " + p.Screen.Kind + " " + p.Screen.PixelWidth + "x" + p.Screen.PixelHeight);
            Check(!p.HasCameraVideo && !p.CameraStyle.Visible && p.HasMicAudio == audible && !last.CameraMissing && !last.CameraCut, "ikinci bir kamera görüntüsü yok" + (audible ? ", ses kendi dosyasında" : ""));
            Check(Math.Abs(p.Duration - length) < 0.2, "süre " + p.Duration.ToString("0.000") + " / " + length.ToString("0.000"));
            Check(p.Style.Padding == 0 && p.Style.CornerRadius == 0 && p.Style.Background.Kind == BackgroundKind.None && p.Zooms.Count == 0 && p.Export.Fps == 30, "yalın görünüm, zoom yok, 30 kare/sn");
            List<string> names = new List<string>();
            foreach (string f in Directory.GetFiles(s.Folder)) names.Add(Path.GetFileName(f).ToLowerInvariant());
            names.Sort(StringComparer.Ordinal);
            Check(string.Join(" ", names) == (sound ? "camera.mov " : "") + "events.json project.json screen.mov thumbnail.jpg", "dosyalar: " + string.Join(" ", names));
            CameraTimes(Path.Combine(s.Folder, "screen.mov"), p.Duration, s.Clock.Position(paused) / 1e7, (resumed - paused) / 1e7);
            using (AudioReader voice = AudioReader.Open(Path.Combine(s.Folder, "screen.mov"))) Check(voice == null, "filmin kendisinde ses yok");
            ProjectStore again = new ProjectStore(store.Root);
            Project read = again.Projects.Find(delegate(Project other) { return other.Id == p.Id; });
            Check(read != null && Json.Same(read.Screen, p.Screen) && again.EventsOf(p).CaptureWidth == CameraWidth && again.EventsOf(p).Cursor.Count == 0, "kütüphane yeniden okundu, events.json yalnızca boyutu taşıyor");
        }

        void AloneUnplugged(string cameraFile)
        {
            Console.WriteLine("Yalnızca kamera, kayıt sırasında kopuyor");
            RecordingSession s = OpenAlone(cameraFile, false);
            ManualResetEvent ended = new ManualResetEvent(false);
            s.Ended += delegate { ended.Set(); };
            s.Begin();
            // The film of the "camera" is two and a half seconds long, then it is gone.
            for (int i = 0; i < 160 && !ended.WaitOne(50); i++) s.Poll();
            Check(ended.WaitOne(0) && !s.HasFailed, "fark edildi: kayıt kendiliğinden bitiyor");
            Project p = Save(s);
            if (p == null) return;
            Check(p.Screen.IsCamera && p.Duration > 0.5 && p.Duration < 9 && !last.CameraMissing && !last.CameraCut, "o ana kadarki film projede, süre " + p.Duration.ToString("0.000"));
        }

        // ------------------------------------------------------------------ Trouble

        /// <summary>A disk that needs longer for the end than Kadraj waits for one that hangs. But it does not hang.</summary>
        void SlowDisk(string cameraFile)
        {
            Console.WriteLine("Disk çok yavaş");
            int limit = RecordingSession.ClosingLimit;
            RecordingSession.ClosingLimit = 1200;
            DiskQueue.Hindrance = delegate { Thread.Sleep(900); };
            try
            {
                RecordingSession s = OpenAlone(cameraFile, false);
                s.Begin();
                Wait(s, 4);
                Stopwatch clock = Stopwatch.StartNew();
                Project p = Save(s);
                Check(clock.ElapsedMilliseconds > 2 * RecordingSession.ClosingLimit && p != null && last.Reason == null && Math.Abs(p.Duration - length) < 0.2,
                    "bitmesi uzun sürdü, kayıt tam: " + (p != null ? p.Duration.ToString("0.000") : last.Reason));
            }
            finally
            {
                DiskQueue.Hindrance = delegate { };
                RecordingSession.ClosingLimit = limit;
            }
        }

        void Unplugged(string cameraFile)
        {
            Console.WriteLine("Kamera kayıt sırasında kopuyor");
            TestWindow window = TestWindow.Open(0);
            RecordingSession s = Open(window, cameraFile, false);
            s.Begin();
            Wait(s, 3.5);
            // The film of the "camera" is two and a half seconds long, then it is gone. A busy machine takes longer to play it.
            for (int i = 0; i < 200 && capture.Failure == 0; i++)
            {
                s.Poll();
                Thread.Sleep(50);
            }
            RecordingStatus status = s.Poll();
            Check(capture.Failure != 0 && status.Camera == DeviceState.Lost && status.Warning != null, "fark edildi: " + status.Warning);
            Project p = Save(s);
            window.End();
            if (p == null) return;
            Check(p.HasCameraVideo && last.CameraCut && !last.CameraMissing, "o ana kadarki görüntü projede");
            Check(Math.Abs(p.Duration - length) < 0.2, "süre " + p.Duration.ToString("0.000") + " / " + length.ToString("0.000"));
        }

        void Closed()
        {
            Console.WriteLine("Kaydedilen pencere kapanıyor");
            TestWindow window = TestWindow.Open(0);
            RecordingSession s = Open(window, null, false);
            ManualResetEvent ended = new ManualResetEvent(false);
            s.Ended += delegate { ended.Set(); };
            s.Begin();
            Wait(s, 1.5);
            window.End();
            // It closes on a thread of its own, and a busy machine takes longer for that. Only once it is gone there is something to notice.
            for (int i = 0; i < 200 && Desktop.IsWindow(window.Window); i++) Thread.Sleep(50);
            for (int i = 0; i < 20 && !ended.WaitOne(50); i++) s.Poll();
            Check(ended.WaitOne(0), "fark edildi");
            Project p = Save(s);
            if (p != null) Check(p.Duration > 1.4 && Math.Abs(p.Duration - length) < 0.2 && !p.HasCameraVideo && !p.CameraStyle.Visible, "süre " + p.Duration.ToString("0.000") + " / " + length.ToString("0.000") + ", kamera yok");
        }

        void Discarded()
        {
            Console.WriteLine("Vazgeçilen kayıt");
            TestWindow window = TestWindow.Open(0);
            RecordingSession s = Open(window, null, false);
            s.Discard();
            Check(!Directory.Exists(s.Folder), "başlamadan vazgeçilince klasör silindi");
            window.End();
        }

        /// <summary>--session-crash: records until it is killed. Tells its folder, and when four seconds have been recorded.</summary>
        /// <param name="mode">"": a window with camera and microphone; "alone": the camera alone with a microphone; "alone-quiet": without one</param>
        public static int RecordForever(string folder, string mode)
        {
            SessionTest t = new SessionTest(folder);
            string camera = Path.Combine(folder, "kamera.mp4");
            RecordingSession s = mode == "" ? t.Open(TestWindow.Open(0), camera, true) : t.OpenAlone(camera, mode == "alone");
            s.Begin();
            Console.WriteLine(s.Folder);
            Wait(s, 4);
            Console.WriteLine("4 sn");
            while (true)
            {
                s.Poll();
                Thread.Sleep(50);
            }
        }

        /// <param name="mode">See RecordForever</param>
        void Crashed(string mode)
        {
            bool alone = mode != "";
            // The file that somebody else has opened while the recording is to be recovered
            string held = mode == "alone-quiet" ? "screen.mov" : "camera.mov";
            Console.WriteLine(alone ? "Kadraj yalnızca kamerayı kaydederken ölüyor" : "Kadraj kayıt sırasında ölüyor");
            ProcessStartInfo info = new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName, "--session-crash \"" + folder + "\"" + (alone ? " " + mode : ""));
            info.UseShellExecute = false;
            info.RedirectStandardOutput = true;
            info.StandardOutputEncoding = System.Text.Encoding.UTF8;
            using (Process child = Process.Start(info))
            {
                string path = child.StandardOutput.ReadLine();
                Stopwatch clock = Stopwatch.StartNew();
                // Until it has recorded for four seconds. It says so itself: on a busy machine that may take longer.
                child.StandardOutput.ReadLineAsync().Wait(20000);
                bool undecided;
                Check(RecordingRecovery.Find(store.Folders(), out undecided).Count == 0 && undecided, "başka bir Kadraj'ın süren kaydına dokunulmuyor");
                child.Kill();
                child.WaitForExit();
                double ran = clock.Elapsed.TotalSeconds;
                List<UnfinishedRecording> found = RecordingRecovery.Find(store.Folders(), out undecided);
                Check(found.Count == 1 && !undecided && found[0].Folder == path, found.Count + " yarım kayıt bulundu");
                if (found.Count != 1) return;
                string told = null;
                using (File.Open(Path.Combine(path, held), FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    try
                    {
                        RecordingRecovery.Recover(found[0], store.Root);
                    }
                    catch (UserException e)
                    {
                        told = e.Message;
                    }
                }
                Check(told != null && File.Exists(Path.Combine(path, held + ".index")) && !File.Exists(Path.Combine(path, "project.json")), held + " başka programda açıkken bekliyor: " + told);
                Project p = RecordingRecovery.Recover(found[0], store.Root);
                store.Reload();
                Check(store.Projects.Exists(delegate(Project other) { return other.Id == p.Id; }), "kütüphaneye geri döndü");
                Check(p.Duration > 2.8 && p.Duration < ran + 0.9, "kurtarılan süre " + p.Duration.ToString("0.000") + " / " + ran.ToString("0.000"));
                if (alone) Check(p.Screen.IsCamera && p.Screen.Title == "Deneme kamerası" && !p.HasCameraVideo && p.Style.Padding == 0 && !p.Screen.HasSystemAudio, "kameranın filmi olduğu ve adı da kurtarıldı");
                else Check(p.HasCameraVideo && p.Screen.Title == "Kadraj deneme penceresi", "kamera ve başlık da kurtarıldı");
                string left = "";
                foreach (string f in Directory.GetFiles(path)) left += " " + Path.GetFileName(f);
                Check(!left.Contains(".index") && !left.Contains("recording.json"), "dosyalar:" + left);
                Check(RecordingRecovery.Find(store.Folders(), out undecided).Count == 0, "geride yarım kayıt yok");
            }
        }
    }
}
