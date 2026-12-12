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

        /// <summary>--capture-sizes</summary>
        public static int Resized()
        {
            foreach (Listener kind in Enum.GetValues(typeof(Listener)))
            {
                Listener listener = kind;
                Thread thread = new Thread(delegate() { Sizes(listener); });
                thread.SetApartmentState(ApartmentState.MTA);
                thread.Start();
                thread.Join();
            }
            return 0;
        }

        /// <summary>What the thread does that the recording belongs to.</summary>
        enum Listener { Nothing, Messages, Queue }

        [StructLayout(LayoutKind.Sequential)]
        struct QueueOptions
        {
            public int Size, ThreadType, ApartmentType;
        }

        [DllImport("CoreMessaging.dll", ExactSpelling = true)]
        static extern int CreateDispatcherQueueController(QueueOptions options, out IntPtr controller);

        /// <summary>Windows 11 tells the new size with the next picture. What do others do?</summary>
        static void Sizes(Listener listener)
        {
            Console.WriteLine("Boyutu değişen pencere, " + (listener == Listener.Nothing ? "ileti beklemeyen iş parçacığı" : listener == Listener.Messages ? "ileti işleyen iş parçacığı" : "ileti kuyruğu olan iş parçacığı"));
            TestWindow window = TestWindow.Open(0);
            try
            {
                IntPtr controller = IntPtr.Zero;
                if (listener == Listener.Queue) MF.Check(CreateDispatcherQueueController(new QueueOptions { Size = 12, ThreadType = 2 }, out controller));
                GraphicsCaptureItem item = GraphicsCapture.ForWindow(window.Window);
                const DirectXPixelFormat format = DirectXPixelFormat.B8G8R8A8UIntNormalized;
                using (Gpu gpu = new Gpu())
                using (Direct3D11CaptureFramePool pool = Direct3D11CaptureFramePool.CreateFreeThreaded(GraphicsCapture.Wrap(gpu.Device), format, 3, item.Size))
                using (GraphicsCaptureSession session = pool.CreateCaptureSession(item))
                {
                    session.StartCapture();
                    foreach (Size wanted in new[] { new Size(640, 360), new Size(400, 360), new Size(700, 300) })
                    {
                        window.Wanted = wanted;
                        Console.WriteLine("  " + wanted.Width + "x" + wanted.Height);
                        string last = "";
                        bool renewed = false;
                        for (Stopwatch time = Stopwatch.StartNew(); time.ElapsedMilliseconds < 1400; )
                        {
                            if (listener != Listener.Nothing) Application.DoEvents();
                            if (!renewed && time.ElapsedMilliseconds > 700)
                            {
                                renewed = true;
                                last = "";
                                pool.Recreate(GraphicsCapture.Wrap(gpu.Device), format, 3, new Windows.Graphics.SizeInt32 { Width = wanted.Width, Height = wanted.Height });
                            }
                            Direct3D11CaptureFrame frame = pool.TryGetNextFrame();
                            if (frame == null)
                            {
                                Thread.Sleep(5);
                                continue;
                            }
                            string now = Describe(gpu, frame) + ", öge " + item.Size.Width + "x" + item.Size.Height;
                            frame.Dispose();
                            if (now != last) Console.WriteLine("    " + time.ElapsedMilliseconds + " ms" + (renewed ? ", havuz yeni: " : ": ") + now);
                            last = now;
                        }
                        GraphicsCaptureItem other = GraphicsCapture.ForWindow(window.Window);
                        Console.WriteLine("    yeni öge " + other.Size.Width + "x" + other.Size.Height);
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

        /// <summary>The size that the picture claims to have, and how far the two colours of the test window really reach.</summary>
        static string Describe(Gpu gpu, Direct3D11CaptureFrame frame)
        {
            IntPtr texture = GraphicsCapture.TextureOf(frame.Surface);
            try
            {
                TextureDesc d;
                ((ID3D11Texture2D)Marshal.GetObjectForIUnknown(texture)).GetDesc(out d);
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
