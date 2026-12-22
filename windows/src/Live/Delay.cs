using System;
using System.Collections.Generic;
using Kadraj.Rendering;

namespace Kadraj.Live
{
    /// <summary>
    /// The pictures of the last moments, on the graphics card: a stream that is a little behind the screen knows what comes
    /// next. What must not be seen can be covered before it is sent. For one thread.
    /// </summary>
    sealed class PictureDelay : IDisposable
    {
        /// <summary>One of them. Its content stays the same until as many others came as there are places.</summary>
        internal sealed class Moment
        {
            public VideoPicture Picture;
            /// <summary>When it was taken, 100 ns (RecordingClock.Now)</summary>
            public long Time = long.MinValue;
            /// <summary>Somebody reads what stands in it.</summary>
            public bool IsRead;
        }

        readonly Gpu gpu;
        readonly Moment[] moments;
        readonly Resampler resampler;
        /// <summary>For pictures that are kept smaller than they came.</summary>
        Surface small;
        int newest = -1;

        public PictureDelay(Gpu gpu, int count)
        {
            this.gpu = gpu;
            moments = new Moment[Math.Max(1, count)];
            resampler = new Resampler(gpu);
        }

        /// <summary>Keeps this picture, in this size.</summary>
        public Moment Add(Surface picture, int width, int height, long time)
        {
            int i = (newest + 1) % moments.Length;
            Moment m = moments[i];
            if (m == null || m.Picture.Width != width || m.Picture.Height != height)
            {
                if (m != null) m.Picture.Dispose();
                m = moments[i] = new Moment { Picture = new VideoPicture(gpu, width, height, targets: true) };
            }
            lock (gpu.Sync)
            {
                // A camera's odd last row or column is left out.
                if (picture.Width - width > 1 || picture.Height - height > 1)
                {
                    if (small == null || small.Width != width || small.Height != height)
                    {
                        if (small != null) small.Dispose();
                        small = null;
                        small = gpu.CreateCanvas(width, height);
                    }
                    resampler.Draw(picture, small);
                    picture = small;
                }
                FrameRenderer.ToNv12(gpu, picture, m.Picture.LumaTarget, m.Picture.ChromaTarget);
            }
            m.Picture.Time = 0;
            m.Time = time;
            m.IsRead = false;
            newest = i;
            return m;
        }

        /// <summary>What was seen at this time: the newest one that is not newer. Null: that is longer ago than any of them.</summary>
        public Moment At(long time)
        {
            for (int k = 0; k < moments.Length && newest >= 0; k++)
            {
                Moment m = moments[(newest - k + moments.Length) % moments.Length];
                if (m == null) return null;
                if (m.Time <= time) return m;
            }
            return null;
        }

        public void Dispose()
        {
            foreach (Moment m in moments) if (m != null) m.Picture.Dispose();
            Array.Clear(moments, 0, moments.Length);
            newest = -1;
            if (small != null) small.Dispose();
            small = null;
            resampler.Dispose();
        }
    }

    /// <summary>Pieces of sound that somebody hears only later. They come on one thread and go on another one.</summary>
    sealed class SoundDelay
    {
        sealed class Piece
        {
            public float[] Samples;
            public int Frames, Channels;
            public long Position, Time;
        }

        /// <summary>When nobody takes them, the oldest are dropped.</summary>
        const int Most = 1000;
        readonly Queue<Piece> pieces = new Queue<Piece>();

        public void Add(float[] samples, int frames, int channels, long position, long time)
        {
            Piece p = new Piece { Samples = new float[frames * channels], Frames = frames, Channels = channels, Position = position, Time = time };
            Array.Copy(samples, p.Samples, p.Samples.Length);
            lock (pieces)
            {
                pieces.Enqueue(p);
                if (pieces.Count > Most) pieces.Dequeue();
            }
        }

        /// <summary>Hands on what came until this time.</summary>
        public void Give(long time, Action<float[], int, int, long> to)
        {
            while (true)
            {
                Piece p;
                lock (pieces)
                {
                    if (pieces.Count == 0 || pieces.Peek().Time > time) return;
                    p = pieces.Dequeue();
                }
                to(p.Samples, p.Frames, p.Channels, p.Position);
            }
        }
    }
}
