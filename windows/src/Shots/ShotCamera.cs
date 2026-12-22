using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using Kadraj.App;
using Kadraj.Capture;
using Kadraj.Interop;
using Kadraj.Rendering;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;

namespace Kadraj.Shots
{
    /// <summary>What was on a display or in a window at one moment.</summary>
    sealed class Shot
    {
        /// <summary>Rows of sRGB BGRA bytes</summary>
        public byte[] Pixels;
        public int Width, Height;
        /// <summary>What was shot, and where that was on the desktop then (pixels)</summary>
        public CaptureSource Source;
        public RectI Bounds;

        /// <summary>A part of it, in pixels of the picture; the parts beyond its edges are left out.</summary>
        public Shot Part(RectI r)
        {
            r = ShotRules.Common(r, new RectI(0, 0, Width, Height));
            if (r.Width == Width && r.Height == Height) return this;
            byte[] part = new byte[r.Width * r.Height * 4];
            for (int y = 0; y < r.Height; y++) Buffer.BlockCopy(Pixels, ((r.Top + y) * Width + r.Left) * 4, part, y * r.Width * 4, r.Width * 4);
            return new Shot
            {
                Pixels = part, Width = r.Width, Height = r.Height, Source = Source,
                Bounds = new RectI(Bounds.Left + r.Left, Bounds.Top + r.Top, Bounds.Left + r.Right, Bounds.Top + r.Bottom)
            };
        }
    }

    /// <summary>
    /// Single pictures of a display or a window, in the same way as they are recorded: games are seen, and the colours of a
    /// display in HDR mode are those that one saw. The mouse pointer is left out. MTA threads.
    /// </summary>
    sealed class ShotCamera : IDisposable
    {
        /// <summary>So long Windows may take for a picture, in milliseconds. Usually it is there with the next one of the display.</summary>
        const int Patience = 2000;

        readonly object sync = new object();
        Gpu gpu;
        /// <summary>
        /// Something that could be captured, but is not. When a program has nothing of that kind any more, Windows puts its
        /// tools away and needs 70 milliseconds to fetch them for the next picture. That happened after every fourth one, with
        /// each tidying up of .NET.
        /// </summary>
        static volatile object kept;

        /// <summary>
        /// The driver of a graphics card needs a quarter of a second to begin, and in a game that is another moment. As long as
        /// the camera is ready it is there at once. Costs memory, but no time.
        /// </summary>
        public void GetReady()
        {
            lock (sync) Card();
        }

        public bool IsReady { get { return gpu != null; } }

        Gpu Card()
        {
            if (gpu != null && gpu.IsLost) Dispose();
            if (gpu == null) gpu = new Gpu();
            if (kept == null) Keep();
            return gpu;
        }

        static void Keep()
        {
            List<CaptureSource> displays = CaptureSource.Displays();
            if (displays.Count > 0) kept = GraphicsCapture.ForMonitor(displays[0].Handle);
        }

        /// <summary>Lets go of the graphics card. The next picture gets it again.</summary>
        public void Dispose()
        {
            lock (sync)
            {
                if (gpu != null) gpu.Dispose();
                gpu = null;
            }
        }

        /// <summary>
        /// Loads once what the first picture would have to wait for. Whatever goes wrong here is told when a picture is wanted.
        /// </summary>
        public static void WarmUp()
        {
            try
            {
                Keep();
                using (Gpu gpu = new Gpu()) GraphicsCapture.Wrap(gpu.Device);
                GraphicsCapture.HideBorder(null);
            }
            catch (Exception e)
            {
                CrashLog.Write(e);
            }
        }

        /// <summary>One after the other, as close together as possible. Without those that went off just now. Throws UserException if there is none.</summary>
        public List<Shot> Take(List<CaptureSource> sources)
        {
            List<Shot> shots = new List<Shot>();
            Exception problem = null;
            lock (sync)
            {
                foreach (CaptureSource s in sources)
                    try
                    {
                        shots.Add(Take(Card(), s));
                    }
                    catch (COMException e)
                    {
                        problem = e;
                    }
                    catch (TimeoutException e)
                    {
                        problem = e;
                    }
            }
            if (shots.Count > 0) return shots;
            if (problem != null) CrashLog.Write(problem);
            throw new UserException(Text.Get("Windows ekranın görüntüsünü vermedi. Biraz sonra tekrar dene."));
        }

        static Shot Take(Gpu gpu, CaptureSource source)
        {
            GraphicsCaptureItem item = source.IsWindow ? GraphicsCapture.ForWindow(source.Handle) : GraphicsCapture.ForMonitor(source.Handle);
            DisplayDetails display = DisplayDetails.Of(source.Monitor);
            bool advanced = display.IsAdvanced || Environment.GetEnvironmentVariable("KADRAJ_HDR") == "1";
            DirectXPixelFormat format = advanced ? DirectXPixelFormat.R16G16B16A16Float : DirectXPixelFormat.B8G8R8A8UIntNormalized;
            using (AutoResetEvent wake = new AutoResetEvent(false))
            using (Direct3D11CaptureFramePool pool = Direct3D11CaptureFramePool.CreateFreeThreaded(GraphicsCapture.Wrap(gpu.Device), format, 1, item.Size))
            {
                Windows.Foundation.TypedEventHandler<Direct3D11CaptureFramePool, object> arrived = delegate
                {
                    try
                    {
                        wake.Set();
                    }
                    catch (ObjectDisposedException) { }         // another picture, when nobody waits any more
                };
                pool.FrameArrived += arrived;
                using (GraphicsCaptureSession session = pool.CreateCaptureSession(item))
                {
                    session.IsCursorCaptureEnabled = false;
                    GraphicsCapture.HideBorder(session);
                    RectI bounds = source.Bounds;
                    source.Locate(ref bounds);
                    session.StartCapture();
                    long end = RecordingClock.Now + Patience * 10000L;
                    Direct3D11CaptureFrame frame;
                    while ((frame = pool.TryGetNextFrame()) == null)
                    {
                        if (RecordingClock.Now > end) throw new TimeoutException("No picture of " + (source.IsWindow ? "the window" : source.Device));
                        wake.WaitOne(20);
                    }
                    pool.FrameArrived -= arrived;
                    using (frame) return Read(gpu, frame, advanced, display.IsAdvanced ? display.White : 1, source, bounds);
                }
            }
        }

        static Shot Read(Gpu gpu, Direct3D11CaptureFrame frame, bool advanced, double white, CaptureSource source, RectI bounds)
        {
            TextureDesc whole = GraphicsCapture.Describe(frame.Surface);
            int width = Math.Min((int)whole.Width, frame.ContentSize.Width), height = Math.Min((int)whole.Height, frame.ContentSize.Height);
            if (width < 1 || height < 1) throw new TimeoutException("Empty picture");
            IntPtr texture = GraphicsCapture.TextureOf(frame.Surface);
            try
            {
                using (Surface canvas = gpu.CreateCanvas(width, height))
                {
                    lock (gpu.Sync)
                    {
                        if (advanced) FromLinear(gpu, texture, whole, canvas, white);
                        else
                        {
                            Box box = new Box { Right = (uint)width, Bottom = (uint)height, Back = 1 };
                            gpu.Context.CopySubresourceRegion(canvas.Texture, 0, 0, 0, 0, texture, 0, ref box);
                        }
                    }
                    return new Shot { Pixels = gpu.ReadPixels(canvas), Width = width, Height = height, Source = source, Bounds = bounds };
                }
            }
            finally
            {
                Marshal.Release(texture);
            }
        }

        /// <summary>
        /// A picture of an HDR display, as recordings show it: linear light with ordinary white at "white"; what is brighter is
        /// cut off. Under gpu.Sync.
        /// </summary>
        static void FromLinear(Gpu gpu, IntPtr texture, TextureDesc whole, Surface to, double white)
        {
            IntPtr view = gpu.CreateView(texture, D3D.FormatRgba16Float);
            Constants c = new Constants();
            c.SetCanvas(to.Width, to.Height);
            c.Quad = new Float4(0, 0, to.Width, to.Height);
            c.A = new Float4(1.0 / whole.Width, 1.0 / whole.Height, 0, 0);
            c.B = new Float4(1 / white, 0, 0, 0);
            gpu.Begin(to.Target, to.Width, to.Height);
            gpu.Draw("Copy", ref c, false, view);
            gpu.End();
            D3D.Release(ref view);
        }
    }
}
