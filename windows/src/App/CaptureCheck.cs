using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;
using Kadraj.Capture;
using Kadraj.Interop;
using Kadraj.Rendering;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;

namespace Kadraj.App
{
    /// <summary>What this Windows lets us record. For machines that nobody can look at.</summary>
    static class CaptureCheck
    {
        [DllImport("dwmapi.dll")]
        static extern int DwmIsCompositionEnabled(out bool enabled);

        sealed class Kind : Form
        {
            public int Extra;

            protected override bool ShowWithoutActivation { get { return true; } }

            protected override CreateParams CreateParams
            {
                get
                {
                    CreateParams p = base.CreateParams;
                    p.ExStyle |= Extra;
                    return p;
                }
            }
        }

        public static int Run()
        {
            bool composed;
            int hr = DwmIsCompositionEnabled(out composed);
            Console.WriteLine("Oturum " + System.Diagnostics.Process.GetCurrentProcess().SessionId + ", etkileşimli: " + Environment.UserInteractive + ", uzak: " + SystemInformation.TerminalServerSession
                + ", yönetici: " + new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator) + ", DWM: " + (hr < 0 ? "0x" + hr.ToString("X8") : composed.ToString()));
            try
            {
                Console.WriteLine("Windows.Graphics.Capture: " + GraphicsCaptureSession.IsSupported() + ", çerçevesiz kayıt izni: " + (GraphicsCapture.HideBorder(null) ?? "yok"));
            }
            catch (Exception e)
            {
                Console.WriteLine("Windows.Graphics.Capture: " + Short(e));
            }
            foreach (CaptureSource s in CaptureSource.Displays()) Try("ekran " + s.Title, delegate { return GraphicsCapture.ForMonitor(s.Handle); });
            foreach (CaptureSource s in CaptureSource.Windows()) Try("pencere " + s.Program + " [" + Desktop.ClassName(s.Handle) + "]", delegate { return GraphicsCapture.ForWindow(s.Handle); });
            Thread thread = new Thread(Kinds);
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            return 0;
        }

        // ------------------------------------------------------------------ A window that changes its size

        /// <summary>When the pool of pictures gets the new size: after a while, with the first picture that tells it, or as soon as the window has it.</summary>
        enum Renewal { Later, Picture, Window }

        /// <summary>--capture-sizes</summary>
        public static int Resized()
        {
            foreach (Renewal kind in Enum.GetValues(typeof(Renewal)))
            {
                Renewal renewal = kind;
                Thread thread = new Thread(delegate() { Sizes(renewal); });
                thread.SetApartmentState(ApartmentState.MTA);
                thread.Start();
                thread.Join();
            }
            return 0;
        }

        static void Sizes(Renewal renewal)
        {
            Console.WriteLine("Boyutu değişen pencere; görüntü havuzu " + (renewal == Renewal.Later ? "700 ms sonra yenileniyor" : renewal == Renewal.Picture ? "görüntüyle birlikte yenileniyor" : "pencereyle birlikte yenileniyor"));
            TestWindow window = TestWindow.Open(0);
            try
            {
                GraphicsCaptureItem item = GraphicsCapture.ForWindow(window.Window);
                const DirectXPixelFormat format = DirectXPixelFormat.B8G8R8A8UIntNormalized;
                Windows.Graphics.SizeInt32 size = item.Size;
                using (Gpu gpu = new Gpu())
                using (Direct3D11CaptureFramePool pool = Direct3D11CaptureFramePool.CreateFreeThreaded(GraphicsCapture.Wrap(gpu.Device), format, 3, size))
                using (GraphicsCaptureSession session = pool.CreateCaptureSession(item))
                {
                    session.StartCapture();
                    foreach (Size wanted in new[] { new Size(640, 360), new Size(400, 360), new Size(700, 300) })
                    {
                        window.Wanted = wanted;
                        Console.WriteLine("  " + wanted.Width + "x" + wanted.Height);
                        string last = "";
                        int pictures = 0;
                        Stopwatch time = Stopwatch.StartNew();
                        while (time.ElapsedMilliseconds < 1400)
                        {
                            Windows.Graphics.SizeInt32 now = size;
                            if (renewal == Renewal.Later && time.ElapsedMilliseconds > 700) now = new Windows.Graphics.SizeInt32 { Width = wanted.Width, Height = wanted.Height };
                            if (renewal == Renewal.Window) now = item.Size;
                            Direct3D11CaptureFrame frame = null;
                            if (Same(now, size))
                            {
                                frame = pool.TryGetNextFrame();
                                if (frame == null)
                                {
                                    Thread.Sleep(5);
                                    continue;
                                }
                                pictures++;
                                string what = Describe(gpu, frame) + ", pencere " + item.Size.Width + "x" + item.Size.Height;
                                if (what != last) Console.WriteLine("    " + time.ElapsedMilliseconds + " ms, " + pictures + ". görüntü: " + what);
                                last = what;
                                if (renewal == Renewal.Picture) now = frame.ContentSize;
                                frame.Dispose();
                            }
                            if (Same(now, size)) continue;
                            size = now;
                            pool.Recreate(GraphicsCapture.Wrap(gpu.Device), format, 3, size);
                            Console.WriteLine("    " + time.ElapsedMilliseconds + " ms, havuz " + size.Width + "x" + size.Height);
                        }
                        Console.WriteLine("    " + pictures + " görüntü");
                    }
                }
            }
            catch (Exception e)
            {
                Console.WriteLine("  " + Short(e));
            }
            finally
            {
                window.End();
            }
        }

        static bool Same(Windows.Graphics.SizeInt32 a, Windows.Graphics.SizeInt32 b)
        {
            return a.Width == b.Width && a.Height == b.Height;
        }

        /// <summary>The size that the picture claims to have, and how far the two colours of the test window really reach.</summary>
        static string Describe(Gpu gpu, Direct3D11CaptureFrame frame)
        {
            TextureDesc d = GraphicsCapture.Describe(frame.Surface);
            IntPtr texture = GraphicsCapture.TextureOf(frame.Surface);
            try
            {
                using (Surface copy = gpu.CreateCanvas((int)d.Width, (int)d.Height))
                {
                    Box all = new Box { Right = d.Width, Bottom = d.Height, Back = 1 };
                    lock (gpu.Sync) gpu.Context.CopySubresourceRegion(copy.Texture, 0, 0, 0, 0, texture, 0, ref all);
                    byte[] pixels = gpu.ReadPixels(copy);
                    int orange = 0, blue = 0;
                    for (int x = 0; x < (int)d.Width; x++)
                    {
                        int green = pixels[(200 * (int)d.Width + x) * 4 + 1];
                        if (Math.Abs(green - Color.Orange.G) < 12) orange++;
                        else if (Math.Abs(green - Color.SteelBlue.G) < 12) blue++;
                    }
                    return "içerik " + frame.ContentSize.Width + "x" + frame.ContentSize.Height + ", doku " + d.Width + "x" + d.Height + ", renkler " + orange + "+" + blue;
                }
            }
            finally
            {
                Marshal.Release(texture);
            }
        }

        // ------------------------------------------------------------------ Kinds of windows

        static void Kinds()
        {
            foreach (FormBorderStyle border in new[] { FormBorderStyle.Sizable, FormBorderStyle.None })
                foreach (bool inTaskbar in new[] { true, false })
                    foreach (bool onTop in new[] { false, true })
                        foreach (int extra in new[] { 0, (int)Desktop.NoActivate, (int)Desktop.ToolWindow })
                        {
                            using (Kind f = new Kind { FormBorderStyle = border, ShowInTaskbar = inTaskbar, TopMost = onTop, Extra = extra, StartPosition = FormStartPosition.Manual })
                            {
                                Rectangle area = Screen.PrimaryScreen.WorkingArea;
                                f.Bounds = new Rectangle(area.Right - 420, area.Bottom - 320, 400, 300);
                                f.Text = "Kadraj deneme penceresi";
                                f.Show();
                                for (int i = 0; i < 10; i++)
                                {
                                    Application.DoEvents();
                                    Thread.Sleep(10);
                                }
                                IntPtr handle = f.Handle;
                                Try((border == FormBorderStyle.None ? "çerçevesiz" : "çerçeveli") + (inTaskbar ? "" : ", görev çubuğunda yok") + (onTop ? ", üstte" : "")
                                    + (extra == (int)Desktop.NoActivate ? ", etkinleşmez" : extra != 0 ? ", araç penceresi" : ""), delegate { return GraphicsCapture.ForWindow(handle); });
                            }
                        }
        }

        static void Try(string what, Func<GraphicsCaptureItem> make)
        {
            string result;
            try
            {
                GraphicsCaptureItem item = make();
                result = item.Size.Width + "x" + item.Size.Height;
            }
            catch (Exception e)
            {
                result = Short(e);
            }
            Console.WriteLine("  " + what + ": " + result);
        }

        static string Short(Exception e)
        {
            return e.GetType().Name + " 0x" + e.HResult.ToString("X8") + " " + UserException.Describe(e, "");
        }
    }
}
