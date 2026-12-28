using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kadraj.Capture;
using Kadraj.Design;
using Kadraj.Interop;
using Kadraj.Library;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.App
{
    static partial class UiTest
    {
        /// <summary>
        /// "--ui-library": the library empty, with one, with a few and with many recordings. None of them was ever made: they
        /// have a picture and no film.
        /// </summary>
        public static int Library(string output)
        {
            Start(output);
            ProjectStore store = ProjectStore.Shared;
            if (store.Projects.Count > 0) throw new InvalidOperationException("Bu sınama boş bir klasör ister");
            KadrajApp.OpenLibrary();
            LibraryWindow library = Open<LibraryWindow>();
            Func<IEnumerable<LibraryCard>> cards = delegate { return All<LibraryCard>(library).Where(c => c.IsVisible); };
            Wait(400);
            Check(!cards().Any() && !Has(library, "Yeni Kayıt") && Has(library, "İlk Kaydını Başlat") && Has(library, "Video Aç…"), "boş kütüphanede tek büyük düğme");
            Shoot(library, "library-empty");
            Sized(library, 800, 520);
            Shoot(library, "library-empty-small");
            Sized(library, 1080, 720);
            ShootDialog("dialog-about", delegate { KadrajApp.ShowAbout(library); });
            ShootDialog("dialog-licenses", delegate { KadrajApp.ShowLicenses(library); });
            string asked = "";
            Func<string, string[], int> robot = Dialog.Robot;
            Dialog.Robot = delegate(string title, string[] buttons)
            {
                asked += title + "|";
                return Math.Max(0, Array.IndexOf(buttons, Text.Get("Lisanslar")));
            };
            KadrajApp.ShowAbout(library);
            Dialog.Robot = robot;
            Check(asked.EndsWith("|" + Text.Get("Lisanslar") + "|"), "Hakkında'dan lisanslara gidiliyor");

            List<BitmapSource> screens = PaintedSources.Displays().Select(s => PaintedSources.Paint(s, 1280)).ToList();
            List<BitmapSource> windows = PaintedSources.Windows(8).Select(s => PaintedSources.Paint(s, 1280)).ToList();
            BitmapSource face = PaintedSources.Portrait(1280, 720), upright = PaintedSources.Portrait(720, 1280);
            // The same game, from elsewhere each time
            for (int i = 1; i < 5; i++)
                screens.Add(new TransformedBitmap(new CroppedBitmap(screens[1], new Int32Rect(120 * i, 30 + 40 * i, 1160 - 160 * i, 652 - 90 * i)), new ScaleTransform(i % 2 == 0 ? 1 : -1, 1)));
            Invent("Giriş sayfasındaki hata", 10, "09:48", 391, ScreenSource.WindowKind, windows[4], "ms");
            Wait(500);
            Check(cards().Count() == 1 && Has(library, "Yeni Kayıt") && Has(library, "Sıradaki kaydın"), "ilk kayıt büyük, yanında sıradakinin yeri");
            Shoot(library, "library-one");
            Invent("Son viraj", 9, "20:15", 28, "display", screens[4], "s", p => p.Screen.Game = p.Screen.Clip = true);
            Invent("Sahil yürüyüşü", 8, "18:02", 47, ScreenSource.FilmKind, upright, "m");
            Wait(500);
            Check(Has(library, "Discord için Kopyala"), "kısa bir kayıt doğrudan kopyalanabiliyor");
            Shoot(library, "library-three");
            Invent("Kanal tanıtımı", 6, "11:20", 118, ScreenSource.CameraKind, face, "m");
            Invent("Köprünün altından", 5, "23:41", 15, "display", screens[3], "ms", p => p.Screen.Game = p.Screen.Clip = true);
            Invent("Cuma gecesi yayını", 4, "21:00", 6500, "display", screens[2], "kms", p => p.Screen.Game = p.Screen.Live = true);
            Invent("Bütçe tablosu nasıl okunur, hangi sütun ne işe yarar", 1, "16:05", 222, ScreenSource.WindowKind, windows[5], "m");
            Invent("Yeşil kanyon, üç tur", 1, "22:10", 2165, "display", screens[1], "ms", p => p.Screen.Game = true);
            Invent("Mercekler, 4. ders", 0, "14:32", 860, "display", screens[0], "kms");
            Wait(900);
            Check(cards().Count() == 9 && !Has(library, "Sıradaki kaydın") && !Has(library, "Hepsi"), "dokuz kayıt; seçilecek tür sırası yok");
            Check(cards().All(c => c.Picture != null), "hepsinin resmi var");
            Check(!Has(library, "Discord için Kopyala"), "sohbete sığmayacak kadar uzun olanda düğme yok");
            Shoot(library, "library");
            LibraryCard second = cards().First(c => c.Project.Name.StartsWith("Yeşil"));
            Over(second, true);
            Check(!Has(second, "Discord için Kopyala"), "uzun kartta da yok");
            LibraryCard third = cards().First(c => c.Project.Name.StartsWith("Köprü"));
            Over(third, true);
            Check(Has(third, "Discord için Kopyala"), "klibin üstüne gelince düğmesi var");
            ShootPart(third, "library-card-clip", 2);
            Over(third, false);
            Check(!Has(third, "Discord için Kopyala"), "fare gidince düğme de gidiyor");
            third.ShowChat(ChatButton.Condition.Works, 0.42, 20);
            Check(Says(third, Text.Percent(0.42)), "hazırlanırken kartta da görülüyor");
            ShootPart(third, "library-card-copying", 2);
            third.ShowChat(ChatButton.Condition.Rests, 0, 20);
            Pick(third);
            Check(third.IsSelected, "tıklanan kart seçildi");
            Shoot(library, "library-chosen");
            ShootPart(second, "library-card", 2);
            Over(second, false);
            Pick(cards().First());
            Check(!third.IsSelected && cards().First().IsSelected, "seçim büyük karta geçti");
            Shoot(library, "library-chosen-large");
            Shoot(Laid(library.MenuFor(store.Projects[0])), "library-menu");
            Drag(library, DragDrop.PreviewDragEnterEvent, Dragged(Path.Combine(store.FolderOf(store.Projects[0]), Project.ThumbnailFileName)));
            Wait(60);
            Shoot(library, "library-drop");
            Drag(library, DragDrop.PreviewDragLeaveEvent, Dragged(folder));
            Sized(library, 800, 480);
            Shoot(library, "library-small");
            foreach (double width in new double[] { 800, 879, 880, 999, 1000, 1080 })
            {
                Sized(library, width, 720);
                CheckBar(library, "Yeni Kayıt");
            }
            Sized(library, 1720, 980);
            Shoot(library, "library-wide");
            Sized(library, 1080, 720);

            Console.WriteLine("Bildirimler");
            string cut = store.MakeFolder(Guid.NewGuid()), broken = store.MakeFolder(Guid.NewGuid());
            File.WriteAllBytes(Path.Combine(cut, "screen.mov"), new byte[34567890]);
            File.WriteAllText(Path.Combine(broken, Project.FileName), "{");
            library.Refresh();
            Check(WaitFor(() => Says(library, Text.Get("Yarım kalan bir kayıt var")), 5000) && Says(library, Text.Get("Bir kayıt okunamıyor")), "yarım kalan ve okunamayan kayıt söyleniyor");
            Wait(200);
            Shoot(library, "library-notices");
            foreach (string gone in new[] { cut, broken }) Directory.Delete(gone, true);
            library.Refresh();
            Check(WaitFor(() => !Says(library, Text.Get("Yarım kalan bir kayıt var")), 5000), "bildirimler kalktı");

            Console.WriteLine("Çok kayıt");
            string[] games = { "Kanyon", "Sisli vadi", "Gece turu", "Final", "Antrenman", "Rüzgâra karşı" };
            for (int i = 0; i < 40; i++)
                Invent(games[i % games.Length] + " " + (i / games.Length + 1), 12 + i * 11, "2" + i % 4 + ":" + (10 + i), 20 + i * 97 % 900, "display", i % 5 == 0 ? windows[i % 8] : screens[1 + i % 5], i % 3 == 0 ? "kms" : "s",
                    p => { p.Screen.Game = i % 5 != 0; p.Screen.Clip = i % 5 > 2; });
            Wait(900);
            Check(store.Projects.Count == 49 && Has(library, "Hepsi"), "tür seçilebiliyor");
            int loaded = cards().Count(c => c.Picture != null);
            Check(loaded > 8 && loaded < 40, "yalnızca yakındakilerin resmi bellekte: " + loaded);
            Shoot(library, "library-many");
            Press(Button(library, "Klip"));
            Wait(400);
            int clips = store.Projects.Count(p => p.Screen.Clip);
            Check(cards().Count() == clips && cards().All(c => c.Project.Screen.Clip), "yalnızca klipler: " + clips);
            Shoot(library, "library-clips");
            library.Seek("ruzgara");
            Wait(400);
            Check(cards().All(c => c.Project.Name.StartsWith("Rüzgâra")) && cards().Any(), "aranan bulundu");
            Shoot(library, "library-found");
            library.Seek("böyle bir şey yok");
            Wait(200);
            Check(!cards().Any() && Says(library, Text.Format("“%@” için %@ türünde sonuç yok", "böyle bir şey yok", Text.Get("Klip"))), "bulunamayınca nerede arandığı da söyleniyor");
            Shoot(library, "library-nothing");
            library.Seek("kanal tanit");
            Wait(200);
            string elsewhere = Text.Format("Bütün Türlerde Göster (%lld)", 1);
            Check(!cards().Any() && Has(library, elsewhere), "başka bir türde varsa oraya götüren düğme var");
            Shoot(library, "library-elsewhere");
            Press(Button(library, elsewhere));
            Wait(200);
            Check(cards().Count() == 1 && cards().First().Project.Name == "Kanal tanıtımı", "düğme bütün türlerde arattı");
            library.Seek("böyle bir şey yok");
            Wait(200);
            Check(Says(library, Text.Format("“%@” için sonuç yok", "böyle bir şey yok")) && !Has(library, elsewhere), "hiçbir türde yoksa düğme de yok");
            Follow(library, screens, windows);
            Shelf(library);
            library.Close();
            return Finish();
        }

        /// <summary>However narrow the window is, one can read what one looks for, and begins something new with one press.</summary>
        static void CheckBar(LibraryWindow library, string action)
        {
            TextBox search = (TextBox)Field(library, "search");
            double room = search.ActualWidth - search.Padding.Left - search.Padding.Right;
            Check(search.IsVisible && room >= 90 && Has(library, action), library.ActualWidth + " genişlikte aramaya " + Math.Round(room) + " nokta kalıyor, “" + Text.Get(action) + "” duruyor");
        }

        /// <summary>What is chosen, what is looked for and what the keys do while recordings come and go.</summary>
        static void Follow(LibraryWindow library, List<BitmapSource> screens, List<BitmapSource> windows)
        {
            Console.WriteLine("Gelen ve giden kayıtlar");
            ProjectStore store = ProjectStore.Shared;
            Func<List<LibraryCard>> cards = delegate { return All<LibraryCard>(library).Where(c => c.IsVisible).ToList(); };
            Func<LibraryCard> chosen = delegate { return cards().SingleOrDefault(c => c.IsSelected); };
            TextBox search = All<TextBox>(library).First(t => t.IsVisible);
            ScrollViewer scroller = (ScrollViewer)Field(library, "scroller");
            Panel ground = (Panel)Field(library, "ground");

            // The keys
            search.Focus();
            Strike(library, search, System.Windows.Input.Key.Escape);
            Wait(200);
            Check(search.Text == "" && cards().Count == store.Projects.Count && cards()[0].IsKeyboardFocused && chosen() == cards()[0], "Esc aramayı temizledi, klavye ilk kayıtta");
            string newest = chosen().Project.Name;
            Wait(600);
            Check(ground.Children.Count == 1, "ışık geri geldi: " + ground.Children.Count);
            search.Focus();
            library.Seek("mercek");
            Wait(200);
            Check(cards().Count == 1 && chosen() == cards()[0] && chosen().Project.Name == newest && !chosen().IsKeyboardFocused, "aranan kayıt başka bir kartta da seçili");
            Strike(library, search, System.Windows.Input.Key.Down);
            Check(cards()[0].IsKeyboardFocused, "aşağı ok bulunana geçti");
            library.Seek("gece turu 3");
            Wait(200);
            search.Focus();
            Strike(library, search, System.Windows.Input.Key.Enter);
            search.Focus();
            Strike(library, search, System.Windows.Input.Key.Escape);
            Wait(200);
            Check(chosen().Project.Name == "Gece turu 3" && chosen().IsKeyboardFocused && search.Text == "", "bulunup seçilen, Esc'den sonra da seçili: " + chosen().Project.Name);
            library.Seek("mercek");
            Wait(200);
            Pick(cards()[0]);
            Wait(600);
            Check(ground.Children.Count == 0, "ararken ışık sönüyor: " + ground.Children.Count);
            for (int i = 0; i < 5; i++)
            {
                library.Seek(i % 2 == 0 ? "" : "mercek");
                Wait(60);
            }
            Wait(700);
            Check(ground.Children.Count == 1 && chosen() == cards()[0] && chosen().IsKeyboardFocused, "arama silinince seçim ve klavye büyük karta döndü; tek ışık var: " + ground.Children.Count);
            Check(cards()[0].PredictFocus(FocusNavigationDirection.Right) == cards()[1], "sağ ok yandaki kayda gidiyor");
            List<DependencyObject> stops = Stops(library);
            int at = stops.IndexOf(search), first = stops.FindIndex(s => s is LibraryCard);
            Check(at >= 0 && at < first && stops.Count(s => s is LibraryCard) == 1, "sekme tuşu: arama " + (at + 1) + ", kayıtlar " + (first + 1) + ", toplam " + stops.Count + " durak");

            // A picture that is drawn again
            LibraryCard large = cards()[0];
            BitmapSource before = large.Picture;
            string file = Path.Combine(store.FolderOf(large.Project), Project.ThumbnailFileName);
            Pictures.Save(windows[2], file);
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddSeconds(5));
            bool wasEmpty = false;
            Action look = delegate { wasEmpty |= large.Picture == null; };
            large.PictureChanged += look;
            library.Refresh();
            Check(large.Picture == before && WaitFor(() => large.Picture != before, 5000) && !wasEmpty, "yeniden çizilen resim geldi, arada boş kalmadı");
            large.PictureChanged -= look;

            // A video that was opened disturbs nobody
            Press(Button(library, "Klip"));
            library.Seek("final");
            Wait(200);
            int found = cards().Count;
            Invent("Eklenen video", -0.01, "15:00", 30, ScreenSource.FilmKind, windows[1], "m");
            Wait(200);
            Check(found > 0 && cards().Count == found && search.Text == "final", "eklenen video aramayı ve türü bozmadı");
            library.Seek("");
            Press(Button(library, "Hepsi"));
            Wait(200);
            Check(cards()[0].Project.Name == "Eklenen video", "eklenen video başta");

            // A new recording has to be seen
            Pick(cards()[2]);
            string followed = chosen().Project.Name;
            scroller.ScrollToEnd();
            Wait(200);
            Check(scroller.VerticalOffset > 100, "aşağıda");
            Invent("Yeni gelen", -0.02, "15:00", 30, "display", screens[0], "m");
            Wait(300);
            Check(scroller.VerticalOffset == 0 && cards()[0].Project.Name == "Yeni gelen", "yeni kayıt görünüyor");
            Check(chosen().Project.Name == followed, "seçili kayıt aynı kaldı: " + chosen().Project.Name);
            Pick(cards()[0]);
            Invent("Saati yanlış", -300, "10:00", 30, "display", screens[0], "m");
            Wait(200);
            Check(cards()[0].Project.Name == "Saati yanlış" && chosen().Project.Name == "Yeni gelen" && chosen() == cards()[1], "büyük karttaki seçim küçük karta geçti");
            Press(Button(library, "Klip"));
            Invent("Ondan sonra", -0.03, "16:00", 30, "display", screens[0], "m");
            Wait(200);
            Check(cards().Count == store.Projects.Count, "tarihi ileride olan bir kayıt sonrakileri gizlemiyor");
            Shoot(library, "library-followed");

            // What is deleted leaves its place to the next one
            cards()[3].Focus();
            string next = cards()[4].Project.Name;
            store.Delete(chosen().Project, true);
            Wait(200);
            Check(chosen() == cards()[3] && chosen().Project.Name == next && chosen().IsKeyboardFocused, "silinenin yerindeki kayıt seçildi: " + chosen().Project.Name);
            next = cards()[4].Project.Name;
            Dialog.Robot = (title, buttons) => 0;
            Strike(library, chosen(), System.Windows.Input.Key.Delete);
            Dialog.Robot = null;
            Wait(200);
            Check(chosen() == cards()[3] && chosen().Project.Name == next && chosen().IsKeyboardFocused, "Delete tuşundan sonra da");
            LibraryCard last = cards().Last();
            last.Focus();
            store.Delete(last.Project, true);
            Wait(200);
            Check(chosen() == cards().Last(), "sonuncudan sonra bir önceki");

            // Kadraj 2.6 did not write down that something is a clip.
            string old = Text.Get("Klip") + " 3 Ara 2026 21.14.05";
            Invent(old, 400, "21:14", 30, "display", screens[2], "s", p => p.Screen.Game = true);
            Invent("Klip 2 final", 401, "21:14", 30, "display", screens[2], "s", p => p.Screen.Game = true);
            store.Reload();
            Wait(200);
            Func<string, string> sort = name => RecordingSort.Of(store.Projects.First(p => p.Name == name)).Name;
            Check(sort(old) == Text.Get("Klip") && sort("Klip 2 final") == Text.Get("Oyun"), "2.6'nın klipleri de klip");
            store.Rename(store.Projects.First(p => p.Name == old), "Son saniye");
            store.Reload();
            Wait(200);
            Check(sort("Son saniye") == Text.Get("Klip"), "adı değişince de klip kalıyor");

            // Whoever adds something wants to see it.
            Press(Button(library, "Klip"));
            library.Seek("final");
            Wait(200);
            Drag(library, DragDrop.PreviewDropEvent, Dragged(Path.Combine(store.FolderOf(store.Projects[0]), Project.ThumbnailFileName)));
            Wait(200);
            Check(search.Text == "" && cards().Count == store.Projects.Count, "dosya bırakınca arama ve tür seçimi kalkıyor");
            Check(WaitFor(() => Has(library, "Tamam"), 8000), "video olmayan dosya geri çevrildi");
            Press(Button(library, "Tamam"));
            search.Focus();
            Strike(library, search, System.Windows.Input.Key.Escape);
        }

        /// <summary>A key as the window sees it, before what has the keyboard.</summary>
        static void Strike(Window w, UIElement at, Key key)
        {
            at.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(w), 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            Wait(30);
        }

        /// <summary>Everything that the Tab key reaches, in its order.</summary>
        static List<DependencyObject> Stops(Window w)
        {
            List<DependencyObject> stops = new List<DependencyObject>();
            w.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
            for (DependencyObject now = Keyboard.FocusedElement as DependencyObject; now != null && !stops.Contains(now) && stops.Count < 200; now = Keyboard.FocusedElement as DependencyObject)
            {
                stops.Add(now);
                ((UIElement)now).MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
            }
            return stops;
        }

        static void Sized(Window w, double width, double height)
        {
            w.Width = width;
            w.Height = height;
            Wait(700);
        }

        static void Over(UIElement element, bool isOver)
        {
            element.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = isOver ? Mouse.MouseEnterEvent : Mouse.MouseLeaveEvent });
        }

        static void Pick(UIElement element)
        {
            element.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent });
        }

        /// <param name="parts">k = camera, m = microphone, s = sound of the computer</param>
        static void Invent(string name, double daysAgo, string time, double seconds, string kind, BitmapSource picture, string parts, Action<Project> more = null)
        {
            CameraSource camera = parts.Contains("k") || parts.Contains("m") ? new CameraSource { HasVideo = parts.Contains("k"), HasAudio = parts.Contains("m"), PixelWidth = 1280, PixelHeight = 720 } : null;
            Project p = Project.New(name, seconds, new ScreenSource { PixelWidth = picture.PixelWidth, PixelHeight = picture.PixelHeight, Kind = kind, HasSystemAudio = parts.Contains("s") }, camera);
            p.CreatedAt = Timestamp.From((DateTime.Today.AddDays(-daysAgo) + TimeSpan.Parse(time)).ToUniversalTime());
            if (more != null) more(p);
            string at = ProjectStore.Shared.MakeFolder(p.Id);
            Pictures.Save(picture, Path.Combine(at, Project.ThumbnailFileName));
            ProjectStore.Shared.Save(p);
        }
    }
}
