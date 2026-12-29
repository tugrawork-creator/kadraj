using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Threading;
using Kadraj.App;
using Kadraj.Capture;
using Kadraj.Media;
using Kadraj.Shield;

namespace Kadraj.Live
{
    sealed class LiveSettings
    {
        /// <summary>The stream zooms in where the user clicks, as the editor does after a recording.</summary>
        public bool ZoomOnClick = true;
        /// <summary>So far the stream is behind the screen (seconds, at most LongestDelay). What happens meanwhile is known before a picture is sent.</summary>
        public double Delay;
        public const double LongestDelay = 3;
        /// <summary>The camera comes forward and goes back by itself, see LiveDirector. The stream is a second behind the screen for it.</summary>
        public bool Directs;
        /// <summary>While it runs the user would rather have their own look. Any thread.</summary>
        public volatile bool IsDirectorOff;
        /// <summary>What is known about the user's voice from earlier, for the director</summary>
        public VoiceLevel Voice;
        /// <summary>What a stream may show; null: everything. With it the stream is as far behind the screen as the shield needs (StreamShield.Delay).</summary>
        public ShieldRules Shield;
        /// <summary>What the viewers hear; null: everything that is recorded.</summary>
        public LiveSounds Sounds;
        /// <summary>Shows the user what is sent; null: nobody will want to see it.</summary>
        public LiveMirror Mirror;
        public int Width, Height, Fps = 30, AudioBitRate = 160000, Channels = 2;
        public double VideoBitRate = 6e6;
    }

    /// <summary>Where a recording is streamed to. The key is a secret: it is never written into a file or a log.</summary>
    sealed class LiveTarget
    {
        public string Url, Key;
        /// <summary>Of the service, for the user.</summary>
        public string Name = "";
        public LiveSettings Settings = new LiveSettings { Width = 1920, Height = 1080, Fps = 30, VideoBitRate = 6e6 };
        /// <summary>The same stream goes to these as well, at the same time. Their Settings do not count.</summary>
        public LiveTarget[] Also = new LiveTarget[0];

        public LiveTarget[] All { get { return new[] { this }.Concat(Also).ToArray(); } }
        /// <summary>Of all services</summary>
        public string Names { get { return string.Join(" + ", All.Select(t => t.Name)); } }

        /// <summary>For tests: nobody is at home at this address.</summary>
        internal static LiveTarget Nobody { get { return new LiveTarget { Url = "rtmp://127.0.0.1:9/live", Key = "test", Name = "Deneme" }; } }
    }

    enum LiveState { Connecting, Live, Reconnecting, Ended, Failed }

    /// <summary>
    /// Takes the packets of the encoders (on their threads) and sends them to the service on a thread of its own, so that
    /// a slow network never holds up the encoders or the recording on disk.
    ///
    /// - When the network cannot keep up and more than MostBehind waits, pictures are dropped up to the next key picture;
    ///   sound is never dropped. WantsKey tells the encoder to make one soon.
    /// - When the connection is lost, it connects again by itself, with growing pauses, and goes on with the next key
    ///   picture. Times go on where they were, so the service sees one stream.
    /// - A service that refuses the key (or the stream) ends it: trying again would not help. Not so when it had taken the
    ///   stream before: then it may still take the lost connection for a running stream, and is asked again for a while.
    /// </summary>
    sealed class LiveOutput : IDisposable
    {
        const long MostBehind = 3000;   // ms
        const int Timeout = 10000;

        sealed class Item { public bool Video, Key; public byte[] Data; public int Length; public long Ms; }

        readonly RtmpAddress address;
        readonly string key;
        readonly LiveSettings settings;
        readonly Queue<Item> queue = new Queue<Item>();
        readonly object gate = new object();
        readonly Thread worker;
        byte[] videoConfiguration, audioConfiguration, converted = new byte[1 << 16];
        long start = -1, lastVideoMs = -1;
        /// <summary>A stream that ends sooner than this after it began was probably not wanted by the service.</summary>
        internal static long QuickEnd = 5 * RecordingClock.Second;
        /// <summary>A service that had the stream and does not take it back for so long will not take it back.</summary>
        internal static long MostRefused = 180 * RecordingClock.Second;
        /// <summary>
        /// A service that has been away for so long when the stream ends did not get it to the end. A shorter break would have
        /// mended itself, or the user has ended the stream on the page of the service first.
        /// </summary>
        internal static long LongAway = 30 * RecordingClock.Second;
        /// <summary>Longest pauses between two attempts (ms), before the stream ever began and afterwards</summary>
        const int LongestFirst = 4000, Longest = 15000;
        /// <summary>A stream that could not begin for so long will not begin by waiting: the user should hear why.</summary>
        internal static long GiveUp = 20 * RecordingClock.Second;
        bool stopping, droppingVideo = true;
        volatile bool wantsKey = true;
        volatile LiveState state = LiveState.Connecting;
        volatile string problem;
        /// <summary>Why nothing more comes from Kadraj itself (Abandon); null: it goes on. Then it does not matter how the connection is.</summary>
        volatile string abandoned;
        /// <summary>When the connection was lost the last time, 100 ns (RecordingClock.Now); 0: never.</summary>
        long awaySince;
        RtmpClient client;
        // Only for the worker
        bool wasHeld, hasSent;
        long refusedSince;
        int pause = 1000;

        /// <summary>Since the first picture went out</summary>
        public int DroppedPictures { get; private set; }
        public int Reconnects { get; private set; }
        /// <summary>The service took the stream at least once.</summary>
        public bool Began { get; private set; }
        public long BytesSent { get { RtmpClient c = client; return sentBefore + (c != null ? c.BytesSent : 0); } }
        long sentBefore;
        /// <summary>How far the stream lags behind the encoders, ms.</summary>
        public long Behind { get { lock (gate) return Span(); } }
        public LiveState State { get { return abandoned != null ? LiveState.Failed : state; } }
        /// <summary>The service's own words when it refused, or why the connection was lost.</summary>
        public string Problem { get { return abandoned ?? problem; } }
        /// <summary>The service had the stream, but has been away for a while now (LongAway).</summary>
        public bool IsAway { get { return State == LiveState.Reconnecting && RecordingClock.Now - Interlocked.Read(ref awaySince) >= LongAway; } }

        /// <summary>
        /// True until a key picture went out after a start, a reconnect or dropped pictures; reading it does not reset it.
        /// While nobody is connected, nobody needs one.
        /// </summary>
        public bool WantsKey { get { return wantsKey && state == LiveState.Live; } }

        public LiveOutput(RtmpAddress address, string key, LiveSettings settings, byte[] audioSpecificConfig)
        {
            this.address = address;
            this.key = key;
            this.settings = settings;
            audioConfiguration = audioSpecificConfig;
            worker = new Thread(Work) { IsBackground = true, Name = "Live" };
            worker.Start();
        }

        /// <summary>From the thread of the video encoder. The packet's memory is reused afterwards, so it is copied.</summary>
        public void AddVideo(Packet p)
        {
            bool isKey;
            byte[] configuration;
            int length = Bitstream.ToLengthPrefixed(p, VideoCodec.H264, ref converted, out isKey, out configuration);
            byte[] data = new byte[length];
            Buffer.BlockCopy(converted, 0, data, 0, length);
            lock (gate)
            {
                if (configuration != null) videoConfiguration = configuration;
                // Services want the pictures in order, each one later than the one before.
                long ms = Math.Max(Milliseconds(p.Time), lastVideoMs + 1);
                lastVideoMs = ms;
                Add(new Item { Video = true, Key = isKey || p.IsKey, Data = data, Length = length, Ms = ms });
            }
        }

        /// <param name="firstSample">Number of the first sample at 48 kHz, as AudioEncoder gives it</param>
        public void AddAudio(byte[] data, long firstSample)
        {
            byte[] copy = (byte[])data.Clone();
            lock (gate) Add(new Item { Data = copy, Length = copy.Length, Ms = Milliseconds(firstSample * 10000000L / AudioEncoder.Rate) });
        }

        long Milliseconds(long time100ns)
        {
            if (start < 0) start = time100ns;
            return Math.Max(0, (time100ns - start) / 10000);
        }

        void Add(Item item)
        {
            if (stopping) return;
            queue.Enqueue(item);
            if (Span() > MostBehind)
            {
                // Keep the sound, give up the pictures that wait; the next key picture starts again.
                Item[] all = queue.ToArray();
                queue.Clear();
                foreach (Item i in all)
                {
                    if (i.Video) Drop();
                    else queue.Enqueue(i);
                }
                droppingVideo = true;
                wantsKey = true;
            }
            Monitor.PulseAll(gate);
        }

        void Drop()
        {
            if (hasSent) DroppedPictures++;
        }

        /// <summary>What waits is too old by now. With the gate held.</summary>
        void Forget()
        {
            foreach (Item i in queue) if (i.Video) Drop();
            queue.Clear();
        }

        void Fail(string why)
        {
            problem = why;
            state = LiveState.Failed;
            lock (gate)
            {
                stopping = true;
                queue.Clear();
            }
        }

        /// <summary>There is nothing more to send: the stream ends as failed, whatever the connection does. Any thread; does not wait for it.</summary>
        public void Abandon(string why)
        {
            lock (gate)
            {
                if (stopping) return;
                abandoned = why;
                stopping = true;
                queue.Clear();
                Monitor.PulseAll(gate);
            }
        }

        /// <summary>
        /// The service does not want the stream. Whether it is worth asking again: it had the stream before, so address and key
        /// are right, but it may not have noticed yet that the last connection is gone.
        /// </summary>
        bool MayAskAgain()
        {
            if (!wasHeld) return false;
            long now = RecordingClock.Now;
            if (refusedSince == 0) refusedSince = now;
            return now - refusedSince < MostRefused;
        }

        /// <summary>The pause before the next attempt, longer every time. False: the stream is to end.</summary>
        bool Rest()
        {
            int ms = Began ? pause : Math.Min(pause, LongestFirst);
            pause = Math.Min(pause * 2, Longest);
            long until = RecordingClock.Now + ms * 10000L;
            lock (gate)
            {
                // Every picture and every sound wakes this thread.
                for (long left = ms; left > 0 && !stopping; left = (until - RecordingClock.Now + 9999) / 10000) Monitor.Wait(gate, (int)left);
                Forget();
                return !stopping;
            }
        }

        long Span()
        {
            if (queue.Count == 0) return 0;
            long first = long.MaxValue, last = 0;
            foreach (Item i in queue)
            {
                if (i.Ms < first) first = i.Ms;
                if (i.Ms > last) last = i.Ms;
            }
            return last - first;
        }

        void Work()
        {
            int quickEnds = 0;
            long publishedAt = 0, firstTry = RecordingClock.Now;
            while (true)
            {
                lock (gate) if (stopping && queue.Count == 0) break;
                if (client == null || client.Failure != null)
                {
                    if (client != null)
                    {
                        problem = client.Failure;
                        sentBefore += client.BytesSent;
                        client.Dispose();
                        client = null;
                        Reconnects++;
                        // One that comes back only for a moment was away all the time.
                        if (awaySince == 0 || RecordingClock.Now - publishedAt >= QuickEnd) Interlocked.Exchange(ref awaySince, RecordingClock.Now);
                        state = LiveState.Reconnecting;
                        lock (gate) { droppingVideo = true; wantsKey = true; }
                        // Some services take a wrong key and close the connection right after: asking again and again
                        // changes nothing, and they might count it against the user.
                        if (RecordingClock.Now - publishedAt < QuickEnd)
                        {
                            quickEnds++;
                            if (!MayAskAgain() && (wasHeld || quickEnds >= 3))
                            {
                                Fail(Text.Get("Servis yayını her seferinde hemen kapattı. Yayın anahtarı yanlış ya da eskimiş olabilir."));
                                return;
                            }
                            if (!Rest()) break;
                        }
                        else
                        {
                            wasHeld = true;
                            refusedSince = 0;
                            quickEnds = 0;
                            pause = 1000;
                        }
                    }
                    lock (gate) if (stopping) break;
                    try
                    {
                        client = RtmpClient.Publish(address, key, Timeout);
                        // The user has ended the stream meanwhile: nobody should see what was not on air yet.
                        lock (gate)
                            if (stopping)
                            {
                                queue.Clear();
                                break;
                            }
                        client.SendMetadata(settings.Width, settings.Height, settings.Fps, settings.VideoBitRate, settings.AudioBitRate, settings.Channels);
                        if (audioConfiguration != null) client.SendAudioConfiguration(audioConfiguration, 0);
                        lock (gate)
                        {
                            // The stream begins now, not with what has waited for the connection.
                            Forget();
                            droppingVideo = true;
                            wantsKey = true;
                        }
                        state = LiveState.Live;
                        Began = true;
                        problem = null;
                        publishedAt = RecordingClock.Now;
                        if (quickEnds == 0) pause = 1000;
                    }
                    catch (RtmpException e)
                    {
                        if (client != null) client.Dispose();
                        client = null;
                        // The service said no: a wrong key, a stream it does not want. Asking again changes nothing.
                        if (!MayAskAgain())
                        {
                            Fail(Explain(e));
                            return;
                        }
                        problem = Explain(e);
                        state = LiveState.Reconnecting;
                        if (!Rest()) break;
                        continue;
                    }
                    catch (Exception e)
                    {
                        if (client != null) client.Dispose();
                        client = null;
                        // A certificate that is not right does not become right; an address that cannot be reached for a while
                        // before the stream ever began is most likely wrong. Later the internet may only be gone for a moment.
                        if (e is AuthenticationException || !Began && RecordingClock.Now - firstTry >= GiveUp)
                        {
                            Fail(Explain(e));
                            return;
                        }
                        problem = Explain(e);
                        state = Began ? LiveState.Reconnecting : LiveState.Connecting;
                        if (!Rest()) break;
                        continue;
                    }
                }

                Item next = null;
                byte[] videoConfig = null;
                lock (gate)
                {
                    while (queue.Count == 0 && !stopping) Monitor.Wait(gate, 500);
                    if (queue.Count == 0) continue;
                    next = queue.Dequeue();
                    if (next.Video)
                    {
                        if (droppingVideo)
                        {
                            if (!next.Key || videoConfiguration == null) { Drop(); continue; }
                            droppingVideo = false;
                            hasSent = true;
                            wantsKey = false;
                            videoConfig = videoConfiguration;
                        }
                    }
                }
                try
                {
                    if (videoConfig != null) client.SendVideoConfiguration(videoConfig, next.Ms);
                    if (next.Video) client.SendVideo(next.Data, next.Length, next.Key, next.Ms);
                    else client.SendAudio(next.Data, next.Length, next.Ms);
                }
                catch (Exception)
                {
                    // client.Failure says why; the loop connects again.
                }
            }
            if (client != null)
            {
                client.Unpublish();
                sentBefore += client.BytesSent;
                client.Dispose();
                client = null;
            }
            if (state != LiveState.Failed) state = LiveState.Ended;
        }

        /// <summary>Why a connection failed, in the words of the user rather than those of Windows.</summary>
        static string Explain(Exception e)
        {
            if (e is IOException && e.InnerException != null) e = e.InnerException;
            RtmpException refused = e as RtmpException;
            if (refused != null)
            {
                if (refused.ClosedAfter == "publish" || refused.ClosedAfter == "createStream" || refused.ClosedAfter == "FCPublish" || refused.ClosedAfter == "releaseStream")
                    return Text.Get("Servis yayını kabul etmedi: yayın anahtarı yanlış ya da eskimiş olabilir. Anahtarı servisten yeniden kopyalayıp yapıştır.");
                if (refused.ClosedAfter != null) return Text.Get("Servis bağlantıyı kapattı. Yayın adresi yanlış olabilir.");
                if (refused.IsBroken) return Text.Get("Sunucu bozuk veri gönderdi, bağlantı kesildi. Yayın adresi yanlış olabilir.");
                return Text.Format("Servis yayını kabul etmedi: “%@”", refused.Message);
            }
            if (e is AuthenticationException) return Text.Get("Sunucunun güvenlik sertifikası doğrulanamadı. Yayın adresi yanlış olabilir.");
            SocketException socket = e as SocketException;
            SocketError code = socket != null ? socket.SocketErrorCode : SocketError.Success;
            if (code == SocketError.HostNotFound || code == SocketError.NoData || code == SocketError.TryAgain)
                return Text.Get("Yayın sunucusu bulunamadı. Adresi ve internet bağlantını kontrol et.");
            if (code == SocketError.ConnectionRefused) return Text.Get("Yayın sunucusu bağlantıyı kabul etmedi. Adresi kontrol et.");
            if (code == SocketError.NetworkUnreachable || code == SocketError.HostUnreachable || code == SocketError.NetworkDown)
                return Text.Get("İnternete bağlanılamıyor.");
            if (code == SocketError.TimedOut || e is TimeoutException) return Text.Get("Yayın sunucusu yanıt vermedi. İnternet bağlantını kontrol et.");
            return e.Message;
        }

        /// <summary>Sends what waits (at most a few seconds) and ends the stream.</summary>
        public void Finish()
        {
            lock (gate)
            {
                stopping = true;
                Monitor.PulseAll(gate);
            }
            if (!worker.Join(5000))
            {
                RtmpClient c = client;
                if (c != null) c.Dispose();
                worker.Join(2000);
            }
        }

        public void Dispose()
        {
            Finish();
        }
    }
}
