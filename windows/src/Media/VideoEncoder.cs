using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Kadraj.Interop;
using Kadraj.Rendering;

namespace Kadraj.Media
{
    sealed class VideoSettings
    {
        public VideoCodec Codec;
        public int Width, Height, Fps = 60;
        /// <summary>Average bits per second.</summary>
        public double BitRate;
        /// <summary>1 ... 100: constant quality instead of a constant average. 0 = BitRate counts.</summary>
        public int Quality;
        /// <summary>Most pictures from one key picture to the next.</summary>
        public int KeyframeInterval = 60;
        /// <summary>
        /// A constant bit rate, as live services want it: the average alone lets a still screen send almost nothing and
        /// a busy one far more than the connection carries.
        /// </summary>
        public bool Constant;
    }

    /// <summary>A picture that is waiting to be drawn and encoded: targets for the luma and chroma plane.</summary>
    sealed class EncoderFrame
    {
        public IntPtr Luma, Chroma;
        internal IMFSample Sample;
        /// <summary>Only for encoders that work in main memory.</summary>
        internal Planes Planes;
        internal long Time;
        /// <summary>It shall be possible to show this one without those before it.</summary>
        internal bool IsKey;
    }

    /// <summary>Luma and chroma as two ordinary textures with copies that the processor can read.</summary>
    sealed class Planes : IDisposable
    {
        public IntPtr LumaTexture, ChromaTexture, Luma, Chroma, LumaCopy, ChromaCopy;

        public Planes(Gpu gpu, int width, int height)
        {
            TextureDesc d = new TextureDesc(width, height, D3D.FormatR8, D3D.BindTarget);
            LumaTexture = gpu.CreateTexture(ref d, IntPtr.Zero);
            Luma = gpu.CreateTarget(LumaTexture, D3D.FormatR8);
            d = new TextureDesc(width / 2, height / 2, D3D.FormatRg8, D3D.BindTarget);
            ChromaTexture = gpu.CreateTexture(ref d, IntPtr.Zero);
            Chroma = gpu.CreateTarget(ChromaTexture, D3D.FormatRg8);
            d = new TextureDesc(width, height, D3D.FormatR8, 0);
            d.Usage = D3D.UsageStaging;
            d.CpuAccess = D3D.CpuRead;
            LumaCopy = gpu.CreateTexture(ref d, IntPtr.Zero);
            d.Width /= 2;
            d.Height /= 2;
            d.Format = D3D.FormatRg8;
            ChromaCopy = gpu.CreateTexture(ref d, IntPtr.Zero);
        }

        public void Dispose()
        {
            D3D.Release(ref Luma);
            D3D.Release(ref Chroma);
            D3D.Release(ref LumaTexture);
            D3D.Release(ref ChromaTexture);
            D3D.Release(ref LumaCopy);
            D3D.Release(ref ChromaCopy);
        }
    }

    /// <summary>
    /// Compresses pictures to H.264 or HEVC: with the encoder of the graphics card, without one with that of Windows.
    /// Works in the background. Packets arrive on a thread of the encoder, in the order of the pictures, one after the other.
    /// </summary>
    sealed class VideoEncoder : IDisposable
    {
        readonly Gpu gpu;
        readonly VideoSettings settings;
        readonly Action<Packet> output;
        readonly object sync = new object();
        readonly Queue<EncoderFrame> waiting = new Queue<EncoderFrame>();
        readonly Stack<Planes> freePlanes = new Stack<Planes>();
        readonly List<Planes> allPlanes = new List<Planes>();
        readonly Thread worker;
        /// <summary>What is in the packet that is just being handed over, see Packet. Belongs to the worker.</summary>
        byte[] contents;

        IMFTransform transform;
        /// <summary>The settings of the encoder; null if it has none.</summary>
        ICodecAPI control;
        IMFMediaEventGenerator events;
        IMFVideoSampleAllocatorEx allocator;
        TransformOutputInfo outputInfo;
        bool firstPacket = true, finishing, drainSent, ended, closed;
        int requests;
        /// <summary>Pictures that the encoder got, and how many of them have come back as packets.</summary>
        int given, taken;
        /// <summary>When the encoder last said something, in milliseconds; -1 = never.</summary>
        long lastEvent = -1;
        readonly Stopwatch clock = Stopwatch.StartNew();
        /// <summary>The driver has crashed if its encoder says nothing for so many milliseconds although it has work.</summary>
        internal const int Patience = 10000;
        Exception failure;
        /// <summary>Bits a second that somebody asked for and the encoder does not know yet; 0: none.</summary>
        long wantedRate;

        public string Name { get; private set; }
        public bool IsHardware { get; private set; }

        /// <summary>Windows' own HEVC encoder ends the whole program if pictures have more rows.</summary>
        const int MostRowsOfWindows = 3072;

        /// <summary>Throws NotSupportedException if this computer cannot do it.</summary>
        public VideoEncoder(Gpu gpu, VideoSettings settings, Action<Packet> output)
        {
            this.gpu = gpu;
            this.settings = settings;
            this.output = output;
            MF.Start();
            string problems = "";
            bool forceSoftware = gpu.IsSoftware || Environment.GetEnvironmentVariable("KADRAJ_SOFTWARE_ENCODER") == "1";
            for (int pass = forceSoftware ? 1 : 0; pass < 2 && transform == null; pass++)
            {
                if (pass == 1 && settings.Codec == VideoCodec.Hevc && settings.Height > MostRowsOfWindows) break;
                foreach (IMFActivate candidate in Find(gpu, settings.Codec, pass == 0))
                {
                    if (transform != null) break;
                    string name = NameOf(candidate);
                    try
                    {
                        Open(candidate, pass == 0);
                        Name = name;
                        IsHardware = pass == 0;
                    }
                    catch (Exception e)
                    {
                        if (!(e is COMException || e is ArgumentException || e is NotImplementedException || e is InvalidCastException)) throw;
                        problems += name + ": " + e.Message + " ";
                        Close();
                        candidate.ShutdownObject();
                    }
                    finally
                    {
                        MF.Free(candidate);
                    }
                }
            }
            if (transform == null) throw new NotSupportedException(settings.Codec + " " + settings.Width + "x" + settings.Height + " " + problems);
            worker = new Thread(Work);
            worker.Name = "Video encoder";
            worker.IsBackground = true;
            worker.SetApartmentState(ApartmentState.MTA);
            worker.Start();
        }

        /// <summary>How many rows a picture may have; 0 = no encoder. Whether it really takes a certain size shows when it is created.</summary>
        public static int MostRows(Gpu gpu, VideoCodec codec)
        {
            MF.Start();
            int rows = 0;
            for (int pass = gpu.IsSoftware ? 1 : 0; pass < 2; pass++)
            {
                foreach (IMFActivate a in Find(gpu, codec, pass == 0))
                {
                    rows = Math.Max(rows, pass == 1 && codec == VideoCodec.Hevc ? MostRowsOfWindows : int.MaxValue);
                    MF.Free(a);
                }
            }
            return rows;
        }

        static List<IMFActivate> Find(Gpu gpu, VideoCodec codec, bool hardware)
        {
            RegisterTypeInfo type = new RegisterTypeInfo();
            type.Major = MF.Video;
            type.Subtype = codec == VideoCodec.H264 ? MF.H264 : MF.Hevc;
            const uint synchronous = 1, asynchronous = 2, hardwareFlag = 4, sorted = 0x40;
            uint flags = (hardware ? hardwareFlag : synchronous | asynchronous) | sorted;
            IntPtr list = IntPtr.Zero;
            uint count = 0;
            int hr = -1;
            if (hardware)
            {
                // Only encoders of the graphics card that draws: notebooks often have two.
                IMFAttributes a = MF.Attributes();
                a.SetBlob(MF.AdapterLuid, BitConverter.GetBytes(gpu.Luid), 8);
                hr = MF.MFTEnum2(MF.CategoryVideoEncoder, flags, IntPtr.Zero, ref type, a, out list, out count);
                MF.Free(a);
            }
            if (hr < 0) hr = MF.MFTEnumEx(MF.CategoryVideoEncoder, flags, IntPtr.Zero, ref type, out list, out count);
            List<IMFActivate> result = new List<IMFActivate>();
            if (hr < 0 || list == IntPtr.Zero) return result;
            for (int i = 0; i < count; i++)
            {
                IntPtr p = Marshal.ReadIntPtr(list, i * IntPtr.Size);
                result.Add((IMFActivate)Marshal.GetObjectForIUnknown(p));
                Marshal.Release(p);
            }
            Marshal.FreeCoTaskMem(list);
            return result;
        }

        static string NameOf(IMFActivate a)
        {
            string name;
            uint length;
            return a.GetAllocatedString(MF.FriendlyName, out name, out length) >= 0 ? name : "?";
        }

        // ------------------------------------------------------------------ Preparation

        void Open(IMFActivate candidate, bool hardware)
        {
            object o;
            MF.Check(candidate.ActivateObject(typeof(IMFTransform).GUID, out o));
            transform = (IMFTransform)o;
            uint asynchronous = 0;
            IMFAttributes attributes;
            if (transform.GetAttributes(out attributes) >= 0 && attributes != null)
            {
                attributes.GetUINT32(MF.TransformAsync, out asynchronous);
                if (asynchronous != 0) attributes.SetUINT32(MF.TransformAsyncUnlock, 1);
                MF.Free(attributes);
            }
            if (asynchronous != 0) events = (IMFMediaEventGenerator)transform;
            if (hardware)
            {
                IntPtr manager = Marshal.GetIUnknownForObject(gpu.Manager);
                try
                {
                    MF.Check(transform.ProcessMessage(MF.MessageSetD3DManager, manager));
                }
                finally
                {
                    Marshal.Release(manager);
                }
            }

            // Not every encoder knows every setting; what is missing is no reason to give up.
            control = transform as ICodecAPI;
            if (control != null)
            {
                Set(MF.RateControl, settings.Quality > 0 ? 3u : settings.Constant ? 0u : 1u);
                if (settings.Quality > 0) Set(MF.Quality, (uint)settings.Quality);
                else
                {
                    Set(MF.MeanBitrate, (uint)settings.BitRate);
                    Set(MF.MaxBitrate, (uint)Math.Min(settings.BitRate * (settings.Constant ? 1 : 2), uint.MaxValue));
                }
                Set(MF.GopSize, (uint)settings.KeyframeInterval);
                Set(MF.BFrames, 0);
                if (!hardware) Set(MF.QualityVsSpeed, 50);
            }

            IMFMediaType compressed = MF.MediaType(MF.Video, settings.Codec == VideoCodec.H264 ? MF.H264 : MF.Hevc);
            compressed.SetUINT32(MF.AvgBitrate, (uint)Math.Min(settings.BitRate, uint.MaxValue));
            compressed.SetUINT32(MF.Profile, settings.Codec == VideoCodec.H264 ? 100u : 1u);
            compressed.SetUINT32(MF.MaxKeyframeSpacing, (uint)settings.KeyframeInterval);
            Describe(compressed);
            MF.Check(transform.SetOutputType(0, compressed, 0));
            MF.Free(compressed);

            IMFMediaType raw = MF.MediaType(MF.Video, MF.Nv12);
            Describe(raw);
            MF.Check(transform.SetInputType(0, raw, 0));

            if (hardware)
            {
                MF.MFCreateVideoSampleAllocatorEx(typeof(IMFVideoSampleAllocatorEx).GUID, out allocator);
                allocator.SetDirectXManager(gpu.Manager);
                IMFAttributes a = MF.Attributes();
                a.SetUINT32(MF.AllocatorBindFlags, D3D.BindTarget | D3D.BindShader);
                a.SetUINT32(MF.AllocatorUsage, D3D.UsageDefault);
                allocator.InitializeSampleAllocatorEx(4, 16, a, raw);
                MF.Free(a);
            }
            else
            {
                for (int i = 0; i < 4; i++)
                {
                    Planes p = new Planes(gpu, settings.Width, settings.Height);
                    allPlanes.Add(p);
                    freePlanes.Push(p);
                }
            }
            MF.Free(raw);
            MF.Check(transform.GetOutputStreamInfo(0, out outputInfo));
            MF.Check(transform.ProcessMessage(MF.MessageBeginStreaming, IntPtr.Zero));
            MF.Check(transform.ProcessMessage(MF.MessageStartOfStream, IntPtr.Zero));
        }

        void Set(Guid key, uint value)
        {
            PropVariant v = PropVariant.FromUInt(value);
            control.SetValue(key, ref v);
        }

        /// <summary>From one of the next pictures on. Not every encoder can do it; then all stays as it is. Any thread.</summary>
        public void ChangeBitRate(double bitRate)
        {
            Interlocked.Exchange(ref wantedRate, (long)bitRate);
        }

        /// <summary>To be called right before a picture goes in: it counts for the next one.</summary>
        void AskForKey(EncoderFrame f)
        {
            long rate = Interlocked.Exchange(ref wantedRate, 0);
            if (rate > 0 && control != null && settings.Quality == 0)
            {
                Set(MF.MeanBitrate, (uint)rate);
                Set(MF.MaxBitrate, (uint)Math.Min(rate * (settings.Constant ? 1 : 2), uint.MaxValue));
            }
            if (f.IsKey && control != null) Set(MF.ForceKeyframe, 1);
        }

        void Describe(IMFMediaType t)
        {
            t.SetUINT64(MF.FrameSize, MF.Pack(settings.Width, settings.Height));
            t.SetUINT64(MF.FrameRate, MF.Pack(settings.Fps, 1));
            t.SetUINT64(MF.PixelAspect, MF.Pack(1, 1));
            t.SetUINT32(MF.Interlace, 2);
            // BT.709 with the tone curve of sRGB, limited range: see Mp4Writer.
            t.SetUINT32(MF.YuvMatrix, 1);
            t.SetUINT32(MF.Primaries, 2);
            t.SetUINT32(MF.Transfer, 7);
            t.SetUINT32(MF.NominalRange, 2);
        }

        // ------------------------------------------------------------------ Pictures

        /// <summary>
        /// Something to draw the next picture into. Every picture has to go to Encode or Return. If all are busy: waits,
        /// or gives null.
        /// </summary>
        public EncoderFrame Rent(bool wait)
        {
            EncoderFrame f = new EncoderFrame();
            if (allocator == null)
            {
                lock (sync)
                {
                    while (freePlanes.Count == 0)
                    {
                        Rethrow();
                        if (!wait) return null;
                        Monitor.Wait(sync, 100);
                    }
                    f.Planes = freePlanes.Pop();
                }
                f.Luma = f.Planes.Luma;
                f.Chroma = f.Planes.Chroma;
                return f;
            }
            long begin = clock.ElapsedMilliseconds;
            while (true)
            {
                lock (sync) Rethrow();
                int hr = allocator.AllocateSample(out f.Sample);
                if (hr >= 0) break;
                if (hr != MF.AllocatorEmpty) MF.Check(hr);
                if (!wait) return null;
                if (IsSilent(begin, Patience)) Fail(new TimeoutException(Name));
                Thread.Sleep(1);
            }
            IMFMediaBuffer buffer;
            f.Sample.GetBufferByIndex(0, out buffer);
            IntPtr texture;
            uint slice, length;
            IMFDXGIBuffer picture = (IMFDXGIBuffer)buffer;
            picture.GetResource(D3D.IidTexture2D, out texture);
            picture.GetSubresourceIndex(out slice);
            buffer.GetMaxLength(out length);
            buffer.SetCurrentLength(length);
            TargetViewDesc d = new TargetViewDesc();
            d.Dimension = 5;   // one picture of a texture array
            d.FirstArraySlice = slice;
            d.ArraySize = 1;
            d.Format = D3D.FormatR8;
            f.Luma = gpu.Device.CreateRenderTargetView(texture, ref d);
            d.Format = D3D.FormatRg8;
            f.Chroma = gpu.Device.CreateRenderTargetView(texture, ref d);
            Marshal.Release(texture);
            MF.Free(buffer);
            return f;
        }

        /// <summary>Gives back a picture that is not needed after all.</summary>
        public void Return(EncoderFrame f)
        {
            if (f.Planes == null)
            {
                D3D.Release(ref f.Luma);
                D3D.Release(ref f.Chroma);
                MF.Free(f.Sample);
                f.Sample = null;
                return;
            }
            lock (sync)
            {
                freePlanes.Push(f.Planes);
                Monitor.PulseAll(sync);
            }
        }

        /// <summary>Takes a drawn picture. Times (100 ns units) have to grow.</summary>
        /// <param name="asKey">
        /// The film shall be able to begin with this picture. Encoders that don't know this wish go on as usual, with a key
        /// picture after KeyframeInterval at the latest.
        /// </param>
        public void Encode(EncoderFrame f, long time, bool asKey = false)
        {
            f.Time = time;
            f.IsKey = asKey;
            if (f.Planes == null)
            {
                D3D.Release(ref f.Luma);
                D3D.Release(ref f.Chroma);
                f.Sample.SetSampleTime(time);
                f.Sample.SetSampleDuration((long)(MF.Second / settings.Fps));
            }
            else
            {
                lock (gpu.Sync)
                {
                    gpu.Context.CopyResource(f.Planes.LumaCopy, f.Planes.LumaTexture);
                    gpu.Context.CopyResource(f.Planes.ChromaCopy, f.Planes.ChromaTexture);
                    gpu.Context.Flush();
                }
            }
            lock (sync)
            {
                Rethrow();
                waiting.Enqueue(f);
                if (events != null) Feed();
                Monitor.PulseAll(sync);
            }
        }

        /// <summary>Waits until everything is encoded.</summary>
        public void Finish()
        {
            lock (sync)
            {
                finishing = true;
                Monitor.PulseAll(sync);
                if (events != null) MF.Check(Drain());
                long begin = clock.ElapsedMilliseconds;
                while (!ended && failure == null)
                {
                    Monitor.Wait(sync, 200);
                    if (events != null && !ended && IsSilent(begin, Patience)) Fail(new TimeoutException(Name));
                }
                Rethrow();
            }
        }

        /// <summary>Whether the encoder of a graphics card has said nothing for so long, at least since the given moment.</summary>
        bool IsSilent(long since, int milliseconds)
        {
            return clock.ElapsedMilliseconds - Math.Max(since, lastEvent) > milliseconds;
        }

        /// <summary>
        /// Tells the encoder of a graphics card that nothing more comes, but only once it has given back every picture: that
        /// of NVIDIA waits five seconds for itself if it hears it while it takes one, and it may take the whole process along
        /// if it is closed before it is done. Others keep the last pictures until they hear it; they are asked after half
        /// a second in which nothing happened. Call with the lock held.
        /// </summary>
        int Drain()
        {
            long begin = clock.ElapsedMilliseconds;
            while (!ended && (waiting.Count > 0 && !IsSilent(begin, Patience) || (taken < given || lastEvent < 0) && !IsSilent(begin, 500)))
                Monitor.Wait(sync, 20);
            if (ended || drainSent) return 0;
            drainSent = true;
            return transform.ProcessMessage(MF.MessageDrain, IntPtr.Zero);
        }

        void Rethrow()
        {
            if (failure != null) throw new IOException(failure.Message, failure);
        }

        public void Dispose()
        {
            lock (sync)
            {
                if (closed) return;
                closed = true;
                while (waiting.Count > 0)
                {
                    EncoderFrame f = waiting.Dequeue();
                    if (f.Sample != null) MF.Free(f.Sample);
                }
                Monitor.PulseAll(sync);
                if (events != null) Drain();
            }
            if (!worker.Join(3000)) return;   // stuck in the driver: better leave it behind than hang as well
            Close();
        }

        void Close()
        {
            if (transform != null)
            {
                IMFShutdown shutdown = transform as IMFShutdown;
                if (shutdown != null) shutdown.Shutdown();
                MF.Free(transform);
            }
            transform = null;
            control = null;
            events = null;
            if (allocator != null) MF.Free(allocator);
            allocator = null;
            foreach (Planes p in allPlanes) p.Dispose();
            allPlanes.Clear();
            freePlanes.Clear();
        }

        // ------------------------------------------------------------------ Work in the background

        void Work()
        {
            try
            {
                if (events != null) HandleEvents();
                else EncodeInTurn();
            }
            catch (Exception e)
            {
                Fail(e);
            }
            lock (sync)
            {
                ended = true;
                Monitor.PulseAll(sync);
            }
        }

        void Fail(Exception e)
        {
            lock (sync)
            {
                failure = failure ?? e;
                Monitor.PulseAll(sync);
            }
        }

        /// <summary>Encoders of graphics cards say themselves when they want pictures and when packets are ready.</summary>
        void HandleEvents()
        {
            while (true)
            {
                IMFMediaEvent e;
                uint type;
                int status;
                MF.Check(events.GetEvent(0, out e));
                MF.Check(e.GetEventType(out type));
                MF.Check(e.GetStatus(out status));
                MF.Free(e);
                MF.Check(status);
                lock (sync)
                {
                    lastEvent = clock.ElapsedMilliseconds;
                    if (type == MF.EventNeedInput)
                    {
                        requests++;
                        Feed();
                    }
                    Monitor.PulseAll(sync);
                }
                if (type == MF.EventDrainComplete) return;
                if (type != MF.EventHaveOutput || !Collect()) continue;
                lock (sync)
                {
                    taken++;
                    Monitor.PulseAll(sync);
                }
            }
        }

        /// <summary>Hands waiting pictures to the encoder as far as it asked for some. Call with the lock held.</summary>
        void Feed()
        {
            while (requests > 0 && waiting.Count > 0)
            {
                EncoderFrame f = waiting.Dequeue();
                requests--;
                AskForKey(f);
                int hr = transform.ProcessInput(0, f.Sample, 0);
                MF.Free(f.Sample);
                f.Sample = null;
                MF.Check(hr);
                given++;
            }
        }

        void EncodeInTurn()
        {
            while (true)
            {
                EncoderFrame f;
                lock (sync)
                {
                    while (waiting.Count == 0 && !finishing && !closed) Monitor.Wait(sync);
                    if (closed) return;
                    f = waiting.Count > 0 ? waiting.Dequeue() : null;
                }
                if (f == null) break;
                IMFSample sample = ReadBack(f);
                Return(f);
                try
                {
                    AskForKey(f);
                    int hr = transform.ProcessInput(0, sample, 0);
                    if (hr == MF.NotAccepting)
                    {
                        while (Collect()) { }
                        hr = transform.ProcessInput(0, sample, 0);
                    }
                    MF.Check(hr);
                }
                finally
                {
                    MF.Free(sample);
                }
                while (Collect()) { }
            }
            MF.Check(transform.ProcessMessage(MF.MessageDrain, IntPtr.Zero));
            while (Collect()) { }
        }

        /// <summary>Copies a drawn picture into main memory.</summary>
        unsafe IMFSample ReadBack(EncoderFrame f)
        {
            int w = settings.Width, h = settings.Height;
            IMFMediaBuffer buffer;
            MF.MFCreateMemoryBuffer((uint)(w * h * 3 / 2), out buffer);
            IntPtr data;
            uint most, length;
            buffer.Lock(out data, out most, out length);
            byte* to = (byte*)data;
            lock (gpu.Sync)
            {
                MappedSubresource m;
                MF.Check(gpu.Context.Map(f.Planes.LumaCopy, 0, D3D.MapRead, 0, out m));
                for (int y = 0; y < h; y++) Memory.Copy(to + (long)y * w, (byte*)m.Data + (long)y * m.RowPitch, w);
                gpu.Context.Unmap(f.Planes.LumaCopy, 0);
                to += (long)w * h;
                MF.Check(gpu.Context.Map(f.Planes.ChromaCopy, 0, D3D.MapRead, 0, out m));
                for (int y = 0; y < h / 2; y++) Memory.Copy(to + (long)y * w, (byte*)m.Data + (long)y * m.RowPitch, w);
                gpu.Context.Unmap(f.Planes.ChromaCopy, 0);
            }
            buffer.Unlock();
            buffer.SetCurrentLength((uint)(w * h * 3 / 2));
            IMFSample sample;
            MF.MFCreateSample(out sample);
            sample.AddBuffer(buffer);
            MF.Free(buffer);
            sample.SetSampleTime(f.Time);
            sample.SetSampleDuration((long)(MF.Second / settings.Fps));
            return sample;
        }

        /// <summary>Takes one packet from the encoder; false if there is none.</summary>
        bool Collect()
        {
            bool own = (outputInfo.Flags & (TransformOutputInfo.ProvidesSamples | TransformOutputInfo.CanProvideSamples)) == 0;
            TransformOutput o = new TransformOutput();
            if (own)
            {
                IMFSample empty;
                IMFMediaBuffer room;
                MF.MFCreateSample(out empty);
                MF.MFCreateMemoryBuffer(Math.Max(outputInfo.Size, (uint)(settings.Width * settings.Height * 3 / 2)), out room);
                empty.AddBuffer(room);
                MF.Free(room);
                o.Sample = Marshal.GetIUnknownForObject(empty);
                MF.Free(empty);
            }
            uint status;
            int hr = transform.ProcessOutput(0, 1, ref o, out status);
            if (o.Events != IntPtr.Zero) Marshal.Release(o.Events);
            IMFSample sample = null;
            if (o.Sample != IntPtr.Zero)
            {
                sample = (IMFSample)Marshal.GetObjectForIUnknown(o.Sample);
                Marshal.Release(o.Sample);
            }
            try
            {
                if (hr == MF.StreamChange)
                {
                    IMFMediaType type;
                    MF.Check(transform.GetOutputAvailableType(0, 0, out type));
                    MF.Check(transform.SetOutputType(0, type, 0));
                    MF.Free(type);
                    MF.Check(transform.GetOutputStreamInfo(0, out outputInfo));
                    return true;
                }
                if (hr == MF.NeedMoreInput) return false;
                MF.Check(hr);
                if (sample == null) return false;
                Packet p = new Packet();
                p.Length = Read(sample);
                p.Data = contents;
                MF.Check(sample.GetSampleTime(out p.Time));
                uint clean;
                p.IsKey = sample.GetUINT32(MF.CleanPoint, out clean) >= 0 && clean != 0;
                if (firstPacket)
                {
                    firstPacket = false;
                    byte[] header = Header();
                    if (header != null)
                    {
                        p.Data = Memory.Join(header, contents, p.Length);
                        p.Length = p.Data.Length;
                    }
                }
                Send(p);
                return true;
            }
            finally
            {
                MF.Free(sample);
            }
        }

        /// <summary>If nobody can take the packets any more (a full disk), the encoder still has to come to an end.</summary>
        void Send(Packet p)
        {
            lock (sync) if (closed || failure != null) return;
            try
            {
                output(p);
            }
            catch (Exception e)
            {
                Fail(e);
            }
        }

        /// <summary>Copies what is in a sample into "contents". Returns how much it is.</summary>
        int Read(IMFSample sample)
        {
            IMFMediaBuffer buffer;
            sample.ConvertToContiguousBuffer(out buffer);
            IntPtr data;
            uint most, length;
            buffer.Lock(out data, out most, out length);
            Memory.Grow(ref contents, (int)length);
            Marshal.Copy(data, contents, 0, (int)length);
            buffer.Unlock();
            MF.Free(buffer);
            return (int)length;
        }

        /// <summary>The parameter sets. Some encoders only give them here and not in front of the first picture.</summary>
        byte[] Header()
        {
            IMFMediaType type;
            if (transform.GetOutputCurrentType(0, out type) < 0) return null;
            try
            {
                uint size;
                if (type.GetBlobSize(MF.SequenceHeader, out size) < 0 || size < 8) return null;
                byte[] header = new byte[size];
                return type.GetBlob(MF.SequenceHeader, header, size, out size) >= 0 ? header : null;
            }
            finally
            {
                MF.Free(type);
            }
        }
    }

    static unsafe class Memory
    {
        [DllImport("kernel32.dll", EntryPoint = "RtlMoveMemory", ExactSpelling = true)]
        static extern void Move(void* destination, void* source, IntPtr length);

        public static void Copy(void* destination, void* source, int length)
        {
            Move(destination, source, (IntPtr)length);
        }

        /// <param name="length">How much of b counts</param>
        public static byte[] Join(byte[] a, byte[] b, int length)
        {
            byte[] result = new byte[a.Length + length];
            Buffer.BlockCopy(a, 0, result, 0, a.Length);
            Buffer.BlockCopy(b, 0, result, a.Length, length);
            return result;
        }

        /// <summary>For a buffer that is used again and again: another one takes its place when it is too small.</summary>
        public static void Grow(ref byte[] buffer, int size)
        {
            // Not for every picture that is a little larger than the largest so far.
            if (buffer == null || buffer.Length < size) buffer = new byte[size + size / 2];
        }
    }
}
