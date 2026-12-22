using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kadraj.Characters;
using Kadraj.Design;
using Kadraj.Editor;
using Kadraj.Library;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.App
{
    static partial class UiTest
    {
        /// <summary>The recording of "--make-sample" in the library of this test. Nothing is heard when it is played.</summary>
        static Project AddSample(string name, bool hasCamera)
        {
            ProjectStore store = ProjectStore.Shared;
            string made = Path.Combine(folder, name);
            if (Task.Run(() => SampleTools.Make(made)).Result != 0) throw new InvalidOperationException("Örnek kayıt yapılamadı");
            Project p = Project.FromText(File.ReadAllText(Path.Combine(made, Project.FileName)));
            p.Name = name;
            p.Audio.SystemMuted = p.Audio.MicMuted = true;
            // The voice stays, only the picture is missing: as in a recording with a microphone alone.
            if (!hasCamera) p.Camera.HasVideo = p.CameraStyle.Visible = false;
            File.WriteAllText(Path.Combine(made, Project.FileName), p.ToText());
            Directory.CreateDirectory(store.Root);
            Directory.Move(made, store.FolderOf(p));
            store.Reload();
            return store.Projects.Find(x => x.Id == p.Id);
        }

        static byte[] PixelsOf(BitmapSource picture)
        {
            byte[] pixels = new byte[picture.PixelWidth * picture.PixelHeight * 4];
            picture.CopyPixels(pixels, picture.PixelWidth * 4, 0);
            return pixels;
        }

        /// <summary>How different two pictures are inside of an area and outside of it, on average (0 ... 255).</summary>
        static void Compare(byte[] a, byte[] b, int width, Area area, out double inside, out double outside)
        {
            double sumIn = 0, sumOut = 0;
            long countIn = 0, countOut = 0;
            for (int i = 0; i < a.Length; i += 4)
            {
                int d = Math.Abs(a[i] - b[i]) + Math.Abs(a[i + 1] - b[i + 1]) + Math.Abs(a[i + 2] - b[i + 2]);
                int x = i / 4 % width, y = i / 4 / width;
                if (x >= area.Left && x < area.Right && y >= area.Top && y < area.Bottom)
                {
                    sumIn += d;
                    countIn++;
                }
                else
                {
                    sumOut += d;
                    countOut++;
                }
            }
            inside = sumIn / 3 / Math.Max(1, countIn);
            outside = sumOut / 3 / Math.Max(1, countOut);
        }

        /// <summary>The camera's place in the picture of the preview, with so much room around it.</summary>
        static Area PlaceIn(EditorWindow w, double time, double room)
        {
            WriteableBitmap picture = w.Player.Picture;
            Area card = new Scene(w.Model.Project, w.Model.Events, picture.PixelWidth, picture.PixelHeight, null).PoseAt(time).Camera;
            room *= card.Height;
            return new Area(card.Left - room, card.Top - room, card.Right + room, card.Bottom + room);
        }

        /// <summary>The violet of its hood is nowhere on its card: so it is not only the card that is seen.</summary>
        static bool ShowsCat(EditorWindow w, double time)
        {
            if (w.Player.Picture == null) return false;
            Area card = PlaceIn(w, time, -0.2);
            byte[] pixels = PixelsOf(w.Player.Picture);
            int width = w.Player.Picture.PixelWidth, all = 0, violet = 0;
            for (int y = (int)card.Top; y < card.Bottom; y++)
                for (int x = (int)card.Left; x < card.Right; x++)
                {
                    int i = (y * width + x) * 4;
                    all++;
                    if (pixels[i] > pixels[i + 1] + 50 && pixels[i] > pixels[i + 2] + 30) violet++;
                }
            return violet > all * 0.08;
        }

        /// <summary>
        /// "--ui-character": a character instead of the camera, chosen in the editor. Nothing is seen or heard.
        /// </summary>
        public static int CharacterFlow(string output)
        {
            Start(output);
            Dialog.Robot = (title, buttons) => 0;
            FirstTime();
            Project own = AddSample("Kameralı", true), voice = AddSample("Kamerasız", false);
            ChooseCharacter(own);
            ChooseWithoutCamera(voice);
            ChooseOwn(own, voice);
            LiveViews();
            return Finish();
        }

        static Window WindowOf(UIElement content)
        {
            return new Window
            {
                Content = content, SizeToContent = SizeToContent.WidthAndHeight, WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = KadrajWindow.Beyond, Top = 0
            };
        }

        /// <summary>All of them for the first time. Whoever is there already goes on moving while the others are being made.</summary>
        static void FirstTime()
        {
            Console.WriteLine("İlk kez");
            Stack row = Ui.Row(0);
            CharacterView first = new CharacterView { Width = 116, Height = 116, Margin = new Thickness(12, 40, 12, 20), Character = new CharacterStyle() };
            row.Children.Add(first);
            Border ground = new Border { Background = Theme.Brush(0xFF1B1620), Child = row };
            Window w = WindowOf(ground);
            long begin = Capture.RecordingClock.Now;
            Func<long> passed = () => (Capture.RecordingClock.Now - begin) / 10000;
            w.Show();
            Check(WaitFor(() => first.HasPicture && first.Drawn > 3, 15000), "biri: " + passed() + " ms");

            CharacterView[] others = Cast.All.Skip(1).Select(k => new CharacterView { Width = 116, Height = 72, Radius = 8, Margin = new Thickness(6, 40, 6, 20), IsStill = true, Character = new CharacterStyle { Kind = k } }).ToArray();
            foreach (CharacterView v in others) row.Children.Add(v);
            int drawn = first.Drawn;
            begin = Capture.RecordingClock.Now;
            Check(WaitFor(() => others.All(v => v.Drawn > 0), 30000), "öbür " + others.Length + ": " + passed() + " ms");
            // One picture of it may have been wanted before them. If it had to wait for them, that would be all.
            Check(first.Drawn - drawn > 2 || passed() < 300, "o sırada ilki " + (first.Drawn - drawn) + " kez çizildi");
            Shoot(ground, "character-all", 2);
            w.Close();
        }

        /// <summary>The preview shows what is wanted by now, and has stopped changing.</summary>
        static byte[] Settled(EditorWindow w)
        {
            // Until its pictures have been read nobody is there.
            Project p = w.Model.Project;
            if (p.Character != null) WaitFor(() => Cast.Of(p.Character, w.Model.Folder).IsReady, 20000);
            // A machine with much to do needs long for a picture, and the old one is seen until then. Every wish has its answer:
            // the first one may still belong to what was wanted before, the second one does not.
            int answers = 0;
            Action<int, double> count = delegate { answers++; };
            w.Player.Shown += count;
            foreach (int wanted in new[] { 1, 2 })
            {
                w.Player.Retry();
                WaitFor(() => answers >= wanted, 10000);
            }
            w.Player.Shown -= count;
            byte[] last = null;
            WaitFor(delegate
            {
                if (w.Player.IsLoading || w.Player.Picture == null) return false;
                byte[] now = PixelsOf(w.Player.Picture);
                bool isSame = last != null && last.SequenceEqual(now);
                last = now;
                if (!isSame) Wait(150);
                return isSame;
            }, 20000);
            return last;
        }

        /// <summary>How many pictures the preview shows in a while from here on.</summary>
        static int Played(EditorWindow w, double from)
        {
            int pictures = 0;
            Action<int, double> count = delegate { pictures++; };
            w.Model.Seek(from);
            Settled(w);
            w.Player.Shown += count;
            w.Model.Play();
            Wait(2000);
            w.Model.Pause();
            w.Player.Shown -= count;
            return pictures;
        }

        static void ChooseCharacter(Project p)
        {
            Console.WriteLine("Kameranın yerine");
            KadrajApp.OpenEditor(p);
            EditorWindow w = Open<EditorWindow>();
            EditorModel m = w.Model;
            Check(WaitFor(() => !w.Player.IsLoading, 20000) && w.Player.LoadError == null, "düzenleyici açıldı " + w.Player.LoadError);
            m.Seek(2.05);
            w.Inspector.Tab = InspectorTab.Camera;
            Wait(300);
            byte[] camera = Settled(w);
            ShootPage(w, "character-nobody");
            FrameworkElement page = w.Inspector.Page;
            Check(((Tile)Button(page, "Kendi Kameran")).IsChosen && !((Tile)Button(page, "Kedi")).IsChosen, "önce kendi kamerası seçili");
            Check(Has(page, "Yüz Üstte, Ekran Altta") && !Has(page, "Karakter Üstte, Ekran Altta") && !Has(page, "Renkli zemin"), "karakter yokken yalnızca yüzden söz ediliyor");
            Area place = PlaceIn(w, 2.05, 0.4);
            int usual = Played(w, 0.5);
            m.Seek(2.05);
            Settled(w);

            long begin = Capture.RecordingClock.Now;
            Press(Button(page, "Kedi"));
            CharacterStyle cat = m.Project.Character;
            Check(cat != null && cat.Kind == CharacterKind.Cat && cat.Look == 0 && m.Project.CameraStyle.Visible, "kedi seçildi");
            Check(((Tile)Button(page, "Kedi")).IsChosen && !((Tile)Button(page, "Kendi Kameran")).IsChosen, "seçili görünen de o");
            Check(Has(page, "Karakter Üstte, Ekran Altta") && !Has(page, "Yüz Üstte, Ekran Altta") && Has(page, "Renkli zemin"), "dikey klip de karakterden söz ediyor");
            Check(WaitFor(() => m.Events.Motion != null, 20000), "ses dinlendi: " + (Capture.RecordingClock.Now - begin) / 10000 + " ms");
            Check(WaitFor(() => ShowsCat(w, 2.05), 20000), "önizlemede göründü: " + (Capture.RecordingClock.Now - begin) / 10000 + " ms");
            byte[] seen = Settled(w);
            double inside, outside;
            Compare(camera, seen, w.Player.Picture.PixelWidth, place, out inside, out outside);
            Check(inside > 20 && outside < 0.5, "önizlemede kameranın yerinde kedi var: içeride " + Math.Round(inside, 1) + ", dışarıda " + Math.Round(outside, 2));
            Shoot(w, "character-editor");
            WaitFor(() => All<CharacterView>(page).All(v => !v.IsVisible || v.HasPicture), 10000);
            ShootPage(w, "character");

            // Its voice: the mouth is open in a word and closed between two sentences.
            CharacterMotion motion = m.Events.Motion;
            double speaking = Enumerable.Range(0, 200).Max(i => motion.At(0.3 + i * 0.02).Pose.Open), silent = motion.At(5.2).Pose.Open;
            Check(speaking > 0.2 && silent < 0.05, "ağzı sesle oynuyor: konuşurken " + Math.Round(speaking, 2) + ", susunca " + Math.Round(silent, 2));

            Press(Button(page, "Sarman"));
            Check(m.Project.Character.Look == 1 && ((Tile)Button(page, "Sarman")).IsChosen, "rengi değişti");
            byte[] ginger = Settled(w);
            Compare(seen, ginger, w.Player.Picture.PixelWidth, place, out inside, out outside);
            Check(inside > 5 && outside < 0.5, "önizlemede de değişti: " + Math.Round(inside, 1) + ", dışarıda " + Math.Round(outside, 2));
            ShootPage(w, "character-ginger");

            // Without a card it stands in front of the recording, and so does the next one.
            Press(Button(page, "Renkli zemin"));
            Check(m.Project.IsCutOut && m.Project.Character.Look == 1, "kartı gitti, rengi aynı");
            byte[] free = Settled(w);
            Compare(ginger, free, w.Player.Picture.PixelWidth, place, out inside, out outside);
            Check(inside > 5 && outside < 0.5, "önizlemede kartsız: " + Math.Round(inside, 1) + ", dışarıda " + Math.Round(outside, 2));
            Check(!All<TextBlock>(page).Any(t => t.IsVisible && t.Text == Text.Get("Şekil")) && All<TextBlock>(page).Any(t => t.IsVisible && t.Text == Text.Get("Kenar mesafesi")), "biçimi sorulmuyor, yeri soruluyor");
            Shoot(w, "character-free");
            ShootPage(w, "character-free");
            Press(Button(page, "Tilki"));
            Check(m.Project.Character.Kind == CharacterKind.Fox && m.Project.IsCutOut, "sonraki de kartsız duruyor");
            m.Undo();
            Check(m.Project.Character.Kind == CharacterKind.Cat && m.Project.IsCutOut, "geri al kediyi geri getiriyor");
            m.Undo();
            Check(!m.Project.IsCutOut && ((ToggleButton)Button(page, "Renkli zemin")).IsChecked == true, "bir daha geri al kartını da");
            m.Undo();
            Check(m.Project.Character.Look == 0, "geri al rengi geri getiriyor");
            m.Undo();
            Check(m.Project.Character == null && m.Project.ShowsCameraFilm, "bir daha geri al kamerayı geri getiriyor");
            byte[] back = Settled(w);
            Compare(camera, back, w.Player.Picture.PixelWidth, place, out inside, out outside);
            Check(inside < 0.5 && outside < 0.5, "görüntü baştaki gibi: " + Math.Round(inside, 2) + ", " + Math.Round(outside, 2));
            m.Redo();
            m.Redo();
            Check(m.Project.Character != null && m.Project.Character.Look == 1, "yinele de çalışıyor");

            // Without a pause while it plays. A computer without a graphics card shows few pictures with a camera, too.
            int pictures = Played(w, 0.5);
            Check(pictures > Math.Min(24, usual * 0.5) && w.Player.Issue == null, "oynarken 2 saniyede " + pictures + " kare, kamerayla " + usual + " " + w.Player.Issue);

            // The camera over the whole picture for a while, and the way there and back
            m.Update("a", project => project.Layouts.Add(new LayoutPart { Start = 4, End = 7, Layout = LayoutKind.Camera }));
            foreach (double t in new[] { 4.15, 5.5, 6.85 })
            {
                m.Seek(t);
                Settled(w);
                Shoot(w.Preview, "character-whole-" + Math.Round(t * 100));
            }
            m.Undo();

            Press(Button(page, "Kendi Kameran"));
            Check(m.Project.Character == null && m.Project.CameraStyle.Visible, "kendi kamerasına dönüyor");
            w.SaveNow();
            w.Close();
            Wait(200);
        }

        static void ChooseWithoutCamera(Project p)
        {
            Console.WriteLine("Kamera yokken");
            KadrajApp.OpenEditor(p);
            EditorWindow w = Application.Current.Windows.OfType<EditorWindow>().First(e => e.Model.Project.Id == p.Id);
            EditorModel m = w.Model;
            Check(WaitFor(() => !w.Player.IsLoading, 20000) && w.Player.LoadError == null, "düzenleyici açıldı " + w.Player.LoadError);
            m.Seek(2.05);
            w.Inspector.Tab = InspectorTab.Camera;
            Wait(300);
            byte[] empty = Settled(w);
            FrameworkElement page = w.Inspector.Page;
            Func<bool> hasTool = () => Named(w.Timeline, Text.Get("Görünüm Ekle")) != null;
            Check(((Tile)Button(page, "Yok")).IsChosen && !m.Project.HasCameraVideo && !hasTool(), "kimse yok, görünüm de eklenemiyor");
            ShootPage(w, "character-alone");
            Press(Button(page, "Kedi"));
            Check(m.Project.HasCameraVideo && m.Project.CameraStyle.Visible && ((IPlacement)m.Project.CameraStyle).Kind == LayoutKind.Bubble && hasTool(), "kedi balonda, görünüm eklenebiliyor");
            Check(WaitFor(() => ShowsCat(w, 2.05), 20000), "önizlemede göründü");
            byte[] seen = Settled(w);
            Area place = PlaceIn(w, 2.05, 0.4);
            double inside, outside;
            Compare(empty, seen, w.Player.Picture.PixelWidth, place, out inside, out outside);
            Check(inside > 20 && outside < 0.5, "önizlemede yalnızca kedi yeni: " + Math.Round(inside, 1) + ", dışarıda " + Math.Round(outside, 2));
            Shoot(w, "character-without-camera");

            // It is still there the next time.
            w.SaveNow();
            Project kept = Project.FromText(File.ReadAllText(Path.Combine(ProjectStore.Shared.FolderOf(p), Project.FileName)));
            Check(kept.Character != null && kept.Character.Kind == CharacterKind.Cat, "kaydedildi");
            Press(Button(page, "Yok"));
            Check(m.Project.Character == null && !m.Project.CameraStyle.Visible && !m.Project.HasCameraVideo && !hasTool(), "vazgeçince eskisi gibi");
            Compare(empty, Settled(w), w.Player.Picture.PixelWidth, place, out inside, out outside);
            Check(inside < 0.5 && outside < 0.5, "görüntü de eskisi gibi: " + Math.Round(inside, 2) + ", " + Math.Round(outside, 2));
            w.SaveNow();
            w.Close();
            Wait(200);
        }

        /// <summary>A character in windows, at the sizes in which the recorder shows it.</summary>
        static void LiveViews()
        {
            Console.WriteLine("Pencerede");
            CharacterView small = new CharacterView { Width = 52, Height = 52, Margin = new Thickness(20, 24, 20, 20), Character = new CharacterStyle() };
            CharacterView large = new CharacterView { Width = 116, Height = 116, Margin = new Thickness(20, 40, 20, 20), Character = new CharacterStyle { Look = 1 } };
            CharacterView still = new CharacterView { Width = 116, Height = 72, Radius = 8, Margin = new Thickness(20, 40, 20, 20), IsStill = true, Character = new CharacterStyle { Look = 2 } };
            Border ground = new Border { Background = Theme.Brush(0xFF1B1620), Child = Ui.Row(0, small, large, still) };
            Window w = WindowOf(ground);
            w.Show();
            long begin = Capture.RecordingClock.Now;
            Check(WaitFor(() => small.HasPicture && large.HasPicture && still.HasPicture, 15000), "üçü de çizildi: " + (Capture.RecordingClock.Now - begin) / 10000 + " ms");
            Wait(300);
            Shoot(ground, "character-views", 2);

            byte[] before = PixelsOf(still.Picture);
            Func<CharacterView, double, double> widest = delegate(CharacterView v, double loud)
            {
                double open = 0;
                for (int i = 0; i < 30; i++)
                {
                    v.Hear(loud * (0.6 + 0.4 * Math.Sin(i * 1.7)));
                    Wait(40);
                    open = Math.Max(open, v.Pose.Open);
                }
                return open;
            };
            double quiet = widest(large, 0.002);
            double loudest = widest(large, 0.5);
            Shoot(ground, "character-views-speaking", 2);
            Check(quiet < 0.05 && loudest > 0.3, "ağzı sesin yüksekliğiyle oynuyor: sessizken " + Math.Round(quiet, 2) + ", konuşurken " + Math.Round(loudest, 2));
            Wait(700);
            Check(large.Pose.Open < 0.05, "ses kesilince kapanıyor: " + Math.Round(large.Pose.Open, 2));
            Check(before.SequenceEqual(PixelsOf(still.Picture)), "duran kıpırdamıyor");

            int drawn = large.Drawn;
            Wait(1000);
            Check(large.Drawn - drawn > 10, "saniyede " + (large.Drawn - drawn) + " resim");
            large.Visibility = Visibility.Hidden;
            Wait(200);
            drawn = large.Drawn;
            Wait(400);
            Check(large.Drawn == drawn, "görünmeyince çizilmiyor");
            large.Visibility = Visibility.Visible;
            large.Character = new CharacterStyle { Look = 2 };
            Check(WaitFor(() => large.Drawn > drawn + 3, 5000), "geri gelince devam ediyor");
            large.Character = null;
            Wait(100);
            Check(large.Picture == null, "kimse seçilmeyince boş");
            w.Close();
        }
    }
}
