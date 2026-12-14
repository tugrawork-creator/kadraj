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
using Kadraj.Models;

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
            Check(!Has(editor, "Kamera") && !Has(editor, "İmleç") && Has(editor, "Arka Plan") && Has(editor, "Zoom") && Has(editor, "Yazı"), "Kamera ve İmleç sekmeleri yok");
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
            editor.Close();
            Wait(400);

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
            queue.Add(new[] { large });
            bool begun = WaitFor(delegate { return queue.Copied.HasValue || queue.Current == null; }, 60000);
            Check(begun && queue.Current != null, "kopyalanıyor");
            if (queue.Current != null) Press(Button(library, "Vazgeç"));
            Check(queue.Current == null && queue.News == null && !Has(library, "Vazgeç"), "vazgeçildi");
            Job.WaitForAll(20000);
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
