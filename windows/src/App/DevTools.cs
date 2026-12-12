using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.App
{
    /// <summary>
    /// Commands for development and for the automatic tests, run as "Kadraj.exe --command ...". Their output is Turkish,
    /// like that of the Mac version.
    /// </summary>
    static class DevTools
    {
        public static int Run(string[] a)
        {
            StreamWriter output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false));
            output.AutoFlush = true;
            Console.SetOut(output);
            try
            {
                switch (a[0])
                {
                    case "--backgrounds": return ShowBackgrounds(a[1]);
                    case "--media-test": return MediaTest.Run(a[1]);
                    case "--media-info": return MediaTest.Inspect(a[1]);
                    default:
                        Console.WriteLine("Bilinmeyen komut: " + a[0]);
                        return 2;
                }
            }
            catch (Exception e)
            {
                Console.WriteLine(e);
                return 1;
            }
        }

        /// <summary>All backgrounds in one picture.</summary>
        static int ShowBackgrounds(string path)
        {
            using (Gpu gpu = new Gpu())
            using (FrameRenderer renderer = new FrameRenderer(gpu))
            {
                Console.WriteLine(gpu.Name + (gpu.IsSoftware ? " (yazılım)" : ""));
                const int columns = 7, w = 320, h = 200;
                int rows = (Backgrounds.All.Count + columns - 1) / columns;
                byte[] sheet = new byte[columns * w * rows * h * 4];
                Project p = Project.New("Deneme", 10, new ScreenSource { PixelWidth = 1600, PixelHeight = 1000 }, null);
                Stopwatch clock = Stopwatch.StartNew();
                for (int i = 0; i < Backgrounds.All.Count; i++)
                {
                    p.Style.Background.GradientIndex = i;
                    using (Surface canvas = gpu.CreateCanvas(w, h))
                    {
                        renderer.Draw(new Scene(Json.Copy(p), new RecordingEvents(), w, h), null, null, 0, canvas);
                        byte[] pixels = gpu.ReadPixels(canvas);
                        for (int y = 0; y < h; y++)
                            Buffer.BlockCopy(pixels, y * w * 4, sheet, ((i / columns * h + y) * columns * w + i % columns * w) * 4, w * 4);
                    }
                }
                Console.WriteLine(clock.ElapsedMilliseconds + " ms");
                Pictures.Save(Pictures.FromPixels(sheet, columns * w, rows * h), path);
            }
            return 0;
        }
    }
}
