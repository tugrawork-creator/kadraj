using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using Kadraj.Capture;
using Kadraj.Interop;
using Kadraj.Live;
using Kadraj.Media;
using Kadraj.Models;
using Kadraj.Recorder;
using Kadraj.Rendering;
using Kadraj.Shield;

namespace Kadraj.App
{
    /// <summary>Part of --live-evil: how a stream begins, breaks, comes back and ends, with services that do what real ones do.</summary>
    static partial class LiveEvilTest
    {
        /// <summary>A service of its own on this computer: one after another its connections go through what the test wants.</summary>
        sealed class Service : IDisposable
        {
            readonly TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            readonly Stopwatch time = Stopwatch.StartNew();
            readonly List<long> came = new List<long>();
            readonly List<Server> servers = new List<Server>();

            public Service(Action<Server, int> does)
            {
                // What a slow server has not read yet waits at the client, and not in the memory of Windows (Server.Speed).
                listener.Server.ReceiveBufferSize = 1 << 15;
                listener.Start();
                new Thread(delegate()
                {
                    try
                    {
                        for (int n = 1; ; n++)
                        {
                            Server s = new Server(listener);
                            lock (came)
                            {
                                came.Add(time.ElapsedMilliseconds);
                                servers.Add(s);
                            }
                            Welcome(s);
                            // connect, releaseStream, FCPublish, createStream, publish
                            SpinWait.SpinUntil(() => s.Commands >= 5, 5000);
                            does(s, n);
                        }
                    }
                    catch (Exception)
                    {
                        // The listener was stopped, or the client went away.
                    }
                }) { IsBackground = true, Name = "Service" }.Start();
            }

            public string Url { get { return "rtmp://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port + "/app"; } }
            public int Count { get { lock (came) return came.Count; } }
            public Server Last { get { lock (came) return servers.Count > 0 ? servers[servers.Count - 1] : null; } }
            /// <summary>Between a connection and the one before it (ms)</summary>
            public long Gap(int n) { lock (came) return n < came.Count ? came[n] - came[n - 1] : -1; }

            public void Dispose()
            {
                listener.Stop();
                lock (came) foreach (Server s in servers) s.Dispose();
            }
        }

        static void Take(Server s)
        {
            s.Command("onStatus", 0.0, null, Status("status", "NetStream.Publish.Start", "Publishing"));
        }

        static void Refuse(Server s)
        {
            s.Command("onStatus", 0.0, null, Status("error", "NetStream.Publish.BadName", "Bad name"));
        }

        /// <summary>A LiveOutput that gets 30 made-up pictures a second, and sound.</summary>
        sealed class Feed : IDisposable
        {
            public readonly LiveOutput Output;
            readonly Thread thread;
            volatile bool isOver;

            public Feed(Service service)
            {
                Output = new LiveOutput(RtmpAddress.Parse(service.Url), Key, new LiveSettings { Width = 320, Height = 180 }, new byte[] { 0x11, 0x90 });
                thread = new Thread(Run) { IsBackground = true };
                thread.Start();
            }

            void Run()
            {
                byte[] key = { 0, 0, 0, 1, 0x67, 0x42, 0, 0x1F, 0xAA, 0, 0, 0, 1, 0x68, 0xCE, 0x3C, 0x80, 0, 0, 0, 1, 0x65, 0x88, 0x84 }, other = { 0, 0, 0, 1, 0x41, 0x9A, 0x24 };
                Stopwatch time = Stopwatch.StartNew();
                long lastKey = -RecordingClock.Second;
                for (int n = 0; !isOver; n++)
                {
                    long now = n * RecordingClock.Second / 30;
                    bool isKey = n % 60 == 0 || Output.WantsKey && now - lastKey >= RecordingClock.Second;
                    if (isKey) lastKey = now;
                    byte[] data = isKey ? key : other;
                    Output.AddVideo(new Packet { Data = data, Length = data.Length, Time = now, IsKey = isKey });
                    Output.AddAudio(new byte[] { 0x21, 0x10, 5 }, n * 1600L);
                    int wait = (int)((n + 1) * 1000L / 30 - time.ElapsedMilliseconds);
                    if (wait > 0) Thread.Sleep(wait);
                }
            }

            public bool WaitFor(LiveState state, int ms)
            {
                return SpinUntil(() => Output.State == state, ms);
            }

            public void Dispose()
            {
                Output.Dispose();
                isOver = true;
                thread.Join();
            }
        }

        static bool SpinUntil(Func<bool> done, int ms)
        {
            Stopwatch time = Stopwatch.StartNew();
            while (!done())
            {
                if (time.ElapsedMilliseconds > ms) return false;
                Thread.Sleep(10);
            }
            return true;
        }

        static int Returns()
        {
            int failures = 0;
            long held = LiveOutput.QuickEnd, refused = LiveOutput.MostRefused, away = LiveOutput.LongAway;
            LiveOutput.QuickEnd = RecordingClock.Second;
            LiveOutput.MostRefused = 5 * RecordingClock.Second;
            LiveOutput.LongAway = 4 * RecordingClock.Second;
            try
            {
                failures += Together(TakenBack, NotTakenBack, NeverTaken, HungUp, EndedTooSoon, LateBeginning, FirstPicture);
                failures += Together(GoneForGood, SilentCamera, () => NoPictures(false), () => NoPictures(true));
            }
            finally
            {
                LiveOutput.QuickEnd = held;
                LiveOutput.MostRefused = refused;
                LiveOutput.LongAway = away;
            }
            failures += ToldAfterwards();
            long thirtyHours = 30 * 3600L;
            return failures + Check(RecordingClock.Time(thirtyHours * Stopwatch.Frequency) == thirtyHours * RecordingClock.Second, "30 saatlik yayında saat doğru");
        }

        static int Together(params Func<int>[] all)
        {
            int failures = 0;
            Thread[] threads = Array.ConvertAll(all, delegate(Func<int> one)
            {
                Thread t = new Thread(delegate() { int n = one(); Interlocked.Add(ref failures, n); }) { IsBackground = true };
                t.SetApartmentState(ApartmentState.MTA);
                t.Start();
                return t;
            });
            foreach (Thread t in threads) t.Join();
            return failures;
        }

        /// <summary>The internet was gone for a moment. The service still thinks that the stream is running, and says no twice.</summary>
        static int TakenBack()
        {
            using (Service service = new Service(delegate(Server s, int n)
            {
                if (n == 2 || n == 3) Refuse(s);
                else Take(s);
                if (n > 1) return;
                Thread.Sleep(1300);
                s.Reset();
            }))
            using (Feed feed = new Feed(service))
            {
                bool isBack = SpinUntil(() => service.Count == 4 && service.Last.Pictures > 5 || feed.Output.State == LiveState.Failed, 15000) && feed.Output.State == LiveState.Live;
                return Check(isBack && service.Last.StartsWithKey, "yayını tutmuş servis iki kez hayır dedi, yayın yine de geri geldi (" + service.Count + " bağlantı, " + feed.Output.State + ")")
                    + Check(service.Gap(2) >= 900 && service.Gap(3) >= 1900, "arada beklendi: " + service.Gap(2) + " ve " + service.Gap(3) + " ms");
            }
        }

        static int NotTakenBack()
        {
            using (Service service = new Service(delegate(Server s, int n)
            {
                if (n > 1) Refuse(s);
                else
                {
                    Take(s);
                    Thread.Sleep(1300);
                    s.Dispose();
                }
            }))
            using (Feed feed = new Feed(service))
            {
                Stopwatch time = Stopwatch.StartNew();
                bool isOver = feed.WaitFor(LiveState.Failed, 20000);
                return Check(isOver && time.ElapsedMilliseconds > 6000 && service.Count >= 4 && service.Count <= 6 && feed.Output.Problem.Contains("Bad name"),
                    "geri almayan servise bir süre soruldu, sonra bırakıldı (" + service.Count + " bağlantı, " + time.ElapsedMilliseconds + " ms): " + feed.Output.Problem);
            }
        }

        static int NeverTaken()
        {
            int failures = 0;
            foreach (bool isRude in new[] { false, true })
                using (Service service = new Service(delegate(Server s, int n)
                {
                    if (isRude) s.Reset();
                    else Refuse(s);
                }))
                using (Feed feed = new Feed(service))
                {
                    bool isOver = feed.WaitFor(LiveState.Failed, 3000);
                    Thread.Sleep(300);
                    failures += Check(isOver && service.Count == 1 && !feed.Output.Began, "ilk seferde " + (isRude ? "bağlantıyı koparan" : "hayır diyen") + " servise bir daha sorulmadı (" + service.Count + " bağlantı): " + feed.Output.Problem);
                }
            return failures;
        }

        /// <summary>As with a wrong key at some services: they take it and hang up.</summary>
        static int HungUp()
        {
            using (Service service = new Service(delegate(Server s, int n)
            {
                Take(s);
                Thread.Sleep(50);
                s.Dispose();
            }))
            using (Feed feed = new Feed(service))
            {
                bool isOver = feed.WaitFor(LiveState.Failed, 12000);
                return Check(isOver && service.Count == 3 && service.Gap(1) >= 900 && service.Gap(2) >= 1900,
                    "her seferinde hemen kapatan servis üç kez denendi, araları " + service.Gap(1) + " ve " + service.Gap(2) + " ms");
            }
        }

        /// <summary>The user ends the stream while the service still thinks about it.</summary>
        static int EndedTooSoon()
        {
            using (Service service = new Service(delegate(Server s, int n)
            {
                Thread.Sleep(1500);
                Take(s);
            }))
            using (Feed feed = new Feed(service))
            {
                SpinUntil(() => service.Count == 1, 5000);
                Thread.Sleep(700);
                feed.Output.Finish();
                Thread.Sleep(300);
                return Check(service.Last.Pictures == 0 && !feed.Output.Began && feed.Output.State == LiveState.Ended, "bağlanırken bitirilen yayın sonradan başlamadı (" + service.Last.Pictures + " resim, " + feed.Output.State + ")");
            }
        }

        /// <summary>A service that takes its time: what has waited for it is not sent afterwards.</summary>
        static int LateBeginning()
        {
            using (Service service = new Service(delegate(Server s, int n)
            {
                Thread.Sleep(1500);
                Take(s);
            }))
            using (Feed feed = new Feed(service))
            {
                feed.WaitFor(LiveState.Live, 8000);
                Thread.Sleep(200);
                int early = service.Last.Pictures;
                bool begins = SpinUntil(() => service.Last.Pictures > 5, 3000);
                return Check(early < 15 && begins && service.Last.StartsWithKey, "geç bağlanan yayın bekleyen resimlerle başlamadı (ilk 200 ms: " + early + ")")
                    + Check(feed.Output.DroppedPictures == 0 && feed.Output.Behind < 1000, "başlangıç kayıp sayılmadı (" + feed.Output.DroppedPictures + ")");
            }
        }

        /// <summary>
        /// The encoder makes a key picture when a connection has come back, and not only every two seconds: with breaks 1.2 seconds
        /// apart, somebody would have to wait for more than a second otherwise.
        /// </summary>
        static int FirstPicture()
        {
            const int Width = 320, Height = 180, Times = 4;
            long[] waited = new long[Times];
            using (ManualResetEvent isDone = new ManualResetEvent(false))
            using (Service service = new Service(delegate(Server s, int n)
            {
                if (n > Times) return;
                Stopwatch time = Stopwatch.StartNew();
                Take(s);
                SpinUntil(() => s.Pictures > 0, 4000);
                waited[n - 1] = time.ElapsedMilliseconds;
                if (n == Times) isDone.Set();
                Thread.Sleep((int)Math.Max(0, 1200 - time.ElapsedMilliseconds));
                s.Reset();
            }))
            using (Gpu gpu = new Gpu())
            using (Surface screen = gpu.CreatePicture(new byte[Width * Height * 4], Width, Height))
            {
                Project look = RecordingRebuilder.MakeProject(Guid.NewGuid(), Timestamp.Now, 1, new ScreenSource { PixelWidth = Width, PixelHeight = Height, Scale = 1 }, null, new RecordingEvents());
                using (LiveSession live = new LiveSession(gpu, () => screen, Width, Height, null, null, null, look, new LiveSettings { Width = Width, Height = Height, VideoBitRate = 1e6 }, new[] { new LiveTarget { Url = service.Url, Key = Key, Name = "Deneme" } }))
                {
                    bool came = isDone.WaitOne(25000);
                    live.Finish();
                    // The first one waits for the graphics card and the encoder as well.
                    return Check(came && waited.Skip(1).All(ms => ms < 1000), "kopup geri gelen yayında ilk resim " + string.Join(", ", waited.Skip(1)) + " ms sonra ulaştı");
                }
            }
        }

        /// <summary>Two services have the stream. One goes away and does not come back, later the other one as well.</summary>
        static int GoneForGood()
        {
            const int Width = 320, Height = 180;
            string gone = Text.Get("Bağlantı koptu ve yayın bitene kadar geri gelmedi.");
            int failures = 0;
            Service bad = null;
            using (ManualResetEvent isTime = new ManualResetEvent(false))
            using (Service good = new Service(delegate(Server s, int n) { Take(s); }))
            using (Gpu gpu = new Gpu())
            using (Surface screen = gpu.CreatePicture(new byte[Width * Height * 4], Width, Height))
                try
                {
                    bad = new Service(delegate(Server s, int n)
                    {
                        Take(s);
                        isTime.WaitOne(20000);
                        bad.Dispose();
                    });
                    Project look = Project.New("Deneme", 1, new ScreenSource { PixelWidth = Width, PixelHeight = Height, Scale = 1 }, null);
                    LiveTarget[] targets = { new LiveTarget { Url = good.Url, Key = Key, Name = "İyi" }, new LiveTarget { Url = bad.Url, Key = Key, Name = "Kötü" } };
                    using (LiveSession live = new LiveSession(gpu, () => screen, Width, Height, null, null, null, look, new LiveSettings { Width = Width, Height = Height, VideoBitRate = 1e6 }, targets))
                    {
                        LiveOutputs o = live.Output;
                        bool began = SpinUntil(() => o.Parts.All(p => p.State == LiveState.Live), 10000);
                        // Longer than what counts as a service that never wanted it
                        Thread.Sleep(1500);
                        isTime.Set();
                        bool broke = SpinUntil(() => o.Parts[1].State == LiveState.Reconnecting, 5000);
                        Stopwatch time = Stopwatch.StartNew();
                        failures += Check(began && broke && o.Failure == null && o.GoesOn, "yayın kısa bir kopuklukta biterse sorun sayılmıyor");
                        bool isTold = SpinUntil(() => o.Failure != null, 12000);
                        string said = o.Failure ?? "-";
                        failures += Check(isTold && time.ElapsedMilliseconds > 3000 && said == "Kötü: " + gone && o.GoesOn, "geri gelmeyen servis " + time.ElapsedMilliseconds + " ms sonra yarıda kalmış sayılıyor, öteki sürüyor: " + said);
                        good.Dispose();
                        bool isOver = SpinUntil(() => !o.GoesOn, 12000);
                        said = o.Failure ?? "-";
                        failures += Check(isOver && o.Began && o.State == LiveState.Reconnecting && said == "İyi: " + gone + "\nKötü: " + gone, "ikisi de geri gelmeyince yayın yarıda kalmış sayılıyor: " + said.Replace("\n", " / "));
                    }
                }
                finally
                {
                    if (bad != null) bad.Dispose();
                }
            return failures;
        }

        /// <summary>
        /// No picture can be made any more: the graphics card has failed, or the encoder hangs. The sound alone would keep the stream
        /// going, and the viewers would look at the last picture for good.
        /// </summary>
        static int NoPictures(bool hangs)
        {
            const int Width = 320, Height = 180;
            string what = hangs ? "takılan kodlayıcı" : "resim çizerken çıkan hata", why = Text.Get("Kadraj yayının görüntüsünü hazırlayamadı.");
            int failures;
            using (ManualResetEvent goesOn = new ManualResetEvent(false))
            using (Service service = new Service(delegate(Server s, int n) { Take(s); }))
            using (Gpu gpu = new Gpu())
            using (Surface screen = gpu.CreatePicture(new byte[Width * Height * 4], Width, Height))
            {
                Project look = Project.New("Deneme", 1, new ScreenSource { PixelWidth = Width, PixelHeight = Height, Scale = 1 }, null);
                RecordingClock clock = new RecordingClock();
                PictureTimes times = new PictureTimes();
                double over;
                SeenWindow window = new SeenWindow { Place = new RectI(0, 0, Width, Height), Program = "browser" };
                StreamShield shield = hangs ? null : new StreamShield(gpu, () => window.Place, () => Area.Unit, new ShieldRules(new[] { "browser" }) { ReadsTexts = true }, () => new List<SeenWindow> { window });
                using (LiveSession live = new LiveSession(gpu, () => screen, Width, Height, null, null, clock, look, new LiveSettings { Width = Width, Height = Height, VideoBitRate = 1e6 }, new[] { new LiveTarget { Url = service.Url, Key = Key, Name = "Deneme" } }, shield, times))
                {
                    times.Add(RecordingClock.Now);
                    clock.Start(RecordingClock.Now);
                    LiveOutputs o = live.Output;
                    bool began = SpinUntil(delegate { live.Tend(); return service.Last != null && service.Last.Pictures > 10; }, 15000) && o.State == LiveState.Live;
                    Stopwatch time = Stopwatch.StartNew();
                    if (hangs) live.Encoded = delegate { goesOn.WaitOne(40000); };
                    else live.Drawn = delegate { throw new InvalidOperationException("For --live-evil"); };
                    bool isOver = SpinUntil(delegate { live.Tend(); return o.State == LiveState.Failed; }, 25000);
                    long took = time.ElapsedMilliseconds;
                    failures = Check(began && isOver && took > (hangs ? 8000 : 0) && o.Failure == why && o.Problem == why && !o.GoesOn, what + " yayını " + took + " ms sonra bitiriyor: " + (o.Failure ?? "-"));
                    goesOn.Set();
                    over = clock.Position(RecordingClock.Now) / (double)RecordingClock.Second;
                    // The recording goes on for a while.
                    for (int i = 0; i < 40; i++)
                    {
                        Thread.Sleep(50);
                        times.Add(RecordingClock.Now);
                    }
                    live.Finish();
                    failures += Check(o.State == LiveState.Failed && o.Failure == why, "sonunda da böyle söyleniyor (" + o.State + ")");
                }
                if (shield == null) return failures;
                List<HiddenPlace> hidden = shield.Notes.Of(clock.Position).FindAll(h => h.End > over);
                return failures + Check(hidden.Count == 0, "kaydın bundan sonrası gizlenmiyor" + string.Concat(hidden.Select(h => " " + h.Kind + " " + h.Start.ToString("0.0") + "-" + h.End.ToString("0.0"))));
            }
        }

        /// <summary>A film for a camera (PretendDevice) that shows nothing but red.</summary>
        /// <param name="times">From when until when it has pictures, in seconds</param>
        static void WriteCamera(Gpu gpu, string path, params double[] times)
        {
            // Few, so that a slow computer has less to do.
            const int Width = 640, Height = 360, Fps = 5;
            double length = times[times.Length - 1];
            byte[] red = new byte[Width * Height * 4];
            for (int i = 0; i < red.Length; i += 4) red[i + 2] = red[i + 3] = 255;
            using (Mp4Writer file = Mp4Writer.Export(path, length, Fps, Fps, false))
            {
                Mp4Writer.Track track = file.AddVideo(VideoCodec.H264, Width, Height);
                using (FrameRenderer renderer = new FrameRenderer(gpu))
                using (Surface drawn = gpu.CreatePicture(red, Width, Height))
                using (VideoEncoder video = new VideoEncoder(gpu, new VideoSettings { Codec = VideoCodec.H264, Width = Width, Height = Height, Fps = Fps, BitRate = 1e6, KeyframeInterval = Fps }, p => file.WriteVideo(track, p)))
                {
                    for (int part = 0; part < times.Length; part += 2)
                        for (double t = times[part]; t < times[part + 1]; t += 1.0 / Fps)
                        {
                            EncoderFrame f = video.Rent(true);
                            lock (gpu.Sync) FrameRenderer.ToNv12(gpu, drawn, f.Luma, f.Chroma);
                            video.Encode(f, (long)(t * RecordingClock.Second));
                        }
                    video.Finish();
                }
                file.Finish(length);
            }
        }

        /// <summary>What is seen where the camera lies</summary>
        enum Seen { Camera, Screen, Nothing }

        /// <summary>
        /// The camera of three streams (one right away, one a second behind, one with the director) is slow, then says nothing for a
        /// while, comes back and is unplugged. Nobody shall look at a frozen face for longer than three seconds, nor at an empty place.
        /// </summary>
        static int SilentCamera()
        {
            const int Width = 640, Height = 360;
            const long Second = RecordingClock.Second, Near = Second;
            int failures = 0;
            string folder = Path.Combine(Path.GetTempPath(), "kadraj-camera-" + Guid.NewGuid().ToString("N")), film = Path.Combine(folder, "kamera.mp4");
            string[] names = { "hemen giden yayında", "bir saniye geriden giden yayında", "yönetmenli yayında" };
            List<KeyValuePair<long, Seen>>[] all = names.Select(n => new List<KeyValuePair<long, Seen>>()).ToArray();
            List<LiveSession> streams = new List<LiveSession>();
            List<long> came = new List<long>();
            List<LayoutPart> parts;
            RecordingClock clock = new RecordingClock();
            Directory.CreateDirectory(folder);
            PretendDevice.KeepsGaps = true;
            try
            {
                // A stream that nobody takes gives up after a while, and a slow computer needs longer than that.
                using (Service service = new Service((s, n) => Take(s)))
                using (Gpu gpu = new Gpu())
                using (Surface screen = gpu.CreatePicture(Enumerable.Repeat((byte)200, Width * Height * 4).ToArray(), Width, Height))
                {
                    WriteCamera(gpu, film, 0, 3, 5.4, 6.2, 13.6, 17.6);
                    Project look = Project.New("Deneme", 1, new ScreenSource { PixelWidth = Width, PixelHeight = Height, Scale = 1 }, new CameraSource { HasVideo = true });
                    using (CameraCapture camera = new CameraCapture("file:" + film, 30))
                    using (CameraPreview watch = new CameraPreview(camera, 90, delegate { lock (came) came.Add(RecordingClock.Now); }))
                        try
                        {
                            clock.Start(RecordingClock.Now);
                            for (int i = 0; i < names.Length; i++)
                            {
                                LiveTarget target = new LiveTarget { Url = service.Url, Key = Key, Name = "Deneme" };
                                LiveSettings s = target.Settings;
                                s.Width = Width;
                                s.Height = Height;
                                // Three at once are enough work for a slow computer.
                                s.Fps = 15;
                                s.Delay = i;
                                s.Directs = i == 2;
                                if (s.Directs) s.Voice = new VoiceLevel { Usual = -28, Loud = -25, Heard = 60 };
                                s.Sounds = new LiveSounds();
                                LiveSession live = new LiveSession(gpu, () => screen, Width, Height, camera, null, clock, look, s, target.All);
                                streams.Add(live);
                                List<KeyValuePair<long, Seen>> seen = all[i];
                                live.Drawn = delegate(Surface canvas, long now, long moment)
                                {
                                    // It lies in the lower right corner, usually 86 pixels wide and 14 away from the edge.
                                    byte[] pixels = gpu.ReadPixels(canvas);
                                    int at = ((Height - 14 - 43) * Width + Width - 14 - 43) * 4;
                                    byte b = pixels[at], g = pixels[at + 1], r = pixels[at + 2];
                                    Seen what = r > 180 && g < 80 && b < 80 ? Seen.Camera : Math.Abs(r - 200) < 12 && Math.Abs(g - 200) < 12 && Math.Abs(b - 200) < 12 ? Seen.Screen : Seen.Nothing;
                                    lock (seen) seen.Add(new KeyValuePair<long, Seen>(moment, what));
                                };
                            }
                            LiveDirector director = streams[2].Director;
                            // Somebody talks all the time, but not from the beginning: it takes a while until a voice is known.
                            float[] piece = new float[480], silence = new float[960];
                            long said = clock.Position(RecordingClock.Now) * 48000 / Second, until = long.MaxValue;
                            for (long begun = said; said < begun + 48000 * 60 && RecordingClock.Now < until; said += 480)
                            {
                                DirectorTest.Voice(piece, said, said < begun + 48000 * 3 / 2 ? 0 : 0.06);
                                while (clock.Position(RecordingClock.Now) < (said + 480) * Second / 48000) Thread.Sleep(3);
                                director.HearComputer(silence, 480, 2, said * Second / 48000);
                                director.HearMicrophone(piece, 480, 1, said * Second / 48000);
                                if (camera.Failure != 0 && until == long.MaxValue) until = RecordingClock.Now + 5 * Second;
                            }
                            failures += Check(until != long.MaxValue, "deneme kamerası çekildi");
                            failures += Check(streams.TrueForAll(s => s.Output.State == LiveState.Live), "üç yayın da sonuna kadar sürdü: " + string.Join(", ", streams.Select(s => s.Output.State)));
                            parts = director.Parts();
                        }
                        finally
                        {
                            foreach (LiveSession s in streams) s.Dispose();
                        }
                }
            }
            finally
            {
                PretendDevice.KeepsGaps = false;
                Directory.Delete(folder, true);
            }

            if (came.Count == 0) return failures + Check(false, "deneme kamerası hiç görüntü vermedi");
            long last = came[came.Count - 1], back = 0, silent = 0;
            for (int i = 1; i < came.Count; i++)
                if (came[i] - came[i - 1] > 4 * Second)
                {
                    silent = came[i - 1] + 3 * Second;
                    back = came[i];
                }
            failures += Check(back > 0, "deneme kamerası bir süre sustu");
            // A busy computer may make a gap longer than it is in the film, and gives the streams a picture later than the test.
            Func<long, bool> isThere = t => t <= last && t - came.LastOrDefault(c => c <= t) <= 3 * Second;
            for (int i = 0; i < names.Length; i++)
            {
                List<KeyValuePair<long, Seen>> seen = all[i].SkipWhile(p => p.Value != Seen.Camera).ToList();
                // Where it changes, a picture more or less does not matter.
                List<KeyValuePair<long, Seen>> clear = seen.Where(p => isThere(p.Key - Near) == isThere(p.Key) && isThere(p.Key) == isThere(p.Key + Near)).ToList();
                Func<long, long, int> between = (a, b) => clear.Count(p => p.Key > a && p.Key < b);
                Func<long, string> at = t => ((t - came[0]) / (double)Second).ToString("0.0");
                List<KeyValuePair<long, Seen>> wrong = clear.FindAll(p => p.Value != (isThere(p.Key) ? Seen.Camera : Seen.Screen));
                int gone = between(silent, back), again = between(back, last), unplugged = between(last, long.MaxValue);
                failures += Check(wrong.Count == 0 && gone >= 3 && again >= 3 && unplugged >= 3, names[i] + " susan kamera kayboluyor, geri gelince görünüyor, çekilince yine kayboluyor (" + clear.Count + " kare, " + wrong.Count + " yanlış):" +
                    string.Concat(seen.Where((p, k) => k == 0 || seen[k - 1].Value != p.Value).Select(p => " " + at(p.Key) + " " + p.Value)) +
                    "; kamerasız " + at(silent) + "-" + at(back) + " (" + gone + " kare), geri (" + again + "), " + at(last) + " sonrası (" + unplugged + ")" + string.Concat(wrong.Select(p => ", yanlış " + at(p.Key) + " " + p.Value)));
            }
            double from = clock.Position(silent) / (double)Second, to = clock.Position(back) / (double)Second;
            return failures + Check(parts.Any(p => p.Start < to - 0.5 && p.End > from + 0.5), "yönetmen o sırada kayıt için sürüyor: " + string.Join(", ", parts.Select(p => p.Start.ToString("0.0") + "-" + p.End.ToString("0.0"))) + "; kamera yok: " + from.ToString("0.0") + "-" + to.ToString("0.0"));
        }

        /// <summary>What the user reads after a recording whose stream did not get to the end.</summary>
        static int ToldAfterwards()
        {
            string title, text, why = Text.Get("Bağlantı koptu ve yayın bitene kadar geri gelmedi.");
            Project p = new Project { Duration = 60 };
            bool isTold = RecordingAlerts.Describe(new RecordingResult { Project = p, LiveProblem = why, LiveBegan = true }, out title, out text);
            int failures = Check(isTold && title == Text.Get("Yayın yarıda kaldı") && text == Text.Format("%@ Kayıt tamam ve kütüphanende.", why), "yarıda kalan yayın: " + title + ": " + text);
            isTold = RecordingAlerts.Describe(new RecordingResult { Project = p, LiveProblem = why, LiveBegan = true, CameraCut = true }, out title, out text);
            return failures + Check(isTold && title == Text.Get("Yayın yarıda kaldı") && text.StartsWith(why) && text.Contains(Text.Get("Kamera görüntün sonuna kadar kaydedilmedi")) && text.Contains(Text.Get("Kamera kayıt sırasında kesildi.")),
                "kesilen kamera yayının arkasında kaybolmuyor: " + title + ": " + text);
        }
    }
}
