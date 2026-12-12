using System;
using System.IO;
using System.Threading;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Kadraj.App;
using Kadraj.Media;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Editor
{
    /// <summary>
    /// Small pictures of the whole recording for the timeline. A thread of its own makes them, with a graphics device of
    /// its own that is given back when all are there.
    /// </summary>
    sealed class Thumbnails : IDisposable
    {
        const int Fewest = 8, Most = 120, Side = 280;
        /// <summary>Seconds between two pictures, unless there are too many or too few.</summary>
        const double Distance = 1.5;

        readonly string path;
        readonly double duration, step;
        readonly int width, height;
        readonly BitmapSource[] pictures;
        readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
        readonly Thread thread;
        volatile bool closing;

        /// <summary>One more picture. On the thread of the interface.</summary>
        public event Action Added;
        public bool IsComplete { get; private set; }

        public Thumbnails(Project project, string folder)
        {
            path = Path.Combine(folder, project.Screen.File);
            duration = project.Duration;
            int count = (int)Maths.Clamp(Math.Ceiling(duration / Distance), Fewest, Most);
            step = duration / count;
            pictures = new BitmapSource[count];
            double aspect = project.Screen.PixelWidth > 0 && project.Screen.PixelHeight > 0 ? project.Screen.PixelWidth / (double)project.Screen.PixelHeight : 16.0 / 9;
            width = Math.Max(2, (int)Math.Round(aspect >= 1 ? Side : Side * aspect));
            height = Math.Max(2, (int)Math.Round(aspect >= 1 ? Side / aspect : Side));
            thread = new Thread(Work);
            thread.Name = "Thumbnails";
            thread.IsBackground = true;
            thread.Priority = ThreadPriority.BelowNormal;
            thread.SetApartmentState(ApartmentState.MTA);
            if (step > 0) thread.Start();
        }

        /// <summary>The picture for a moment of the recording, or one nearby as long as it is missing; null = none.</summary>
        public BitmapSource At(double source)
        {
            int index = step > 0 ? (int)Maths.Clamp(Math.Floor(source / step), 0, pictures.Length - 1) : 0;
            for (int d = 0; d <= 4; d++)
            {
                if (index - d >= 0 && pictures[index - d] != null) return pictures[index - d];
                if (index + d < pictures.Length && pictures[index + d] != null) return pictures[index + d];
            }
            return null;
        }

        /// <summary>Returns once the file is closed.</summary>
        public void Dispose()
        {
            closing = true;
            if (thread.IsAlive) thread.Join(5000);
        }

        void Work()
        {
            try
            {
                using (Gpu gpu = new Gpu())
                using (VideoReader reader = new VideoReader(gpu, path))
                using (Resampler resampler = new Resampler(gpu))
                using (Surface canvas = gpu.CreateCanvas(width, height))
                {
                    // Every fourth one first: that gives an idea of the whole soon.
                    for (int pass = 0; pass < 2; pass++)
                        for (int i = 0; i < pictures.Length && !closing; i++)
                            if (i % 4 == 0 == (pass == 0)) Make(gpu, reader, resampler, canvas, i);
                }
            }
            catch (Exception e)
            {
                // The timeline works without pictures.
                if (!closing) CrashLog.Write(e);
            }
            dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate { IsComplete = true; }));
        }

        void Make(Gpu gpu, VideoReader reader, Resampler resampler, Surface canvas, int index)
        {
            VideoPicture p = reader.At((index + 0.5) * step);
            if (p == null) return;
            resampler.Draw(p, canvas);
            BitmapSource b = Pictures.FromPixels(gpu.ReadPixels(canvas), width, height);
            dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate
            {
                if (closing) return;
                pictures[index] = b;
                if (Added != null) Added();
            }));
        }
    }
}
