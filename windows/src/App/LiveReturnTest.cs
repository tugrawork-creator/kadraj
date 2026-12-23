using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using Kadraj.Capture;
using Kadraj.Live;
using Kadraj.Media;
using Kadraj.Models;
using Kadraj.Recorder;
using Kadraj.Rendering;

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
            long held = LiveOutput.QuickEnd, refused = LiveOutput.MostRefused;
            LiveOutput.QuickEnd = RecordingClock.Second;
            LiveOutput.MostRefused = 5 * RecordingClock.Second;
            try
            {
                Func<int>[] all = { TakenBack, NotTakenBack, NeverTaken, HungUp, EndedTooSoon, LateBeginning, FirstPicture };
                Thread[] threads = Array.ConvertAll(all, delegate(Func<int> one)
                {
                    Thread t = new Thread(delegate() { int n = one(); Interlocked.Add(ref failures, n); }) { IsBackground = true };
                    t.SetApartmentState(ApartmentState.MTA);
                    t.Start();
                    return t;
                });
                foreach (Thread t in threads) t.Join();
            }
            finally
            {
                LiveOutput.QuickEnd = held;
                LiveOutput.MostRefused = refused;
            }
            long thirtyHours = 30 * 3600L;
            return failures + Check(RecordingClock.Time(thirtyHours * Stopwatch.Frequency) == thirtyHours * RecordingClock.Second, "30 saatlik yayında saat doğru");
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
    }
}
