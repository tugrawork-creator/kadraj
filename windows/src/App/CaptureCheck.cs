using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;
using Kadraj.Capture;
using Kadraj.Interop;
using Windows.Graphics.Capture;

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
