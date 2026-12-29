using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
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
    /// <summary>Edits a recording the way a user would: with the keys, the buttons and by dragging.</summary>
    static partial class UiTest
    {
        static bool Near(double a, double b, double tolerance = 1e-6)
        {
            return Math.Abs(a - b) <= tolerance;
        }

        static void Key(EditorWindow w, Key key, ModifierKeys modifiers = ModifierKeys.None)
        {
            if (!w.React(key, modifiers)) Check(false, "tuş bir şey yapmadı: " + key);
            Wait(30);
        }

        static void Drag(Tracks t, Part part, Edge edge, double seconds)
        {
            Point p = t.PointOf(part, edge);
            t.Press(p);
            for (int i = 1; i <= 6; i++)
            {
                t.Drag(new Point(p.X + seconds * t.Scale * i / 6, p.Y));
                Wait(10);
            }
            t.Release();
        }

        static List<string> Leftovers(string path)
        {
            return Directory.GetFiles(Path.GetDirectoryName(path)).Where(f => f.EndsWith(".kadraj-tmp")).Select(Path.GetFileName).ToList();
        }

        /// <summary>The average of a part of the preview.</summary>
        static double Brightness(BitmapSource b)
        {
            byte[] pixels = new byte[b.PixelWidth * b.PixelHeight * 4];
            b.CopyPixels(pixels, b.PixelWidth * 4, 0);
            double sum = 0;
            for (int i = 0; i < pixels.Length; i += 4) sum += pixels[i] + pixels[i + 1] + pixels[i + 2];
            return sum / (pixels.Length / 4 * 3);
        }

        /// <summary>As if it had never been edited.</summary>
        static void Reset(EditorModel m)
        {
            m.Update("temizle", delegate(Project p)
            {
                p.Clips = new List<Clip> { new Clip { SourceEnd = p.Duration } };
                p.Masks.Clear();
                p.Layouts.Clear();
                p.Crop = null;
                p.Style = new StyleSettings();
                p.CameraStyle = new CameraStyle();
                p.Export = new ExportSettings();
            });
            m.RenewAutoZooms();
            m.Seek(0);
        }

        /// <summary>The picture at a cut is the first one of the next clip, wherever the sums of the lengths end up.</summary>
        static void CheckCuts()
        {
            int[,] clips = { { 3, 12 }, { 30, 96 }, { 153, 162 }, { 200, 211 }, { 301, 400 }, { 430, 437 }, { 440, 451 }, { 500, 600 } };
            List<Clip> list = new List<Clip>();
            for (int i = 0; i < clips.GetLength(0); i++) list.Add(new Clip { SourceStart = clips[i, 0] / 30.0, SourceEnd = clips[i, 1] / 30.0 });
            TimeMap map = new TimeMap(list);
            int cut = 0;
            bool isRight = true;
            for (int i = 0; i < list.Count - 1; i++)
            {
                cut += clips[i, 1] - clips[i, 0];
                isRight &= map.IndexAt(cut / 30.0) == i + 1 && map.IndexAt((cut - 1) / 30.0) == i;
            }
            Check(isRight, "kesimdeki kare sonraki klibin ilk karesi");
        }

        /// <summary>What the video shows of the keyboard: shortcuts, and nothing that types a character.</summary>
        static void CheckShortcuts()
        {
            Func<int, bool, string, string> names = delegate(int key, bool extended, string held)
            {
                List<string> k = InputTracker.Shortcut(key, extended, held.Contains("c"), held.Contains("a"), held.Contains("g"), held.Contains("s"), held.Contains("w"));
                return k == null ? "-" : string.Join("+", k);
            };
            string shown = string.Join(" ", names('K', false, "cs"), names('D', false, "w"), names(0x25, true, "a"), names(0x74, false, ""), names(0x64, false, "c"));
            Check(shown == "Ctrl+Shift+K Win+D Alt+← F5 Ctrl+4", "kısayollar: " + shown);
            string typed = string.Join(" ", names('K', false, ""), names('K', false, "s"), names('Q', false, "cg"), names(0x66, false, "a"), names(0x25, false, "a"), names(0x0C, false, "as"));
            Check(typed == "- - - - - -", "yazılanlar gösterilmiyor: " + typed);
        }

        /// <summary>Screen and camera in other ways: for a part of the video, for all of it, and by dragging the camera.</summary>
        static void Layouts(EditorWindow w, double whole)
        {
            Console.WriteLine("Görünüm");
            EditorModel m = w.Model;
            Tracks tracks = w.Timeline.Tracks;
            Func<string> state = () => m.Project.CameraStyle.Layout + " " + string.Join(" ", m.Project.Layouts.Select(l => l.Layout + "@" + l.Start.ToString("0.0") + "-" + l.End.ToString("0.0")));
            List<Clip> clips = m.Project.Clips;
            List<Mask> masks = m.Project.Masks;
            m.Update("Sınama", delegate(Project p)
            {
                p.Clips = new List<Clip> { new Clip { SourceEnd = p.Duration } };
                p.Masks.Clear();
                p.Zooms.Clear();
            }, false);
            m.Selection = null;
            m.Seek(whole * 0.3);
            double height = tracks.FullHeight;
            Key(w, System.Windows.Input.Key.L);
            Check(m.Project.Layouts.Count == 1 && m.SelectedLayout != null && m.SelectedLayout.Layout == LayoutKind.Split && m.SelectedLayout.Side == CameraSide.Right, "eklendi ve seçildi: " + state());
            if (m.SelectedLayout == null) return;
            Wait(50);
            Check(w.Inspector.Tab == InspectorTab.Camera, "ayar paneli kameraya geçti");
            Check(tracks.FullHeight > height, "zaman çizelgesinde izi var");
            Check(m.Time > whole * 0.3 && m.Map.SourceTime(m.Time) < m.SelectedLayout.End, "kafa geçişin bittiği yerde " + m.Time.ToString("0.00"));
            Check(w.Preview.Bubble.Bubble == null, "yan yana görünümde balon yok");
            Part part = m.Selection.Value;
            double start = m.SelectedLayout.Start, end = m.SelectedLayout.End;

            Press(Button(w.Inspector, "Yalnızca Kamera"));
            Check(m.SelectedLayout.Layout == LayoutKind.Camera && m.Project.CameraStyle.Layout == LayoutKind.Bubble, "yalnızca seçili bölüm değişti: " + state());
            Drag(tracks, part, Edge.End, -0.4);
            Check(Near(m.SelectedLayout.Start, start, 0.001) && m.SelectedLayout.End < end - 0.2, "sonu çekildi " + (m.SelectedLayout.End - end).ToString("0.00"));
            end = m.SelectedLayout.End;
            Drag(tracks, part, Edge.None, 0.3);
            Check(m.SelectedLayout.Start > start + 0.15 && Near(m.SelectedLayout.End - m.SelectedLayout.Start, end - start, 0.01), "kaydırıldı " + (m.SelectedLayout.Start - start).ToString("0.00"));
            Key(w, System.Windows.Input.Key.Z, ModifierKeys.Control);
            Check(Near(m.LayoutOf(part.Id).Start, start, 0.001), "sürükleme tek adımda geri alındı");
            double there = m.Map.NearestOutputTime(start) - 0.5, late, until;
            m.Seek(there);
            Drag(tracks, part, Edge.Start, -0.5 + 4 / tracks.Scale);
            Check(Near(m.Time, there) && Near(m.Map.NearestOutputTime(m.SelectedLayout.Start), there), "başı oynatma kafasına yapıştı, kafa yerinde kaldı");
            Key(w, System.Windows.Input.Key.Z, ModifierKeys.Control);
            tracks.Press(tracks.PointOf(part, Edge.Start));
            tracks.Release();
            Check(m.Time > there + 0.5, "kenarına tıklayınca bölüm gösterildi");
            m.NewLayoutRange(whole - 0.5, out late, out until);
            Check(Near(late, whole - 1) && Near(until, whole), "sona yakın yerde 1 saniyelik eklenir");

            double free = tracks.X(m.Map.NearestOutputTime(m.LayoutOf(part.Id).End)) + 0.2 * tracks.Scale;
            if (free < tracks.X(whole) - 0.5 * tracks.Scale)
            {
                tracks.Press(new Point(free, tracks.MiddleOf(PartKind.Layout)));
                tracks.Release();
                Wait(30);
                Check(m.Project.Layouts.Count == 2 && m.Project.Layouts[1].Start >= m.Project.Layouts[0].End - 1e-6, "boş yere tıklayınca eklendi, üst üste binmedi: " + state());
                Key(w, System.Windows.Input.Key.Delete);
                Check(m.Project.Layouts.Count == 1, "silindi");
            }

            // The bubble, before the part begins
            m.Selection = null;
            m.Seek(0);
            Wait(50);
            w.Inspector.Tab = InspectorTab.Sound;
            BubbleOverlay bubble = w.Preview.Bubble;
            Check(bubble.IsVisible && bubble.Bubble.HasValue, "balon önizlemede tutulabiliyor");
            if (!bubble.Bubble.HasValue) return;
            Rect r = bubble.Bubble.Value;
            Point middle = new Point(r.X + r.Width / 2, r.Y + r.Height / 2), centre = new Point(bubble.ActualWidth / 2, bubble.ActualHeight / 2);
            bubble.Press(middle);
            bubble.Release();
            Check(w.Inspector.Tab == InspectorTab.Camera, "balona tıklayınca ayarları açıldı");
            Action<Point> drag = delegate(Point to)
            {
                r = bubble.Bubble.Value;
                Point from = new Point(r.X + r.Width / 2, r.Y + r.Height / 2);
                bubble.Press(from);
                for (int i = 1; i <= 5; i++)
                {
                    bubble.Drag(new Point(from.X + (to.X - from.X) * i / 5, from.Y + (to.Y - from.Y) * i / 5));
                    Wait(10);
                }
            };
            drag(new Point(centre.X * 0.8, centre.Y * 1.1));
            Wait(150);
            Shoot(w, "layout-dragging");
            bubble.Release();
            Vec place = Arrangement.PlaceOf(m.Project.CameraStyle);
            r = bubble.Bubble.Value;
            Check(m.Project.CameraStyle.Place != null && Near(r.X + r.Width / 2, centre.X * 0.8, 1.5) && Near(r.Y + r.Height / 2, centre.Y * 1.1, 1.5), "fareyle aynı yere gitti " + place.X.ToString("0.00") + " " + place.Y.ToString("0.00"));
            drag(new Point(centre.X + 5, centre.Y - 5));
            bubble.Release();
            place = Arrangement.PlaceOf(m.Project.CameraStyle);
            Check(place.X == 0.5 && place.Y == 0.5, "ortaya yapıştı");
            drag(new Point(0, 0));
            bubble.Release();
            Check(m.Project.CameraStyle.Place == null && m.Project.CameraStyle.Corner == ScreenCorner.TopLeft, "köşe köşe olarak saklandı");
            for (int i = 0; i < 3; i++) Key(w, System.Windows.Input.Key.Z, ModifierKeys.Control);
            Check(m.Project.CameraStyle.Place == null && m.Project.CameraStyle.Corner == ScreenCorner.BottomRight, "üç sürükleme üç adımda geri alındı");
            Press(Button(w.Inspector, "Üst"));
            Check(m.Project.CameraStyle.Place != null && m.Project.CameraStyle.Place.X == 0.5 && m.Project.CameraStyle.Place.Y == 0, "düğmeyle üst ortaya");

            // Everything else follows
            Press(Button(w.Inspector, "Yan Yana"));
            Check(m.Project.CameraStyle.Layout == LayoutKind.Split, "bütün video yan yana: " + state());
            m.SetAspect(AspectRatio.Portrait9x16);
            Check(m.Project.CameraStyle.Side == CameraSide.Bottom, "dikey videoda kamera alta geçti");
            Wait(400);
            Shoot(w, "layout-stacked");
            m.SetAspect(AspectRatio.Auto);
            Check(m.Project.CameraStyle.Side == CameraSide.Right, "yatay videoda yeniden sağa");
            Press(Button(w.Inspector, "Yalnızca Ekran"));
            Check(!m.Project.CameraStyle.Visible, "eski sürümler için kamera gizli");
            Press(Button(w.Inspector, "Balon"));
            m.Selection = part;
            Key(w, System.Windows.Input.Key.Delete);
            Check(m.Project.Layouts.Count == 0 && !m.Selection.HasValue && Near(tracks.FullHeight, height), "silindi, izi de kalktı");
            Key(w, System.Windows.Input.Key.Z, ModifierKeys.Control);
            Check(m.Project.Layouts.Count == 1, "geri geldi");
            List<LayoutPart> layouts = m.Project.Layouts;
            LayoutRules(m, whole);
            LayoutHandling(w, whole);
            // For the saved project and the exported video
            m.Selection = null;
            m.Update("Sınama", delegate(Project p)
            {
                p.Clips = clips;
                p.Masks = masks;
                p.CameraStyle = new CameraStyle();
                p.Style.Aspect = AspectRatio.Auto;
                p.Layouts = layouts;
                p.Layouts[0].Layout = LayoutKind.Split;
            }, false);
        }

        static LayoutPart LayoutFrom(double start, double end, LayoutKind kind, CameraSide side = CameraSide.Right)
        {
            return new LayoutPart { Start = start, End = end, Layout = kind, Side = side };
        }

        static void Put(EditorModel m, params LayoutPart[] parts)
        {
            m.Selection = null;
            m.Update("Sınama", delegate(Project p) { p.Layouts = parts.ToList(); }, false);
        }

        /// <summary>Which layout is seen where parts meet, lie above each other or beside a cut.</summary>
        static void LayoutRules(EditorModel m, double whole)
        {
            double a = whole * 0.2, b = whole * 0.5, c = whole * 0.8, progress;
            Arrangement before;
            Func<double, LayoutKind> kind = at => new LayoutTimeline(m.Project, 1920, 1080).At(at).Kind;
            // What snapping makes of numbers: the first one ends a hair before the second one begins.
            Put(m, LayoutFrom(a, b - 1e-9, LayoutKind.Split), LayoutFrom(b, c, LayoutKind.Split, CameraSide.Left));
            Arrangement now = new LayoutTimeline(m.Project, 1920, 1080).At(b + 0.05, out before, out progress);
            Check(now.Camera.Value.Left < now.Screen.Value.Left && before != null && before.Kind == LayoutKind.Split && before.Camera.Value.Left > before.Screen.Value.Left,
                "bitişik bölümlerde doğrudan ötekine geçiliyor");
            Check(LayoutTimeline.PartAt(m.Project, b - 1e-10) == m.Project.Layouts[0] && LayoutTimeline.PartAt(m.Project, b) == m.Project.Layouts[1], "aradaki boşluk öncekine ait");
            Put(m, LayoutFrom(a, b, LayoutKind.Split), LayoutFrom(b + 0.2, c, LayoutKind.Camera));
            Check(kind(b + 0.1) == LayoutKind.Bubble && LayoutTimeline.PartAt(m.Project, b + 0.1) == null, "gerçek boşlukta videonun kendi görünümü");

            for (int i = 0; i < 2; i++)
            {
                LayoutPart longer = LayoutFrom(a, c, LayoutKind.Split), shorter = LayoutFrom(a + 1e-9, b, LayoutKind.Camera);
                if (i == 0) Put(m, longer, shorter);
                else Put(m, shorter, longer);
                Check(m.Project.Layouts[1].Layout == LayoutKind.Camera && kind(b - 0.05) == LayoutKind.Camera && kind(b + 0.05) == LayoutKind.Split, "birlikte başlayanlardan kısa olan üstte");
            }
            Put(m, LayoutFrom(a, c, LayoutKind.Split), LayoutFrom(a + 0.3, b, LayoutKind.Camera));
            Check(kind(a + 0.2) == LayoutKind.Split && kind(b - 0.05) == LayoutKind.Camera && kind(b + 0.05) == LayoutKind.Split, "sonra başlayan üstte");

            m.Update("Sınama", delegate(Project p)
            {
                p.Clips = new List<Clip> { new Clip { SourceEnd = a }, new Clip { SourceStart = b, SourceEnd = p.Duration, Speed = 2 } };
                p.Layouts = new List<LayoutPart> { LayoutFrom(b + 0.03, c, LayoutKind.Split) };
            }, false);
            now = new LayoutTimeline(m.Project, 1920, 1080).At(b, out before, out progress);
            Check(now.Kind == LayoutKind.Split && before == null && LayoutTimeline.PartAt(m.Project, b) != null, "kesimin hemen arkasındaki görünüm kesimle başlıyor");
            m.Update("Sınama", delegate(Project p) { p.Clips = new List<Clip> { new Clip { SourceEnd = p.Duration } }; }, false);

            // Kadraj 2.0 changes the corner and keeps a place that it does not know.
            string style = "{\"start\":1,\"end\":2,\"corner\":\"topLeft\",\"place\":{\"x\":0.8,\"y\":0.3}}";
            CameraStyle other = Json.To<CameraStyle>(Json.Parse(style)), same = Json.To<CameraStyle>(Json.Parse(style.Replace("topLeft", "topRight")));
            LayoutPart part = Json.To<LayoutPart>(Json.Parse(style));
            Check(other.Place == null && other.Corner == ScreenCorner.TopLeft && part != null && part.Place == null && same.Place != null && same.Place.X == 0.8, "eski sürümde seçilen köşe geçerli");
        }

        /// <summary>What the mouse and the keys do with the parts.</summary>
        static void LayoutHandling(EditorWindow w, double whole)
        {
            EditorModel m = w.Model;
            Tracks tracks = w.Timeline.Tracks;
            BubbleOverlay bubble = w.Preview.Bubble;
            double a = whole * 0.2, b = whole * 0.5, c = whole * 0.8;
            Func<Point> middle = delegate
            {
                Rect r = bubble.Bubble.Value;
                return new Point(r.X + r.Width / 2, r.Y + r.Height / 2);
            };

            LayoutPart beside = LayoutFrom(a, c, LayoutKind.Bubble);
            beside.Place = new BubblePlace { X = 0, Y = 0.5 };
            Put(m, beside);
            m.Seek(c - 0.1);
            Wait(50);
            w.Inspector.Tab = InspectorTab.Sound;
            Check(bubble.Bubble.HasValue && middle().X < bubble.ActualWidth / 2, "balon bölümdeki yerinde");
            if (!bubble.Bubble.HasValue) return;
            bubble.Press(middle());
            bubble.Release();
            Check(w.Inspector.Tab == InspectorTab.Camera && m.SelectedLayout != null, "balona tıklayınca o bölüm seçildi");

            beside = LayoutFrom(b, whole, LayoutKind.Bubble);
            beside.Place = new BubblePlace { X = 0, Y = 0.5 };
            Put(m, beside);
            Key(w, System.Windows.Input.Key.End);
            Wait(50);
            Check(m.Time == m.Duration && bubble.Bubble.HasValue && middle().X < bubble.ActualWidth / 2, "videonun sonunda son karenin balonu tutuluyor");
            m.SelectLayoutHere();
            Check(m.SelectedLayout != null, "son karede görünen bölüm seçiliyor");

            // While something is held, the keys wait.
            Put(m, LayoutFrom(a, b, LayoutKind.Split));
            m.Seek(0);
            Part part = new Part(PartKind.Layout, m.Project.Layouts[0].Id);
            Point from = tracks.PointOf(part, Edge.None);
            tracks.Press(from);
            double there = m.Time;
            Check(there > a, "basınca bölüm gösterildi");
            for (int i = 1; i <= 4; i++) tracks.Drag(new Point(from.X + ((there - a) * tracks.Scale + 3) * i / 4, from.Y));
            Check(m.IsDragging, "sürükleniyor");
            w.React(System.Windows.Input.Key.Delete, ModifierKeys.None);
            w.React(System.Windows.Input.Key.Escape, ModifierKeys.None);
            w.React(System.Windows.Input.Key.Z, ModifierKeys.Control);
            Check(m.Project.Layouts.Count == 1 && m.SelectedLayout != null && m.Project.Layouts[0].Start > a, "sürüklerken tuşlar bekliyor");
            tracks.Release();
            Check(!m.IsDragging && Near(m.Map.NearestOutputTime(m.Project.Layouts[0].Start), there), "başı, gösterilen yerdeki kafaya yapıştı");
            Key(w, System.Windows.Input.Key.Delete);
            Check(m.Project.Layouts.Count == 0, "bırakınca tuşlar yeniden çalışıyor");

            // With the aspect ratio "Auto" the crop makes the shape of the picture.
            Put(m, LayoutFrom(a, b, LayoutKind.Split, CameraSide.Left));
            m.Update("Sınama", delegate(Project p)
            {
                p.Style.Aspect = AspectRatio.Auto;
                p.CameraStyle.Layout = LayoutKind.Split;
                p.CameraStyle.Side = CameraSide.Right;
            }, false);
            Func<string> sides = () => m.Project.CameraStyle.Side + " " + m.Project.Layouts[0].Side;
            m.SetCrop(new Area(0.3, 0, 0.6, 1));
            Check(sides() == "Bottom Top", "dar kırpınca kameralar alta ve üste geçti: " + sides());
            Key(w, System.Windows.Input.Key.Z, ModifierKeys.Control);
            Check(sides() == "Right Left" && m.Project.Crop == null, "tek adımda geri alındı: " + sides());
            m.SetCrop(new Area(0.3, 0, 0.6, 1));
            m.RemoveCrop();
            Check(sides() == "Right Left" && m.Project.Crop == null, "kırpma kalkınca yeniden yanlarda: " + sides());

            // The camera gets what the screen cannot use: less than that cannot be chosen.
            m.SetAspect(AspectRatio.Square);
            m.Selection = null;
            w.Inspector.Tab = InspectorTab.Camera;
            Wait(50);
            ValueSlider share = All<ValueSlider>(w.Inspector).FirstOrDefault(s => s.IsVisible && s.Low == Arrangement.SmallestShare && s.High == Arrangement.LargestShare);
            double least = Arrangement.LeastShare(m.Project, m.Project.CameraStyle.Side, 1000, 1000);
            if (share == null) Check(least >= Arrangement.LargestShare - 0.01, "payı seçilemiyor");
            else
                for (int i = 0; i < 2; i++)
                {
                    share.Choose(Arrangement.SmallestShare);
                    Check(Near(share.Value, Math.Max(least, Arrangement.SmallestShare), 0.011), "ayar gerçek payı gösteriyor " + share.Value.ToString("0.00"));
                }
        }

        static void Edit(EditorWindow w, Action<int> answerWith, List<string> questions)
        {
            EditorModel m = w.Model;
            Guid id = m.Project.Id;
            Reset(m);
            Console.WriteLine("Önizleme");
            Check(WaitFor(() => !w.Player.IsLoading, 20000) && w.Player.LoadError == null, "açıldı " + w.Player.LoadError);
            Check(WaitFor(() => w.Player.Picture != null, 5000) && w.Player.Issue == null, "ilk kare " + w.Player.Issue);
            if (w.Player.Picture == null) return;
            Check(Brightness(w.Player.Picture) > 8, "kare boş değil");
            Check(WaitFor(() => w.Thumbnails.IsComplete, 20000), "küçük kareler hazır");
            double whole = m.Duration;
            Check(whole > 2.5, "süre " + whole.ToString("0.00"));

            int shown = 0;
            double last = -1, largestStep = 0;
            bool isInOrder = true;
            Action<int, double> count = delegate(int run, double time)
            {
                shown++;
                if (last >= 0)
                {
                    isInOrder &= time >= last;
                    largestStep = Math.Max(largestStep, time - last);
                }
                last = time;
            };
            Key(w, System.Windows.Input.Key.Home);
            Wait(200);
            w.Player.Shown += count;
            long begin = RecordingClock.Now;
            Key(w, System.Windows.Input.Key.Space);
            Check(m.IsPlaying, "oynuyor");
            Wait(1500);
            double passed = (RecordingClock.Now - begin) / 1e7, at = m.Time;
            Key(w, System.Windows.Input.Key.Space);
            w.Player.Shown -= count;
            Check(!m.IsPlaying, "durdu");
            Check(at > passed - 0.45 && at < passed + 0.05, "oynatma hızı: " + passed.ToString("0.00") + " sn'de " + at.ToString("0.00") + " sn");
            Check(isInOrder && shown > (w.Player.IsSlow ? 8 : 20), shown + " kare, en büyük adım " + (largestStep * 1000).ToString("0") + " ms");
            double stopped = m.Time;
            Wait(300);
            Check(m.Time == stopped, "kafa yerinde");

            // A picture that was under way when it paused must not be shown any more: it would jump ahead and back again.
            double ahead = 0, seen = -1;
            Action<int, double> watch = delegate(int run, double time)
            {
                seen = time;
                if (!m.IsPlaying) ahead = Math.Max(ahead, time - m.Time);
            };
            w.Player.Shown += watch;
            for (int i = 0; i < 12; i++)
            {
                m.Seek(0.2);
                m.Play();
                Wait(80 + 5 * i);
                m.Pause();
                // Until the picture of the playhead is there. A slow machine would show it after the next jump, and that is none.
                seen = -1;
                WaitFor(() => seen == m.Time, 3000);
            }
            w.Player.Shown -= watch;
            Check(ahead <= 0, "duraklatınca görüntü sıçramıyor" + (ahead > 0 ? ", " + (ahead * 1000).ToString("0") + " ms ileri gitti" : ""));

            m.Seek(whole - 0.5);
            Key(w, System.Windows.Input.Key.Space);
            Check(WaitFor(() => !m.IsPlaying, 3000) && Near(m.Time, whole, 0.02), "sonda durdu " + m.Time.ToString("0.000"));
            Key(w, System.Windows.Input.Key.Space);
            Wait(250);
            Check(m.IsPlaying && m.Time < 0.6, "sondan yeniden başladı");
            m.Pause();
            m.Seek(1);
            Key(w, System.Windows.Input.Key.Right);
            Check(Near(m.Time, 31 / 30.0), "bir kare ileri");
            Key(w, System.Windows.Input.Key.Left);
            Key(w, System.Windows.Input.Key.Left);
            Check(Near(m.Time, 29 / 30.0), "iki kare geri");
            Key(w, System.Windows.Input.Key.Right, ModifierKeys.Shift);
            Check(Near(m.Time, 59 / 30.0), "bir saniye ileri");

            Looks(w, answerWith);
            Panel(w);
            questions.Clear();
            w.Inspector.Tab = InspectorTab.Clip;

            Console.WriteLine("Klipler");
            CheckCuts();
            CheckShortcuts();
            m.Seek(whole / 2);
            Key(w, System.Windows.Input.Key.S);
            Check(m.Project.Clips.Count == 2 && Near(m.Duration, whole), "bölündü");
            Key(w, System.Windows.Input.Key.Z, ModifierKeys.Control);
            Check(m.Project.Clips.Count == 1, "geri alındı");
            Key(w, System.Windows.Input.Key.Y, ModifierKeys.Control);
            Check(m.Project.Clips.Count == 2, "yinelendi");
            w.Timeline.UpdateLayout();
            Part first = new Part(PartKind.Clip, m.Project.Clips[0].Id), second = new Part(PartKind.Clip, m.Project.Clips[1].Id);
            m.Selection = first;
            Wait(50);
            Check(w.Inspector.Tab == InspectorTab.Clip, "ayar paneli klibe geçti");
            Press(Button(w.Inspector, "2×"));
            Check(Near(m.Duration, whole * 0.75, 0.001), "ilk klip iki kat hızlı " + m.Duration.ToString("0.00"));
            Drag(w.Timeline.Tracks, second, Edge.End, -0.4);
            Check(Near(m.Duration, whole * 0.75 - 0.4, 0.02), "ikinci klip sondan kısaltıldı " + m.Duration.ToString("0.00"));
            Check(m.UndoTitle == Text.Format("Geri Al: %@", Text.Get("Kırp")), "geri alma: " + m.UndoTitle);
            Key(w, System.Windows.Input.Key.Z, ModifierKeys.Control);
            Check(Near(m.Duration, whole * 0.75, 0.001), "sürükleme tek adımda geri alındı");
            Key(w, System.Windows.Input.Key.Z, ModifierKeys.Control | ModifierKeys.Shift);
            Check(Near(m.Duration, whole * 0.75 - 0.4, 0.02), "yinelendi");

            Console.WriteLine("Zoom");
            Zoom made = new Zoom { Start = 0.2, End = 1.4, Scale = 2, IsAuto = true };
            m.Update("Sınama", p => { p.Zooms.Clear(); p.Zooms.Add(made); }, false);
            m.UpdateZoom(made.Id, z => z.Scale = 3);
            m.RenewAutoZooms();
            Zoom kept = m.Project.Zooms.Find(z => z.Id == made.Id);
            Check(kept != null && kept.Scale == 3 && !kept.IsAuto, "elle değiştirilen otomatik zoom yenilenince yerinde kalıyor");
            m.RemoveAllZooms();
            m.Seek(0.2);
            Key(w, System.Windows.Input.Key.Z);
            Check(m.Project.Zooms.Count == 1 && m.SelectedZoom != null, "eklendi ve seçildi");
            Wait(50);
            Check(w.Inspector.Tab == InspectorTab.Zoom, "ayar paneli zoom'a geçti");
            Part zoom = m.Selection.Value;
            double start = m.SelectedZoom.Start, end = m.SelectedZoom.End;
            Drag(w.Timeline.Tracks, zoom, Edge.End, -0.5);
            Check(Near(m.SelectedZoom.Start, start, 0.001) && m.SelectedZoom.End < end - 0.3, "sonu çekildi " + (m.SelectedZoom.End - end).ToString("0.00"));
            end = m.SelectedZoom.End;
            Drag(w.Timeline.Tracks, zoom, Edge.None, 0.3);
            Check(m.SelectedZoom.Start > start + 0.2, "kaydırıldı " + (m.SelectedZoom.Start - start).ToString("0.00"));
            m.UpdateZoom(zoom.Id, z => z.Scale = 3);
            Check(m.SelectedZoom.Scale == 3, "ölçek");
            Key(w, System.Windows.Input.Key.Delete);
            Check(m.Project.Zooms.Count == 0 && !m.Selection.HasValue, "silindi");
            Key(w, System.Windows.Input.Key.Z, ModifierKeys.Control);
            Check(m.Project.Zooms.Count == 1, "geri geldi");

            Console.WriteLine("Maske");
            Key(w, System.Windows.Input.Key.M);
            Check(m.Project.Masks.Count == 1 && m.SelectedMask != null && m.EditedMask != null, "eklendi ve seçildi");
            Check(m.SelectedMask.Start <= m.Map.SourceTime(m.Time - 1 / EditorModel.StepRate) + 1e-6, "bir önceki karede de var");
            Wait(50);
            Check(w.Inspector.Tab == InspectorTab.Mask, "ayar paneli maskeye geçti");
            Press(Button(w.Inspector, "Düz"));
            Check(m.SelectedMask.Kind == MaskKind.Cover, "düz maske");
            Press(Button(w.Inspector, "Tüm Videoya Uygula"));
            Check(m.SelectedMask.Start == 0 && Near(m.SelectedMask.End, m.Project.Duration, 0.001), "tüm videoya");

            Layouts(w, whole);

            Console.WriteLine("Kırpma");
            w.Inspector.Tab = InspectorTab.Background;
            Wait(50);
            Press(Button(w.Inspector, "Görüntüyü Kırp"));
            Check(m.IsCropping, "kırpma açıldı");
            w.Preview.CropFrame.Area = new Area(0.1, 0.2, 0.9, 0.9);
            Key(w, System.Windows.Input.Key.Escape);
            Check(!m.IsCropping && m.Project.Crop == null, "vazgeçildi");
            Press(Button(w.Inspector, "Görüntüyü Kırp"));
            w.Preview.CropFrame.Area = new Area(0.1, 0.2, 0.9, 0.9);
            Key(w, System.Windows.Input.Key.Enter);
            Check(!m.IsCropping && m.Project.Crop != null && Near(m.Project.Crop.Width, 0.8, 0.01), "uygulandı");

            Console.WriteLine("Ad ve dosya");
            TextBox name = All<TextBox>(w).First(t => t.Text == m.Project.Name);
            name.Text = "  Düzenlenmiş kayıt  ";
            w.SaveNow();
            Check(m.Project.Name == "Düzenlenmiş kayıt" && w.Title == m.Project.Name, "ad değişti");
            Check(ProjectStore.Shared.Projects.Find(p => p.Id == id).Name == m.Project.Name, "kütüphane de biliyor");
            Project saved = new ProjectStore(ProjectStore.Shared.Root).Projects.Find(p => p.Id == id);
            Check(saved != null && Json.Same(saved, m.Project), "diskteki aynı");
            m.Update("deneme", p => p.Style.Padding = 0.12);
            Wait(900);
            saved = new ProjectStore(ProjectStore.Shared.Root).Projects.Find(p => p.Id == id);
            Check(saved != null && Near(saved.Style.Padding, 0.12), "kendiliğinden kaydedildi");

            Console.WriteLine("Dışa aktarma");
            string file = Path.Combine(folder, "deneme.mp4");
            ExportPanel.Robot = () => file;
            Key(w, System.Windows.Input.Key.E, ModifierKeys.Control);
            Check(w.Export != null, "sayfa açıldı");
            Wait(300);
            Press(Button(w.Export, "720p"));
            Press(Button(w.Export, "30 fps"));
            Press(Button(w.Export, "Dışa Aktar…"));
            Check(w.Export.IsRunning, "başladı");
            Wait(350);
            if (w.Export.IsRunning) Shoot(w, "export-running");
            Check(WaitFor(() => !w.Export.IsRunning, 60000), "bitti");
            Check(w.Export.Problem == null && w.Export.Result == file, "sonuç " + w.Export.Problem);
            ExportSettings next = RecordingRebuilder.MakeProject(Guid.NewGuid(), m.Project.CreatedAt, 9, m.Project.Screen, null, new RecordingEvents()).Export;
            Check(next.Quality == ExportQuality.Hd720 && next.Fps == 30, "yeni kayıt da bu ayarlarla başlıyor");
            Wait(200);
            Shoot(w, "export-finished");
            if (File.Exists(file))
            {
                int width, height;
                Scene.CanvasSize(m.Project, 1280, out width, out height);
                double duration = m.Duration;
                Task.Run(delegate
                {
                    using (Gpu gpu = new Gpu())
                    using (VideoReader video = new VideoReader(gpu, file))
                    using (AudioReader sound = AudioReader.Open(file))
                    {
                        Check(video.Width == width && video.Height == height, "boyut " + video.Width + "×" + video.Height);
                        Check(Near(video.Duration, duration, 0.05), "süre " + video.Duration.ToString("0.00"));
                        Check(video.At(duration / 2) != null, "ortası okunuyor");
                        Check(sound != null, "ses var");
                    }
                }).Wait();
            }
            else Check(false, "dosya yok");
            Check(Leftovers(file).Count == 0, "geçici dosya kalmadı");
            Press(Button(w.Export, "Kapat"));
            Check(w.Export == null, "sayfa kapandı");

            ExportOverOpenFile(m, file);

            Console.WriteLine("Dışa aktarmayı durdurma");
            File.Delete(file);
            m.Update("deneme", delegate(Project p)
            {
                p.Export.Quality = ExportQuality.Uhd2160;
                p.Export.Fps = 60;
            });
            w.OpenExport();
            Wait(150);
            Press(Button(w.Export, "Dışa Aktar…"));
            Wait(150);
            Press(Button(w.Export, "İptal"));
            Check(WaitFor(() => !w.Export.IsRunning, 10000) && w.Export.Result == null && w.Export.Problem == null, "iptal edildi");
            Check(!File.Exists(file) && Leftovers(file).Count == 0, "dosya kalmadı " + string.Join(", ", Leftovers(file)));
            Wait(100);
            Shoot(w, "export-cancelled");
            questions.Clear();
            Press(Button(w.Export, "Dışa Aktar…"));
            Wait(100);
            answerWith(1);
            w.Close();
            Check(questions.Count == 1 && questions[0] == Text.Get("Dışa aktarma sürüyor"), "kapatırken soruldu: " + string.Join(", ", questions));
            Check(Open<EditorWindow>() == w, "vazgeçince açık kaldı");
            answerWith(0);
            if (w.Export != null && w.Export.IsRunning) w.Close();
            else Check(false, "dışa aktarma soru sırasında bitti");
            Wait(100);
            Check(Open<EditorWindow>() == null, "durdurup kapattı");
            Check(!File.Exists(file) && Leftovers(file).Count == 0, "dosya kalmadı");

            Console.WriteLine("Dışa aktarırken bilgisayarı kapatma");
            questions.Clear();
            KadrajApp.OpenEditor(ProjectStore.Shared.Projects.Find(p => p.Id == id));
            w = Open<EditorWindow>();
            Check(WaitFor(() => !w.Player.IsLoading, 20000) && w.Player.LoadError == null, "yeniden açıldı");
            w.OpenExport();
            Wait(150);
            Press(Button(w.Export, "Dışa Aktar…"));
            Check(WaitFor(() => Leftovers(file).Count > 0, 20000) && w.Export.IsRunning, "dosya yazılıyor");
            System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
            EndSession();
            long waited = clock.ElapsedMilliseconds;
            // A slow computer may need longer than Windows would wait. If nothing had stopped it, all of the film would be there in the end.
            Check(!w.Export.IsRunning && WaitFor(() => Leftovers(file).Count == 0, 10000) && !File.Exists(file), "yarım dosya kalmadı: " + waited + " ms");
            Check(waited < 4000, "Windows'u bekletmiyor");
            w.Close();
            Wait(100);
            Check(Open<EditorWindow>() == null && questions.Count == 0, "pencere sormadan kapanıyor " + string.Join(", ", questions));

            Console.WriteLine("Yeniden açma ve açıkken silme");
            questions.Clear();
            Project again = ProjectStore.Shared.Projects.Find(p => p.Id == id);
            KadrajApp.OpenEditor(again);
            KadrajApp.OpenEditor(again);
            Check(Application.Current.Windows.OfType<EditorWindow>().Count() == 1, "aynı kayıt tek pencerede");
            w = Open<EditorWindow>();
            Check(WaitFor(() => !w.Player.IsLoading, 20000) && w.Player.LoadError == null, "açıldı");
            Check(w.Model.Project.Clips.Count == 2 && w.Model.Project.Masks.Count == 1 && w.Model.Project.Layouts.Count == 1 && w.Model.Project.Crop != null && !w.Model.CanUndo, "düzenlemeler yerinde");
            w.OpenExport();
            Wait(150);
            Press(Button(w.Export, "Dışa Aktar…"));
            Wait(100);
            string where = ProjectStore.Shared.FolderOf(again);
            ProjectStore.Shared.Delete(again);
            Wait(100);
            Check(Open<EditorWindow>() == null && questions.Count == 0, "silinince pencere sormadan kapandı " + string.Join(", ", questions));
            Check(!Directory.Exists(where), "klasör gitti");
            Check(!File.Exists(file) && Leftovers(file).Count == 0, "dosya kalmadı");
            ExportPanel.Robot = null;
        }

        /// <summary>What Kadraj does when Windows is shut down. Nothing is shut down here.</summary>
        static void EndSession()
        {
            object e = Activator.CreateInstance(typeof(SessionEndingCancelEventArgs), BindingFlags.NonPublic | BindingFlags.Instance, null, new object[] { ReasonSessionEnding.Shutdown }, null);
            typeof(Application).GetMethod("OnSessionEnding", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(Application.Current, new[] { e });
        }

        /// <summary>Somebody exports again while a player still shows the last video.</summary>
        static void ExportOverOpenFile(EditorModel m, string file)
        {
            Func<FileStream> open = () => File.Open(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            string told = null, written = null;
            long before = new FileInfo(file).Length;
            Task.Run(delegate
            {
                using (open())
                {
                    try
                    {
                        Exporter.Run(m.Project, m.Events, m.Folder, file, delegate { }, CancellationToken.None);
                    }
                    catch (UserException e)
                    {
                        told = e.Message;
                    }
                }
                FileStream player = null;
                written = Exporter.Run(m.Project, m.Events, m.Folder, file, delegate { player = player ?? open(); }, CancellationToken.None);
                player.Dispose();
            }).Wait();
            Check(told != null && new FileInfo(file).Length == before, "açık dosya baştan söylendi: " + told);
            Check(Path.GetFileName(written) == "deneme (2).mp4" && new FileInfo(written).Length > 10000 && Leftovers(file).Count == 0, "sonradan açılınca yanına kaydedildi: " + Path.GetFileName(written));
            File.Delete(written);
        }

        /// <summary>"--ui-edit": edits the first recording with a camera in the library of the folder, which is deleted in the end.</summary>
        public static int EditFlow(string output)
        {
            Start(output);
            List<string> questions = new List<string>();
            int answer = 0;
            Dialog.Robot = delegate(string title, string[] buttons)
            {
                questions.Add(title);
                return Math.Min(answer, buttons.Length - 1);
            };
            Edit(OpenFirst(p => p.HasCameraVideo), i => answer = i, questions);
            return Finish();
        }
    }
}
