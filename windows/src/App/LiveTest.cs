using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Kadraj.Capture;
using Kadraj.Characters;
using Kadraj.Live;
using Kadraj.Library;
using Kadraj.Media;
using Kadraj.Models;
using Kadraj.Recorder;
using Kadraj.Rendering;
using Kadraj.Shield;

namespace Kadraj.App
{
    /// <summary>
    /// --live-test: sends a stream of moving colours and a tone in real time, as a recording would, to an RTMP address.
    /// With a server on this computer (for example "ffmpeg -listen 1 -i rtmp://127.0.0.1/live/test -c copy out.flv") it
    /// shows that the stream arrives whole, without anybody's account. The key is never printed.
    /// </summary>
    static class LiveTest
    {
        /// <summary>
        /// KADRAJ_TEST_CERT names the certificate of a server on this computer (for RTMPS): the test trusts exactly that one,
        /// and nothing else changes.
        /// </summary>
        public static void TrustTestServer()
        {
            if (Environment.GetEnvironmentVariable("KADRAJ_RTMP_TRACE") == "1") RtmpClient.Trace = delegate(string s) { Console.WriteLine("  RTMP: " + s); };
            string path = Environment.GetEnvironmentVariable("KADRAJ_TEST_CERT");
            if (string.IsNullOrEmpty(path)) return;
            string expected = new System.Security.Cryptography.X509Certificates.X509Certificate2(path).GetCertHashString();
            RtmpClient.TestTrust = delegate(object sender, System.Security.Cryptography.X509Certificates.X509Certificate certificate,
                System.Security.Cryptography.X509Certificates.X509Chain chain, System.Net.Security.SslPolicyErrors errors)
            {
                bool same = certificate != null && certificate.GetCertHashString() == expected;
                Console.WriteLine("Sertifika: " + (same ? "deneme sunucusununki, kabul" : "tanınmıyor, ret") + " (" + errors + ")");
                return same;
            };
        }

        public static int Run(string url, int seconds, string key)
        {
            const int width = 1280, height = 720, fps = 30;
            RtmpAddress address = RtmpAddress.Parse(url);
            Console.WriteLine("Yayın: " + address.TcUrl + ", " + seconds + " s");
            LiveSettings settings = new LiveSettings { Width = width, Height = height, Fps = fps, VideoBitRate = 4.5e6 };
            int failures = 0;
            using (Gpu gpu = new Gpu())
            using (AudioEncoder audioEncoderForConfig = new AudioEncoder(2, settings.AudioBitRate, delegate(byte[] d, long f) { }))
            using (LiveOutput live = new LiveOutput(address, key, settings, audioEncoderForConfig.Configuration))
            using (AudioEncoder audio = new AudioEncoder(2, settings.AudioBitRate, live.AddAudio))
            using (VideoEncoder video = new VideoEncoder(gpu, new VideoSettings { Codec = VideoCodec.H264, Width = width, Height = height, Fps = fps, BitRate = settings.VideoBitRate, Constant = true, KeyframeInterval = 2 * fps }, live.AddVideo))
            {
                Console.WriteLine("Kodlayıcı: " + video.Name);
                byte[] pixels = new byte[width * height * 4];
                float[] tone = new float[AudioEncoder.Rate / fps * 2];
                long sample = 0;
                Stopwatch clock = Stopwatch.StartNew();
                int count = seconds * fps;
                for (int n = 0; n < count; n++)
                {
                    Paint(pixels, width, height, n);
                    using (Surface picture = gpu.CreatePicture(pixels, width, height))
                    {
                        EncoderFrame f = video.Rent(true);
                        lock (gpu.Sync) FrameRenderer.ToNv12(gpu, picture, f.Luma, f.Chroma);
                        video.Encode(f, n * 10000000L / fps, live.WantsKey && n % fps == 0);
                    }
                    for (int i = 0; i < tone.Length / 2; i++, sample++)
                    {
                        float v = (float)(0.2 * Math.Sin(2 * Math.PI * (n / fps % 2 == 0 ? 440 : 660) * sample / AudioEncoder.Rate));
                        tone[2 * i] = v;
                        tone[2 * i + 1] = v;
                    }
                    audio.Write(tone, tone.Length / 2);
                    if (n % fps == 0)
                        Console.WriteLine(n / fps + " s: " + live.State + ", " + live.BytesSent / 1024 + " KB, " + live.Behind + " ms geride, " + live.DroppedPictures + " kare düştü" +
                            (live.Problem != null ? " (" + live.Problem + ")" : ""));
                    if (live.State == LiveState.Failed) break;
                    long due = (n + 1) * 1000L / fps;
                    long wait = due - clock.ElapsedMilliseconds;
                    if (wait > 0) Thread.Sleep((int)wait);
                }
                video.Finish();
                audio.Finish();
                live.Finish();
                Console.WriteLine("Bitti: " + live.State + ", " + live.BytesSent / 1024 + " KB, " + live.DroppedPictures + " kare düştü, " + live.Reconnects + " kez yeniden bağlandı" +
                    (live.Problem != null ? " (" + live.Problem + ")" : ""));
                if (live.State != LiveState.Ended) failures++;
            }
            return failures;
        }

        /// <summary>
        /// A whole recording of a window that nobody sees, with a "camera" that is a video file, streamed while it is saved.
        /// The voice comes from a file as well, no real microphone and no sound of the computer are heard.
        /// </summary>
        /// <param name="character">Somebody stands in for the camera; what it sees must not get into the stream.</param>
        /// <param name="delay">So many seconds the stream is behind</param>
        /// <param name="isShielded">Something private stands in the window, and the stream must not show it.</param>
        public static int RunSession(string url, int seconds, string key, string folder, CharacterStyle character = null, double delay = 0, bool isShielded = false)
        {
            Directory.CreateDirectory(folder);
            string cameraFile = Path.Combine(folder, "kamera.mp4"), voice = Path.Combine(folder, "ses.wav");
            using (Gpu gpu = new Gpu()) MediaTest.WriteNumbered(gpu, cameraFile, 1280, 720, 30, (seconds + 8) * 30);
            double from, until;
            // A voice that is there already is heard instead: one can measure then whether a mouth fits it.
            if (!File.Exists(voice)) ReactionTest.WriteVoice(voice, out from, out until);
            ProjectStore store = new ProjectStore(Path.Combine(folder, "Kadraj"));
            TestWindow window = TestWindow.Open(0, false, true);
            RecordingOptions o = new RecordingOptions { Source = CaptureSource.Window(window.Window), MicrophoneId = "file:" + voice, SystemAudio = false, Fps = 30, Countdown = false };
            o.Character = character;
            o.Live = new LiveTarget { Url = url, Key = key, Name = "Deneme" };
            o.Live.Settings.Fps = 30;
            o.Live.Settings.Delay = delay;
            if (isShielded)
            {
                o.Live.Settings.Shield = new ShieldRules(null) { ReadsTexts = true };
                window.Says = new[] { "Bugün hava çok güzel", "E-posta: deniz.kaya@example.com", "Yeni harita yarın açılıyor", "Tel: 0591 555 01 47" };
            }
            int covered = 0;
            Guid id = Guid.NewGuid();
            int failures = 0;
            bool wasLive = false;
            Console.WriteLine("Kayıt ve yayın: " + RtmpAddress.Parse(url).TcUrl + ", " + seconds + " s");
            RecordingSession s = new RecordingSession(id, o, store.MakeFolder(id), new CameraCapture("file:" + cameraFile, 30));
            try
            {
                s.WaitForDevices(3000);
                s.Begin();
                if (s.LiveFailure != null) Console.WriteLine("Yayın başlamadı: " + s.LiveFailure);
                // Each tenth of a second by the clock, not after it: a long test must not take longer than it says.
                Stopwatch loop = Stopwatch.StartNew();
                for (int n = 0; n < seconds * 10; n++)
                {
                    // A pause from 3 to 6 seconds: the stream must show the pause picture then (checked on what arrived).
                    if (seconds >= 8 && n == 30) { s.Clock.Pause(RecordingClock.Now); Console.WriteLine("duraklatıldı"); }
                    if (seconds >= 8 && n == 60) { s.Clock.Resume(RecordingClock.Now); Console.WriteLine("devam ediyor"); }
                    RecordingStatus st = s.Poll();
                    if (st.Live == LiveState.Live) wasLive = true;
                    if (st.Shield != null) covered = st.Shield.CannotRead ? -1 : Math.Max(covered, st.Shield.Texts);
                    if (n % 10 == 0)
                        Console.WriteLine(n / 10 + " s: " + st.Live + ", " + st.LiveRate.ToString("0.0") + " Mb/sn, " + st.LiveDropped + " kare gitmedi" +
                            (st.Shield != null ? ", " + (st.Shield.CannotRead ? "bu Windows okuyamıyor" : st.Shield.Texts + " özel yazı kapalı") : "") + (st.Warning != null ? ", uyarı: " + st.Warning : "") + (st.LiveProblem != null ? " (" + st.LiveProblem + ")" : ""));
                    long rest = (n + 1) * 100L - loop.ElapsedMilliseconds;
                    if (rest > 0) Thread.Sleep((int)rest);
                }
                Stopwatch ending = Stopwatch.StartNew();
                double length = s.Clock.Length / (double)RecordingClock.Second;
                RecordingResult r = s.Finish();
                Exception problem = r.Project == null ? null : store.Save(r.Project);
                s.Close(r.Project != null && problem == null);
                Console.WriteLine("Kayıt bitti: " + ending.ElapsedMilliseconds + " ms, " + (r.Project != null ? r.Project.Duration.ToString("0.00") + " s, kamera " + r.Project.HasCameraVideo : "proje yok " + r.Reason));
                string title, text;
                if (r.Project != null && RecordingAlerts.Describe(r, out title, out text)) Console.WriteLine("Kayıttan sonra: " + title + " / " + text);
                // A stream nobody can reach must end in words for the user, and one that went well in silence.
                bool unreachable = key == "yok";
                if (unreachable ? r.LiveProblem == null || r.LiveBegan : r.LiveProblem != null) { failures++; Console.WriteLine("HATA: yayının sonucu " + r.LiveProblem); }
                if (isShielded && (covered == 0 || covered > 2)) { failures++; Console.WriteLine("HATA: kalkan 2 yerine " + covered + " özel yazı buldu"); }
                if (!wasLive && !unreachable) { failures++; Console.WriteLine("HATA: yayın hiç başlamadı"); }
                if (r.Project == null || problem != null || Math.Abs(r.Project.Duration - length) > 0.3) { failures++; Console.WriteLine("HATA: kayıt " + problem + ", süre " + length.ToString("0.00")); }
                if (character != null && (r.Project == null || !Json.Same(r.Project.Character, character) || !r.Project.CameraStyle.Visible)) { failures++; Console.WriteLine("HATA: karakter kayda geçmedi"); }
                if (character != null && character.Own != null && r.Project != null && character.Own.Files.Any(n => n.Length > 0 && !File.Exists(Path.Combine(store.FolderOf(r.Project), n))))
                {
                    failures++;
                    Console.WriteLine("HATA: karakterin resimleri kaydın yanında değil");
                }
                if (r.Project != null && !r.Project.HasMicAudio) { failures++; Console.WriteLine("HATA: kayıtta mikrofon yok"); }
                if (s.Live != null) { failures++; Console.WriteLine("HATA: yayın kayıtla bitmedi"); }
                // Both use the same graphics card. What the stream needs for its first pictures must not stop the recording.
                double gap = r.Project == null ? 0 : LongestGap(Path.Combine(store.FolderOf(r.Project), RecordingFolder.ScreenFile), 2.8);
                if (gap > 0.25) failures++;
                Console.WriteLine((gap > 0.25 ? "HATA: " : "") + "kaydın başında en uzun ara " + Math.Round(gap * 1000) + " ms");
            }
            finally
            {
                window.End();
            }
            Console.WriteLine(failures == 0 ? "TÜMÜ GEÇTİ" : failures + " SORUN");
            return failures;
        }

        /// <summary>Somebody as a user would draw them. The list of the user stays as it is: this one only has a list in the folder of the test.</summary>
        public static CharacterStyle Drawn(string folder)
        {
            Environment.SetEnvironmentVariable("KADRAJ_SETTINGS", Path.Combine(folder, "settings", "settings.json"));
            return OwnCharacters.Make(new[] { DrawingTools.Save(folder, "mavi ağzı kapalı.png", DrawingTools.Face.Quiet), DrawingTools.Save(folder, "mavi ağzı açık.png", DrawingTools.Face.Speaks) });
        }

        /// <summary>The longest time between two pictures of a film in its first seconds. The test window never stands still.</summary>
        static double LongestGap(string path, double until)
        {
            double last = 0, longest = 0;
            using (Gpu gpu = new Gpu())
            using (VideoReader reader = new VideoReader(gpu, path))
                for (double t = 0; t < until; t += 0.01)
                {
                    VideoPicture picture = reader.At(t);
                    if (picture == null || picture.Time <= last) continue;
                    longest = Math.Max(longest, picture.Time - last);
                    last = picture.Time;
                }
            return Math.Max(longest, until - last);
        }

        /// <summary>
        /// The whole way of a stream without screen, camera or microphone: a painted "screen" goes through LiveSession,
        /// which draws it with the style of a fresh recording (background, corners, shadow) and mixes a tone in.
        /// </summary>
        public static int RunScene(string url, int seconds, string key)
        {
            const int width = 1280, height = 800, fps = 30;
            RtmpAddress address = RtmpAddress.Parse(url);
            LiveSettings settings = new LiveSettings { Width = 1920, Height = 1080, Fps = fps, VideoBitRate = 6e6 };
            Project look = RecordingRebuilder.MakeProject(Guid.NewGuid(), Timestamp.Now, seconds,
                new ScreenSource { PixelWidth = width, PixelHeight = height, Scale = 1, Kind = "display", Title = "Deneme" }, null, new RecordingEvents());
            Console.WriteLine("Sahneli yayın: " + address.TcUrl + ", " + seconds + " s, " + settings.Width + "x" + settings.Height);
            int failures = 0;
            using (Gpu gpu = new Gpu())
            {
                byte[] pixels = new byte[width * height * 4];
                Paint(pixels, width, height, 0);
                Surface current;
                lock (gpu.Sync) current = gpu.CreatePicture(pixels, width, height);
                Stopwatch mouseClock = Stopwatch.StartNew();
                using (LiveSession live = new LiveSession(gpu, delegate { return current; }, width, height, null,
                    delegate(double from) { return Mouse(from, mouseClock.Elapsed.TotalSeconds, width, height); }, null, look, settings, new[] { new LiveTarget { Url = url, Key = key, Name = "Deneme" } }))
                {
                    // KADRAJ_TEST_SKEW: so many millionths faster the microphone runs, and slower the computer, as sound cards
                    // with clocks of their own do.
                    double skew = 0;
                    string skewed = Environment.GetEnvironmentVariable("KADRAJ_TEST_SKEW");
                    if (!string.IsNullOrEmpty(skewed)) skew = Math.Max(-10000, Math.Min(10000, double.Parse(skewed, System.Globalization.CultureInfo.InvariantCulture))) / 1e6;
                    if (skew != 0) Console.WriteLine("Ses kartı saatleri: mikrofon " + (skew * 1e6).ToString("+0;-0") + ", bilgisayar " + (-skew * 1e6).ToString("+0;-0") + " milyonda");
                    float[] tone = new float[(AudioEncoder.Rate / fps + 64) * 2];
                    long sample = 0;
                    // A microphone of its own: mono, 1000 Hz, in pieces of 10 ms that sometimes come late and then several at
                    // once, as Windows sends them. The computer plays 440 Hz; both have to arrive, mixed, without gaps.
                    ManualResetEvent quiet = new ManualResetEvent(false);
                    Thread voice = new Thread(delegate()
                    {
                        float[] piece = new float[480];
                        long said = 0;
                        Stopwatch since = Stopwatch.StartNew();
                        for (int k = 0; !quiet.WaitOne(k % 7 == 3 ? 25 : 10); k++)
                        {
                            long due = (long)(since.Elapsed.TotalSeconds * AudioEncoder.Rate * (1 + skew));
                            while (said + piece.Length <= due)
                            {
                                for (int i = 0; i < piece.Length; i++) piece[i] = (float)(0.1 * Math.Sin(2 * Math.PI * 1000 * (said + i) / AudioEncoder.Rate));
                                live.Mixer.Microphone(piece, piece.Length, 1, 0);
                                said += piece.Length;
                            }
                        }
                    }) { IsBackground = true, Name = "Test microphone" };
                    voice.Start();
                    Stopwatch clock = Stopwatch.StartNew();
                    for (int n = 0; n < seconds * fps; n++)
                    {
                        Paint(pixels, width, height, n);
                        Surface next = gpu.CreatePicture(pixels, width, height);
                        lock (gpu.Sync)
                        {
                            current.Dispose();
                            current = next;
                        }
                        int count = (int)((long)((n + 1) * (double)AudioEncoder.Rate / fps * (1 - skew)) - sample);
                        for (int i = 0; i < count; i++, sample++)
                            tone[2 * i] = tone[2 * i + 1] = (float)(0.2 * Math.Sin(2 * Math.PI * 440 * sample / AudioEncoder.Rate));
                        live.Mixer.Computer(tone, count, 2, 0);
                        LiveOutputs o = live.Output;
                        if (n % fps == 0)
                            Console.WriteLine(n / fps + " s: " + o.State + ", " + o.BytesSent / 1024 + " KB, " + o.Behind + " ms geride, " + o.DroppedPictures + " kare düştü, " + live.Skipped + " atlandı" +
                                (o.Problem != null ? " (" + o.Problem + ")" : ""));
                        if (o.State == LiveState.Failed) break;
                        long wait = (n + 1) * 1000L / fps - clock.ElapsedMilliseconds;
                        if (wait > 0) Thread.Sleep((int)wait);
                    }
                    quiet.Set();
                    voice.Join(1000);
                    Console.WriteLine("Akışın önünde: bilgisayar " + live.Mixer.ComputerAhead.ToString("0.0") + " ms, mikrofon " + live.Mixer.MicrophoneAhead.ToString("0.0") + " ms");
                    live.Finish();
                    LiveOutputs end = live.Output;
                    Console.WriteLine("Bitti: " + end.State + ", " + end.BytesSent / 1024 + " KB, " + end.DroppedPictures + " kare düştü, " + live.Skipped + " atlandı");
                    if (end.State != LiveState.Ended) failures++;
                }
                lock (gpu.Sync) current.Dispose();
            }
            return failures;
        }

        /// <summary>
        /// --live-zoom: whether the zoom of a stream moves smoothly although it is computed again ten times a second from
        /// what the mouse did so far; compared with the same zooms computed once over everything, as the editor would.
        /// </summary>
        public static int ZoomCheck()
        {
            bool fine = true;
            foreach (double delay in new[] { 0, 0.5, 1, 1.5 }) fine &= ZoomCheck(delay);
            Console.WriteLine(fine ? "TÜMÜ GEÇTİ" : "SORUN");
            return fine ? 0 : 1;
        }

        /// <param name="delay">So many seconds the stream is behind: so much of the future it knows, and a zoom can begin before its click.</param>
        static bool ZoomCheck(double delay)
        {
            const int fps = 30, width = 1280, height = 800;
            const double seconds = 12;
            Project look = RecordingRebuilder.MakeProject(Guid.NewGuid(), Timestamp.Now, 1,
                new ScreenSource { PixelWidth = width, PixelHeight = height, Scale = 1, Kind = "display", Title = "Deneme" }, null, new RecordingEvents());
            LiveZooms zooms = new LiveZooms(look.ZoomSettings, delay);
            Scene scene = null;
            double start = 0, lastScene = -1;
            List<ZoomState> live = new List<ZoomState>();
            for (int n = 0; n < seconds * fps; n++)
            {
                double now = n / (double)fps;
                if (scene == null || now - lastScene >= 0.1 - 1e-9)
                {
                    start = Math.Max(0, now - 4);
                    RecordingEvents piece = LiveSession.Rebase(Mouse(start, now + delay, width, height), start);
                    zooms.Follow(piece, start);
                    scene = new Scene(LiveSession.Piece(look, now - start + 1, start, zooms), piece, 1920, 1080);
                    lastScene = now;
                }
                live.Add(scene.Zoom.StateAt(now - start));
            }
            // The same clicks at once give the same zooms: the rule only looks at the order.
            LiveZooms all = new LiveZooms(look.ZoomSettings, delay);
            RecordingEvents everything = Mouse(0, seconds + 1 + delay, width, height);
            all.Follow(everything, 0);
            Scene whole = new Scene(LiveSession.Piece(look, seconds + 1, 0, all), everything, 1920, 1080);
            double scaleOff = 0, centerOff = 0, liveJerk = 0, wholeJerk = 0, most = 1;
            for (int n = 0; n < live.Count; n++)
            {
                ZoomState w = whole.Zoom.StateAt(n / (double)fps);
                scaleOff = Math.Max(scaleOff, Math.Abs(live[n].Scale - w.Scale));
                Area a = Seen(live[n]), b = Seen(w);
                centerOff = Math.Max(centerOff, Math.Max(Math.Abs(a.Left - b.Left), Math.Abs(a.Top - b.Top)));
                most = Math.Max(most, live[n].Scale);
                if (n < 2) continue;
                // How suddenly the view changes its way: large where it jerks.
                liveJerk = Math.Max(liveJerk, Jerk(live[n - 2], live[n - 1], live[n]));
                wholeJerk = Math.Max(wholeJerk, Jerk(whole.Zoom.StateAt((n - 2) / (double)fps), whole.Zoom.StateAt((n - 1) / (double)fps), w));
            }
            // The editor begins 0.6 seconds before the click. Less is possible if a click is not known so early.
            double first = live.FindIndex(z => z.Scale > 1.01) / (double)fps, before = Clicks[0] - first;
            Console.WriteLine(delay.ToString("0.0") + " s geriden: ilk zoom tıktan " + before.ToString("0.00") + " s önce başlıyor; " + all.Count + " zoom, en büyük " + most.ToString("0.00") + "x; canlı ile tek seferlik arasında ölçek farkı " + scaleOff.ToString("0.000") +
                ", merkez farkı " + centerOff.ToString("0.000") + "; sarsıntı canlı " + liveJerk.ToString("0.0000") + " / tek seferlik " + wholeJerk.ToString("0.0000"));
            return all.Count == 2 && most > 1.9 && scaleOff < 0.01 && liveJerk < Math.Max(0.002, 2 * wholeJerk) && Math.Abs(before - Math.Min(0.6, Math.Max(0, delay - 0.25))) < 0.12;
        }

        /// <summary>What can be seen of the screen, in fractions of it: where the center does not matter, it does not count.</summary>
        static Area Seen(ZoomState z)
        {
            double size = 1 / Math.Max(1, z.Scale);
            double left = Math.Max(0, Math.Min(1 - size, z.Center.X - size / 2)), top = Math.Max(0, Math.Min(1 - size, z.Center.Y - size / 2));
            return new Area(left, top, left + size, top + size);
        }

        /// <summary>How suddenly the view changes its way, from three pictures in a row: large where it jerks.</summary>
        static double Jerk(ZoomState a, ZoomState b, ZoomState c)
        {
            Area x = Seen(a), y = Seen(b), z = Seen(c);
            return Math.Max(Math.Abs(x.Width - 2 * y.Width + z.Width), Math.Max(Math.Abs(x.Left - 2 * y.Left + z.Left), Math.Abs(x.Top - 2 * y.Top + z.Top)));
        }

        /// <summary>Clicks of the made-up mouse of RunScene, seconds of the stream: two close together, then one alone.</summary>
        public static readonly double[] Clicks = { 2, 2.6, 8 };

        /// <summary>A mouse that goes round, as InputTracker.SnapshotSince would tell it.</summary>
        static RecordingEvents Mouse(double from, double now, int width, int height)
        {
            RecordingEvents e = new RecordingEvents { CaptureWidth = width, CaptureHeight = height };
            for (double t = Math.Max(0, from - 0.2); t <= now; t += 0.01) e.Cursor.Add(new CursorSample { T = t, X = MouseX(t), Y = MouseY(t) });
            foreach (double c in Clicks) if (c >= from && c <= now) e.Clicks.Add(new ClickEvent { T = c, X = MouseX(c), Y = MouseY(c) });
            return e;
        }

        static double MouseX(double t) { return 0.5 + 0.3 * Math.Cos(t * 0.8); }
        static double MouseY(double t) { return 0.5 + 0.25 * Math.Sin(t * 0.8); }

        /// <summary>Bars that move, and a square that runs across: dropped or doubled pictures are easy to see.</summary>
        static void Paint(byte[] p, int width, int height, int n)
        {
            int shift = n * 8;
            for (int y = 0; y < height; y++)
            {
                int row = y * width * 4;
                for (int x = 0; x < width; x++)
                {
                    int band = ((x + shift) / 160) % 6;
                    int at = row + x * 4;
                    p[at] = (byte)(band == 0 || band == 3 ? 230 : 40);
                    p[at + 1] = (byte)(band == 1 || band == 4 ? 220 : 60);
                    p[at + 2] = (byte)(band == 2 || band == 5 ? 240 : 80);
                    p[at + 3] = 255;
                }
            }
            int sx = (n * 12) % (width - 120), sy = height / 2 - 60;
            for (int y = sy; y < sy + 120; y++)
                for (int x = sx; x < sx + 120; x++)
                {
                    int at = (y * width + x) * 4;
                    p[at] = p[at + 1] = p[at + 2] = 255;
                }
        }
    }
}
