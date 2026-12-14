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
using Kadraj.Models;
using Kadraj.Recorder;
using Kadraj.Rendering;

namespace Kadraj.App
{
    static partial class UiTest
    {
        /// <summary>An upright video may be larger than the part of the recording that it shows; nothing else may.</summary>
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
            KadrajApp.OpenRecorder();
            RecorderWindow recorder = Open<RecorderWindow>();
            recorder.Refresh();
            Wait(900);
            Check(has(recorder, "Sistem sesini kaydet") && has(recorder, "Klavye kısayollarını kaydet"), "ekran kaydının seçenekleri görünüyor");
            // The switch for games: what it shows and hides. Recording one needs a window, which this test does not open.
            Check(has(recorder, "Oyun kaydı") && !Settings.Shared.Game, "oyun kaydı anahtarı var, kapalı");
            Press(Button(recorder, "Oyun kaydı"));
            Wait(100);
            string note = Text.IsTurkish ? "Oyunun üstünde" : "Only a small sign";
            Check(Settings.Shared.Game && !has(recorder, "3 sn geri sayım") && !has(recorder, "Klavye kısayollarını kaydet") && All<TextBlock>(recorder).Any(t => t.IsVisible && t.Text.StartsWith(note)),
                "açılınca geri sayım ve kısayol seçenekleri gidiyor, ne olacağı yazıyor");
            Shoot(recorder, "game-switch");
            Press(Button(recorder, "Oyun kaydı"));
            Wait(100);
            Check(!Settings.Shared.Game && has(recorder, "3 sn geri sayım") && has(recorder, "Klavye kısayollarını kaydet") && !All<TextBlock>(recorder).Any(t => t.IsVisible && t.Text.StartsWith(note)),
                "kapatınca seçenekler geri geliyor");
            Press(Button(recorder, "Kamera"));
            Wait(200);
            Func<string, bool> says = delegate(string turkish) { return All<TextBlock>(recorder).Any(t => t.IsVisible && t.Text == Text.Get(turkish)); };
            Check(!Button(recorder, "Kaydı Başlat").IsEnabled && says("Önce aşağıdan bir kamera seç. Ekran kaydedilmez."), "kamera seçilmeden başlatılamıyor, nedeni yazıyor");
            Check(!has(recorder, "Sistem sesini kaydet") && !has(recorder, "Klavye kısayollarını kaydet") && !has(recorder, "60 fps") && !has(recorder, "Oyun kaydı") && has(recorder, "3 sn geri sayım"),
                "ekrana ait seçenekler gizlendi, geri sayım duruyor");
            Shoot(recorder, "camera-none");
            ComboBox cameras = All<ComboBox>(recorder).First(b => b.IsVisible && TextOf(b) == Text.Get("Kamera"));
            cameras.SelectedIndex = 1;
            Check(WaitFor(delegate { return Button(recorder, "Kaydı Başlat").IsEnabled; }, 5000) && says("Ekran kaydedilmez. Video, kameranın gördüğü olur."), "kamera seçilince başlatılabiliyor");
            Check(Settings.Shared.CameraOnly, "seçim hatırlanıyor");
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
            Coordinator.Mark();         // the shortcut
            Check(Coordinator.Status.Marks == 1, "an işaretlendi");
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
            Press(Button(bar, "Devam et"));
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
            // The same in the window: a face cut to 9:16 leaves as 1080 x 1920, and the page says what that means.
            m.Update("deneme", delegate(Project x)
            {
                x.Style.Aspect = AspectRatio.Portrait9x16;
                x.Export.Format = ExportFormat.Mp4H264;
                x.Export.Quality = ExportQuality.Fhd1080;
            });
            editor.Inspector.Tab = InspectorTab.Background;
            Wait(150);
            Check(m.CanCropToCanvas && has(editor.Inspector, "Tuvale Göre Kırp"), "dikey tuvalde yatay film: düğme görünüyor");
            Shoot(editor, "camera-upright-bars");
            if (has(editor.Inspector, "Tuvale Göre Kırp")) Press(Button(editor.Inspector, "Tuvale Göre Kırp"));
            Wait(150);
            Check(m.Project.Crop != null && Near(m.Project.Crop.Width, 0.31640625, 1e-6) && !m.CanCropToCanvas && !has(editor.Inspector, "Tuvale Göre Kırp"),
                "tek tıkla ortasından kırpıldı, düğme gitti");
            Wait(600);
            Shoot(editor, "camera-upright");
            editor.OpenExport();
            Wait(300);
            Check(editor.Export != null, "dışa aktarma sayfası açıldı");
            if (editor.Export != null)
            {
                List<string> said = All<TextBlock>(editor.Export).Where(t => t.IsVisible).Select(t => t.Text).ToList();
                Check(said.Contains("1080 × 1920 px") && said.Any(t => t.Contains("1080 px'e büyütülür")), "sayfa 1080 × 1920 diyor ve görüntünün büyütüldüğünü söylüyor");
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
            Check(!has(recorder, "Sistem sesini kaydet") && !Button(recorder, "Kaydı Başlat").IsEnabled, "pencere yine Kamera ile açıldı; eski kamera bağlı değil, başlatılamıyor");
            cameras = All<ComboBox>(recorder).First(b => b.IsVisible && TextOf(b) == Text.Get("Kamera"));
            cameras.SelectedIndex = cameras.Items.Count - 1;
            Check(WaitFor(delegate { return Button(recorder, "Kaydı Başlat").IsEnabled; }, 5000), "yeni kamera seçildi");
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
            recorder = Open<RecorderWindow>();
            if (recorder != null) recorder.Close();
            library.Close();
            Wait(300);
            Console.WriteLine("Kayıt klasörü: " + place);
            return Finish();
        }
    }
}
