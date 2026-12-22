using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Kadraj.App;
using Kadraj.Media;
using Kadraj.Rendering;

namespace Kadraj.Highlights
{
    /// <summary>
    /// Small pictures of moments of a film, in the order in which they are wanted. Those that need no other picture are much
    /// quicker to have, so it is one of them, as near as possible. A thread of its own makes them, with a graphics device that is
    /// given back when nothing more is wanted for a while.
    /// </summary>
    sealed class HighlightPictures : IDisposable
    {
        /// <summary>The longest side (pixels), and how many are kept</summary>
        const int Side = 360, Most = 240;
        /// <summary>A picture may be so far away from the moment (seconds).</summary>
        const double Near = 1.5;

        /// <summary>What it takes to read them</summary>
        sealed class Source : IDisposable
        {
            readonly Gpu gpu = new Gpu();
            readonly Resampler resampler;
            readonly VideoReader reader;
            readonly double[] keys;
            Surface canvas;

            public Source(string path)
            {
                try
                {
                    keys = Mp4Info.Read(path).Keys.ToArray();
                    resampler = new Resampler(gpu);
                    reader = new VideoReader(gpu, path);
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            public BitmapSource At(double time)
            {
                int after = Array.BinarySearch(keys, time);
                if (after < 0) after = ~after;
                double best = double.MaxValue;
                for (int i = Math.Max(0, after - 1); i <= after && i < keys.Length; i++) if (Math.Abs(keys[i] - time) < Math.Abs(best - time)) best = keys[i];
                // Not before it begins: times are rounded in many places.
                VideoPicture p = reader.At(Math.Abs(best - time) <= Near ? best + 0.002 : time);
                if (p == null) return null;
                if (canvas == null)
                {
                    double k = Math.Min(1, Side / (double)Math.Max(p.VisibleWidth, p.VisibleHeight));
                    canvas = gpu.CreateCanvas(Math.Max(2, (int)Math.Round(p.VisibleWidth * k)), Math.Max(2, (int)Math.Round(p.VisibleHeight * k)));
                }
                resampler.Draw(p, canvas);
                return Pictures.FromPixels(gpu.ReadPixels(canvas), canvas.Width, canvas.Height);
            }

            public void Dispose()
            {
                if (canvas != null) canvas.Dispose();
                if (reader != null) reader.Dispose();
                if (resampler != null) resampler.Dispose();
                gpu.Dispose();
            }
        }

        readonly string path;
        readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
        readonly Dictionary<double, BitmapSource> made = new Dictionary<double, BitmapSource>();
        readonly List<double> wanted = new List<double>();
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        readonly Thread thread;
        volatile bool closing;

        /// <summary>There is one more. On the thread of the interface.</summary>
        public event Action Added;

        public HighlightPictures(string path)
        {
            this.path = path;
            thread = new Thread(Work);
            thread.Name = "Highlight pictures";
            thread.IsBackground = true;
            thread.Priority = ThreadPriority.BelowNormal;
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
        }

        /// <summary>The picture of this moment; null = there is none (yet).</summary>
        public BitmapSource At(double time)
        {
            BitmapSource b;
            return made.TryGetValue(time, out b) ? b : null;
        }

        /// <summary>From now on these are wanted and nothing else, the first one first.</summary>
        public void Want(IEnumerable<double> times)
        {
            List<double> all = times.Distinct().ToList();
            if (made.Count > Most) foreach (double old in made.Keys.Except(all).ToList()) made.Remove(old);
            lock (wanted)
            {
                wanted.Clear();
                wanted.AddRange(all.Where(t => !made.ContainsKey(t)));
            }
            wake.Set();
        }

        /// <summary>Returns once the file is closed.</summary>
        public void Dispose()
        {
            if (closing) return;
            closing = true;
            wake.Set();
            thread.Join(5000);
        }

        void Work()
        {
            // A device that is not needed any more is given back after so long (milliseconds).
            const int idle = 3000;
            Source source = null;
            int failures = 0;
            while (!closing)
            {
                double? next = null;
                lock (wanted)
                    if (wanted.Count > 0)
                    {
                        next = wanted[0];
                        wanted.RemoveAt(0);
                    }
                if (next == null)
                {
                    if (wake.WaitOne(source == null ? Timeout.Infinite : idle) || source == null) continue;
                    source.Dispose();
                    source = null;
                    continue;
                }
                double time = next.Value;
                BitmapSource picture = null;
                try
                {
                    if (source == null) source = new Source(path);
                    picture = source.At(time);
                }
                catch (Exception e)
                {
                    // The moments can be watched without them. The driver of the graphics card may have been started anew, though.
                    if (!closing) CrashLog.Write(e);
                    if (source != null) source.Dispose();
                    source = null;
                    if (++failures == 3) break;
                }
                dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate
                {
                    if (closing) return;
                    made[time] = picture;
                    if (picture != null && Added != null) Added();
                }));
            }
            if (source != null) source.Dispose();
        }
    }
}
