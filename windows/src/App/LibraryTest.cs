using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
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
            Check(!cards().Any() && Says(library, Text.Format("“%@” için sonuç yok", "böyle bir şey yok")), "bulunamayınca söyleniyor");
            Shoot(library, "library-nothing");
            Invent("Yeni gelen", -0.01, "15:00", 30, "display", screens[0], "m");
            Wait(400);
            Check(cards().Any(c => c.Project.Name == "Yeni gelen") && store.Projects.Count == 50 && cards().Count() == 50, "yeni kayıt gelince arama ve tür sıfırlandı");
            Shelf(library);
            library.Close();
            return Finish();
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
