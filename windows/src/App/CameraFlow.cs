using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Kadraj.Capture;
using Kadraj.Design;
using Kadraj.Editor;
using Kadraj.Export;
using Kadraj.Library;
using Kadraj.Media;
using Kadraj.Models;
using Kadraj.Recorder;
using Kadraj.Rendering;

namespace Kadraj.App
{
    static partial class UiTest
    {
        /// <summary>An upright video may be larger than the part of the recording that it shows; nothing else may.</summary>
        /// <summary>
        /// Nothing of the background is seen beside a recording that has the shape of its place, whatever the size of the video. The
        /// same as in the test of the Mac app (SelfTests.swift).
        /// </summary>
        static void WholeCanvas()
        {
            int tried = 0, open = 0;
            string worst = "";
            foreach (int[] screen in new[] { new[] { 1920, 1080 }, new[] { 2560, 1440 }, new[] { 3840, 2160 }, new[] { 3440, 1440 }, new[] { 2560, 1600 }, new[] { 1366, 768 } })
                foreach (AspectRatio aspect in Enum.GetValues(typeof(AspectRatio)))
                    foreach (bool hasCamera in new[] { false, true })
                    {
                        CameraSource camera = hasCamera ? new CameraSource { PixelWidth = 1280, PixelHeight = 720 } : null;
                        Project p = Project.New("Deneme", 10, new ScreenSource { PixelWidth = screen[0], PixelHeight = screen[1] }, camera);
                        p.Style.Aspect = aspect;
                        p.Style.Padding = 0;
                        p.CameraStyle.Layout = hasCamera ? LayoutKind.Split : LayoutKind.Screen;
                        p.CameraStyle.Side = CameraSide.Top;
                        p.CameraStyle.Share = 0.35;
                        // With a camera above it, the place of the screen has a shape of its own only on a canvas with a shape of its own.
                        if (hasCamera && Arrangement.PlaceAspect(p) == null) continue;
                        p.Crop = Arrangement.CropToCanvas(p) ?? p.Crop;
                        for (int side = 120; side <= 3840; side += 2)
                        {
                            int w, h;
                            Scene.CanvasSize(p, side, out w, out h);
                            Arrangement a = new Arrangement(p, p.CameraStyle, w, h);
                            Area s = a.Screen.Value;
                            bool isWhole = s.Left <= 0 && s.Right >= w && s.Bottom >= h && (hasCamera ? a.Camera.Value.Top <= 0 && a.Camera.Value.Bottom >= s.Top : s.Top <= 0);
                            // Above an upright game the camera is as wide as the video. On a broader canvas it is not: it would be a strip.
                            if (hasCamera && aspect == AspectRatio.Portrait9x16) isWhole &= a.Camera.Value.Left <= 0 && a.Camera.Value.Right >= w;
                            tried++;
                            if (isWhole) continue;
                            open++;
                            if (worst.Length == 0) worst = ", ilk " + screen[0] + "x" + screen[1] + " " + aspect + " " + w + "x" + h + (hasCamera ? " kameralı" : "");
                        }
                    }
            Check(open == 0 && tried > 50000, "dolu tuvalin kenarında çizgi yok: " + tried + " boyuttan " + open + " tanesinde" + worst);
        }

        static void ExportSizes()
        {
            Console.WriteLine("Dikey video");
            Project p = Project.New("Deneme", 10, new ScreenSource { PixelWidth = 1920, PixelHeight = 1080 }, null);
            p.Style.Padding = 0;
            p.Export.Format = ExportFormat.Mp4H264;
            p.Export.Quality = ExportQuality.Fhd1080;
            Func<string> size = delegate
            {
                int width, height;
                Scene.CanvasSize(p, Exporter.LongSide(p), out width, out height);
                return width + "x" + height;
            };
            double from, to;
            Check(size() == "1920x1080" && !Exporter.IsEnlarged(p, out from, out to), "yatay kayıt olduğu gibi: " + size());
            p.Style.Aspect = AspectRatio.Portrait9x16;
            Check(size() == "1080x1920" && !Exporter.IsEnlarged(p, out from, out to), "dikey tuvalde bütün ekran: " + size() + ", büyütülmüyor");
            p.Crop = new Crop { X = 656.0 / 1920, Y = 0, Width = 608.0 / 1920, Height = 1 };
            bool isEnlarged = Exporter.IsEnlarged(p, out from, out to);
            Check(size() == "1080x1920" && isEnlarged && from == 608 && to == 1080, "9:16 kırpılınca: " + size() + ", " + from + " px " + to + " px'e büyüyor");
            p.Export.Quality = ExportQuality.Hd720;
            Check(size() == "720x1280", "720p seçilince: " + size());
            p.Export.Quality = ExportQuality.Uhd2160;
            Check(size() == "1080x1920", "4K seçilse de daha büyük olmuyor: " + size());
            p.Export.Format = ExportFormat.Gif;
            Check(size() == "540x960" && !Exporter.IsEnlarged(p, out from, out to), "GIF: " + size());
            p.Export.Format = ExportFormat.Mp4H264;
            p.Export.Quality = ExportQuality.Fhd1080;
            p.Style.Aspect = AspectRatio.Portrait4x5;
            p.Crop = new Crop { X = 528.0 / 1920, Y = 0, Width = 864.0 / 1920, Height = 1 };
            Check(size() == "1080x1350", "4:5 kırpılınca: " + size());
            p.Style.Aspect = AspectRatio.Auto;
            p.Crop = new Crop { X = 0, Y = 0, Width = 0.5, Height = 0.5 };
            isEnlarged = Exporter.IsEnlarged(p, out from, out to);
            Check(size() == "1280x720" && isEnlarged && from == 960 && to == 1280, "yatayda kural aynı: " + size() + ", " + from + " px " + to + " px'e büyüyor");
            // The crop that one click makes
            p.Screen = new ScreenSource { PixelWidth = 1920, PixelHeight = 1080 };
            p.Crop = null;
            Check(Arrangement.CropToCanvas(p) == null, "tuval kendi biçimindeyken kırpılacak bir şey yok");
            p.Style.Aspect = AspectRatio.Portrait9x16;
            Crop made = Arrangement.CropToCanvas(p);
            Check(made != null && Near(made.X, 0.341796875, 1e-9) && made.Y == 0 && Near(made.Width, 0.31640625, 1e-9) && made.Height == 1,
                "16:9 kayıt 9:16 tuvale ortasından kırpılıyor" + (made == null ? "" : ": " + made.X.ToString("0.0000") + " " + made.Width.ToString("0.0000")));
            p.Crop = made;
            Check(Arrangement.CropToCanvas(p) == null && size() == "1080x1920", "sonra kırpılacak bir şey kalmıyor: " + size());
            // What is shown already is cut further, not the whole recording again.
            p.Style.Aspect = AspectRatio.Square;
            p.Crop = new Crop { X = 0.5, Y = 0, Width = 0.5, Height = 1 };
            made = Arrangement.CropToCanvas(p);
            Check(made != null && Near(made.X, 0.5, 1e-9) && Near(made.Width, 0.5, 1e-9) && Near(made.Y, 0.0555555555, 1e-6) && Near(made.Height, 0.8888888888, 1e-6),
                "kırpılmış bölüm kare tuvale kendi içinden kırpılıyor");
            p.Style.Aspect = AspectRatio.Auto;
            p.Crop = null;
            p.Screen = new ScreenSource { PixelWidth = 3840, PixelHeight = 2160 };
            Check(size() == "1920x1080" && !Exporter.IsEnlarged(p, out from, out to), "büyük kayıt küçülüyor: " + size());
        }

        /// <summary>The recorder on a laptop whose display is smaller than the window: then everything in it is smaller.</summary>
        static RecorderWindow LowDisplay(RecorderWindow recorder)
        {
            Console.WriteLine("Alçak ekran");
            double width = recorder.ActualWidth, height = recorder.ActualHeight;
            Func<double, RecorderWindow> open = delegate(double room)
            {
                Open<RecorderWindow>().Close();
                Wait(200);
                RecorderWindow.LowDisplay = room;
                KadrajApp.OpenRecorder();
                RecorderWindow w = Open<RecorderWindow>();
                w.Refresh();
                Wait(900);
                return w;
            };
            recorder = open(560);
            double k = recorder.ActualHeight / height;
            Check(recorder.ActualHeight <= 560.5 && k < 0.95 && Near(recorder.ActualWidth / width, k, 0.01), "560 noktalık ekranda pencere küçülüyor: " + recorder.ActualWidth.ToString("0") + " x " + recorder.ActualHeight.ToString("0"));
            string[] all = { "Ekran", "Pencere", "Oyun", "Yalnızca Kamera", "Kütüphane", "Mikrofonu kaydet", "Bilgisayar sesini kaydet", "Canlı Yayın", "Ayarlar", "Kaydı Başlat" };
            Check(all.All(name => IsInReach(recorder, name)), "bütün düğmeler ekranda");
            // The longest that can open beside the button.
            Press(Button(recorder, "Kaydederken canlı yayın yap"));
            Press(Button(recorder, "YouTube"));
            Wait(500);
            Check(IsInReach(recorder, "Kayda ve Yayına Başla") && IsInReach(recorder, "YouTube Studio'yu Aç"), "yayın kartı açıkken de");
            Shoot(recorder, "recorder-low");
            Press(Button(recorder, "Twitch"));
            Press(Button(recorder, "Kaydederken canlı yayın yap"));
            Check(!Settings.Shared.Live, "yayın kapandı");
            return open(0);
        }

        /// <summary>
        /// Displays that went off and on again before the recording, and windows around it that cannot appear: none of that may
        /// cost a recording, and least of all leave a Kadraj that hides its windows and waits for nothing.
        /// </summary>
        static bool OtherDisplays(string film, List<string> questions)
        {
            Console.WriteLine("Ekran uyuyup uyanmış");
            ProjectStore store = ProjectStore.Shared;
            CaptureSource real = CaptureSource.Displays()[0];
            // Windows counts the upper half of such a number up before it gives the lower one away again.
            IntPtr old = new IntPtr(real.Handle.ToInt64() + 0x20000);
            Func<string, string, CaptureSource> without = delegate(string title, string device)
            {
                return new CaptureSource { Handle = old, Title = title, Device = device, Bounds = real.Bounds };
            };
            CaptureSource asleep = without(real.Title, real.Device), moved = without(real.Title, @"\\.\DISPLAY98"), gone = without("Yok", real.Device);
            CaptureSource found = asleep.Again();
            Check(!asleep.Exists && found != null && found.Handle == real.Handle, "yeni kimliğiyle bulunuyor");
            Check(CaptureSource.Displays().Count(s => s.Title == real.Title) > 1 || moved.Again() != null && moved.Again().Handle == real.Handle, "başka yere takılınca adıyla bulunuyor");
            Check(gone.Again() == null, "yerine başka ekran konmuyor");
            CaptureSource shared = asleep, other = without(real.Title, real.Device);
            Check(!gone.Renew() && gone.Handle == old && other.Renew() && other.Exists && other.Handle == real.Handle && other.Title == real.Title && shared.Handle == old, "kayıt sürerken de yeni kimliğini alıyor");

            Func<string, string, string, CaptureSource> display = delegate(string identities, string title, string device)
            {
                return new CaptureSource { Identities = identities.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).ToList(), Title = title, Device = device, Handle = old };
            };
            Func<CaptureSource, CaptureSource[], CaptureSource> among = delegate(CaptureSource which, CaptureSource[] now) { return which.Among(new List<CaptureSource>(now)); };
            CaptureSource left = display("L", "LG", "1"), right = display("R", "LG", "2"), promoted = display("R", "LG", "1"), leftLater = display("L", "LG", "2");
            CaptureSource elsewhere = display("X", "LG", "3"), unknown = display("", "Ekran 1", "1"), leftUnknown = display("", "LG", "1");
            Check(among(left, new[] { right }) == null && among(left, new[] { promoted }) == null && among(left, new[] { unknown, right }) == null, "iki aynı ekrandan biri gidince öbürüne geçilmiyor");
            Check(among(left, new[] { promoted, leftLater }) == leftLater && among(right, new[] { promoted, leftLater }) == promoted, "ikisi yer değiştirse de doğrusu bulunuyor");
            Check(among(left, new[] { elsewhere }) == null && among(left, new[] { leftUnknown }) == null, "emin olunmayana geçilmiyor");
            CaptureSource plain = display("P", "Ekran 1", "1"), stranger = display("Q", "Ekran 1", "1"), plainLater = display("P", "Ekran 2", "2");
            Check(among(plain, new[] { stranger }) == null && among(plain, new[] { unknown }) == null && among(plain, new[] { stranger, plainLater }) == plainLater, "adı olmayan ekran sırasıyla karıştırılmıyor");
            Check(among(unknown, new[] { stranger }) == stranger && among(unknown, new[] { plainLater }) == null, "kimliği bilinmeyen yalnızca yerinde ve adıyla");
            CaptureSource both = display("T L", "TV", "1"), television = display("T", "TV", "1");
            Check(among(left, new[] { both }) == both && among(both, new[] { right, left }) == left && among(both, new[] { left, television }) == television, "aynı görüntüyü gösteren ekranlardan biri kalınca da bulunuyor");
            Check(new RecordingStatus { IsAway = true, Camera = DeviceState.Lost }.Warning == Text.Get("Kaydedilen ekran yok, gelmesi bekleniyor"), "ekran yokken söyleniyor");
            CaptureSource whole = CaptureSource.Displays()[0];
            if (whole.Identities.Count > 0)
            {
                whole.Handle = old;
                whole.Device = @"\\.\DISPLAY98";
                Check(whole.Renew() && whole.Handle == real.Handle && whole.Device == real.Device, "gerçek ekran kimliğiyle bulunuyor");
                whole.Handle = old;
                whole.Title = "Yok";
                Check(whole.Again() != null && whole.Again().Handle == real.Handle, "adı değişse de yeni kayıt onunla başlıyor");
                CaptureSource vague = new CaptureSource { Handle = real.Handle, Title = "Ekran 1", Device = real.Device };
                Check(vague.Again().Identities.SequenceEqual(real.Identities) && vague.Again().Title == real.Title, "kimliği eksik listelenen, kayıt başlarken tamamlanıyor");
                Check(whole.Scale == real.Scale, "ekran yokken ölçeği aklında: " + whole.Scale.ToString("0.00"));
            }

            Func<CaptureSource, RecordingOptions> camera = delegate(CaptureSource source)
            {
                RecordingOptions o = Coordinator.LastOptions.Copy();
                o.CameraOnly = true;
                o.CameraId = "file:" + film;
                o.Source = source;
                return o;
            };
            // A recording from the beginning to the library.
            Func<RecordingOptions, bool, string, bool> record = delegate(RecordingOptions o, bool hasWindows, string what)
            {
                questions.Clear();
                int count = store.Projects.Count;
                System.Threading.Tasks.Task t = Coordinator.Start(o, null);
                if (!Reaches(RecordingPhase.Recording)) return false;
                Wait(700);
                CameraStageWindow stage = Open<CameraStageWindow>();
                ControlBarWindow bar = Open<ControlBarWindow>();
                Check(hasWindows ? stage != null && stage.IsVisible && stage.Width > 300 && bar != null && bar.IsVisible : (stage == null || !stage.IsVisible) && bar == null, what);
                t = Coordinator.Stop();
                if (!Reaches(RecordingPhase.Idle)) return false;
                Check(store.Projects.Count == count + 1 && questions.Count == 0, "kayıt kütüphanede " + string.Join(", ", questions));
                EditorWindow editor = Open<EditorWindow>();
                if (editor != null) editor.Close();
                return true;
            };
            if (!record(camera(asleep), true, "ekran uyanmış: canlı görüntü ve çubuk yerinde")) return false;
            Check(Coordinator.LastOptions.Source.Handle == real.Handle, "kısayol da yeni kimliği biliyor");
            if (!record(camera(gone), true, "ekran yok: canlı görüntü ve çubuk ana ekranda")) return false;

            // The screen itself cannot be replaced by another one.
            RecordingOptions screen = camera(gone);
            screen.CameraOnly = false;
            screen.CameraId = null;
            questions.Clear();
            int before = store.Projects.Count;
            System.Threading.Tasks.Task starting = Coordinator.Start(screen, null);
            Reaches(RecordingPhase.Idle);
            Check(questions.Count == 1 && questions[0] == Text.Get("Kayıt başlatılamadı") && store.Projects.Count == before, "ekran kaydı başlamıyor, nedeni yazıyor: " + string.Join(", ", questions));

            Console.WriteLine("Pencereler açılamıyor");
            Action<Type> usual = RecordingOverlays.Appears;
            try
            {
                RecordingOverlays.Appears = delegate(Type t) { throw new InvalidOperationException("Test: " + t.Name); };
                if (!record(camera(real), false, "canlı görüntü de çubuk da yok")) return false;
                Check(File.Exists(CrashLog.FileName), "nedeni hata kaydında");
                File.Delete(CrashLog.FileName);

                // The countdown cannot be left out: whoever wants one is not ready yet.
                RecordingOptions counted = camera(real);
                counted.Countdown = true;
                questions.Clear();
                before = store.Projects.Count;
                int folders = Directory.GetDirectories(store.Root).Length;
                starting = Coordinator.Start(counted, null);
                WaitFor(delegate { return Coordinator.IsBusy; }, 1000);
                Reaches(RecordingPhase.Idle);
                Wait(300);
                Check(questions.Count == 1 && questions[0] == Text.Get("Kayıt başlatılamadı"), "geri sayım açılamıyor: " + string.Join(", ", questions));
                Check(store.Projects.Count == before && Directory.GetDirectories(store.Root).Length == folders && Open<CameraStageWindow>() == null, "geride bir şey kalmadı");
                File.Delete(CrashLog.FileName);
            }
            finally
            {
                RecordingOverlays.Appears = usual;
            }
            return record(camera(real), true, "sonraki kayıt yine olağan");
        }

        /// <summary>A disk that does not answer any more: Kadraj says so instead of waiting for it, and nothing is lost.</summary>
        static void HangingDisk(List<string> questions)
        {
            Console.WriteLine("Disk yanıt vermiyor");
            ProjectStore store = ProjectStore.Shared;
            int limit = RecordingSession.ClosingLimit, before = store.Projects.Count;
            System.Threading.ManualResetEvent awake = new System.Threading.ManualResetEvent(false);
            RecordingSession.ClosingLimit = 1500;
            try
            {
                questions.Clear();
                System.Threading.Tasks.Task t = Coordinator.Start(Coordinator.LastOptions.Copy(), null);
                if (!Reaches(RecordingPhase.Recording)) return;
                Wait(1500);
                DiskQueue.Hindrance = delegate { awake.WaitOne(); };
                Wait(1500);
                // Not what the bar says: that is as old as this thread was held up.
                RecordingClock clock = ((RecordingSession)Field(Coordinator, "session")).Clock;
                t = Coordinator.Stop();
                double length = clock.Length / (double)RecordingClock.Second;
                if (!Reaches(RecordingPhase.Idle, 8000)) return;
                WaitFor(delegate { return questions.Count > 0; }, 1000);
                Check(questions.Count == 1 && questions[0] == Text.Get("Kayıt kaydedilemedi") && store.Projects.Count == before, "beklemeden söylüyor: " + string.Join(", ", questions));
                bool isOpen;
                Check(RecordingRecovery.Find(store.Folders(), out isOpen).Count == 0 && isOpen, "kayıt hâlâ açık, kurtarılacaklar arasında değil");
                awake.Set();
                List<UnfinishedRecording> found = null;
                WaitFor(delegate
                {
                    found = RecordingRecovery.Find(store.Folders(), out isOpen);
                    return found.Count > 0;
                }, 10000);
                Check(found.Count == 1, "disk uyanınca kurtarılabiliyor");
                if (found.Count != 1) return;
                Project p = System.Threading.Tasks.Task.Run(delegate { return RecordingRecovery.Recover(found[0], store.Root); }).Result;
                store.Reload();
                Check(store.Projects.Count == before + 1 && p.Screen.IsCamera && Math.Abs(p.Duration - length) < 0.6, "tamamı: " + p.Duration.ToString("0.00") + " / " + length.ToString("0.00"));
            }
            finally
            {
                awake.Set();
                DiskQueue.Hindrance = delegate { };
                RecordingSession.ClosingLimit = limit;
            }
        }

        /// <summary>Whether all of a button of the recorder can be seen, and the taskbar covers none of it.</summary>
        static bool IsInReach(RecorderWindow w, string button)
        {
            FrameworkElement b = Button(w, button);
            double bottom = b.TranslatePoint(new Point(0, b.ActualHeight), w).Y;
            Interop.Desktop.MonitorInfo info = new Interop.Desktop.MonitorInfo();
            info.Size = System.Runtime.InteropServices.Marshal.SizeOf(typeof(Interop.Desktop.MonitorInfo));
            Interop.Desktop.GetMonitorInfo(Interop.Desktop.MonitorFromWindow(w.Handle, 2), ref info);
            double scale = Math.Max(96, Interop.Desktop.GetDpiForWindow(w.Handle)) / 96.0, room = RecorderWindow.LowDisplay > 0 ? RecorderWindow.LowDisplay : info.WorkArea.Height / scale;
            return bottom <= w.ActualHeight && w.Top + w.ActualHeight <= info.WorkArea.Top / scale + room + 1;
        }

        /// <summary>
        /// "--ui-camera": recordings of the camera alone through the buttons that a user would press. The "camera" is a film
        /// that is made here, there is no microphone and no window on the desktop: nothing of it can be seen or heard.
        /// </summary>
        public static int CameraFlow(string output)
        {
            Start(output);
            string film = Path.Combine(folder, "kamera.mp4"), shortFilm = Path.Combine(folder, "kisa-kamera.mp4");
            int width = 1280, height = 720;
            System.Threading.Tasks.Task.Run(delegate
            {
                using (Gpu gpu = new Gpu())
                {
                    // Without a graphics card the "camera" could not keep up with pictures of that size.
                    if (gpu.IsSoftware)
                    {
                        width = 640;
                        height = 360;
                    }
                    MediaTest.WriteNumbered(gpu, film, width, height, 30, 45 * 30);
                    MediaTest.WriteNumbered(gpu, shortFilm, width, height, 30, 9 * 30);
                }
            }).Wait();
            Pretend(film);
            // The live picture is as large as the display allows: that needs a real one.
            RecorderWindow.DisplayList = CaptureSource.Displays;
            List<string> questions = new List<string>();
            Dialog.Robot = delegate(string title, string[] buttons)
            {
                questions.Add(title);
                return 0;
            };
            Settings.Shared.CameraId = Settings.Shared.MicrophoneId = "";
            Settings.Shared.DidPickDefaults = true;
            ProjectStore store = ProjectStore.Shared;
            int before = store.Projects.Count;

            // Button() insists on finding one; this only asks.
            Func<DependencyObject, string, bool> has = delegate(DependencyObject root, string name) { return All<ButtonBase>(root).Any(b => b.IsVisible && TextOf(b) == Text.Get(name)); };

            Console.WriteLine("Kayıt penceresi");
            // A computer with a second output, also where this one has none at all.
            OtherOutputs.HasOthers = () => true;
            const string outputs = "Öteki ses çıkışlarını da kaydet";
            Settings.Shared.SystemAudio = true;
            KadrajApp.OpenRecorder();
            RecorderWindow recorder = Open<RecorderWindow>();
            recorder.Refresh();
            Wait(900);
            Check(!has(recorder, "Klavye kısayollarını kaydet") && !has(recorder, outputs), "ayarlar kapalı");
            Press(Button(recorder, "Ayarlar"));
            Wait(400);
            Check(has(recorder, "Bilgisayar sesini kaydet") && has(recorder, "Klavye kısayollarını kaydet") && has(recorder, "60 fps") && has(recorder, "3 saniye geri sayım"), "açılınca ekran kaydının seçenekleri görünüyor");
            Check(has(recorder, outputs) && Settings.Shared.OtherOutputs, "bilgisayarın öteki çıkışları için bir seçenek var, açık");
            Shoot(recorder, "options-outputs");
            Press(Button(recorder, outputs));
            Check(!Settings.Shared.OtherOutputs, "kapatılabiliyor");
            Press(Button(recorder, outputs));
            Press(Button(recorder, "Bilgisayar sesini kaydet"));
            Wait(100);
            Check(Settings.Shared.OtherOutputs && !has(recorder, outputs), "bilgisayar sesi kapanınca o seçenek de gidiyor");
            Press(Button(recorder, "Bilgisayar sesini kaydet"));
            Wait(100);
            // Games: what is shown and hidden. Recording one needs a window, which this test does not open.
            Check(has(recorder, "Oyun") && !Settings.Shared.Game, "oyun türü var, seçili değil");
            Press(Button(recorder, "Oyun"));
            Wait(100);
            string note = Text.IsTurkish ? "Oyunun üstünde" : "Only a small sign";
            Check(Settings.Shared.Game && !has(recorder, "3 saniye geri sayım") && !has(recorder, "Klavye kısayollarını kaydet") && has(recorder, "60 fps") && All<TextBlock>(recorder).Any(t => t.IsVisible && t.Text.StartsWith(note)),
                "seçilince geri sayım ve kısayol seçenekleri gidiyor, ne olacağı yazıyor");
            Shoot(recorder, "game-kind");
            // Without the long recording, but with viewers.
            Press(Button(recorder, "Yalnızca son saniyeler"));
            Wait(100);
            Check(has(recorder, "Son Anları Sakla") && Button(recorder, "Kaydederken canlı yayın yap").IsEnabled, "yalnızca son anlar saklanıyor, yayın da seçilebiliyor");
            Settings.Shared.Live = true;
            ((LiveCard)Field(recorder, "live")).Forbidden = null;
            typeof(RecorderWindow).GetMethod("ShowStreaming", Inner).Invoke(recorder, null);
            typeof(RecorderWindow).GetMethod("ShowStart", Inner).Invoke(recorder, null);
            Wait(200);
            Check(has(recorder, "Yayına Başla") && !has(recorder, "Son Anları Sakla") && !has(recorder, "Kayda ve Yayına Başla"), "yayınla birlikte düğme bunu söylüyor");
            Shoot(recorder, "game-keeping-live");
            Settings.Shared.Live = false;
            ((LiveCard)Field(recorder, "live")).Forbidden = null;
            typeof(RecorderWindow).GetMethod("ShowStreaming", Inner).Invoke(recorder, null);
            Press(Button(recorder, "Oyunun tamamı"));
            Press(Button(recorder, "Ekran"));
            Wait(100);
            Check(!Settings.Shared.Game && !Settings.Shared.Replay && has(recorder, "3 saniye geri sayım") && has(recorder, "Klavye kısayollarını kaydet") && !All<TextBlock>(recorder).Any(t => t.IsVisible && t.Text.StartsWith(note)),
                "başka tür seçilince seçenekler geri geliyor");
            recorder = LowDisplay(recorder);
            // With a camera it says where that is seen: it is not in the viewfinder.
            Settings.Shared.CameraId = "file:" + film;
            Press(Button(recorder, "Oyun"));
            Check(WaitFor(delegate { return Says(recorder, Text.Get("Oyunu örtmez")); }, 8000) && Says(recorder, Text.Get("Kameran oyununu örtmez, yalnızca videoda görünür. Bastığın tuşlar izlenmez.")), "oyunda kameranın nerede görüneceği yazıyor");
            Shoot(recorder, "game-camera");
            Settings.Shared.CameraId = "";
            Press(Button(recorder, "Ekran"));
            Wait(100);

            // Without a camera there is nothing to record; with one it is the first, and off again with the next kind.
            Func<List<CaptureDevice>> devices = RecorderWindow.CameraList;
            RecorderWindow.CameraList = delegate { return new List<CaptureDevice>(); };
            recorder.Refresh();
            Press(Button(recorder, "Yalnızca Kamera"));
            Wait(400);
            Check(!Button(recorder, "Kaydı Başlat").IsEnabled && Says(recorder, Text.Get("Önce bir kamera bağla")) && Says(recorder, Text.Get("Bir kamera bağla; Kadraj onu kendiliğinden görür.")), "kamerasız başlatılamıyor, nedeni yazıyor");
            Shoot(recorder, "camera-none");
            RecorderWindow.CameraList = devices;
            recorder.Refresh();
            Check(WaitFor(delegate { return Button(recorder, "Kaydı Başlat").IsEnabled; }, 5000), "kamera bağlanınca başlatılabiliyor");
            // Whoever is quicker than the camera: the recording gets the one that is just opening, whatever happens to the window meanwhile.
            CameraWatch watch = (CameraWatch)Field(recorder, "camera");
            Func<bool> rests = delegate { return !(bool)Field(watch, "isWorking"); };
            WaitFor(delegate { return watch.State == CameraState.Showing; }, 8000);
            watch.Choose("", false);
            WaitFor(rests, 5000);
            watch.Choose("file:" + film, false);
            // If a display goes off or on just now, the window looks for everything anew and has opened it by itself.
            Check(!rests() || watch.State == CameraState.Showing, "kamera açılıyor");
            System.Threading.Tasks.Task<CameraCapture> given = watch.Give();
            watch.Update();
            Check(WaitFor(delegate { return given.IsCompleted; }, 10000) && given.Result != null && given.Result.Width == width, "daha açılırken başlayan kayıt da kamerayı alıyor");
            if (given.Result != null) System.Threading.Tasks.Task.Run((Action)given.Result.Dispose).Wait();
            watch.Resume();
            Check(WaitFor(delegate { return watch.State == CameraState.Showing; }, 8000), "kayıt bırakınca görüntü geri geliyor");
            Press(Button(recorder, "Ayarlar"));
            Wait(400);
            Check(!has(recorder, "Bilgisayar sesini kaydet") && !has(recorder, "Klavye kısayollarını kaydet") && !has(recorder, "60 fps") && !has(recorder, outputs) && !has(recorder, "Kamerayı kaydet") && has(recorder, "3 saniye geri sayım"),
                "ekrana ait seçenekler gizlendi, geri sayım duruyor");
            Check(Settings.Shared.CameraOnly && Settings.Shared.CameraId.Length == 0, "tür hatırlanıyor; öteki türlerde kamera kapalı kalacak");
            RingsAreWhole(recorder, recorder, "ayarlar açıkken");
            Wait(2200);
            Shoot(recorder, "camera-chosen");

            Console.WriteLine("Baştan sona bir kayıt");
            Press(Button(recorder, "Kaydı Başlat"));
            if (!Reaches(RecordingPhase.Countdown)) return 1;
            Check(!recorder.IsVisible, "kayıt penceresi gizlendi");
            Wait(700);
            CameraStageWindow stage = Open<CameraStageWindow>();
            Check(stage != null && Open<CameraBubbleWindow>() == null, "büyük canlı görüntü açıldı");
            Shoot(Open<CountdownWindow>(), "camera-countdown", 2);
            Reaches(RecordingPhase.Recording);
            Wait(1500);
            if (stage != null)
            {
                Check(stage.Width > 300 && stage.Height > 180, "boyutu " + stage.Width.ToString("0") + " x " + stage.Height.ToString("0"));
                Shoot(stage, "camera-stage");
            }
            ControlBarWindow bar = Open<ControlBarWindow>();
            Shoot(bar, "camera-bar", 2);
            RecordingStatus status = Coordinator.Status;
            Check(status.Camera == DeviceState.On && status.Microphone == DeviceState.Off && status.Warning == null, "kamera kaydediliyor, uyarı yok " + status.Warning);
            Press(Button(bar, "İşaretle"));
            Check(WaitFor(delegate { return Coordinator.Status.Marks == 1; }, 1000), "an işaretlendi");
            Wait(200);
            Shoot(bar, "camera-bar-mark", 2);
            Press(Button(bar, "Duraklat"));
            Check(Coordinator.IsPaused, "duraklatıldı");
            // What the bar shows is some tenths of a second old; the next look at the clock is the one that stays.
            Wait(500);
            double paused = Coordinator.Status.Elapsed;
            Wait(800);
            Check(Math.Abs(Coordinator.Status.Elapsed - paused) < 0.02, "süre duruyor");
            Coordinator.Mark();
            Check(Coordinator.Status.Marks == 1, "duraklatılmışken işaret konmuyor");
            Press(Button(bar, "Devam Et"));
            Wait(2600);
            Coordinator.Mark();
            Check(Coordinator.Status.Marks == 2, "ikinci an işaretlendi");
            Wait(1400);
            Press(Button(bar, "Durdur"));
            Reaches(RecordingPhase.Idle);
            Wait(1200);
            Check(store.Projects.Count == before + 1, "kayıt kütüphanede");
            Check(Open<ControlBarWindow>() == null && Open<CameraStageWindow>() == null && Open<CountdownWindow>() == null && Open<RecorderWindow>() == null, "kayıt pencereleri kapandı");
            EditorWindow editor = Open<EditorWindow>();
            Check(editor != null && questions.Count == 0, "düzenleyici açıldı, soru sorulmadı " + string.Join(", ", questions));
            if (store.Projects.Count == before || editor == null) return Finish();
            Project p = store.Projects[0];
            Check(p.Screen.IsCamera && p.Screen.Title == "Web kamerası" && p.Screen.PixelWidth == width && p.Screen.PixelHeight == height && !p.HasCameraVideo && !p.HasMicAudio && !p.Screen.HasSystemAudio,
                "video kameranın filmi: " + p.Screen.Kind + ", " + p.Screen.Title);
            Check(p.Duration > 5 && p.Duration < 14, "süre " + p.Duration.ToString("0.00"));
            RecordingEvents recorded = store.EventsOf(p);
            Check(recorded.Marks.Count == 2 && recorded.Marks[0] > 0.5 && recorded.Marks[1] > recorded.Marks[0] + 2.2 && recorded.Marks[1] < p.Duration - 1,
                "iki işaret events.json'da: " + string.Join(" ", recorded.Marks.Select(t => t.ToString("0.00"))));

            Console.WriteLine("Düzenleyici");
            Wait(1500);
            Check(!has(editor, "Kamera") && !has(editor, "İmleç") && has(editor, "Arka Plan") && has(editor, "Zoom") && has(editor, "Yazı"),
                "Kamera ve İmleç sekmeleri yok, ötekiler duruyor");
            Shoot(editor, "camera-editor");
            EditorModel m = editor.Model;
            m.AddZoom(1);
            Check(m.Project.Zooms.Count == 1 && m.Project.Zooms[0].Focus.Manual && m.Project.Zooms[0].Focus.Y < 0.5, "yeni zoom yüzün olduğu yere bakıyor");
            Wait(900);
            Shoot(editor, "camera-zoom");
            PreviewPane pane = All<PreviewPane>(editor).Single();
            Border told = (Border)Field(pane, "zoomHint");
            Check(told.IsVisible && !IsShown(pane, "zoomButton") && told.Padding.Left == told.Padding.Right, "imleci olmayan kayıtta yazının iki yanı eşit");
            m.Undo();
            Check(m.Project.Zooms.Count == 0, "geri alındı");
            Console.WriteLine("İşaretler");
            editor.Inspector.Tab = InspectorTab.Clip;
            Wait(100);
            Check(All<TextBlock>(editor.Inspector.Page).Any(t => t.IsVisible && t.Text == Text.Format("%lld işaret", 2)), "Klip sekmesinde iki işaret yazıyor");
            ShootPage(editor, "camera-marks");
            m.Seek(0);
            editor.React(System.Windows.Input.Key.PageDown, System.Windows.Input.ModifierKeys.None);
            double first = m.Time;
            editor.React(System.Windows.Input.Key.PageDown, System.Windows.Input.ModifierKeys.None);
            double second = m.Time;
            editor.React(System.Windows.Input.Key.PageUp, System.Windows.Input.ModifierKeys.None);
            Check(Near(first, recorded.Marks[0], 0.001) && Near(second, recorded.Marks[1], 0.001) && Near(m.Time, first, 0.001),
                "Page Down ve Page Up işaretler arasında gezdiriyor: " + first.ToString("0.00") + " " + second.ToString("0.00"));
            List<ValueSlider> around = All<ValueSlider>(editor.Inspector).Where(s => s.IsVisible && s.Low == 0 && s.High == 60).ToList();
            Check(around.Count == 2 && Near(around[0].Value, 20) && Near(around[1].Value, 10) && !Button(editor.Inspector, "Yalnızca Çevrelerini Tut").IsEnabled,
                "başlangıçta 20 ve 10 sn: bu kısa kayıtta kesilecek bir şey yok");
            if (around.Count == 2)
            {
                around[0].Choose(1);
                around[1].Choose(1);
                Wait(50);
                Check(Button(editor.Inspector, "Yalnızca Çevrelerini Tut").IsEnabled && Near(m.DurationAroundMarks, 4, 0.05), "birer saniye: kalacak süre " + m.DurationAroundMarks.ToString("0.00"));
                Press(Button(editor.Inspector, "Yalnızca Çevrelerini Tut"));
                List<double> kept = m.Marks;
                Check(m.Project.Clips.Count == 2 && Near(m.Duration, 4, 0.05) && kept.Count == 2 && Near(kept[0], 1, 0.05) && Near(kept[1], 3, 0.05),
                    "kesildi: iki klip, " + m.Duration.ToString("0.00") + " sn, işaretler her birinin ortasında");
                Wait(400);
                Shoot(editor, "camera-marks-kept");
                m.Undo();
                Check(m.Project.Clips.Count == 1 && m.Marks.Count == 2, "tek adımda geri alındı");
            }
            ExportSizes();
            WholeCanvas();
            // The same in the window: a face cut to 9:16 leaves as 1080 x 1920, and the page says what that means.
            m.Update("deneme", delegate(Project x)
            {
                x.Style.Aspect = AspectRatio.Portrait9x16;
                x.Export.Format = ExportFormat.Mp4H264;
                x.Export.Quality = ExportQuality.Fhd1080;
            });
            editor.Inspector.Tab = InspectorTab.Background;
            Wait(150);
            Check(m.CanCropToCanvas && has(editor.Inspector, "Biçime Göre Kırp"), "dikey tuvalde yatay film: düğme görünüyor");
            Shoot(editor, "camera-upright-bars");
            if (has(editor.Inspector, "Biçime Göre Kırp")) Press(Button(editor.Inspector, "Biçime Göre Kırp"));
            Wait(150);
            Check(m.Project.Crop != null && Near(m.Project.Crop.Width, 0.31640625, 1e-6) && !m.CanCropToCanvas && !has(editor.Inspector, "Biçime Göre Kırp"),
                "tek tıkla ortasından kırpıldı, düğme gitti");
            Wait(600);
            Shoot(editor, "camera-upright");
            editor.OpenExport();
            Wait(300);
            Check(editor.Export != null, "dışa aktarma sayfası açıldı");
            if (editor.Export != null)
            {
                List<string> said = All<TextBlock>(editor.Export).Where(t => t.IsVisible).Select(t => t.Text).ToList();
                double shown, drawn;
                Check(Exporter.IsEnlarged(m.Project, out shown, out drawn) && Math.Round(drawn) == 1080 && said.Contains("1080 × 1920")
                    && said.Contains(Text.Format("Kaydın gösterilen bölümü %@ px genişliğinde; videoda %@ px'e büyütülür, bu onu keskinleştirmez.", shown, drawn)),
                    "sayfa 1080 × 1920 diyor ve görüntünün büyütüldüğünü söylüyor");
                Shoot(editor, "camera-upright-export");
                Press(Button(editor.Export, "Vazgeç"));
                Check(editor.Export == null, "sayfa kapandı");
            }
            m.Undo();
            Check(m.Project.Crop == null && m.Project.Style.Aspect == AspectRatio.Portrait9x16, "kırpma tek adımda geri alındı");
            m.Undo();
            Check(m.Project.Style.Aspect != AspectRatio.Portrait9x16, "tuval de eski hâlinde");
            editor.Inspector.Tab = InspectorTab.Clip;
            string place = store.FolderOf(p);
            editor.Close();
            Wait(300);

            Console.WriteLine("Kütüphane");
            KadrajApp.OpenLibrary();
            LibraryWindow library = Open<LibraryWindow>();
            Wait(900);
            Shoot(library, "camera-library");

            Console.WriteLine("Kamera kayıt sırasında kopuyor");
            RecorderWindow.CameraList = delegate { return new List<CaptureDevice> { new CaptureDevice { Id = "file:" + shortFilm, Name = "Kısa kamera" } }; };
            Settings.Shared.Countdown = false;
            KadrajApp.OpenRecorder();
            recorder = Open<RecorderWindow>();
            recorder.Refresh();
            Wait(600);
            Check(!has(recorder, "Bilgisayar sesini kaydet") && WaitFor(delegate { return Button(recorder, "Kaydı Başlat").IsEnabled; }, 5000), "pencere yine yalnızca kamerayla açıldı; eskisi bağlı değil, bağlı olan alındı");
            // A camera that is chosen for all kinds and is gone: nobody else's is taken instead.
            Settings.Shared.CameraId = "file:" + film;
            Settings.Shared.CameraName = "Web kamerası";
            recorder.Refresh();
            Wait(600);
            Check(!Button(recorder, "Kaydı Başlat").IsEnabled && Says(recorder, Text.Get("Bağlı değil")), "seçilen kamera bağlı değil: başlatılamıyor");
            CameraPicker cameras = All<CameraPicker>(recorder).Single();
            OpenUnseen(cameras);
            string offered = string.Join(", ", All<RadioButton>(cameras.Board).Where(r => r.IsVisible).Select(r => r.Content + (r.IsChecked == true ? " (seçili)" : "")));
            Check(offered == "Web kamerası (seçili), Kısa kamera" && !All<Tile>(cameras.Board).Any(t => t.IsVisible), "listede ikisi de var, karakterler burada yok: " + offered);
            Press(All<RadioButton>(cameras.Board).Last());
            Check(!cameras.IsOpen && WaitFor(delegate { return Button(recorder, "Kaydı Başlat").IsEnabled; }, 5000), "yeni kamera seçildi");
            questions.Clear();
            Press(Button(recorder, "Kaydı Başlat"));
            if (!Reaches(RecordingPhase.Recording)) return 1;
            // The film of this "camera" is nine seconds long; then it is gone. A slow machine takes longer to play it.
            Reaches(RecordingPhase.Idle, 60000);
            WaitFor(delegate { return questions.Count > 0; }, 3000);
            Check(questions.Count == 1 && questions[0] == Text.Get("Kayıt erken durdu"), "bildirim: " + string.Join(", ", questions));
            Check(store.Projects.Count == before + 2 && store.Projects[0].Screen.IsCamera && store.Projects[0].Screen.Title == "Kısa kamera", "o ana kadarki kayıt kütüphanede");
            editor = Open<EditorWindow>();
            if (editor != null) editor.Close();

            Console.WriteLine("Kamera açılamıyor");
            RecordingOptions o = Coordinator.LastOptions.Copy();
            o.CameraId = "file:" + Path.Combine(folder, "yok.mp4");
            questions.Clear();
            System.Threading.Tasks.Task starting = Coordinator.Start(o, null);
            Reaches(RecordingPhase.Idle);
            Check(questions.Count == 1 && questions[0] == Text.Get("Kamera bağlı değil") && store.Projects.Count == before + 2, "kamerasız devam edilemiyor: " + string.Join(", ", questions));
            // This film is there, but whoever does not test gets no film for a camera, and no file for a microphone.
            o = Coordinator.LastOptions.Copy();
            o.CameraId = "file:" + shortFilm;
            questions.Clear();
            PretendDevice.IsAllowed = false;
            starting = Coordinator.Start(o, null);
            Reaches(RecordingPhase.Idle);
            Check(questions.Count == 1 && questions[0] == Text.Get("Kamera bağlı değil") && store.Projects.Count == before + 2, "deneme dışında dosyadan kamera olmuyor: " + string.Join(", ", questions));
            int channels = System.Threading.Tasks.Task.Run(() => SoundCapture.ChannelsOf("file:" + shortFilm)).Result;
            PretendDevice.IsAllowed = true;
            Check(channels == 1 && System.Threading.Tasks.Task.Run(() => SoundCapture.ChannelsOf("file:" + shortFilm)).Result == 2, "mikrofon da olmuyor");
            recorder = Open<RecorderWindow>();
            if (recorder != null) recorder.Close();
            if (!OtherDisplays(shortFilm, questions)) return 1;
            HangingDisk(questions);
            library.Close();
            Wait(300);
            Console.WriteLine("Kayıt klasörü: " + place);
            return Finish();
        }
    }
}
