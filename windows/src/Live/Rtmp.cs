using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using System.Threading;

namespace Kadraj.Live
{
    /// <summary>
    /// The address of a live service, as the services give it: rtmp://host[:port]/app, or rtmps:// for an encrypted one.
    /// The stream key comes separately and is never part of what is shown or logged.
    /// </summary>
    sealed class RtmpAddress
    {
        public bool Secure;
        public string Host, App, TcUrl;
        public int Port;

        public static RtmpAddress Parse(string url)
        {
            url = (url ?? "").Trim();
            RtmpAddress a = new RtmpAddress();
            string rest;
            if (url.StartsWith("rtmps://", StringComparison.OrdinalIgnoreCase)) { a.Secure = true; rest = url.Substring(8); }
            else if (url.StartsWith("rtmp://", StringComparison.OrdinalIgnoreCase)) rest = url.Substring(7);
            else throw new FormatException("Not an RTMP address");
            int slash = rest.IndexOf('/');
            string authority = slash < 0 ? rest : rest.Substring(0, slash);
            a.App = slash < 0 ? "" : rest.Substring(slash + 1).TrimEnd('/');
            int colon = authority.LastIndexOf(':');
            a.Port = a.Secure ? 443 : 1935;
            if (colon > 0)
            {
                int port;
                if (!int.TryParse(authority.Substring(colon + 1), out port) || port < 1 || port > 65535) throw new FormatException("Not a port");
                a.Port = port;
                authority = authority.Substring(0, colon);
            }
            a.Host = authority;
            if (a.Host.Length == 0) throw new FormatException("No host");
            a.TcUrl = (a.Secure ? "rtmps://" : "rtmp://") + a.Host + (colon > 0 ? ":" + a.Port : "") + "/" + a.App;
            return a;
        }
    }

    /// <summary>Thrown when a service refuses or ends the stream; the message is the service's own.</summary>
    sealed class RtmpException : Exception
    {
        /// <summary>
        /// The service closed the connection without a word, after this command; null if it said why. Twitch and YouTube
        /// close it after "publish" when they do not know the key.
        /// </summary>
        public readonly string ClosedAfter;
        /// <summary>The server sent what no server sends: a message nested too deep, a chunk of no size.</summary>
        public readonly bool IsBroken;

        public RtmpException(string message, string closedAfter = null, bool isBroken = false) : base(message)
        {
            ClosedAfter = closedAfter;
            IsBroken = isBroken;
        }
    }

    /// <summary>
    /// Publishes one stream to an RTMP server: handshake, connect, createStream, publish, then FLV tags of H.264 video and
    /// AAC sound. Kadraj has its own client so that it stays one small file; it speaks only what publishing needs.
    ///
    /// Not thread safe: LiveOutput sends from its own thread. A thread of the client reads what the server sends, answers
    /// pings and acknowledges, and notices when the connection is gone (Failed).
    /// </summary>
    sealed class RtmpClient : IDisposable
    {
        /// <summary>For the tests only: lets a stream go to a server on this computer that has a certificate of its own.</summary>
        internal static RemoteCertificateValidationCallback TestTrust;
        /// <summary>For the tests only: hears each step of connecting.</summary>
        internal static Action<string> Trace;

        static void Step(string what)
        {
            Action<string> trace = Trace;
            if (trace != null) trace(what);
        }

        const int OutChunk = 4096;
        const int CommandChannel = 3, AudioChannel = 4, DataChannel = 5, VideoChannel = 6;

        TcpClient tcp;
        Stream stream;
        readonly object writeGate = new object();
        readonly byte[] header = new byte[18];
        int streamId;
        Thread reader;
        volatile bool closed, closedByServer, brokenByServer, refusedByServer;
        volatile string failure, lastCommand;
        /// <summary>What Windows said when the connection broke</summary>
        volatile Exception lost;
        /// <summary>The key: what the server writes is shown to the user, and never with it.</summary>
        string secret;

        // What the reader keeps of each chunk channel of the server.
        sealed class Incoming { public int Length, Type, StreamId, Have; public long Time, Delta; public MemoryStream Body = new MemoryStream(); public bool Skip; }
        readonly Dictionary<int, Incoming> incoming = new Dictionary<int, Incoming>();
        /// <summary>
        /// What a server sends to one who publishes is short, on a few channels. A server that sends more may want to fill the
        /// memory of the computer that records: longer messages are read past, and more channels end the connection.
        /// </summary>
        const int LongestMessage = 64 * 1024, MostChannels = 64;
        int inChunk = 128;
        long received, acknowledged;
        int window = 2500000;

        // Answers to the client's own commands, by transaction, and the last statuses, while connecting.
        readonly Dictionary<double, List<object>> answers = new Dictionary<double, List<object>>();
        readonly List<List<object>> statuses = new List<List<object>>();
        const int OwnTransactions = 16, KeptStatuses = 8;
        bool isPublishing;
        readonly object answerGate = new object();

        public long BytesSent { get; private set; }
        /// <summary>Why the connection ended, null while it is open.</summary>
        public string Failure { get { return failure; } }

        public static RtmpClient Publish(RtmpAddress address, string key, int timeout)
        {
            RtmpClient c = new RtmpClient();
            try
            {
                c.Open(address, key, timeout);
                return c;
            }
            catch (Exception e)
            {
                RtmpException ended = e is RtmpException ? null : c.EndedByServer();
                c.Dispose();
                if (ended != null) throw ended;
                throw;
            }
        }

        void Open(RtmpAddress address, string key, int timeout)
        {
            secret = key;
            tcp = new TcpClient();
            tcp.NoDelay = true;
            // Enough for a far server; more would only hide for longer that the connection is too slow (LiveQuality).
            tcp.SendBufferSize = 1 << 19;
            IAsyncResult connecting = tcp.BeginConnect(address.Host, address.Port, null, null);
            if (!connecting.AsyncWaitHandle.WaitOne(timeout)) throw new TimeoutException("No connection to " + address.Host);
            tcp.EndConnect(connecting);
            tcp.ReceiveTimeout = timeout;
            tcp.SendTimeout = timeout;
            stream = tcp.GetStream();
            if (address.Secure)
            {
                SslStream ssl = new SslStream(stream, false, TestTrust);
                ssl.AuthenticateAsClient(address.Host, null, SslProtocols.Tls12, true);
                stream = ssl;
                Step("TLS: " + ssl.SslProtocol + ", " + ssl.CipherAlgorithm + " " + ssl.CipherStrength + ", certificate " + (ssl.RemoteCertificate != null ? ssl.RemoteCertificate.Subject : "none"));
            }

            Handshake();
            Step("RTMP handshake done");
            // The reader waits for the server as long as the stream lasts: a server that publishes says nothing for minutes.
            // A read that has begun keeps the limit it began with, so the limit goes before the reader starts; the answers
            // below have their own time, and on a timeout Dispose ends the read.
            tcp.ReceiveTimeout = 0;
            Send(2, 1, 0, 0, BigEndian(OutChunk));   // set chunk size
            reader = new Thread(Read) { IsBackground = true, Name = "RTMP" };
            reader.Start();
            Step("listening");

            Dictionary<string, object> connect = new Dictionary<string, object>();
            connect["app"] = address.App;
            connect["type"] = "nonprivate";
            connect["flashVer"] = "FMLE/3.0 (compatible; Kadraj)";
            connect["tcUrl"] = address.TcUrl;
            Answer(Command("connect", 1, connect), 1, timeout);
            Step("connect accepted");
            Command("releaseStream", 2, null, key);
            Command("FCPublish", 3, null, key);
            List<object> created = Answer(Command("createStream", 4, null), 4, timeout);
            streamId = created.Count > 3 && created[3] is double ? (int)(double)created[3] : 1;
            Step("createStream accepted, stream " + streamId);
            Command("publish", 5, null, key, "live");
            Step("publish sent");

            DateTime until = DateTime.UtcNow.AddMilliseconds(timeout);
            while (true)
            {
                lock (answerGate)
                {
                    foreach (List<object> s in statuses)
                    {
                        string code = Code(s);
                        if (code == "NetStream.Publish.Start")
                        {
                            // From now on the statuses only matter when they end the stream (Handle).
                            isPublishing = true;
                            statuses.Clear();
                            return;
                        }
                        if (code.Contains("Error") || code.Contains("BadName") || code.Contains("Failed") || code.Contains("Rejected"))
                            throw new RtmpException(Description(s));
                    }
                    if (failure != null) throw Failed();
                    TimeSpan left = until - DateTime.UtcNow;
                    if (left <= TimeSpan.Zero) throw new TimeoutException("The service did not start the stream");
                    Monitor.Wait(answerGate, left);
                }
            }
        }

        void Handshake()
        {
            byte[] c1 = new byte[1537];
            c1[0] = 3;
            new Random().NextBytes(c1);
            c1[0] = 3;
            for (int i = 1; i < 9; i++) c1[i] = 0;
            stream.Write(c1, 0, c1.Length);
            stream.Flush();
            byte[] s = ReadExactly(1 + 1536 + 1536);
            if (s[0] != 3) throw new RtmpException("Not an RTMP server");
            stream.Write(s, 1, 1536);   // C2 echoes S1
            stream.Flush();
        }

        byte[] ReadExactly(int count)
        {
            byte[] b = new byte[count];
            int at = 0;
            while (at < count)
            {
                int n = stream.Read(b, at, count - at);
                if (n <= 0)
                {
                    closedByServer = true;
                    throw new IOException("The service closed the connection");
                }
                at += n;
            }
            received += count;
            return b;
        }

        readonly byte[] scrap = new byte[16 * 1024];

        /// <summary>Reads past what is not kept, a little at a time: the server says how much it is, up to 16 MB.</summary>
        void Discard(int count)
        {
            while (count > 0)
            {
                int n = stream.Read(scrap, 0, Math.Min(count, scrap.Length));
                if (n <= 0)
                {
                    closedByServer = true;
                    throw new IOException("The service closed the connection");
                }
                count -= n;
                received += n;
            }
        }

        // ---- sending ----

        public void SendMetadata(int width, int height, double fps, double videoBitRate, int audioBitRate, int channels)
        {
            MemoryStream m = new MemoryStream();
            Amf.Write(m, "@setDataFrame");
            Amf.Write(m, "onMetaData");
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["width"] = (double)width;
            d["height"] = (double)height;
            d["framerate"] = fps;
            d["videocodecid"] = 7.0;
            d["videodatarate"] = videoBitRate / 1000;
            d["audiocodecid"] = 10.0;
            d["audiodatarate"] = audioBitRate / 1000.0;
            d["audiosamplerate"] = 48000.0;
            d["audiosamplesize"] = 16.0;
            d["audiochannels"] = (double)channels;
            d["stereo"] = channels == 2;
            d["encoder"] = "Kadraj";
            Amf.WriteArray(m, d);
            Send(DataChannel, 18, streamId, 0, m.ToArray());
        }

        /// <summary>The AVCDecoderConfigurationRecord; has to come before the first picture and after every reconnect.</summary>
        public void SendVideoConfiguration(byte[] avcC, long ms)
        {
            byte[] body = new byte[5 + avcC.Length];
            body[0] = 0x17;
            Buffer.BlockCopy(avcC, 0, body, 5, avcC.Length);
            Send(VideoChannel, 9, streamId, ms, body);
        }

        /// <param name="data">Units with 4-byte lengths, as in MP4 files</param>
        public void SendVideo(byte[] data, int length, bool isKey, long ms)
        {
            byte[] body = new byte[5 + length];
            body[0] = (byte)(isKey ? 0x17 : 0x27);
            body[1] = 1;
            Buffer.BlockCopy(data, 0, body, 5, length);
            Send(VideoChannel, 9, streamId, ms, body);
        }

        public void SendAudioConfiguration(byte[] audioSpecificConfig, long ms)
        {
            byte[] body = new byte[2 + audioSpecificConfig.Length];
            body[0] = 0xAF;
            Buffer.BlockCopy(audioSpecificConfig, 0, body, 2, audioSpecificConfig.Length);
            Send(AudioChannel, 8, streamId, ms, body);
        }

        public void SendAudio(byte[] data, int length, long ms)
        {
            byte[] body = new byte[2 + length];
            body[0] = 0xAF;
            body[1] = 1;
            Buffer.BlockCopy(data, 0, body, 2, length);
            Send(AudioChannel, 8, streamId, ms, body);
        }

        /// <summary>Ends the stream politely; the connection stays usable for nothing else.</summary>
        public void Unpublish()
        {
            if (failure != null || closed) return;
            try
            {
                Command("FCUnpublish", 6, null, "");
                Command("deleteStream", 7, null, (double)streamId);
            }
            catch (Exception)
            {
            }
        }

        double Command(string name, double transaction, Dictionary<string, object> obj, params object[] args)
        {
            lastCommand = name;
            MemoryStream m = new MemoryStream();
            Amf.Write(m, name);
            Amf.Write(m, transaction);
            if (obj != null) Amf.Write(m, obj);
            else Amf.Write(m, null);
            foreach (object a in args) Amf.Write(m, a);
            Send(CommandChannel, 20, name == "publish" || name == "deleteStream" ? streamId : 0, 0, m.ToArray());
            return transaction;
        }

        List<object> Answer(double transaction, double unused, int timeout)
        {
            DateTime until = DateTime.UtcNow.AddMilliseconds(timeout);
            lock (answerGate)
            {
                while (true)
                {
                    List<object> a;
                    if (answers.TryGetValue(transaction, out a))
                    {
                        answers.Remove(transaction);
                        if ((a[0] as string) == "_error") throw new RtmpException(Description(a));
                        return a;
                    }
                    if (failure != null) throw Failed();
                    TimeSpan left = until - DateTime.UtcNow;
                    if (left <= TimeSpan.Zero) throw new TimeoutException("The service did not answer");
                    Monitor.Wait(answerGate, left);
                }
            }
        }

        /// <summary>One message in chunks: a full header first, then continuation headers (type 3).</summary>
        void Send(int channel, int type, int messageStream, long ms, byte[] body)
        {
            lock (writeGate)
            {
                if (failure != null) throw new IOException(failure);
                uint time = (uint)ms;
                bool extended = time >= 0xFFFFFF;
                int n = 0;
                header[n++] = (byte)channel;
                uint t = extended ? 0xFFFFFFu : time;
                header[n++] = (byte)(t >> 16); header[n++] = (byte)(t >> 8); header[n++] = (byte)t;
                header[n++] = (byte)(body.Length >> 16); header[n++] = (byte)(body.Length >> 8); header[n++] = (byte)body.Length;
                header[n++] = (byte)type;
                header[n++] = (byte)messageStream; header[n++] = (byte)(messageStream >> 8);
                header[n++] = (byte)(messageStream >> 16); header[n++] = (byte)(messageStream >> 24);
                if (extended) { header[n++] = (byte)(time >> 24); header[n++] = (byte)(time >> 16); header[n++] = (byte)(time >> 8); header[n++] = (byte)time; }
                try
                {
                    stream.Write(header, 0, n);
                    int chunk = type == 1 && channel == 2 ? 128 : OutChunk;   // the size changes after its own message
                    int at = 0;
                    while (true)
                    {
                        int part = Math.Min(chunk, body.Length - at);
                        stream.Write(body, at, part);
                        at += part;
                        BytesSent += n + part;
                        if (at >= body.Length) break;
                        n = 0;
                        header[n++] = (byte)(0xC0 | channel);
                        if (extended) { header[n++] = (byte)(time >> 24); header[n++] = (byte)(time >> 16); header[n++] = (byte)(time >> 8); header[n++] = (byte)time; }
                        stream.Write(header, 0, n);
                    }
                    stream.Flush();
                }
                catch (Exception e)
                {
                    Fail("Sending failed: " + e.Message);
                    throw;
                }
            }
        }

        static byte[] BigEndian(int v)
        {
            return new byte[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v };
        }

        // ---- reading ----

        void Read()
        {
            try
            {
                while (!closed)
                {
                    byte first = ReadExactly(1)[0];
                    int format = first >> 6, channel = first & 0x3F;
                    if (channel == 0) channel = 64 + ReadExactly(1)[0];
                    else if (channel == 1) { byte[] b = ReadExactly(2); channel = 64 + b[0] + b[1] * 256; }
                    Incoming c;
                    if (!incoming.TryGetValue(channel, out c))
                    {
                        if (incoming.Count >= MostChannels) throw new InvalidDataException("More than " + MostChannels + " channels");
                        incoming[channel] = c = new Incoming();
                    }
                    long stamp = 0;
                    if (format < 3)
                    {
                        byte[] h = ReadExactly(format == 0 ? 11 : format == 1 ? 7 : 3);
                        stamp = h[0] << 16 | h[1] << 8 | h[2];
                        if (format <= 1) { c.Length = h[3] << 16 | h[4] << 8 | h[5]; c.Type = h[6]; }
                        if (format == 0) c.StreamId = h[7] | h[8] << 8 | h[9] << 16 | h[10] << 24;
                    }
                    if (stamp == 0xFFFFFF || (format == 3 && c.Delta >= 0xFFFFFF))
                    {
                        byte[] e = ReadExactly(4);
                        stamp = (long)((uint)(e[0] << 24 | e[1] << 16 | e[2] << 8 | e[3]));
                    }
                    if (c.Have == 0)
                    {
                        if (format == 0) c.Time = stamp;
                        else if (format < 3) { c.Delta = stamp; c.Time += stamp; }
                        else c.Time += c.Delta;
                        c.Skip = c.Length > LongestMessage;
                    }
                    int part = Math.Min(inChunk, c.Length - c.Have);
                    if (part < 0) throw new InvalidDataException("A message shorter than what came of it");
                    if (c.Skip) Discard(part);
                    else c.Body.Write(ReadExactly(part), 0, part);
                    c.Have += part;
                    if (c.Have >= c.Length)
                    {
                        byte[] message = c.Skip ? null : c.Body.ToArray();
                        c.Body.SetLength(0);
                        c.Have = 0;
                        if (message != null) Handle(c.Type, message);
                    }
                    if (received - acknowledged >= window / 2)
                    {
                        acknowledged = received;
                        Send(2, 3, 0, 0, BigEndian((int)received));
                    }
                }
            }
            catch (Exception e)
            {
                if (e is InvalidDataException) brokenByServer = true;
                // Not every service says goodbye.
                SocketException socket = e as SocketException ?? e.InnerException as SocketException;
                if (socket != null && socket.SocketErrorCode == SocketError.ConnectionReset) closedByServer = true;
                lost = socket;
                if (!closed) Fail(closedByServer || brokenByServer ? e.Message : "The connection was lost: " + e.Message);
            }
        }

        void Handle(int type, byte[] m)
        {
            switch (type)
            {
                case 1:
                    if (m.Length < 4) break;
                    int size = m[0] << 24 | m[1] << 16 | m[2] << 8 | m[3];
                    // No chunk is longer than a message can be; one of no size would never end one.
                    if (size < 1 || size > 0xFFFFFF) throw new InvalidDataException("A chunk size of " + size);
                    inChunk = size;
                    break;
                case 5:
                    // An acknowledgement after every few bytes would only keep the line busy.
                    if (m.Length >= 4) window = Math.Max(4096, m[0] << 24 | m[1] << 16 | m[2] << 8 | m[3]);
                    break;
                case 4:
                    // A ping request has to be answered, or some services end the stream.
                    if (m.Length >= 6 && m[0] == 0 && m[1] == 6)
                        Send(2, 4, 0, 0, new byte[] { 0, 7, m[2], m[3], m[4], m[5] });
                    break;
                case 20:
                    List<object> values = Amf.ReadAll(m);
                    string name = values.Count > 0 ? values[0] as string : null;
                    lock (answerGate)
                    {
                        if ((name == "_result" || name == "_error") && values.Count > 1 && values[1] is double && (double)values[1] >= 1 && (double)values[1] < OwnTransactions)
                            answers[(double)values[1]] = values;
                        else if (name == "onStatus" && !isPublishing)
                        {
                            statuses.Add(values);
                            if (statuses.Count > KeptStatuses) statuses.RemoveAt(0);
                        }
                        Monitor.PulseAll(answerGate);
                    }
                    if (name == "onStatus")
                    {
                        string code = Code(values);
                        if (code.Contains("Error") || code.Contains("Failed") || code == "NetStream.Publish.BadName")
                        {
                            refusedByServer = true;
                            Fail(Description(values));
                        }
                    }
                    break;
            }
        }

        static string Code(List<object> status)
        {
            foreach (object o in status)
            {
                Dictionary<string, object> d = o as Dictionary<string, object>;
                object code;
                if (d != null && d.TryGetValue("code", out code)) return code as string ?? "";
            }
            return "";
        }

        string Description(List<object> status)
        {
            foreach (object o in status)
            {
                Dictionary<string, object> d = o as Dictionary<string, object>;
                object text;
                if (d != null && d.TryGetValue("description", out text) && text is string && Clean((string)text).Length > 0) return Clean((string)text);
            }
            string code = Clean(Code(status));
            return code.Length > 0 ? code : "The service refused the stream";
        }

        /// <summary>
        /// What a server wrote, as it may be shown to the user: a server can write anything there. One line, no longer than a
        /// sentence, and never with the key in it, which some servers repeat.
        /// </summary>
        string Clean(string text)
        {
            if (!string.IsNullOrEmpty(secret)) text = text.Replace(secret, "••••");
            StringBuilder b = new StringBuilder();
            foreach (char ch in text)
            {
                System.Globalization.UnicodeCategory kind = char.GetUnicodeCategory(ch);
                bool space = char.IsWhiteSpace(ch) || kind == System.Globalization.UnicodeCategory.Control || kind == System.Globalization.UnicodeCategory.Format;
                if (space && (b.Length == 0 || b[b.Length - 1] == ' ')) continue;
                if (b.Length >= 160)
                {
                    b.Append('…');
                    break;
                }
                b.Append(space ? ' ' : ch);
            }
            return b.ToString().Trim();
        }

        /// <summary>
        /// While connecting: what to throw now that the connection has ended. RtmpException is the service's doing; when the
        /// network broke, it has said nothing.
        /// </summary>
        Exception Failed()
        {
            Step("ended after " + lastCommand + (closedByServer ? ", closed by the service" : "") + ": " + failure);
            if (!closedByServer && !brokenByServer && !refusedByServer) return new IOException(failure, lost);
            return new RtmpException(failure, closedByServer ? lastCommand : null, brokenByServer);
        }

        /// <summary>
        /// The server has ended the connection, but it was a command on its way there that noticed: the reason is what the reader
        /// has heard. Null: it was not the server.
        /// </summary>
        RtmpException EndedByServer()
        {
            if (reader == null || failure == null) return null;
            reader.Join(500);
            return Failed() as RtmpException;
        }

        void Fail(string why)
        {
            lock (answerGate)
            {
                if (failure == null) failure = why;
                Monitor.PulseAll(answerGate);
            }
        }

        public void Dispose()
        {
            closed = true;
            if (failure == null) failure = "Closed";
            try { if (stream != null) stream.Dispose(); } catch (Exception) { }
            try { if (tcp != null) tcp.Close(); } catch (Exception) { }
        }
    }

    /// <summary>AMF0, as far as RTMP commands need it.</summary>
    static class Amf
    {
        public static void Write(Stream s, object v)
        {
            if (v == null) { s.WriteByte(5); return; }
            if (v is double) { s.WriteByte(0); WriteDouble(s, (double)v); return; }
            if (v is int) { s.WriteByte(0); WriteDouble(s, (int)v); return; }
            if (v is bool) { s.WriteByte(1); s.WriteByte((byte)((bool)v ? 1 : 0)); return; }
            string text = v as string;
            if (text != null) { s.WriteByte(2); WriteString(s, text); return; }
            Dictionary<string, object> d = v as Dictionary<string, object>;
            if (d != null)
            {
                s.WriteByte(3);
                WriteProperties(s, d);
                return;
            }
            throw new ArgumentException("AMF cannot write " + v.GetType().Name);
        }

        public static void WriteArray(Stream s, Dictionary<string, object> d)
        {
            s.WriteByte(8);
            s.Write(new byte[] { (byte)(d.Count >> 24), (byte)(d.Count >> 16), (byte)(d.Count >> 8), (byte)d.Count }, 0, 4);
            WriteProperties(s, d);
        }

        static void WriteProperties(Stream s, Dictionary<string, object> d)
        {
            foreach (KeyValuePair<string, object> p in d)
            {
                WriteString(s, p.Key);
                Write(s, p.Value);
            }
            s.Write(new byte[] { 0, 0, 9 }, 0, 3);
        }

        static void WriteDouble(Stream s, double v)
        {
            byte[] b = BitConverter.GetBytes(v);
            Array.Reverse(b);
            s.Write(b, 0, 8);
        }

        static void WriteString(Stream s, string v)
        {
            byte[] b = Encoding.UTF8.GetBytes(v);
            s.WriteByte((byte)(b.Length >> 8));
            s.WriteByte((byte)b.Length);
            s.Write(b, 0, b.Length);
        }

        public static List<object> ReadAll(byte[] m)
        {
            List<object> values = new List<object>();
            int at = 0;
            try
            {
                while (at < m.Length) values.Add(Read(m, ref at, 0));
            }
            catch (Exception)
            {
                // Values the client does not know end the list; what came before is enough.
            }
            return values;
        }

        /// <summary>Objects in objects: what services answer goes two or three deep. A server that nests deeper would end the
        /// program: each level is a call, and a full stack cannot be caught.</summary>
        const int Deepest = 16;

        static object Read(byte[] m, ref int at, int depth)
        {
            if (depth > Deepest) throw new InvalidDataException("AMF nested deeper than " + Deepest);
            byte type = m[at++];
            switch (type)
            {
                case 0:
                    byte[] b = new byte[8];
                    Buffer.BlockCopy(m, at, b, 0, 8);
                    Array.Reverse(b);
                    at += 8;
                    return BitConverter.ToDouble(b, 0);
                case 1: return m[at++] != 0;
                case 2: return ReadString(m, ref at);
                case 3: return ReadProperties(m, ref at, depth + 1);
                case 5: case 6: return null;
                case 8: at += 4; return ReadProperties(m, ref at, depth + 1);
                default: throw new FormatException("AMF type " + type);
            }
        }

        static string ReadString(byte[] m, ref int at)
        {
            int length = m[at] << 8 | m[at + 1];
            at += 2;
            string s = Encoding.UTF8.GetString(m, at, length);
            at += length;
            return s;
        }

        static Dictionary<string, object> ReadProperties(byte[] m, ref int at, int depth)
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            while (at + 3 <= m.Length)
            {
                if (m[at] == 0 && m[at + 1] == 0 && m[at + 2] == 9) { at += 3; break; }
                string key = ReadString(m, ref at);
                d[key] = Read(m, ref at, depth);
            }
            return d;
        }
    }
}
