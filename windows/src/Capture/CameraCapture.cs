using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using Kadraj.Interop;
using Kadraj.Media;
using Kadraj.Rendering;

namespace Kadraj.Capture
{
    /// <summary>
    /// A running camera. Its pictures go to the preview and, while a recording runs, into a file; switching between the
    /// two does not stop it. MTA threads.
    /// </summary>
    sealed class CameraCapture : IDisposable
    {
        const int LongestSide = 1920;
        /// <summary>For tests: "file:C:\video.mp4" plays a video as if it were a camera, which is unplugged at the end.</summary>
        const string FilePrefix = "file:";

        readonly Gpu gpu;
        readonly Callback callback;
        readonly object sync = new object();
        readonly ManualResetEvent flushed = new ManualResetEvent(false), started = new ManualResetEvent(false);
        IMFMediaSource source;
        IMFSourceReaderAsync reader;
        SampleFormat format;
        VideoPicture picture;
        bool closed;
        int failure;
        long lastArrival, fileStart;

        // What the pictures go to
        CameraRecorder recorder;
        /// <summary>The bubble on the screen and, during a stream, the stream; replaced, never changed.</summary>
        CameraPreview[] previews = new CameraPreview[0];

        public string Id { get; private set; }
        public int Width { get; private set; }
        public int Height { get; private set; }
        public double Fps { get; private set; }
        public Gpu Gpu { get { return gpu; } }
        /// <summary>Error number of Windows; 0 = none. A camera with an error is gone for good.</summary>
        public int Failure { get { return failure; } }
        /// <summary>How long nothing has arrived (100 ns units).</summary>
        public long Quiet { get { return RecordingClock.Now - Interlocked.Read(ref lastArrival); } }

        // ------------------------------------------------------------------ Cameras of this computer

        public static List<CaptureDevice> Devices()
        {
            List<CaptureDevice> result = new List<CaptureDevice>();
            foreach (IMFActivate a in Find())
            {
                string id, name;
                uint length;
                if (a.GetAllocatedString(MF.DeviceLink, out id, out length) >= 0)
                {
                    a.GetAllocatedString(MF.DeviceName, out name, out length);
                    result.Add(new CaptureDevice { Id = id, Name = name ?? "" });
                }
                MF.Free(a);
            }
            return result;
        }

        static List<IMFActivate> Find()
        {
            MF.Start();
            List<IMFActivate> result = new List<IMFActivate>();
            IMFAttributes a = MF.Attributes();
            a.SetGUID(MF.DeviceSourceType, MF.VideoCapture);
            IntPtr list;
            uint count;
            int hr = MF.MFEnumDeviceSources(a, out list, out count);
            MF.Free(a);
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

        // ------------------------------------------------------------------ Start

        /// <param name="fps">Pictures per second, if the camera can do that</param>
        public CameraCapture(string id, int fps)
        {
            Id = id;
            gpu = new Gpu();
            callback = new Callback(this);
            try
            {
                Open(fps);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        void Open(int fps)
        {
            if (Id.StartsWith(FilePrefix)) source = OpenFile(Id.Substring(FilePrefix.Length));
            else foreach (IMFActivate a in Find())
            {
                string link;
                uint length;
                if (source == null && a.GetAllocatedString(MF.DeviceLink, out link, out length) >= 0 && link == Id)
                {
                    object o;
                    int hr = a.ActivateObject(typeof(IMFMediaSource).GUID, out o);
                    MF.Free(a);
                    MF.Check(hr);
                    source = (IMFMediaSource)o;
                }
                else MF.Free(a);
            }
            if (source == null) throw new COMException("", MF.DeviceInvalidated);

            IMFAttributes attributes = MF.Attributes();
            attributes.SetUnknown(MF.AsyncCallback, callback);
            attributes.SetUINT32(MF.AdvancedVideoProcessing, 1);
            if (!gpu.IsSoftware)
            {
                attributes.SetUnknown(MF.D3DManager, gpu.Manager);
                attributes.SetUINT32(MF.HardwareTransforms, 1);
            }
            IMFSourceReader created;
            int result = MF.MFCreateSourceReaderFromMediaSource(source, attributes, out created);
            MF.Free(attributes);
            MF.Check(result);
            reader = (IMFSourceReaderAsync)created;
            Choose(fps);
            ReadFormat();
            lastArrival = RecordingClock.Now;
            MF.Check(Request());
        }

        static IMFMediaSource OpenFile(string path)
        {
            MF.Start();
            IMFSourceResolver resolver;
            MF.Check(MF.MFCreateSourceResolver(out resolver));
            int kind;
            object o;
            int hr = resolver.CreateObjectFromURL(path, 1, IntPtr.Zero, out kind, out o);
            MF.Free(resolver);
            MF.Check(hr);
            return (IMFMediaSource)o;
        }

        /// <summary>Full HD, otherwise HD, otherwise the best there is; not faster than wanted.</summary>
        void Choose(int wanted)
        {
            IMFMediaType best = null;
            double bestScore = double.NegativeInfinity;
            for (uint i = 0; ; i++)
            {
                IMFMediaType t;
                if (reader.GetNativeMediaType(MF.FirstVideoStream, i, out t) < 0) break;
                ulong size, rate;
                Guid kind;
                t.GetGUID(MF.Subtype, out kind);
                if (t.GetUINT64(MF.FrameSize, out size) < 0 || t.GetUINT64(MF.FrameRate, out rate) < 0)
                {
                    MF.Free(t);
                    continue;
                }
                double score = Score((int)(size >> 32), (int)(size & 0xFFFFFFFF), (double)(rate >> 32) / Math.Max(1, (uint)rate), kind, wanted);
                if (score > bestScore)
                {
                    bestScore = score;
                    MF.Free(best);
                    best = t;
                    Fps = (double)(rate >> 32) / Math.Max(1, (uint)rate);
                }
                else MF.Free(t);
            }
            if (best == null) throw new COMException("", MF.InvalidMediaType);
            uint changes;
            int hr = reader.SetNativeMediaType(MF.FirstVideoStream, best, out changes);
            ulong chosen;
            best.GetUINT64(MF.FrameSize, out chosen);
            MF.Free(best);
            MF.Check(hr);
            IMFMediaType wantedType = MF.MediaType(MF.Video, MF.Nv12);
            wantedType.SetUINT64(MF.FrameSize, chosen);
            hr = reader.SetCurrentMediaType(MF.FirstVideoStream, IntPtr.Zero, wantedType);
            MF.Free(wantedType);
            MF.Check(hr);
        }

        static double Score(int width, int height, double fps, Guid kind, int wanted)
        {
            double score = 0;
            if (width == 1920 && height == 1080) score = 4e6;
            else if (width == 1280 && height == 720) score = 3e6;
            else if (Math.Max(width, height) <= LongestSide) score = 1e6 + width * (double)height / 1e2;
            if (fps < 14) score -= 2e6;
            // As fast as wanted; faster costs something, slower more.
            score += fps > wanted + 1 ? 1e5 - (fps - wanted) * 100 : fps * 1000;
            // Uncompressed pictures first: decoding costs time and quality.
            if (kind == MF.Nv12) score += 30;
            else if (kind == MF.Yuy2) score += 20;
            else if (kind == MF.Mjpg) score += 10;
            return score;
        }

        void ReadFormat()
        {
            IMFMediaType t;
            MF.Check(reader.GetCurrentMediaType(MF.FirstVideoStream, out t));
            format = new SampleFormat(t, 0, 0);
            MF.Free(t);
            Width = format.Width;
            Height = format.Height;
        }

        int Request()
        {
            return reader.ReadSample(MF.FirstVideoStream, 0, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        }

        public bool WaitForPicture(int milliseconds)
        {
            return started.WaitOne(milliseconds) && failure == 0;
        }

        // ------------------------------------------------------------------ Pictures

        /// <summary>Receives what Media Foundation sends, on threads of Media Foundation.</summary>
        sealed class Callback : IMFSourceReaderCallback
        {
            readonly CameraCapture camera;

            public Callback(CameraCapture camera)
            {
                this.camera = camera;
            }

            public int OnReadSample(int status, uint index, uint flags, long time, IMFSample sample)
            {
                try
                {
                    if (camera.Id.StartsWith(FilePrefix) && sample != null) camera.Wait(time);
                    camera.Take(status, flags, sample);
                }
                catch (Exception e)
                {
                    camera.Fail(Marshal.GetHRForException(e));
                }
                finally
                {
                    MF.Free(sample);
                }
                return 0;
            }

            public int OnFlush(uint index)
            {
                camera.flushed.Set();
                return 0;
            }

            public int OnEvent(uint index, IntPtr e)
            {
                return 0;
            }
        }

        void Fail(int error)
        {
            failure = error != 0 ? error : MF.DeviceInvalidated;
            started.Set();
        }

        /// <summary>Files come as fast as they can be read, cameras do not.</summary>
        void Wait(long time)
        {
            if (fileStart == 0) fileStart = RecordingClock.Now - time;
            long early = fileStart + time - RecordingClock.Now;
            if (early > 0) Thread.Sleep((int)(early / 10000));
        }

        void Take(int status, uint flags, IMFSample sample)
        {
            long now = RecordingClock.Now;
            lock (sync)
            {
                if (closed) return;
                if (status < 0 || (flags & (MF.ErrorFlag | MF.EndOfStreamFlag)) != 0)
                {
                    Fail(status);
                    return;
                }
                if ((flags & MF.TypeChangedFlag) != 0) ReadFormat();
                if (sample != null)
                {
                    Interlocked.Exchange(ref lastArrival, now);
                    // When the picture was taken; not all drivers say.
                    ulong stamp;
                    long time = sample.GetUINT64(MF.DeviceTimestamp, out stamp) >= 0 ? (long)stamp : now;
                    if (time > now || now - time > RecordingClock.Second / 2) time = now;
                    format.Copy(gpu, sample, ref picture);
                    picture.Time = 0;
                    started.Set();
                    if (recorder != null) recorder.OnPicture(picture, time);
                    foreach (CameraPreview p in previews) p.OnPicture(picture, now);
                }
                int hr = Request();
                if (hr < 0) Fail(hr);
            }
        }

        /// <summary>From now on the pictures also go there (null = no longer).</summary>
        internal void SetRecorder(CameraRecorder r)
        {
            lock (sync) recorder = r;
        }

        internal void SetPreview(CameraPreview p)
        {
            lock (sync)
            {
                List<CameraPreview> list = new List<CameraPreview>(previews);
                if (!list.Contains(p)) list.Add(p);
                previews = list.ToArray();
            }
        }

        internal void RemovePreview(CameraPreview p)
        {
            lock (sync)
            {
                List<CameraPreview> list = new List<CameraPreview>(previews);
                list.Remove(p);
                previews = list.ToArray();
            }
        }

        // ------------------------------------------------------------------ End

        public void Dispose()
        {
            lock (sync)
            {
                if (closed) return;
                closed = true;
                recorder = null;
                previews = new CameraPreview[0];
            }
            if (reader != null)
            {
                if (failure == 0 && reader.Flush(MF.FirstVideoStream) >= 0) flushed.WaitOne(2000);
                MF.Free(reader);
                reader = null;
            }
            if (source != null)
            {
                source.Shutdown();
                MF.Free(source);
                source = null;
            }
            if (picture != null) picture.Dispose();
            gpu.Dispose();
        }
    }

    /// <summary>Small pictures of the camera for the screen, in main memory.</summary>
    sealed class CameraPreview : IDisposable
    {
        volatile int height;
        readonly Action<byte[], int, int> output;
        readonly CameraCapture camera;
        readonly Resampler resampler;
        Surface canvas;
        long last;

        /// <param name="height">Of the pictures, pixels</param>
        /// <param name="output">Rows of BGRA, width, height; on a thread of the camera</param>
        public CameraPreview(CameraCapture camera, int height, Action<byte[], int, int> output)
        {
            this.camera = camera;
            this.height = height;
            this.output = output;
            resampler = new Resampler(camera.Gpu);
            camera.SetPreview(this);
        }

        /// <summary>Of the pictures from now on, pixels.</summary>
        public int Height { set { height = value; } }

        internal void OnPicture(VideoPicture picture, long now)
        {
            if (now - last < RecordingClock.Second / 35) return;
            last = now;
            int h = Math.Min(height, picture.VisibleHeight), w = Math.Max(2, (int)Math.Round(h * picture.VisibleWidth / (double)picture.VisibleHeight));
            if (canvas == null || canvas.Width != w || canvas.Height != h)
            {
                if (canvas != null) canvas.Dispose();
                canvas = camera.Gpu.CreateCanvas(w, h);
            }
            resampler.Draw(picture, canvas);
            output(camera.Gpu.ReadPixels(canvas), w, h);
        }

        public void Dispose()
        {
            camera.RemovePreview(this);
            if (canvas != null) canvas.Dispose();
            canvas = null;
            resampler.Dispose();
        }
    }
}
