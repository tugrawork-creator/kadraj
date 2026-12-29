using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.ExceptionServices;
using System.Threading;
using Kadraj.Capture;
using Kadraj.Live;
using Kadraj.Models;
using Kadraj.Recorder;
using Kadraj.Rendering;

namespace Kadraj.App
{
    /// <summary>
    /// --live-evil: a server on this computer that means harm. It answers as a service does, then sends what no service
    /// sends: objects nested deep enough to fill the stack, long messages, a flood of statuses, a chunk of no size, more
    /// channels than anybody needs, and a refusal with the key and lines in it. Kadraj must not end, must not fill its
    /// memory, and must show the user no more than one line without the key. Nothing leaves this computer.
    /// </summary>
    static partial class LiveEvilTest
    {
        const string Key = "live_123456789_EvilTestKeyAbCdEf";

        public static int Run()
        {
            int failures = 0;
            TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            try
            {
                RtmpAddress address = RtmpAddress.Parse("rtmp://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port + "/app");
                failures += Floods(listener, address);
                failures += Refused(listener, address, "boyu olmayan parça", delegate(Server s) { s.Send(2, 1, BigEndian(0)); });
                // The client has noticed before it sends its next command: then it is the sending that fails, but the reason is the same.
                failures += Refused(listener, address, "komuttan önce gelen bozuk veri", delegate(Server s) { s.Send(2, 1, BigEndian(0)); }, "listening");
                RtmpException refused = Refusal(listener, address, delegate(Server s)
                {
                    s.Asked.WaitOne(5000);
                    s.Command("_result", 1.0, Status("status", "NetConnection.Connect.Success", "Connected"), null);
                    s.Dispose();
                }, "connect accepted");
                failures += Check(refused != null && refused.ClosedAfter == "releaseStream", "komuttan önce kapanan bağlantı: servis kapattı diye bitti");
                failures += Several();
                failures += Rules();
                failures += Slow();
                failures += SlowToAnswer();
                failures += Refused(listener, address, "65 kanal", delegate(Server s)
                {
                    for (int channel = 3; channel < 3 + 65; channel++) s.Send(channel, 20, Amf((object)null));
                });
                failures += Returns();
            }
            finally
            {
                listener.Stop();
            }
            Console.WriteLine(failures == 0 ? "TÜMÜ GEÇTİ" : failures + " SORUN");
            return failures == 0 ? 0 : 1;
        }

        /// <summary>A connection that is published, then flooded; ends with a refusal that repeats the key.</summary>
        static int Floods(TcpListener listener, RtmpAddress address)
        {
            int failures = 0;
            Server server = null;
            Thread accept = new Thread(delegate()
            {
                server = new Server(listener);
                server.Send(2, 1, BigEndian(0xFFFFFF));   // every message in one chunk
                server.Command("_result", 1.0, Status("status", "NetConnection.Connect.Success", "Connected"), null);
                server.Command("_result", 4.0, null, 1.0);
                server.Command("onStatus", 0.0, null, Status("status", "NetStream.Publish.Start", "Publishing"));
            }) { IsBackground = true };
            accept.Start();
            RtmpClient client = RtmpClient.Publish(address, Key, 5000);
            accept.Join();
            try
            {
                long before = Memory();
                Stopwatch flood = Stopwatch.StartNew();
                byte[] status = server.Message(3, 20, Amf("onStatus", 0.0, null, Status("status", "NetStream.Data.Junk", "Junk")));
                for (int i = 0; i < 200000; i++) server.Write(status);
                failures += Check(server.Ping(), "200.000 durum okundu (" + flood.ElapsedMilliseconds + " ms)");
                long grown = Memory() - before;
                failures += Check(grown < 4 << 20, "bellek " + (grown >> 10) + " KB büyüdü, 4 MB'tan az");

                Stopwatch deep = Stopwatch.StartNew();
                server.Send(3, 20, Nested(20000));    // under 64 KB: read, and the nesting stops it
                server.Send(3, 20, Nested(100000));   // 300 KB: read past
                failures += Check(server.Ping(), "20.000 ve 100.000 kat iç içe nesne okundu (" + deep.ElapsedMilliseconds + " ms)");
                failures += Check(client.Failure == null, "bağlantı ayakta" + (client.Failure != null ? ": " + client.Failure : ""));

                server.Command("onStatus", 0.0, null, Status("error", "NetStream.Publish.BadName", "Bad name\r\nfor " + Key + "\u202E" + new string('x', 400)));
                Stopwatch wait = Stopwatch.StartNew();
                while (client.Failure == null && wait.ElapsedMilliseconds < 5000) Thread.Sleep(20);
                string said = client.Failure ?? "";
                Console.WriteLine("  Servisin sözü: " + said.Length + " harf");
                failures += Check(said.Length > 0, "ret fark edildi");
                failures += Check(!said.Contains(Key) && said.Contains("••••"), "anahtar gizli");
                failures += Check(said.IndexOfAny(new[] { '\r', '\n', '\u202E' }) < 0 && said.Length <= 161, "tek satır, en çok 160 harf");
            }
            finally
            {
                client.Dispose();
                server.Dispose();
            }
            return failures;
        }

        /// <summary>
        /// One stream for three services: one takes it, one refuses the key, and at the third nobody is at home. The first must
        /// not notice the others. Then its connection breaks, and it gets the stream back.
        /// </summary>
        static int Several()
        {
            int failures = 0;
            TcpListener good = new TcpListener(IPAddress.Loopback, 0), strict = new TcpListener(IPAddress.Loopback, 0);
            good.Start();
            strict.Start();
            List<Server> taken = new List<Server>();
            Thread takes = new Thread(delegate()
            {
                try
                {
                    while (true)
                    {
                        Server s = new Server(good);
                        lock (taken) taken.Add(s);
                        Welcome(s);
                        s.Command("onStatus", 0.0, null, Status("status", "NetStream.Publish.Start", "Publishing"));
                    }
                }
                catch (Exception)
                {
                    // The listener was stopped.
                }
            }) { IsBackground = true }, refuses = new Thread(delegate()
            {
                try
                {
                    Server s = new Server(strict);
                    Welcome(s);
                    // As a service does: after it was asked for the stream (connect, releaseStream, FCPublish, createStream, publish).
                    SpinWait.SpinUntil(() => s.Commands >= 5, 5000);
                    s.Command("onStatus", 0.0, null, Status("error", "NetStream.Publish.BadName", "Bad name"));
                }
                catch (Exception)
                {
                    // The listener was stopped.
                }
            }) { IsBackground = true };
            takes.Start();
            refuses.Start();
            const int Width = 320, Height = 180;
            LiveTarget[] targets =
            {
                new LiveTarget { Url = "rtmp://127.0.0.1:" + ((IPEndPoint)good.LocalEndpoint).Port + "/app", Key = Key, Name = "Alan" },
                new LiveTarget { Url = "rtmp://127.0.0.1:" + ((IPEndPoint)strict.LocalEndpoint).Port + "/app", Key = Key, Name = "Reddeden" },
                new LiveTarget { Url = "rtmp://127.0.0.1:9/app", Key = Key, Name = "Olmayan" }
            };
            Project look = RecordingRebuilder.MakeProject(Guid.NewGuid(), Timestamp.Now, 1, new ScreenSource { PixelWidth = Width, PixelHeight = Height, Scale = 1 }, null, new RecordingEvents());
            using (Gpu gpu = new Gpu())
            using (Surface screen = gpu.CreatePicture(new byte[Width * Height * 4], Width, Height))
            using (LiveSession live = new LiveSession(gpu, delegate { return screen; }, Width, Height, null, null, null, look, new LiveSettings { Width = Width, Height = Height, VideoBitRate = 1e6 }, targets))
            {
                LiveOutputs o = live.Output;
                Thread.Sleep(8500);
                Server first;
                lock (taken) first = taken.Count > 0 ? taken[0] : null;
                LivePart[] parts = o.Parts;
                failures += Check(first != null && first.Pictures > 100, "alan servise " + (first == null ? 0 : first.Pictures) + " resim ulaştı");
                // Every two seconds one, and one to begin with
                failures += Check(first != null && first.Keys <= 7, "ulaşılamayan servis ötekine fazladan anahtar kare yaptırmıyor: " + (first == null ? 0 : first.Keys));
                failures += Check(parts[0].State == LiveState.Live && parts[1].State == LiveState.Failed && parts[2].State == LiveState.Connecting && o.State == LiveState.Live,
                    "her servisin durumu ayrı: " + string.Join(", ", Array.ConvertAll(parts, p => p.Name + " " + p.State)));
                failures += Check(o.Failure != null && !o.Failure.Contains("Alan") && o.Failure.Contains("Reddeden: ") && o.Failure.Contains("Olmayan: ") && o.GoesOn, "kimin almadığı söyleniyor");
                if (first != null) first.Dispose();
                Stopwatch wait = Stopwatch.StartNew();
                Server second = null;
                while ((second == null || second.Pictures < 30) && wait.ElapsedMilliseconds < 12000)
                {
                    Thread.Sleep(50);
                    lock (taken) second = taken.Count > 1 ? taken[1] : null;
                }
                failures += Check(second != null && second.Pictures >= 30 && second.StartsWithKey, "bağlantısı kopan servis yayını anahtar kareyle geri aldı (" + wait.ElapsedMilliseconds + " ms)");
                Stopwatch end = Stopwatch.StartNew();
                live.Finish();
                failures += Check(end.ElapsedMilliseconds < 8000 && o.Parts[0].State == LiveState.Ended, "hepsiyle birlikte " + end.ElapsedMilliseconds + " ms içinde bitti");
            }
            good.Stop();
            strict.Stop();
            lock (taken) foreach (Server s in taken) s.Dispose();
            return failures;
        }

        /// <summary>LiveQuality alone, with a connection that is worked out: so much comes in, so much goes out, the rest waits.</summary>
        static int Rules()
        {
            int failures = 0;
            const double Full = 6e6;
            const long Step = RecordingClock.Second / 4;
            // Bits a second that get through, by the second
            Func<Func<double, double>, double, Func<double, double>, Drive> drive = delegate(Func<double, double> line, double seconds, Func<double, double> other)
            {
                LiveQuality q = new LiveQuality(Full);
                Drive d = new Drive();
                // Quarters of a second of the stream, each with the bits it was made with
                List<double> waits = new List<double>(), waitsToo = new List<double>();
                for (long now = 0; now < seconds * RecordingClock.Second; now += Step)
                {
                    double t = now / (double)RecordingClock.Second;
                    double ms = Send(waits, q.Rate / 4, line(t) / 4), too = other != null ? Send(waitsToo, q.Rate / 4, other(t) / 4) : ms;
                    d.Worst = Math.Max(d.Worst, Math.Max(ms, too));
                    if (Math.Max(ms, too) > 3000) { d.Lost++; waits.Clear(); waitsToo.Clear(); }
                    if (q.Follow(now, (long)Math.Max(ms, too), (long)Math.Min(ms, too), Math.Min(q.Rate, other != null ? Math.Min(line(t), other(t)) : line(t)))) d.Changes++;
                    d.Least = Math.Min(d.Least, q.Rate);
                    d.End = q.Rate;
                }
                return d;
            };
            Drive good = drive(t => 20e6, 600, null);
            failures += Check(good.Changes == 0 && good.End == Full, "hızlı bağlantıda kalite hiç değişmiyor");
            Drive hiccup = drive(t => t > 30 && t < 30.5 ? 0 : 20e6, 120, null);
            failures += Check(hiccup.Changes == 0, "yarım saniyelik takılma kaliteyi düşürmüyor");
            Drive slow = drive(t => t < 20 ? 20e6 : 3.5e6, 600, null);
            failures += Check(slow.Lost == 0 && slow.End <= 3.5e6 * 1.3 && slow.End > 1.5e6, "yavaşlayan bağlantıda kare atılmıyor: en çok " + slow.Worst.ToString("0") + " ms bekledi, sonda " + (slow.End / 1e6).ToString("0.0") + " Mb/sn");
            failures += Check(slow.Changes <= 24, "yavaş bağlantıda on dakikada " + slow.Changes + " değişiklik");
            Drive fall = drive(t => t < 20 ? 20e6 : 1.8e6, 120, null);
            failures += Check(fall.Lost == 0, "üçte birine düşen bağlantıda kare atılmıyor: en çok " + fall.Worst.ToString("0") + " ms bekledi");
            Drive back = drive(t => t > 20 && t < 60 ? 2.5e6 : 20e6, 240, null);
            failures += Check(back.Least < 3e6 && back.End == Full, "bağlantı düzelince kalite geri geliyor");
            Drive dead = drive(t => 0.2e6, 120, null);
            failures += Check(dead.End == Full * LiveQuality.Least, "çok yavaş bağlantıda " + (dead.End / 1e6).ToString("0.0") + " Mb/sn altına inmiyor");
            Drive one = drive(t => 20e6, 120, t => 0.2e6);
            failures += Check(one.End == Full * LiveQuality.LeastForOne, "iki servisten yalnızca biri yavaşsa öteki en az yarısını alıyor");
            LiveQuality away = new LiveQuality(Full);
            bool changed = false;
            for (long now = 0; now < 60 * RecordingClock.Second; now += Step) changed |= away.Follow(now, -1, -1, 0);
            failures += Check(!changed, "bağlantı yokken kalite değişmiyor");
            return failures;
        }

        /// <summary>A quarter of a second more waits, and as much goes out as the line carries. How long what is left lasts, ms.</summary>
        static double Send(List<double> waits, double bits, double carries)
        {
            waits.Add(bits);
            while (waits.Count > 0 && carries > 0)
            {
                double part = Math.Min(waits[0], carries);
                carries -= part;
                waits[0] -= part;
                if (waits[0] < 1) waits.RemoveAt(0);
            }
            return waits.Count * 250;
        }

        /// <summary>What a worked out connection did.</summary>
        sealed class Drive
        {
            public int Changes, Lost;
            public double Worst, Least = double.MaxValue, End;
        }

        /// <summary>A whole stream of a restless picture over a connection that carries less than half of it: it must get smaller.</summary>
        static int Slow()
        {
            const int Width = 640, Height = 360;
            int failures = 0;
            TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Server.ReceiveBufferSize = 1 << 15;
            listener.Start();
            Server server = null;
            new Thread(delegate()
            {
                try
                {
                    server = new Server(listener);
                    Welcome(server);
                    server.Command("onStatus", 0.0, null, Status("status", "NetStream.Publish.Start", "Publishing"));
                }
                catch (Exception)
                {
                    // The listener was stopped.
                }
            }) { IsBackground = true }.Start();
            Project look = RecordingRebuilder.MakeProject(Guid.NewGuid(), Timestamp.Now, 1, new ScreenSource { PixelWidth = Width, PixelHeight = Height, Scale = 1 }, null, new RecordingEvents());
            LiveTarget target = new LiveTarget { Url = "rtmp://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port + "/app", Key = Key, Name = "Yavaş" };
            using (Gpu gpu = new Gpu())
            {
                Surface[] noise = Noise(gpu, Width, Height);
                int n = 0;
                using (LiveSession live = new LiveSession(gpu, delegate { return noise[n++ % noise.Length]; }, Width, Height, null, null, null, look, new LiveSettings { Width = Width, Height = Height, VideoBitRate = 6e6 }, new[] { target }))
                {
                    Thread.Sleep(3000);
                    long first = live.Output.BytesSent;
                    Thread.Sleep(3000);
                    double before = (live.Output.BytesSent - first) * 8 / 3e6;
                    bool wasLowered = live.IsLowered;
                    if (server != null) server.Speed = 2.5e6 / 8;
                    Stopwatch wait = Stopwatch.StartNew();
                    while (!live.IsLowered && wait.ElapsedMilliseconds < 10000) Thread.Sleep(50);
                    long lowered = wait.ElapsedMilliseconds;
                    Thread.Sleep(12000);
                    if (server != null) server.Speed = 0;
                    // All that waited is gone, and what comes now is as much as the encoder makes.
                    Thread.Sleep(2500);
                    first = live.Output.BytesSent;
                    Thread.Sleep(3000);
                    double after = (live.Output.BytesSent - first) * 8 / 3e6;
                    failures += Check(before > 4 && !wasLowered, "hızlı bağlantıda yayın " + before.ToString("0.0") + " Mb/sn");
                    failures += Check(lowered < 10000, "bağlantı yavaşlayınca kalite " + lowered + " ms sonra düştü");
                    failures += Check(after < before * 0.75 && after > 0.5, "kodlayıcı gerçekten daha az veri üretiyor: " + after.ToString("0.0") + " Mb/sn");
                    failures += Check(live.Output.DroppedPictures < 60, live.Output.DroppedPictures + " kare gitmedi, sonda " + live.Output.Behind + " ms bekliyor");
                    live.Finish();
                }
                foreach (Surface s in noise) s.Dispose();
            }
            listener.Stop();
            if (server != null) server.Dispose();
            return failures;
        }

        /// <summary>Pictures that no encoder can make small</summary>
        static Surface[] Noise(Gpu gpu, int width, int height)
        {
            Random random = new Random(7);
            Surface[] noise = new Surface[8];
            for (int i = 0; i < noise.Length; i++)
            {
                byte[] pixels = new byte[width * height * 4];
                random.NextBytes(pixels);
                noise[i] = gpu.CreatePicture(pixels, width, height);
            }
            return noise;
        }

        /// <summary>What has waited for the connection says nothing about how fast it is.</summary>
        static int SlowToAnswer()
        {
            const int Width = 640, Height = 360;
            using (Service service = new Service(delegate(Server s, int n)
            {
                Thread.Sleep(2600);
                // A little more than the stream needs
                s.Speed = 9e6 / 8;
                Take(s);
            }))
            using (Gpu gpu = new Gpu())
            {
                Surface[] noise = Noise(gpu, Width, Height);
                int n = 0;
                Project look = RecordingRebuilder.MakeProject(Guid.NewGuid(), Timestamp.Now, 1, new ScreenSource { PixelWidth = Width, PixelHeight = Height, Scale = 1 }, null, new RecordingEvents());
                using (LiveSession live = new LiveSession(gpu, () => noise[n++ % noise.Length], Width, Height, null, null, null, look, new LiveSettings { Width = Width, Height = Height, VideoBitRate = 6e6 }, new[] { new LiveTarget { Url = service.Url, Key = Key, Name = "Geç" } }))
                {
                    bool began = SpinUntil(() => live.Output.State == LiveState.Live, 10000), wasLowered = SpinUntil(() => live.IsLowered, 2500);
                    live.Finish();
                    foreach (Surface s in noise) s.Dispose();
                    return Check(began && !wasLowered && service.Last.Pictures > 0, "servis geç yanıt verince yayın kalitesi düşmüyor");
                }
            }
        }

        static void Welcome(Server s)
        {
            s.Command("_result", 1.0, Status("status", "NetConnection.Connect.Success", "Connected"), null);
            s.Command("_result", 4.0, null, 1.0);
        }

        /// <summary>A connection that the server breaks before it answers: connecting must end with "broken".</summary>
        static int Refused(TcpListener listener, RtmpAddress address, string what, Action<Server> harm, string waitsAt = null)
        {
            RtmpException refused = Refusal(listener, address, harm, waitsAt);
            return Check(refused != null && refused.IsBroken, what + ": bağlantı bozuk veri diye bitti");
        }

        /// <summary>What the client says about it; null: nothing, or something else.</summary>
        /// <param name="waitsAt">At this step of connecting (RtmpClient.Trace) it goes on only when it has noticed the harm; null: it never waits.</param>
        static RtmpException Refusal(TcpListener listener, RtmpAddress address, Action<Server> harm, string waitsAt = null)
        {
            Thread reader = null;
            ManualResetEvent stumbled = new ManualResetEvent(false);
            // The thread of the client that reads stumbles over the harm, and ends as soon as it has told the others.
            EventHandler<FirstChanceExceptionEventArgs> notices = delegate
            {
                if (Thread.CurrentThread.Name != "RTMP") return;
                reader = Thread.CurrentThread;
                stumbled.Set();
            };
            if (waitsAt != null)
            {
                AppDomain.CurrentDomain.FirstChanceException += notices;
                RtmpClient.Trace = delegate(string step) { if (step == waitsAt && stumbled.WaitOne(5000)) reader.Join(5000); };
            }
            Server server = null;
            Thread accept = new Thread(delegate()
            {
                server = new Server(listener);
                harm(server);
            }) { IsBackground = true };
            accept.Start();
            RtmpException refused = null;
            try
            {
                RtmpClient.Publish(address, Key, 5000).Dispose();
            }
            catch (RtmpException e)
            {
                refused = e;
            }
            catch (Exception e)
            {
                Console.WriteLine("  " + e.GetType().Name + ": " + e.Message);
            }
            finally
            {
                if (waitsAt != null)
                {
                    RtmpClient.Trace = null;
                    AppDomain.CurrentDomain.FirstChanceException -= notices;
                }
            }
            accept.Join();
            if (server != null) server.Dispose();
            return refused;
        }

        static long Memory()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            return GC.GetTotalMemory(true);
        }

        static int Check(bool ok, string what)
        {
            Console.WriteLine((ok ? "  tamam: " : "  HATA: ") + what);
            return ok ? 0 : 1;
        }

        static Dictionary<string, object> Status(string level, string code, string description)
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["level"] = level;
            d["code"] = code;
            d["description"] = description;
            return d;
        }

        static byte[] Amf(params object[] values)
        {
            MemoryStream m = new MemoryStream();
            foreach (object v in values) Kadraj.Live.Amf.Write(m, v);
            return m.ToArray();
        }

        /// <summary>"onStatus", then an object in an object, so many times.</summary>
        static byte[] Nested(int levels)
        {
            MemoryStream m = new MemoryStream();
            byte[] head = Amf("onStatus", 0.0, null);
            m.Write(head, 0, head.Length);
            m.WriteByte(3);
            for (int i = 0; i < levels; i++) { m.WriteByte(0); m.WriteByte(0); m.WriteByte(3); }
            return m.ToArray();
        }

        static byte[] BigEndian(int v)
        {
            return new[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v };
        }

        /// <summary>One connection of the server: what it sends goes in one chunk; what the client sends is read.</summary>
        sealed class Server : IDisposable
        {
            readonly TcpClient tcp;
            readonly NetworkStream stream;
            readonly AutoResetEvent pong = new AutoResetEvent(false);
            /// <summary>A command has come.</summary>
            public readonly AutoResetEvent Asked = new AutoResetEvent(false);
            /// <summary>Of the stream, by now</summary>
            public volatile int Pictures, Keys, Commands;
            public volatile bool StartsWithKey;
            /// <summary>Bytes a second that are taken; 0: all that come.</summary>
            public double Speed { set { Interlocked.Exchange(ref speed, value); } }
            double speed;

            public Server(TcpListener listener)
            {
                tcp = listener.AcceptTcpClient();
                stream = tcp.GetStream();
                Read(1537);                                   // C0, C1
                byte[] answer = new byte[1 + 1536 + 1536];    // S0, S1, S2
                answer[0] = 3;
                stream.Write(answer, 0, answer.Length);
                Read(1536);                                   // C2
                new Thread(Listen) { IsBackground = true, Name = "Evil server" }.Start();
            }

            byte[] Read(int count)
            {
                byte[] b = new byte[count];
                for (int at = 0; at < count; )
                {
                    int n = stream.Read(b, at, count - at);
                    if (n <= 0) throw new IOException("The client closed the connection");
                    at += n;
                }
                return b;
            }

            /// <summary>The client's messages: a full header, then continuations. Only a ping's answer matters here.</summary>
            void Listen()
            {
                try
                {
                    int chunk = 128;
                    Stopwatch watch = Stopwatch.StartNew();
                    double owed = 0;
                    Dictionary<int, int> length = new Dictionary<int, int>(), type = new Dictionary<int, int>();
                    Dictionary<int, MemoryStream> body = new Dictionary<int, MemoryStream>();
                    while (true)
                    {
                        byte first = Read(1)[0];
                        int format = first >> 6, channel = first & 0x3F;
                        if (format == 0)
                        {
                            byte[] h = Read(11);
                            length[channel] = h[3] << 16 | h[4] << 8 | h[5];
                            type[channel] = h[6];
                            body[channel] = new MemoryStream();
                        }
                        MemoryStream m = body[channel];
                        int part = Math.Min(chunk, length[channel] - (int)m.Length);
                        m.Write(Read(part), 0, part);
                        double slow = Interlocked.CompareExchange(ref speed, 0, 0);
                        if (slow > 0)
                        {
                            // While nothing comes, nothing is saved up for later.
                            owed = Math.Max(owed, watch.Elapsed.TotalSeconds - 0.1) + part / slow;
                            double sleeps = owed - watch.Elapsed.TotalSeconds;
                            if (sleeps > 0.02) Thread.Sleep((int)(sleeps * 1000));
                        }
                        else owed = watch.Elapsed.TotalSeconds;
                        if (m.Length < length[channel]) continue;
                        byte[] message = m.ToArray();
                        m.SetLength(0);
                        if (type[channel] == 1) chunk = message[0] << 24 | message[1] << 16 | message[2] << 8 | message[3];
                        else if (type[channel] == 4 && message.Length >= 2 && message[1] == 7) pong.Set();
                        else if (type[channel] == 20)
                        {
                            Commands++;
                            Asked.Set();
                        }
                        else if (type[channel] == 9 && message.Length > 1 && message[1] == 1)
                        {
                            bool isKey = message[0] >> 4 == 1;
                            if (Pictures == 0) StartsWithKey = isKey;
                            if (isKey) Keys++;
                            Pictures++;
                        }
                    }
                }
                catch (Exception)
                {
                    // The client went away.
                }
            }

            public byte[] Message(int channel, int type, byte[] body)
            {
                MemoryStream m = new MemoryStream();
                if (channel < 64) m.WriteByte((byte)channel);
                else
                {
                    m.WriteByte(0);
                    m.WriteByte((byte)(channel - 64));
                }
                m.Write(new byte[] { 0, 0, 0, (byte)(body.Length >> 16), (byte)(body.Length >> 8), (byte)body.Length, (byte)type, 0, 0, 0, 0 }, 0, 11);
                m.Write(body, 0, body.Length);
                return m.ToArray();
            }

            public void Write(byte[] message)
            {
                stream.Write(message, 0, message.Length);
            }

            public void Send(int channel, int type, byte[] body)
            {
                Write(Message(channel, type, body));
            }

            public void Command(params object[] values)
            {
                Send(3, 20, Amf(values));
            }

            /// <summary>The client answers a ping after all that came before it: true when it did.</summary>
            public bool Ping()
            {
                Send(2, 4, new byte[] { 0, 6, 0, 0, 0, 1 });
                return pong.WaitOne(30000);
            }

            public void Dispose()
            {
                try { tcp.Close(); } catch (Exception) { }
            }

            /// <summary>Ends the connection without a goodbye, as a server that crashes.</summary>
            public void Reset()
            {
                try { tcp.LingerState = new LingerOption(true, 0); } catch (Exception) { }
                Dispose();
            }
        }
    }
}
