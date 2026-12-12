using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Kadraj.App;
using Kadraj.Rendering;

namespace Kadraj.Editor
{
    /// <summary>
    /// Small pictures of the built-in backgrounds. They are drawn once, by what also draws the video: what one picks is
    /// what one gets. Thread of the interface.
    /// </summary>
    static class Swatches
    {
        const int Side = 96;

        static BitmapSource[] pictures;
        static readonly List<Action> waiting = new List<Action>();
        static bool hasBegun;

        /// <summary>Null as long as they are not ready.</summary>
        public static BitmapSource At(int index)
        {
            return pictures == null ? null : pictures[index];
        }

        /// <summary>At once if they are there already.</summary>
        public static void WhenReady(Action action)
        {
            if (pictures != null)
            {
                action();
                return;
            }
            waiting.Add(action);
            if (hasBegun) return;
            hasBegun = true;
            Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
            Task.Run(delegate
            {
                BitmapSource[] made = Draw();
                dispatcher.BeginInvoke((Action)delegate
                {
                    pictures = made;
                    foreach (Action a in waiting) a();
                    waiting.Clear();
                });
            });
        }

        static BitmapSource[] Draw()
        {
            BitmapSource[] result = new BitmapSource[Backgrounds.All.Count];
            try
            {
                using (Gpu gpu = new Gpu())
                using (Surface canvas = gpu.CreateCanvas(Side, Side))
                    for (int i = 0; i < result.Length; i++)
                    {
                        lock (gpu.Sync)
                        {
                            gpu.Begin(canvas.Target, Side, Side);
                            Constants c = new Constants();
                            c.SetCanvas(Side, Side);
                            c.Quad = new Float4(0, 0, Side, Side);
                            FrameRenderer.DrawGradient(gpu, Backgrounds.At(i), ref c, Side, Side);
                            gpu.End();
                        }
                        result[i] = Pictures.FromPixels(gpu.ReadPixels(canvas), Side, Side);
                    }
            }
            catch (Exception e)
            {
                CrashLog.Write(e);      // the names remain
            }
            return result;
        }
    }
}
