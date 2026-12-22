using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Kadraj.App;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Characters
{
    /// <summary>
    /// Draws characters for windows, with one device for all of them and on a thread of its own, which is only there while
    /// somebody needs it.
    /// </summary>
    static class CharacterStudio
    {
        /// <summary>A picture that somebody wants to have</summary>
        public sealed class Order
        {
            public CharacterStyle Who;
            /// <summary>For Cast.Of</summary>
            public string Folder;
            public CharacterPose Pose;
            /// <summary>Of the picture, in pixels; and where on it the card lies that the character looks out of</summary>
            public int Width, Height;
            public Area Card;
            public double Radius;
            /// <summary>On the thread of the studio: rows of BGRA bytes, premultiplied as WPF wants to have them. Null: it did not work.</summary>
            public Action<byte[]> Done;
        }

        /// <summary>What is drawn on, and the way out of the graphics card</summary>
        sealed class Sheet
        {
            public Surface Canvas;
            public IntPtr Staging;

            public void Dispose()
            {
                Canvas.Dispose();
                if (Staging != IntPtr.Zero) Marshal.Release(Staging);
            }
        }

        /// <summary>So long it waits for another order before it gives everything back (ms).</summary>
        const int Patience = 8000;
        const int MostSheets = 4, MostFailures = 3;

        static readonly List<Order> orders = new List<Order>();
        /// <summary>Those who are being made ready for the first time. True: that is over, with or without luck.</summary>
        static readonly Dictionary<Figure, bool> made = new Dictionary<Figure, bool>();
        static bool isOpen;
        static int failures;

        public static void Draw(Order order)
        {
            lock (orders)
            {
                if (failures > MostFailures) return;
                orders.Add(order);
                Monitor.PulseAll(orders);
                if (isOpen) return;
                isOpen = true;
            }
            Thread thread = new Thread(Work) { Name = "Characters", IsBackground = true, Priority = ThreadPriority.BelowNormal };
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
        }

        static void Work()
        {
            Gpu gpu = null;
            CharacterPainter painter = null;
            List<Sheet> sheets = new List<Sheet>();
            Action close = delegate
            {
                foreach (Sheet s in sheets) s.Dispose();
                sheets.Clear();
                if (painter != null) painter.Dispose();
                painter = null;
                if (gpu != null) gpu.Dispose();
                gpu = null;
            };
            while (true)
            {
                Order order;
                lock (orders)
                {
                    order = Next();
                    if (order == null)
                    {
                        // Nobody wants anything, or only those who are not ready yet.
                        if (Monitor.Wait(orders, Patience) || orders.Count > 0) continue;
                        isOpen = false;
                        break;
                    }
                }
                byte[] pixels = null;
                try
                {
                    if (gpu != null && gpu.IsLost) close();
                    if (gpu == null) painter = new CharacterPainter(gpu = new Gpu());
                    pixels = Draw(gpu, painter, sheets, order);
                    failures = 0;
                }
                catch (Exception e)
                {
                    // The window goes on without a character.
                    CrashLog.Write(e);
                    failures++;
                    close();
                }
                order.Done(pixels);
            }
            close();
        }

        /// <summary>What can be drawn now. Whoever is wanted for the first time is made ready elsewhere, so that the others go on moving.</summary>
        static Order Next()
        {
            foreach (Figure each in orders.OrderBy(o => o.Who.Own != null).ThenBy(o => o.Who.Kind).Select(FigureOf).Distinct())
            {
                Figure figure = each;
                if (figure.IsReady || made.ContainsKey(figure)) continue;
                made[figure] = false;
                Task.Run(delegate
                {
                    try
                    {
                        figure.GetReady();
                    }
                    catch
                    {
                        // Drawing it tries that again, and says what is wrong.
                    }
                    lock (orders)
                    {
                        made[figure] = true;
                        Monitor.PulseAll(orders);
                    }
                });
            }
            Order next = orders.Find(o =>
            {
                Figure figure = FigureOf(o);
                bool isOver;
                return figure.IsReady || made.TryGetValue(figure, out isOver) && isOver;
            });
            if (next != null)
            {
                orders.Remove(next);
                made.Remove(FigureOf(next));
            }
            return next;
        }

        static Figure FigureOf(Order o)
        {
            return Cast.Of(o.Who, o.Folder);
        }

        static byte[] Draw(Gpu gpu, CharacterPainter painter, List<Sheet> sheets, Order o)
        {
            Sheet sheet = sheets.Find(s => s.Canvas.Width == o.Width && s.Canvas.Height == o.Height);
            if (sheet == null)
            {
                if (sheets.Count == MostSheets)
                {
                    sheets[0].Dispose();
                    sheets.RemoveAt(0);
                }
                sheet = new Sheet { Canvas = gpu.CreateCanvas(o.Width, o.Height) };
                sheets.Add(sheet);
                sheet.Staging = gpu.CreateStaging(o.Width, o.Height);
            }
            Colouring colours = Cast.LookOf(o.Who);
            Area place;
            Surface character = painter.Draw(FigureOf(o), colours, o.Pose, o.Card, o.Radius, o.Width, o.Height, out place, o.Who.HasCard ? 1 : 0);
            lock (gpu.Sync)
            {
                Constants c = new Constants();
                c.SetCanvas(o.Width, o.Height);
                c.Quad = new Float4(0, 0, o.Width, o.Height);
                gpu.Begin(sheet.Canvas.Target, o.Width, o.Height);
                gpu.Draw("Solid", ref c, false);        // nothing: transparent
                if (o.Who.HasCard) CharacterPainter.DrawCard(gpu, ref c, colours, o.Card, o.Radius);
                if (character != null) CharacterPainter.DrawPicture(gpu, ref c, character, place);
                gpu.End();
            }
            byte[] pixels = gpu.ReadPixels(sheet.Canvas, sheet.Staging);
            Premultiply(pixels);
            return pixels;
        }

        static readonly double[] light = MakeLight();

        static double[] MakeLight()
        {
            double[] all = new double[256];
            for (int i = 0; i < 256; i++) all[i] = i <= 10 ? i / 255.0 / 12.92 : Math.Pow((i / 255.0 + 0.055) / 1.055, 2.4);
            return all;
        }

        /// <summary>The graphics card multiplies light with the opacity, WPF multiplies the stored numbers. It matters at the edges only.</summary>
        static void Premultiply(byte[] pixels)
        {
            for (int i = 0; i < pixels.Length; i += 4)
            {
                int a = pixels[i + 3];
                if (a == 0 || a == 255) continue;
                for (int k = i; k < i + 3; k++)
                {
                    double c = Math.Min(1, light[pixels[k]] * 255 / a);
                    pixels[k] = (byte)((c <= 0.0031308 ? c * 12.92 : 1.055 * Math.Pow(c, 1 / 2.4) - 0.055) * a + 0.5);
                }
            }
        }
    }
}
