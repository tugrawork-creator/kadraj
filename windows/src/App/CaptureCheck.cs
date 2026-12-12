using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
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
            gpu = Task.Run(delegate { return new Gpu(); }).Result;
            foreach (CaptureSource s in CaptureSource.Displays()) Try("ekran " + s.Title, delegate { return GraphicsCapture.ForMonitor(s.Handle); });
            foreach (CaptureSource s in CaptureSource.Windows()) Try("pencere " + s.Program + " [" + Desktop.ClassName(s.Handle) + "]", delegate { return GraphicsCapture.ForWindow(s.Handle); });
            Thread thread = new Thread(Kinds);
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            gpu.Dispose();
            return 0;
        }

        // ------------------------------------------------------------------ A window that changes its size

        /// <summary>What the recorder wants from Windows, alone and all together.</summary>
        [Flags]
        enum Wish { None, NoCursor = 1, NoBorder = 2, HoldPicture = 4, All = 7 }

        /// <summary>--capture-sizes: where Windows tells the new size of a window, and what the pictures look like then.</summary>
        public static int Resized()
        {
            foreach (Wish w in Enum.GetValues(typeof(Wish)))
            {
                Wish wish = w;
                Thread thread = new Thread(delegate() { Sizes(wish); });
                thread.SetApartmentState(ApartmentState.MTA);
                thread.Start();
                thread.Join();
            }
            return 0;
        }

        static void Sizes(Wish wish)
        {
            Console.WriteLine("Boyutu değişen pencere: " + wish);
            TestWindow window = TestWindow.Open(0);
            Direct3D11CaptureFrame held = null;
            try
            {
                GraphicsCaptureItem item = GraphicsCapture.ForWindow(window.Window);
                const DirectXPixelFormat format = DirectXPixelFormat.B8G8R8A8UIntNormalized;
                using (Gpu gpu = new Gpu())
                using (Direct3D11CaptureFramePool pool = Direct3D11CaptureFramePool.CreateFreeThreaded(GraphicsCapture.Wrap(gpu.Device), format, 3, new Windows.Graphics.SizeInt32 { Width = 800, Height = 600 }))
                using (GraphicsCaptureSession session = pool.CreateCaptureSession(item))
                {
                    if ((wish & Wish.NoCursor) != 0) session.IsCursorCaptureEnabled = false;
                    if ((wish & Wish.NoBorder) != 0) GraphicsCapture.HideBorder(session);
                    session.StartCapture();
                    foreach (Size wanted in new[] { new Size(640, 360), new Size(400, 360), new Size(700, 300) })
                    {
                        window.Wanted = wanted;
                        Console.WriteLine("  " + wanted.Width + "x" + wanted.Height);
                        string last = "";
                        int pictures = 0;
                        Stopwatch time = Stopwatch.StartNew();
                        while (time.ElapsedMilliseconds < 800)
                        {
                            Direct3D11CaptureFrame frame = pool.TryGetNextFrame();
                            if (frame == null)
                            {
                                Thread.Sleep(5);
                                continue;
                            }
                            pictures++;
                            string what = Describe(gpu, frame) + ", pencere " + item.Size.Width + "x" + item.Size.Height;
                            if (what != last) Console.WriteLine("    " + time.ElapsedMilliseconds + " ms, " + pictures + ". görüntü: " + what);
                            last = what;
                            if (held != null) held.Dispose();
                            held = null;
                            if ((wish & Wish.HoldPicture) != 0) held = frame;
                            else frame.Dispose();
                        }
                        Console.WriteLine("    " + pictures + " görüntü");
                    }
                    if (held != null) held.Dispose();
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
                                Settle();
                                IntPtr handle = f.Handle;
                                string what = (border == FormBorderStyle.None ? "çerçevesiz" : "çerçeveli") + (inTaskbar ? "" : ", görev çubuğunda yok") + (onTop ? ", üstte" : "")
                                    + (extra == (int)Desktop.NoActivate ? ", etkinleşmez" : extra != 0 ? ", araç penceresi" : "");
                                Try(what, delegate { return GraphicsCapture.ForWindow(handle); });
                                if (!inTaskbar || onTop || extra != 0) continue;
                                f.WindowState = FormWindowState.Maximized;
                                Settle();
                                Try(what + ", ekranı kaplıyor", delegate { return GraphicsCapture.ForWindow(handle); });
                            }
                        }
        }

        static void Settle()
        {
            for (int i = 0; i < 10; i++)
            {
                Application.DoEvents();
                Thread.Sleep(10);
            }
        }

        static Gpu gpu;

        static void Try(string what, Func<GraphicsCaptureItem> make)
        {
            string result;
            try
            {
                GraphicsCaptureItem item = make();
                result = item.Size.Width + "x" + item.Size.Height + Task.Run(delegate { return Compare(item); }).Result;
            }
            catch (Exception e)
            {
                result = Short(e.GetBaseException());
            }
            Console.WriteLine("  " + what + ": " + result);
        }

        /// <summary>The recorder relies on it that the pictures of a window have the size that the window tells.</summary>
        static string Compare(GraphicsCaptureItem item)
        {
            using (Direct3D11CaptureFramePool pool = Direct3D11CaptureFramePool.CreateFreeThreaded(GraphicsCapture.Wrap(gpu.Device), DirectXPixelFormat.B8G8R8A8UIntNormalized, 1, item.Size))
            using (GraphicsCaptureSession session = pool.CreateCaptureSession(item))
            {
                session.StartCapture();
                for (Stopwatch time = Stopwatch.StartNew(); time.ElapsedMilliseconds < 1000; Thread.Sleep(5))
                {
                    Direct3D11CaptureFrame frame = pool.TryGetNextFrame();
                    if (frame == null) continue;
                    string size = frame.ContentSize.Width + "x" + frame.ContentSize.Height;
                    frame.Dispose();
                    return size == item.Size.Width + "x" + item.Size.Height ? "" : ", GÖRÜNTÜSÜ " + size;
                }
            }
            return ", görüntüsü gelmedi";
        }

        static string Short(Exception e)
        {
            return e.GetType().Name + " 0x" + e.HResult.ToString("X8") + " " + UserException.Describe(e, "");
        }
    }
}
