using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Kadraj.Capture;
using Kadraj.Design;
using Kadraj.Direction;
using Kadraj.Editor;
using Kadraj.Interop;
using Kadraj.Library;
using Kadraj.Live;
using Kadraj.Models;
using Kadraj.Recorder;
using Kadraj.Rendering;
using Kadraj.Shield;

namespace Kadraj.App
{
    /// <summary>--ui-director: the director as one meets it: in the editor, beside the picture before a stream, and on the desk during one.</summary>
    static partial class UiTest
    {
        const double DirectedLength = 48;

        public static int DirectorFlow(string output)
        {
            Start(output);
            DirectRecording(DirectedSample());
            DirectStream();
            DirectorOnDesk();
            return Finish();
        }

        /// <summary>Somebody speaks, shouts, and speaks again.</summary>
        static double DirectedVoice(double t)
        {
            double level = t >= 12 && t < 18 || t >= 34 && t < 40 ? 0.06 : t >= 26 && t < 27.4 ? 0.8 : 0, sum = 0;
            if (level > 0 && t % 0.4 < 0.32) for (int k = 1; k <= 8; k++) sum += Math.Sin(2 * Math.PI * 160 * k * t) / Math.Sqrt(k);
            return sum * 0.35 * level + 0.0003 * Math.Sin(t * 4400);
        }

        static Project DirectedSample()
        {
            Project p = Json.Copy(AddSample("Yönetilecek kayıt", true));
            string place = ProjectStore.Shared.FolderOf(p);
            p.Duration = DirectedLength;
            p.Clips.Clear();
            p.Zooms.Clear();
            Task.Run(delegate
            {
                using (Gpu gpu = new Gpu())
                {
                    SampleTools.WriteFilm(gpu, Path.Combine(place, p.Screen.File), 640, 360, DirectedLength, n => MediaTest.Picture(n, 640, 360), t => 0.01 * Math.Sin(t * 2700));
                    SampleTools.WriteFilm(gpu, Path.Combine(place, p.Camera.File), 320, 240, DirectedLength, n => MediaTest.Picture(n, 320, 240), DirectedVoice);
                }
            }).Wait();
            p.Screen.PixelWidth = 640;
            p.Screen.PixelHeight = 360;
            p.Camera.PixelWidth = 320;
            p.Camera.PixelHeight = 240;
            File.Delete(Path.Combine(place, Project.TranscriptFileName));
            File.WriteAllText(Path.Combine(place, Project.FileName), p.ToText());
            ProjectStore.Shared.Reload();
            return ProjectStore.Shared.Projects.Find(x => x.Id == p.Id);
        }

        static void DirectRecording(Project p)
        {
            Console.WriteLine("Yönetmen: düzenleyicide");
            KadrajApp.OpenEditor(p);
            EditorWindow w = Open<EditorWindow>();
            EditorModel m = w.Model;
            Check(WaitFor(() => !w.Player.IsLoading, 20000) && w.Player.LoadError == null, "düzenleyici açıldı " + w.Player.LoadError);
            w.Inspector.Tab = InspectorTab.Camera;
            Wait(300);
            Check(Has(w.Inspector, "Kadraj Yönetsin") && !Has(w.Inspector, "Yönetmenin Görünümlerini Sil"), "düğmesi kamera sayfasında");
            ShootPage(w, "director");
            // One of the user's own, in the middle of what will be directed
            LayoutPart own = new LayoutPart { Layout = LayoutKind.Camera, Start = 14, End = 15.5 };
            m.Update("Sınama", x => x.Layouts.Add(own), false);

            Press(Button(w.Inspector, "Kadraj Yönetsin"));
            Check(m.IsDirecting && Has(w.Inspector, "Durdur") && !Has(w.Inspector, "Kadraj Yönetsin"), "dinliyor, durdurulabiliyor");
            ShootPage(w, "director-listens");
            Press(Button(w.Inspector, "Durdur"));
            Wait(800);
            Check(!m.IsDirecting && m.Project.Layouts.Count == 1, "durdurulan sonradan bir şey eklemiyor");
            Press(Button(w.Inspector, "Kadraj Yönetsin"));
            Check(WaitFor(() => !m.IsDirecting, 60000) && m.DirectingProblem == null, "bitti " + m.DirectingProblem);
            Wait(150);
            Func<List<LayoutPart>> made = () => m.Project.Layouts.FindAll(l => l.IsAuto).OrderBy(l => l.Start).ToList();
            List<LayoutPart> parts = made();
            Console.WriteLine("  " + string.Join(", ", parts.Select(l => Say(l.Start) + "-" + Say(l.End) + " boy " + Say(l.Size))));
            Check(parts.Exists(l => l.Start > 25 && l.Start < 26.5 && l.Size > 0.45) && parts.Exists(l => l.Start > 33 && l.Start < 35 && l.Size < 0.45), "bağırış da konuşma da bulundu");
            Check(m.LayoutOf(own.Id) != null && parts.TrueForAll(l => l.End <= own.Start || l.Start >= own.End) && parts.Exists(l => l.End == own.Start) && parts.Exists(l => l.Start == own.End), "kullanıcınınki duruyor, yönetmen çevresinden dolaşıyor");
            Check(Has(w.Inspector, "Yönetmenin Görünümlerini Sil"), "hepsi birden silinebiliyor");
            m.Seek(m.Map.NearestOutputTime(27));
            Wait(400);
            Shoot(w, "director-shout");
            ShootPage(w, "director-done");
            ShootTimeline(w, "director");
            RingsAreWhole(w, w.Inspector, "kamera sayfası");

            LayoutPart shout = parts.Find(l => l.Size > 0.45);
            m.Update("Sınama", x => x.CameraStyle.Corner = ScreenCorner.TopLeft, false);
            Check(made().Count == parts.Count && made().TrueForAll(l => l.Corner == ScreenCorner.TopLeft), "kameranın köşesi değişince onlar da oraya gidiyor");
            foreach (LayoutKind kind in new[] { LayoutKind.Screen, LayoutKind.Split })
            {
                m.Update("Sınama", x => Arrangement.Become(x.CameraStyle, kind, Arrangement.IsWide(x)), false);
                Check(made().Count == 0 && m.LayoutOf(own.Id) != null, kind + ": kamera ekranın üstünde değilse yönetilecek bir şey de yok");
                m.Undo();
                Check(made().Count == parts.Count, "geri alınca yönetmeninkiler de geliyor");
            }
            m.Update("Sınama", x => Arrangement.SetAspect(x, AspectRatio.Portrait9x16), false);
            Check(made().Count == parts.Count, "video dikey olunca yönetmenin olarak kalıyorlar");
            m.UpdateLayout(shout.Id, l => l.Size = 0.5);
            Check(m.LayoutOf(shout.Id) != null && !m.LayoutOf(shout.Id).IsAuto && made().Count == parts.Count - 1, "elle değiştirilen kullanıcının oluyor");
            Press(Button(w.Inspector, "Yönetmenin Görünümlerini Sil"));
            Check(made().Count == 0 && m.LayoutOf(shout.Id) != null && m.LayoutOf(own.Id) != null, "silince yalnızca yönetmeninkiler gidiyor");
            m.Undo();
            Check(made().Count == parts.Count - 1, "tek adımda geri geliyorlar");
            Press(Button(w.Inspector, "Kadraj Yönetsin"));
            Check(ProjectStore.Shared.Delete(m.Project, true), "dinlerken de silinebiliyor");
            Wait(300);
        }

        static void DirectStream()
        {
            Console.WriteLine("Yönetmen: kayıt penceresinde");
            Settings settings = Settings.Shared;
            CaptureDevice web = new CaptureDevice { Id = "file:yok.mp4", Name = "Web kamerası" }, headset = new CaptureDevice { Id = "mic-a", Name = "Kulaklık" };
            CaptureSource display = new CaptureSource { Bounds = new RectI { Right = 2560, Bottom = 1440 }, Device = "D1", Title = "Dahili Ekran", IsPrimary = true };
            RecorderWindow.CameraList = delegate { return new List<CaptureDevice> { web }; };
            RecorderWindow.MicrophoneList = delegate { return new List<CaptureDevice> { headset }; };
            RecorderWindow.DisplayList = delegate { return new List<CaptureSource> { display }; };
            List<CaptureSource> windows = PaintedSources.Windows(4);
            RecorderWindow.WindowList = delegate { return new List<CaptureSource>(windows); };
            RecorderWindow.Denies = delegate { return false; };
            SoundLevels.Pretended = delegate(string id) { return id == null ? 0.02f : 0.5f; };
            SourceViews.Painter = PaintedSources.Paint;
            settings.Live = settings.CameraOnly = settings.Game = settings.LiveDirector = false;
            settings.SystemAudio = true;
            settings.MicrophoneId = headset.Id;
            settings.MicrophoneName = headset.Name;
            settings.CameraId = web.Id;
            settings.CameraName = web.Name;
            settings.Character = settings.LastCharacter = "cat";
            KadrajApp.OpenRecorder();
            RecorderWindow recorder = Open<RecorderWindow>();
            recorder.Refresh();
            Wait(900);
            Viewfinder finder = (Viewfinder)Field(recorder, "finder");
            ToggleButton director = (ToggleButton)Field(finder, "director");
            ToggleButton beside = ((WindowGallery)Field(finder, "gallery")).Director;
            Check(!director.IsVisible, "yayın yokken düğmesi de yok");
            Press(Button(recorder, "Kaydederken canlı yayın yap"));
            Wait(200);
            Check(director.IsVisible && director.IsChecked == false && director.IsEnabled, "yayın açılınca görüntünün üstünde duruyor, kapalı");
            Shoot(recorder, "recorder-director-off");
            Press(director);
            Wait(900);
            Check(settings.LiveDirector && director.IsChecked == true, "bir tıkla açılıyor");
            Shoot(recorder, "recorder-director-forward");
            Wait(1500);
            Shoot(recorder, "recorder-director-on");
            Press(Button(recorder, "Pencere"));
            Wait(300);
            Check(!director.IsVisible && beside.IsVisible && beside.IsChecked == true, "pencerelerde başlığın yanında, o da açık");
            Shoot(recorder, "recorder-director-window");
            Press(Button(recorder, "Oyun"));
            Wait(300);
            Check(director.IsVisible && director.IsChecked == true, "oyunda da var");
            Shoot(recorder, "recorder-director-game");
            Press(Button(recorder, "Mikrofonu kaydet"));
            Wait(100);
            Check(!director.IsEnabled && director.IsChecked == false && settings.LiveDirector, "mikrofon kapalıyken yönetecek ses yok, seçim unutulmuyor");
            Press(Button(recorder, "Mikrofonu kaydet"));
            Check(director.IsEnabled && director.IsChecked == true, "mikrofon gelince yine açık");
            Press(Button(recorder, "Yalnızca Kamera"));
            Wait(100);
            Check(!director.IsVisible, "yalnızca kamerada yok");
            Press(Button(recorder, "Ekran"));
            RingsAreWhole(recorder, finder, "vizör");
            recorder.Close();
            Wait(200);
        }

        /// <summary>The button on the picture that viewers get</summary>
        static void ReplayOnDesk(RecordingCoordinator c, DeskWindow panel)
        {
            Func<ReplayState, RecordingStatus> live = r => new RecordingStatus { Elapsed = 754, Microphone = DeviceState.On, Peak = 0.1f, Live = LiveState.Live, LiveName = "Twitch", LiveRate = 5.8, Replay = r };
            MethodInfo tell = typeof(RecordingCoordinator).GetMethod("SetStatus", Inner);
            Button replay = (Button)Field(panel, "replay");
            Check(replay.Visibility != Visibility.Visible, "gösterecek bir şey yokken tekrar düğmesi yok");
            tell.Invoke(c, new object[] { live(ReplayState.Can) });
            LaidAgain(panel);
            Check(replay.Visibility == Visibility.Visible && UnseenButton(panel, "Tekrar Göster") == replay, "sonra resmin üstünde: Tekrar Göster");
            Wait(400);
            ShootFloating(panel, "desk-replay");
            Press(replay);
            Check(c.Status.Replay == ReplayState.Can, "yayın yokken basmak bir şey bozmuyor");
            tell.Invoke(c, new object[] { live(ReplayState.Runs) });
            LaidAgain(panel);
            Check(UnseenButton(panel, "Canlıya Dön") == replay, "tekrar sürerken: Canlıya Dön");
            Wait(400);
            ShootFloating(panel, "desk-replay-runs");
        }

        static void DirectorOnDesk()
        {
            Console.WriteLine("Yönetmen: yayın masasında");
            RecordingCoordinator c = RecordingCoordinator.Shared;
            CaptureSource display = new CaptureSource { Bounds = new RectI { Right = 2560, Bottom = 1440 }, Device = "D1", Title = "Dahili Ekran", IsPrimary = true };
            LiveSettings stream = new LiveSettings { Sounds = new LiveSounds(), Mirror = new LiveMirror(), Directs = true };
            PropertyInfo options = typeof(RecordingCoordinator).GetProperty("LastOptions");
            object before = options.GetValue(c, null);
            options.SetValue(c, new RecordingOptions { MicrophoneId = "mic-a", Character = new CharacterStyle() }, null);
            typeof(RecordingCoordinator).GetField("stream", Inner).SetValue(c, stream);
            typeof(RecordingCoordinator).GetField("<Phase>k__BackingField", Inner).SetValue(c, RecordingPhase.Recording);
            typeof(RecordingCoordinator).GetMethod("SetStatus", Inner).Invoke(c, new object[] { new RecordingStatus { Elapsed = 754, Microphone = DeviceState.On, Peak = 0.1f, Live = LiveState.Live, LiveName = "Twitch", LiveRate = 5.8 } });
            DeskWindow panel = new DeskWindow(c, display, null);
            ShowSent(stream.Mirror);
            LaidAgain(panel);
            Wait(400);
            ShootFloating(panel, "desk-director");
            ToggleButton b = (ToggleButton)UnseenButton(panel, "Yönetmen");
            Check(c.HasDirector && b != null && b.IsChecked == true, "masada açık duruyor");
            Press(b);
            Check(stream.IsDirectorOff && Settings.Shared.LiveDirector, "kapatınca bu yayında dinleniyor, sonraki yayının ayarı duruyor");
            Press(b);
            Check(!stream.IsDirectorOff, "geri açılıyor");
            ReplayOnDesk(c, panel);
            panel.Close();
            Programs.Sign = key => MadeUpSign(key[key.Length - 1] - '0');
            stream.Shield = new ShieldRules(new[] { "made-up-5" });
            panel = new DeskWindow(c, display, null);
            ShowSent(stream.Mirror);
            ShieldList list = (ShieldList)Field(panel, "list");
            WaitFor(() => list.All != null, 3000);
            LaidAgain(panel);
            Wait(400);
            ShootFloating(panel, "desk-director-shield");
            panel.Close();
            stream.Shield = null;
            stream.Directs = false;
            panel = new DeskWindow(c, display, null);
            Wait(100);
            LaidAgain(panel);
            Check(!Unseen<ToggleButton>((DependencyObject)panel.Content).Any(x => Text.Get("Yönetmen").Equals(System.Windows.Automation.AutomationProperties.GetName(x))), "yönetmensiz yayında düğmesi yok");
            panel.Close();
            typeof(RecordingCoordinator).GetField("stream", Inner).SetValue(c, null);
            typeof(RecordingCoordinator).GetField("<Phase>k__BackingField", Inner).SetValue(c, RecordingPhase.Idle);
            options.SetValue(c, before, null);
        }
    }
}
