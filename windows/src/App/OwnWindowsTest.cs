using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Kadraj.Capture;
using Kadraj.Interop;
using Kadraj.Recorder;
using Kadraj.Rendering;
using Kadraj.Shots;

namespace Kadraj.App
{
    /// <summary>
    /// The small windows that Kadraj shows beside a recording: one sees them on the display, but in no picture. Clicks go past
    /// them, and through those that are only to be seen. Opens windows and clicks, so only on GitHub's machines.
    /// </summary>
    static class OwnWindowsTest
    {
        [DllImport("user32.dll", ExactSpelling = true)]
        static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll", ExactSpelling = true)]
        static extern void mouse_event(uint flags, int x, int y, uint data, IntPtr extra);

        static int problems;
        static string folder;
        static volatile int clicksBelow, clicksHere;
        /// <summary>The window that stands for another program</summary>
        static IntPtr below;
        static readonly Color Green = Color.FromRgb(0, 200, 0);

        static void Check(bool condition, string what)
        {
            Console.WriteLine((condition ? "  tamam  " : "  HATA   ") + what);
            if (!condition) problems++;
        }

        /// <summary>A thread with windows of its own, as another program has one</summary>
        static Dispatcher Interface(Action begin)
        {
            Dispatcher d = null;
            using (ManualResetEvent isReady = new ManualResetEvent(false))
            {
                Thread thread = new Thread(delegate()
                {
                    begin();
                    d = Dispatcher.CurrentDispatcher;
                    isReady.Set();
                    Dispatcher.Run();
                });
                thread.SetApartmentState(ApartmentState.STA);
                thread.IsBackground = true;
                thread.Start();
                isReady.WaitOne();
            }
            return d;
        }

        /// <summary>What another program would show below: one colour on the whole display. It counts the clicks that reach it.</summary>
        static void Cover(RectI all)
        {
            Window w = new Window
            {
                WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowActivated = false, ShowInTaskbar = false, Topmost = true, Background = new SolidColorBrush(Green),
                Left = 0, Top = 0, Width = all.Width, Height = all.Height
            };
            w.PreviewMouseLeftButtonDown += delegate { clicksBelow++; };
            w.SourceInitialized += delegate
            {
                below = new WindowInteropHelper(w).Handle;
                // Clicked on it must not come to the front: it has to be above all others as well, to hide what else is on the desktop.
                Desktop.SetWindowLongPtr(below, Desktop.ExStyle, new IntPtr(Desktop.GetWindowLongPtr(below, Desktop.ExStyle).ToInt64() | Desktop.NoActivate));
                HwndSource.FromHwnd(below).AddHook(delegate(IntPtr window, int message, IntPtr a, IntPtr b, ref bool handled)
                {
                    const int mouseActivate = 0x21, doNotActivate = 3;
                    if (message != mouseActivate) return IntPtr.Zero;
                    handled = true;
                    return new IntPtr(doNotActivate);
                });
            };
            w.Show();
        }

        static bool IsAbove(IntPtr window, IntPtr other)
        {
            const uint next = 2;
            for (IntPtr w = Desktop.GetWindow(window, next); w != IntPtr.Zero; w = Desktop.GetWindow(w, next)) if (w == other) return true;
            return false;
        }

        static string Click(int x, int y)
        {
            clicksBelow = clicksHere = 0;
            SetCursorPos(x, y);
            Thread.Sleep(80);
            mouse_event(2, 0, 0, 0, IntPtr.Zero);
            Thread.Sleep(30);
            mouse_event(4, 0, 0, 0, IntPtr.Zero);
            // A slow computer takes its time to bring it.
            for (int i = 0; i < 40 && clicksBelow + clicksHere == 0; i++) Thread.Sleep(50);
            Thread.Sleep(120);
            return clicksBelow == 1 && clicksHere == 0 ? "alttaki" : clicksBelow == 0 && clicksHere == 1 ? "pencere" : clicksHere + "/" + clicksBelow;
        }

        static Shot Look(ShotCamera camera, CaptureSource display)
        {
            return camera.Take(new List<CaptureSource> { display })[0];
        }

        /// <summary>How many pixels are not the same in both pictures of the display, there</summary>
        static int Differing(Shot a, Shot b, RectI place)
        {
            int count = 0;
            for (int y = Math.Max(0, place.Top); y < Math.Min(a.Height, place.Bottom); y++)
                for (int x = Math.Max(0, place.Left); x < Math.Min(a.Width, place.Right); x++)
                {
                    int i = (y * a.Width + x) * 4;
                    if (Math.Abs(a.Pixels[i] - b.Pixels[i]) + Math.Abs(a.Pixels[i + 1] - b.Pixels[i + 1]) + Math.Abs(a.Pixels[i + 2] - b.Pixels[i + 2]) > 6) count++;
                }
            return count;
        }

        /// <param name="folder">For pictures of the windows as they look on the display</param>
        public static int Run(string folder)
        {
            if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true")
            {
                Console.WriteLine("Pencere açıp tıklar: yalnızca GitHub'ın makinelerinde");
                return 0;
            }
            OwnWindowsTest.folder = folder;
            Directory.CreateDirectory(folder);
            CaptureSource display = CaptureSource.Displays()[0];
            Dispatcher ui = Interface(delegate { KadrajApp.Create(); });
            Interface(delegate { Cover(display.Bounds); });
            Console.WriteLine("Windows " + Environment.OSVersion.Version + (Desktop.CanHideLayered ? "" : ", saydam pencereleri gizlemiyor"));
            using (ShotCamera camera = new ShotCamera())
            {
                camera.GetReady();
                foreach (bool isGlass in new[] { !Desktop.CanHideLayered, true }.Distinct())
                {
                    OverlayWindow.UsesGlass = isGlass;
                    Console.WriteLine(isGlass ? "Cam pencereler" : "WPF'in saydam pencereleri");
                    byte[] grey = Enumerable.Repeat((byte)128, 300 * 200 * 4).ToArray();
                    CheckWindow(ui, camera, display, "kart", "card", false, () => new ShotCardWindow(Pictures.FromPixels(grey, 300, 200), null, true, null, display), 296 * 200);
                    CheckWindow(ui, camera, display, "kayıt çubuğu", "bar", false, () => new ControlBarWindow(RecordingCoordinator.Shared, display), 200 * 50);
                    CheckWindow(ui, camera, display, "yayın masası", "desk", false, () => new DeskWindow(RecordingCoordinator.Shared, display, null), 300 * 200);
                    CheckWindow(ui, camera, display, "oyundaki işaret", "sign", true, () => new RecordingSignWindow(RecordingCoordinator.Shared, display), 50 * 20);
                    using (ChatTest.Pretend(":tmi.twitch.tv ROOMSTATE #ornek_kanal", "@display-name=Deneme :a!a@a PRIVMSG #ornek_kanal :bunu yalnızca yayıncı görür", "@display-name=Örnek;color=#FF69B4 :b!b@b PRIVMSG #ornek_kanal :izleyici görmez"))
                        CheckWindow(ui, camera, display, "sohbet", "chat", true, () => new ChatWindow(new ChatOptions { Channel = "ornek_kanal" }, new Kadraj.Live.TwitchChat("ornek_kanal"), () => false, display), 340 * 50, w => ((ChatWindow)w).Room.Messages.Count == 2);
                }
            }
            ui.InvokeShutdown();
            Console.WriteLine(problems == 0 ? "TÜMÜ GEÇTİ" : problems + " SORUN");
            return problems == 0 ? 0 : 1;
        }

        /// <param name="isOnlySeen">Clicks go through it.</param>
        /// <param name="least">So many pixels of it are to be seen at least</param>
        static void CheckWindow(Dispatcher ui, ShotCamera camera, CaptureSource display, string name, string file, bool isOnlySeen, Func<OverlayWindow> open, int least, Func<OverlayWindow, bool> isReady = null)
        {
            OverlayWindow window = null;
            IntPtr handle = IntPtr.Zero;
            RectI place = new RectI(), content = new RectI();
            bool isActive = true;
            SetCursorPos(display.Bounds.Width / 2, display.Bounds.Height / 3);
            Thread.Sleep(200);
            Shot before = Look(camera, display);
            ui.Invoke((Action)delegate
            {
                window = open();
                window.PreviewMouseLeftButtonDown += delegate { clicksHere++; };
                window.Show();
                handle = new WindowInteropHelper(window).Handle;
            });
            Thread.Sleep(500);
            for (int i = 0; isReady != null && i < 100; i++)
            {
                if ((bool)ui.Invoke((Func<bool>)(() => isReady(window)))) break;
                Thread.Sleep(100);
            }
            // A chat grows until all that was said stands in it.
            double high = -1, was = -2;
            for (int i = 0; i < 20 && high != was; i++)
            {
                was = high;
                Thread.Sleep(300);
                ui.Invoke((Action)delegate { high = ((FrameworkElement)window.Content).ActualHeight; });
            }
            ui.Invoke((Action)delegate
            {
                Desktop.GetWindowRect(handle, out place);
                FrameworkElement c = (FrameworkElement)window.Content;
                Point a = c.PointToScreen(new Point(0, 0)), b = c.PointToScreen(new Point(c.ActualWidth, c.ActualHeight));
                content = new RectI((int)a.X, (int)a.Y, (int)b.X, (int)b.Y);
                isActive = window.IsActive;
            });
            int hidden = Differing(before, Look(camera, display), place);
            Desktop.SetWindowDisplayAffinity(handle, 0);
            Thread.Sleep(200);
            Shot shown = Look(camera, display);
            int all = Differing(before, shown, place);
            File.WriteAllBytes(Path.Combine(folder, file + (OverlayWindow.UsesGlass ? "-glass" : "") + ".png"), ShotStore.Png(shown.Part(place)));
            Check(hidden == 0 && all > least, name + " resimde yok: " + hidden + "; izin verince " + all);
            Check(!isActive, name + " öne geçmedi");

            string corner = Click(place.Left + 1, place.Top + 1);
            // Otherwise the next click would say nothing about the window.
            bool isAbove = IsAbove(handle, below);
            string middle = Click((content.Left + content.Right) / 2, content.Top + 4);
            Check(corner == "alttaki" && isAbove, name + ": saydam köşesine tıklayınca " + corner + (isAbove ? "" : ", ve o öne geçti"));
            Check(middle == (isOnlySeen ? "alttaki" : "pencere"), name + ": üstüne tıklayınca " + middle);
            if (isOnlySeen)
            {
                Thread.Sleep(200);
                int under = Differing(before, Look(camera, display), place);
                SetCursorPos(display.Bounds.Width / 2, display.Bounds.Height / 3);
                Thread.Sleep(400);
                int later = Differing(before, Look(camera, display), place);
                // It may have more to say by now, as a chat that lost its connection: what counts is that it is back.
                Check((OverlayWindow.UsesGlass ? under == 0 : under > all * 3 / 4) && later > all * 3 / 4, name + ": imleç üstündeyken " + under + ", gidince " + later);
            }
            ui.Invoke((Action)delegate { window.Close(); });
            Thread.Sleep(150);
        }
    }
}
