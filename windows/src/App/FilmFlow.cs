using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Kadraj.Design;
using Kadraj.Editor;
using Kadraj.Library;
using Kadraj.Media;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.App
{
    static partial class UiTest
    {
        /// <summary>
        /// "--ui-films": films that Kadraj has not made come into the library, dropped on its window. The first one has to have
        /// sound and nothing special about it; the others may also be files that nobody can open.
        /// </summary>
        public static int FilmFlow(string output, string[] films)
        {
            Start(output);
            films = films.Select(f => Path.GetFullPath(f)).ToArray();
            List<string> questions = new List<string>();
            Dialog.Robot = delegate(string title, string[] buttons)
            {
                questions.Add(title);
                return 0;
            };
            ProjectStore store = ProjectStore.Shared;
            FilmQueue queue = FilmQueue.Shared;
            int before = store.Projects.Count;
            KadrajApp.OpenLibrary();
            LibraryWindow library = Open<LibraryWindow>();
            Wait(600);
            Shoot(library, "film-library");
            Shoot(Laid(library.BuildMenu(library)), "film-menu");

            Console.WriteLine("Sürükleyip bırakmak");
            TextBlock target = All<TextBlock>(library).First(t => t.Text == Text.Get("Videoyu buraya bırak"));
            Check(!target.IsVisible && library.AllowDrop, "bırakma yeri gizli");
            DataObject text = new DataObject(DataFormats.UnicodeText, "metin"), folderOnly = Dragged(folder);
            Check(Drag(library, DragDrop.PreviewDragEnterEvent, text) == DragDropEffects.None && !target.IsVisible, "metin sürüklenince bir şey olmuyor");
            Check(Drag(library, DragDrop.PreviewDragEnterEvent, folderOnly) == DragDropEffects.None && !target.IsVisible, "klasör kabul edilmiyor");
            Check(Drag(library, DragDrop.PreviewDragEnterEvent, Dragged(films[0])) == DragDropEffects.Copy && target.IsVisible, "video sürüklenince yer görünüyor");
            Wait(100);
            Shoot(library, "film-drop");
            Drag(library, DragDrop.PreviewDragLeaveEvent, Dragged(films[0]));
            Check(!target.IsVisible, "çekilince gizleniyor");

            byte[] original = File.ReadAllBytes(films[0]);
            DateTime written = File.GetLastWriteTimeUtc(films[0]);
            Drag(library, DragDrop.PreviewDropEvent, Dragged(films[0]));
            Check(queue.Current == Path.GetFileName(films[0]) && Says(library, Text.Format("“%@” ekleniyor", queue.Current)), "alınırken söyleniyor");
            Check(WaitFor(delegate { return queue.Current == null; }, 60000) && queue.News == null, "bitti " + queue.News);
            if (store.Projects.Count != before + 1) return Finish();
            Project p = store.Projects[0];
            string own = Path.Combine(store.FolderOf(p), p.Screen.File);
            Check(p.Screen.IsFilm && p.Name == Path.GetFileNameWithoutExtension(films[0]) && p.HasMicAudio && !p.HasCameraVideo && !p.Screen.HasSystemAudio && p.Zooms.Count == 0 && p.Style.Padding == 0,
                "kütüphanede: " + p.Name + ", " + p.Screen.PixelWidth + "x" + p.Screen.PixelHeight + ", " + p.Duration.ToString("0.00") + " sn");
            Check(File.Exists(own) && File.GetLastWriteTimeUtc(films[0]) == written && original.SequenceEqual(File.ReadAllBytes(films[0])), "açılan dosya olduğu gibi duruyor");

            Console.WriteLine("Düzenleyici");
            EditorWindow editor = Open<EditorWindow>();
            Check(editor != null && editor.Model.Project.Id == p.Id, "tek video düzenleyicide açıldı");
            if (editor == null) return Finish();
            Wait(1800);
            Check(Has(editor, "Kamera") && !Has(editor, "İmleç") && Has(editor, "Arka Plan") && Has(editor, "Zoom") && Has(editor, "Yazı"), "Kamera sekmesi var, İmleç sekmesi yok");
            Shoot(editor, "film-editor");
            EditorModel m = editor.Model;
            m.AddZoom(1);
            Check(m.Project.Zooms.Count == 1 && m.Project.Zooms[0].Focus.Manual && Near(m.Project.Zooms[0].Focus.Y, 0.5, 0.001), "yeni zoom ortaya bakıyor");
            m.Undo();
            editor.Inspector.Tab = InspectorTab.Sound;
            Wait(150);
            Check(Says(editor.Inspector, Text.Get("Videonun Sesi")) && !Says(editor.Inspector, Text.Get("Mikrofon")) && !Says(editor.Inspector, Text.Get("Sistem Sesi")), "tek ses: videonun sesi");
            Shoot(editor, "film-sound");
            editor.Inspector.Tab = InspectorTab.Clip;
            Wait(150);
            Check(Says(editor.Inspector, Text.Get("Sessiz Bölümler")) && WaitFor(delegate { return m.Idle.Parts != null; }, 20000), "sessiz bölümler sesten aranıyor: " + (m.Idle.Parts == null ? "-" : m.Idle.Parts.Count.ToString()));
            ShootPage(editor, "film-clip");
            editor.Inspector.Tab = InspectorTab.Text;
            Wait(150);
            Shoot(editor, "film-text");
            MarkFace(editor);
            editor.Close();
            Wait(400);
            FindFace(library);

            Console.WriteLine("Birkaç dosya birden");
            string wrong = Path.Combine(folder, "mektup.mp4"), missing = Path.Combine(folder, "yok.mp4");
            File.WriteAllText(wrong, "Bu bir video değil.");
            before = store.Projects.Count;
            List<string> several = new List<string>(films) { wrong, missing };
            queue.Add(several);
            Check(queue.Count == several.Count && queue.Number == 1, several.Count + " dosya sırada");
            WaitFor(delegate { return queue.Number == 2; }, 60000);
            Shoot(library, "film-several");
            Check(WaitFor(delegate { return queue.Current == null; }, 240000), "hepsi bitti");
            int added = store.Projects.Count - before;
            Check(added >= 1 && added <= films.Length && queue.News != null && queue.News.Contains("mektup.mp4"), added + " video eklendi; açılamayanlar söyleniyor:\n" + queue.NewsTitle + "\n" + queue.News);
            Check(Open<EditorWindow>() == null, "birden çok dosyada düzenleyici açılmadı");
            Wait(500);
            Shoot(library, "film-news");
            Press(Button(library, "Tamam"));
            Check(queue.News == null && !Has(library, "Tamam"), "bildirim kapandı");

            Console.WriteLine("Vazgeçmek");
            // Behind the film comes a lot of nothing, which every reader skips.
            string large = Path.Combine(folder, "büyük.mp4");
            using (FileStream f = new FileStream(large, FileMode.Create))
            {
                const int nothing = 900 << 20;
                f.Write(original, 0, original.Length);
                f.Write(new byte[] { nothing >> 24, nothing >> 16 & 255, nothing >> 8 & 255, nothing & 255, 0x66, 0x72, 0x65, 0x65 }, 0, 8);
                f.SetLength(original.Length + (long)nothing);
            }
            before = store.Projects.Count;
            // Some disks are through with it before anybody could press a button.
            Files.CopyDelay = 20;
            queue.Add(new[] { large });
            bool begun = WaitFor(delegate { return queue.Copied.HasValue || queue.Current == null; }, 60000);
            Check(begun && queue.Current != null, "kopyalanıyor");
            if (queue.Current != null) Press(Button(library, "Vazgeç"));
            Check(queue.Current == null && queue.News == null && !Has(library, "Vazgeç"), "vazgeçildi");
            Job.WaitForAll(20000);
            Files.CopyDelay = 0;
            Wait(200);
            Check(store.Projects.Count == before && Directory.GetDirectories(store.Root, "*" + ProjectStore.Unfinished).Length == 0 && store.Folders().Count == before, "geride bir şey kalmadı");
            File.Delete(large);

            Console.WriteLine("Silmek");
            p = store.Projects.Find(x => x.Name == Path.GetFileNameWithoutExtension(films[0]));
            Dialog.Robot = null;
            ShootDialog("film-delete", delegate { library.Delete(p); });
            Check(store.Projects.Contains(p), "pencere kapatılınca silinmiyor");
            Dialog.Robot = (title, buttons) => 0;
            library.Delete(p);
            Check(!store.Projects.Contains(p) && original.SequenceEqual(File.ReadAllBytes(films[0])), "kütüphanedeki silindi, açılan dosya duruyor");
            library.Close();
            Wait(300);
            return Finish();
        }

        /// <summary>A film that has its camera inside of the picture, as streams do: shown once where that is, it is a camera like any other.</summary>
        static void MarkFace(EditorWindow editor)
        {
            Console.WriteLine("Yüz üstte, oyun altta");
            EditorModel m = editor.Model;
            editor.Inspector.Tab = InspectorTab.Camera;
            Wait(150);
            Check(Has(editor.Inspector, "Yüz Üstte, Oyun Altta") && !Has(editor.Inspector, "Kaldır") && !Has(editor.Inspector, "Oyunun Görünen Yerini Seç"), "yüzün yeri bilinmiyor, tek düğme var");
            Shoot(editor, "face-page");
            Project before = m.Project;
            Press(Button(editor.Inspector, "Yüz Üstte, Oyun Altta"));
            string hint = Text.Get("Çerçeveyi, kameranın göründüğü yere getir");
            Check(m.IsChoosingFace && Says(editor.Preview, Text.Get("Kameran aranıyor…")) && !Has(editor, "Boşluksuz"), "önce kendisi arıyor");
            Area usual = editor.Preview.CropFrame.Area;
            Check(WaitFor(delegate { return !m.IsLookingForFace; }, 30000) && m.IsChoosingFace && Says(editor.Preview, hint) && Json.Same(usual, editor.Preview.CropFrame.Area), "bulamayınca yerini soruyor");
            Shoot(editor, "face-frame");
            Press(Button(editor, "Vazgeç"));
            Check(!m.IsCropping && Json.Same(before, m.Project), "vazgeçince bir şey değişmiyor");
            // The menu of the shapes is there while the recording is being cropped, too.
            m.IsCropping = true;
            editor.Preview.CropFrame.Area = new Area(0.3, 0.1, 0.9, 0.8);
            m.StackFace();
            Check(m.IsChoosingFace && Json.Same(usual, editor.Preview.CropFrame.Area), "kırpma çerçevesi açıkken istenince yüzünkiyle başlıyor");
            Press(Button(editor, "Vazgeç"));

            Press(Button(editor.Inspector, "Yüz Üstte, Oyun Altta"));
            Area face = new Area(0.02, 0.66, 0.27, 0.98);
            editor.Preview.CropFrame.Area = face;
            Check(Says(editor.Preview, hint), "çerçeve elle taşınınca aradığını söylemiyor");
            Press(Button(editor, "Tamam"));
            Check(!m.IsLookingForFace, "yer belli olunca aramıyor");
            Wait(700);
            Check(m.Project.IsFaceInFilm && Arrangement.IsStacked(m.Project) && !m.IsCropping && !Has(editor.Inspector, "Yüz Üstte, Oyun Altta"), "yer gösterilince gerisi kendiliğinden");
            Check(Has(editor.Inspector, "Kaldır") && Has(editor.Inspector, "Yerini Değiştir") && !Has(editor.Inspector, "Aynala"), "yeri değiştirilebiliyor; filmin içindeki yüz aynalanmıyor");
            ShootPage(editor, "face-stacked");
            Project stacked = m.Project;

            Console.WriteLine("Oyunun görünen yeri");
            Press(Button(editor.Inspector, "Oyunun Görünen Yerini Seç"));
            Wait(400);
            CropOverlay frame = editor.Preview.CropFrame;
            Check(m.IsCropping && !m.IsChoosingFace && Button(editor, "Boşluksuz") is System.Windows.Controls.Primitives.ToggleButton && frame.Ratio.HasValue && !Says(editor.Preview, hint), "çerçeve oyunun yerinin biçiminde");
            Shoot(editor, "face-game");
            double wide = editor.Width;
            editor.Width = editor.MinWidth;
            Wait(300);
            FrameworkElement bar = editor.Preview.CropBar, clock = editor.Preview.Clock;
            Check(bar.TranslatePoint(new Point(), editor).X > clock.TranslatePoint(new Point(clock.ActualWidth, 0), editor).X && bar.TranslatePoint(new Point(bar.ActualWidth, 0), editor).X < editor.Inspector.TranslatePoint(new Point(), editor).X,
                "dar pencerede düğmeler süreyi örtmüyor");
            Shoot(editor, "face-game-narrow");
            editor.Width = wide;
            Wait(300);
            double ratio = frame.Ratio.Value;
            frame.Area = new Grip { X = -1, Y = -1 }.DragInShape(frame.Area, 0.1, 0.1, EditorModel.SmallestCrop, ratio);
            frame.Area = new Grip { IsBody = true }.DragInShape(frame.Area, 0.2, 0, EditorModel.SmallestCrop, ratio);
            Press(Button(editor, "Tamam"));
            Wait(500);
            Check(Arrangement.IsStacked(m.Project) && m.Project.Crop.Width < stacked.Crop.Width - 0.05 && m.Project.Crop.X > stacked.Crop.X + 0.1, "küçültülüp yana alındı, boşluk yok");
            Shoot(editor, "face-game-moved");
            Keep(editor);
            Press(Button(editor.Inspector, "Oyunun Görünen Yerini Seç"));
            Wait(100);
            Press(Button(editor, "Boşluksuz"));
            Check(!frame.Ratio.HasValue, "istenince çerçeve serbest");
            Press(Button(editor, "Sıfırla"));
            Check(Json.Same(frame.Area, Area.Unit), "serbestken sıfırlanınca bütün görüntü");
            Press(Button(editor, "Boşluksuz"));
            Press(Button(editor, "Sıfırla"));
            Check(frame.Ratio.HasValue && Near(frame.Area.Height, 1) && frame.Area.Width < 0.9, "boşluksuzken yerini dolduran en büyük bölüm");
            Press(Button(editor, "Vazgeç"));

            Console.WriteLine("Yüzün yerini değiştirmek");
            Press(Button(editor.Inspector, "Yerini Değiştir"));
            Wait(300);
            Check(m.IsChoosingFace && Near(frame.Area.Left, face.Left) && Near(frame.Area.Bottom, face.Bottom), "çerçeve bildiği yerde");
            frame.Area = new Area(0.7, 0.02, 0.98, 0.3);
            Press(Button(editor, "Tamam"));
            Wait(500);
            Check(Near(m.Project.Face.X, 0.7) && Arrangement.IsStacked(m.Project), "taşındı, düzen aynı kaldı");
            Shoot(editor, "face-moved");
            Press(Button(editor.Inspector, "Kaldır"));
            Wait(300);
            Check(!m.Project.HasCameraVideo && !m.Project.CameraStyle.Visible && Arrangement.IsFilled(m.Project) && Has(editor.Inspector, "Yüz Üstte, Oyun Altta"), "kaldırılınca oyun tuvali tek başına dolduruyor");
            Shoot(editor, "face-removed");
            for (int i = 0; i < 4; i++) m.Undo();
            Wait(200);
            Check(Json.Same(before, m.Project), "hepsi geri alınıyor");
        }

        /// <summary>Somebody has chosen what is shown of the game. It stays chosen, whatever happens to its place in the video.</summary>
        static void Keep(EditorWindow editor)
        {
            EditorModel m = editor.Model;
            Project chosen = m.Project;
            Area own = Scene.CropOf(chosen);
            Action undo = delegate
            {
                while (!Json.Same(chosen, m.Project) && m.CanUndo) m.Undo();
            };
            foreach (double share in new[] { 0.6, 0.45, 0.65, chosen.CameraStyle.Share }) m.Update("Pay", p => p.CameraStyle.Share = share, false);
            Check(Near(own, Scene.CropOf(m.Project)), "kameranın payı gidip gelince seçilen yer kaymıyor");
            m.SetAspect(AspectRatio.Landscape16x9);
            m.SetAspect(AspectRatio.Square);
            m.SetAspect(AspectRatio.Portrait9x16);
            Check(Near(own, Scene.CropOf(m.Project)) && Arrangement.IsStacked(m.Project), "video çevrilip geri gelince de");
            undo();

            CropOverlay frame = editor.Preview.CropFrame;
            Press(Button(editor.Inspector, "Oyunun Görünen Yerini Seç"));
            Wait(100);
            m.SetAspect(AspectRatio.Square);
            Wait(100);
            ScreenSource film = m.Project.Screen;
            double shape = frame.Area.Width * film.PixelWidth / (frame.Area.Height * film.PixelHeight);
            Check(m.IsCropping && frame.Ratio.HasValue && Near(shape, Arrangement.PlaceAspect(m.Project).Value) && Near(frame.Ratio.Value, frame.Area.Width / frame.Area.Height), "açık çerçeve videonun yeni biçimine uyuyor");
            Press(Button(editor, "Tamam"));
            Check(Arrangement.IsFilled(m.Project), "onaylanınca yine boşluk yok");
            m.IsCropping = true;
            m.SetAspect(AspectRatio.Auto);
            Wait(100);
            Check(m.IsCropping && !frame.Ratio.HasValue && !Has(editor, "Boşluksuz"), "dolduracak yer kalmayınca çerçeve serbest");
            m.StackFace();
            Check(!m.IsCropping && Arrangement.IsStacked(m.Project), "çerçeve açıkken dizilince kapanıyor");
            undo();
            Check(Json.Same(chosen, m.Project), "hepsi geri alındı");
            Wait(300);
        }

        static bool Near(Area a, Area b)
        {
            return Near(a.Left, b.Left) && Near(a.Top, b.Top) && Near(a.Right, b.Right) && Near(a.Bottom, b.Bottom);
        }

        /// <summary>A stream, in which somebody is seen who plays: the frame goes there by itself.</summary>
        static void FindFace(LibraryWindow library)
        {
            bool knowsFaces = FaceFinder.IsAvailable;
            Console.WriteLine("Kamerayı kendisi bulmak" + (knowsFaces ? "" : " (bu Windows yüz tanımıyor)"));
            StreamPictures stream = new StreamPictures { Width = 1280, Height = 720, Seed = 2, Camera = new System.Drawing.Rectangle(24, 508, 320, 180) };
            EditorWindow editor = OpenStream("yayın", stream);
            if (editor == null) return;
            EditorModel m = editor.Model;
            CropOverlay frame = editor.Preview.CropFrame;
            Press(Button(editor.Inspector, "Yüz Üstte, Oyun Altta"));
            Wait(60);
            Shoot(editor, "face-looking");
            Area place = stream.Place;
            Check(WaitFor(delegate { return !m.IsLookingForFace; }, 30000) && m.FoundFace.HasValue == knowsFaces, "arama bitti");
            if (knowsFaces)
            {
                Check(Near(frame.Area.Left, place.Left, 0.01) && Near(frame.Area.Top, place.Top, 0.01) && Near(frame.Area.Right, place.Right, 0.01) && Near(frame.Area.Bottom, place.Bottom, 0.01)
                    && Says(editor.Preview, Text.Get("Kameran bulundu; çerçeve tam oturmadıysa düzelt")), "çerçeve kendiliğinden kameranın üstünde");
                Shoot(editor, "face-found");
                frame.Area = new Area(0.5, 0.5, 0.8, 0.8);
                Check(Says(editor.Preview, Text.Get("Çerçeveyi, kameranın göründüğü yere getir")), "elle taşınınca başka bir şey söylüyor");
                Press(Button(editor, "Sıfırla"));
                Check(Near(frame.Area.Left, place.Left, 0.01) && Near(frame.Area.Bottom, place.Bottom, 0.01), "sıfırlanınca bulduğu yere dönüyor");
                Press(Button(editor, "Tamam"));
                Wait(700);
                Check(m.Project.IsFaceInFilm && Arrangement.IsStacked(m.Project) && Near(m.Project.Face.X, place.Left, 0.01), "tek onayla yüz üstte, oyun altta");
                ShootPage(editor, "face-found-stacked");

                Press(Button(editor.Inspector, "Yerini Değiştir"));
                Wait(200);
                Check(m.IsChoosingFace && !m.IsLookingForFace && Near(frame.Area.Left, m.Project.Face.X), "bilinen yer yeniden aranmıyor");
                Press(Button(editor, "Sıfırla"));
                // A quick computer has found it again before anybody can look.
                bool isAgain = !m.IsLookingForFace;
                Check(isAgain ? m.FoundFace.HasValue && Near(frame.Area.Left, place.Left, 0.01) : Json.Same(frame.Area, PreviewPane.UsualFace), "sıfırlanınca yeniden arıyor" + (isAgain ? ", buldu bile" : ""));
                Press(Button(editor, "Vazgeç"));
                Check(!m.IsLookingForFace && !m.FoundFace.HasValue, "vazgeçilince arama da bitiyor");
            }
            editor.Close();
            Wait(400);

            // This one is found just where the frame waits for it: going there has to come to an end.
            stream = new StreamPictures { Width = 1280, Height = 720, Seed = 2, Camera = new System.Drawing.Rectangle(0, 501, 387, 219) };
            editor = OpenStream("köşede", stream);
            if (editor == null) return;
            m = editor.Model;
            frame = editor.Preview.CropFrame;
            Press(Button(editor.Inspector, "Yüz Üstte, Oyun Altta"));
            Area usual = frame.Area;
            bool isOver = WaitFor(delegate { return !m.IsLookingForFace; }, 30000);
            if (knowsFaces)
                Check(isOver && m.FoundFace.HasValue && Json.Same(frame.Area, m.FoundFace.Value) && Says(editor.Preview, Text.Get("Kameran bulundu; çerçeve tam oturmadıysa düzelt")),
                    "kamera çerçevenin beklediği köşede de bulunuyor" + (Json.Same(frame.Area, usual) ? ", piksel piksel aynı yerde" : ""));
            Press(Button(editor, "Vazgeç"));

            // Whoever closes the window may delete the film at once, although it was still being looked through.
            Press(Button(editor.Inspector, "Yüz Üstte, Oyun Altta"));
            string film = Path.Combine(m.Folder, m.Project.Screen.File);
            bool wasLooking = m.IsLookingForFace;
            editor.Close();
            string issue = "";
            try
            {
                using (new FileStream(film, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
            }
            catch (IOException e)
            {
                issue = e.Message;
            }
            Check(wasLooking && !m.IsLookingForFace && issue.Length == 0, "ararken kapatılınca film hemen serbest " + issue);
            Wait(400);
        }

        /// <summary>Draws a film, puts it into the library and opens it, with the page of the camera in front.</summary>
        static EditorWindow OpenStream(string name, StreamPictures stream)
        {
            string path = Path.Combine(folder, name + ".mp4");
            byte[][] pictures = Enumerable.Range(0, 12).Select(n => stream.Draw(n)).ToArray();
            // Encoders do not work on the thread of the interface.
            new Job<string>("Film", delegate(System.Threading.CancellationToken cancel, Action<int, double> progress)
            {
                using (Gpu gpu = new Gpu()) FaceTest.Write(gpu, path, stream.Width, stream.Height, 180, n => pictures[n / 15]);
                return path;
            }, delegate(string written, Exception problem) { Check(problem == null, "bir yayın çizildi " + problem); }).Wait(60000);
            FilmQueue.Shared.Add(new[] { path });
            WaitFor(delegate { return FilmQueue.Shared.Current == null; }, 60000);
            Wait(1500);
            EditorWindow editor = Open<EditorWindow>();
            Check(editor != null && editor.Model.Project.Name == name, "yayın açıldı: " + name);
            if (editor != null) editor.Inspector.Tab = InspectorTab.Camera;
            Wait(150);
            return editor;
        }

        static bool Says(DependencyObject root, string text)
        {
            return All<TextBlock>(root).Any(t => t.IsVisible && t.Text == text);
        }

        static DataObject Dragged(string path)
        {
            return new DataObject(DataFormats.FileDrop, new[] { path });
        }

        /// <summary>What a drag from the Explorer raises. WPF lets only itself make such events.</summary>
        static DragDropEffects Drag(UIElement element, RoutedEvent kind, IDataObject data)
        {
            DragEventArgs e = (DragEventArgs)Activator.CreateInstance(typeof(DragEventArgs), BindingFlags.Instance | BindingFlags.NonPublic, null,
                new object[] { data, DragDropKeyStates.LeftMouseButton, DragDropEffects.Copy | DragDropEffects.Move, element, new Point(200, 200) }, null);
            e.RoutedEvent = kind;
            e.Effects = DragDropEffects.None;
            element.RaiseEvent(e);
            return e.Effects;
        }
    }
}
