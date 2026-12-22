using System;
using System.Runtime.InteropServices;
using Kadraj.Capture;
using Kadraj.Interop;
using Kadraj.Media;
using Kadraj.Rendering;

namespace Kadraj.Live
{
    /// <summary>
    /// The picture that has just been sent, small, for the user: what they see here is what viewers get, with everything that
    /// is covered. Costs nothing while nobody looks, and never makes the stream wait for the graphics card.
    /// </summary>
    sealed class LiveMirror
    {
        /// <summary>So often a second is enough to see whether all is well.</summary>
        const int Rate = 12;
        const uint DoNotWait = 0x100000;
        const int StillDrawing = unchecked((int)0x887A000A);
        volatile int rows;
        Resampler resampler;
        Surface small;
        IntPtr staging;
        bool isAsked;
        long last;

        /// <summary>How high the pictures have to be, in pixels; 0: nobody looks.</summary>
        public int Rows { get { return rows; } set { rows = value; } }

        /// <summary>Rows of BGRA, width, height. On the thread of the stream.</summary>
        public event Action<byte[], int, int> Seen;

        /// <summary>After every picture of the stream, on its thread.</summary>
        internal void Take(Gpu gpu, Surface canvas)
        {
            int height = Math.Min(rows, canvas.Height);
            if (height <= 0)
            {
                isAsked = false;
                return;
            }
            // The one from before comes back when the card has it ready. Meanwhile there is no other one.
            if (isAsked && !Give(gpu)) return;
            long now = RecordingClock.Now;
            if (now - last < RecordingClock.Second / Rate) return;
            last = now;
            int width = Math.Max(2, (int)Math.Round(height * canvas.Width / (double)canvas.Height));
            lock (gpu.Sync)
            {
                if (small == null || small.Width != width || small.Height != height)
                {
                    Release();
                    resampler = new Resampler(gpu);
                    small = gpu.CreateCanvas(width, height);
                    staging = gpu.CreateStaging(width, height);
                }
                resampler.Draw(canvas, small);
                gpu.Context.CopyResource(staging, small.Texture);
            }
            isAsked = true;
        }

        /// <summary>False: the card is not ready yet.</summary>
        bool Give(Gpu gpu)
        {
            byte[] pixels;
            lock (gpu.Sync)
            {
                MappedSubresource m;
                int hr = gpu.Context.Map(staging, 0, D3D.MapRead, DoNotWait, out m);
                if (hr == StillDrawing) return false;
                MF.Check(hr);
                pixels = new byte[small.Width * small.Height * 4];
                for (int y = 0; y < small.Height; y++) Marshal.Copy(IntPtr.Add(m.Data, (int)m.RowPitch * y), pixels, y * small.Width * 4, small.Width * 4);
                gpu.Context.Unmap(staging, 0);
            }
            isAsked = false;
            Action<byte[], int, int> seen = Seen;
            if (seen != null) seen(pixels, small.Width, small.Height);
            return true;
        }

        /// <summary>The stream is over. When its thread has ended.</summary>
        internal void Release()
        {
            if (resampler != null) resampler.Dispose();
            if (small != null) small.Dispose();
            D3D.Release(ref staging);
            resampler = null;
            small = null;
            isAsked = false;
        }
    }
}
