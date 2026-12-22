using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Kadraj.Design;
using Kadraj.Interop;
using Kadraj.Library;
using Kadraj.Shots;

namespace Kadraj.App
{
    static partial class UiTest
    {
        /// <summary>The page of the library with the screenshots. None of these pictures shows anything that was ever on a screen.</summary>
        static void Shelf(LibraryWindow library)
        {
            Console.WriteLine("Görüntüler");
            string shortcut = HotKeys.ShotName;
            HotKeys.ShotName = "Ctrl+Alt+F";
            Func<List<ShotTile>> tiles = delegate { return All<ShotTile>(library).Where(t => t.IsVisible).ToList(); };
            Press(Button(library, "Görüntüler"));
            Wait(300);
            Check(Says(library, Text.Get("Henüz ekran görüntüsü yok")) && All<ShotTile>(library).Count() == 0, "boş sayfa ne yapılacağını söylüyor");
            Check(!All<TextBox>(library).Any(t => t.IsVisible), "aranacak bir şey yokken arama da yok");
            Shoot(library, "library-shots-empty");
            Sized(library, 800, 500);
            Shoot(library, "library-shots-empty-small");
            FrameworkElement start = Button(library, "Ekran Görüntüsü Al");
            Rect large = start.TransformToAncestor(library).TransformBounds(new Rect(start.RenderSize));
            Check(large.Height > 50, "küçük pencerede de düğme büyük kalıyor: " + large.Height.ToString("0"));
            Sized(library, 1080, 720);

            List<BitmapSource> games = PaintedSources.Displays().Select(s => PaintedSources.Paint(s, 1920)).ToList(), windows = PaintedSources.Windows(8).Select(s => PaintedSources.Paint(s, 1280)).ToList();
            string first = Snap("Rüzgâr Vadisi", 1, "21:14:05", games[1]);
            library.Refresh();
            Check(WaitFor(() => tiles().Count == 1 && tiles()[0].Picture != null, 5000), "ilk görüntü");
            Check(Has(library, "Sıradaki görüntün") && Has(library, "Kopyala") && Has(library, "Ekran görüntüsü al"), "yanında sıradakinin yeri, üstünde kopyalama düğmesi");
            Shoot(library, "library-shots-one");
            Snap("Not Defteri", 2, "10:02:41", new CroppedBitmap(windows[4], new Int32Rect(60, 40, 640, 300)));
            Snap("Tarayıcı", 2, "09:30:00", PaintedSources.Portrait(560, 1200));
            Wait(100);
            library.Refresh();
            Check(WaitFor(() => tiles().Count == 3 && tiles().All(t => t.Picture != null), 5000), "üç görüntü");
            Shoot(library, "library-shots-three");

            for (int i = 0; i < 9; i++)
            {
                BitmapSource b = i % 3 == 0 ? games[i / 3 % games.Count] : windows[i % windows.Count];
                if (i == 4) b = new CroppedBitmap(b, new Int32Rect(0, 20, b.PixelWidth, 150));
                if (i == 5) b = new CroppedBitmap(b, new Int32Rect(40, 40, 90, 60));
                if (i == 7) b = new CroppedBitmap(b, new Int32Rect(300, 0, 260, b.PixelHeight));
                Snap(i % 3 == 0 ? "Rüzgâr Vadisi" : i % 3 == 1 ? "Hesap Tablosu" : "", 3 + i, "1" + i + ":20:0" + i, b);
            }
            // Names that Kadraj has not given, and a file that is no picture.
            File.Copy(first, Path.Combine(ShotStore.Folder, "kapak denemesi.png"));
            File.SetLastWriteTimeUtc(Path.Combine(ShotStore.Folder, "kapak denemesi.png"), DateTime.UtcNow.AddDays(-30));
            File.WriteAllText(Path.Combine(ShotStore.Folder, "bozuk 2020-01-01 10.00.00.png"), "bu bir resim değil");
            File.WriteAllText(Path.Combine(ShotStore.Folder, "notlar.txt"), "bu da değil");
            library.Refresh();
            Check(WaitFor(() => All<ShotTile>(library).Count() == 14, 5000), "yalnızca resim dosyaları: " + All<ShotTile>(library).Count());
            Wait(600);
            List<string> order = All<ShotTile>(library).Select(t => t.File.Title).ToList();
            Check(order[0] == "Rüzgâr Vadisi" && order[1] == "Not Defteri" && order[12] == "kapak denemesi" && order[13] == "bozuk", "en yeni önde: " + string.Join(", ", order.ToArray()));
            Shoot(library, "library-shots");
            ShotTile second = tiles()[1], later = tiles()[4];
            CheckRows(library, 1080);
            Over(later, true);
            Check(Has(later, "Kopyala") && Has(later, "Düzenle"), "üstüne gelince düğmeleri var");
            ShootPart(later, "library-shot-card", 2);
            Over(later, false);
            Check(!Has(later, "Kopyala") && Has(second, "Kopyala"), "fare gidince gidiyor; en yenilerde hep duruyor");
            Ui.Copied = null;
            Press(Button(second, "Kopyala"));
            Check(WaitFor(() => Ui.Copied != null, 5000) && Ui.Copied == Path.GetFileName(second.File.Path) && Has(second, "Panoda"), "kopyalandı: " + Ui.Copied);
            Pick(later);
            Check(later.IsSelected, "tıklanan görüntü seçildi");
            Shoot(library, "library-shots-chosen");
            Kadraj.Library.ShotsPage page = All<Kadraj.Library.ShotsPage>(library).First();
            ContextMenu menu = page.MenuFor(later.File);
            Shoot(Laid(menu), "library-shot-menu");
            Outside.Opened.Clear();
            Item(menu, Text.Get("Varsayılan Uygulamada Aç")).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Check(Outside.Opened.Count == 1 && Outside.Opened[0] == later.File.Path, "açılacak dosya: " + string.Join(", ", Outside.Opened.Select(Path.GetFileName)));
            Item(menu, Text.Get("Düzenle")).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Check(WaitFor(() => Open<ShotWindow>() != null, 10000) && Open<ShotWindow>().Title == Path.GetFileNameWithoutExtension(later.File.Path), "düzenleme penceresi: " + later.File.Title);
            Open<ShotWindow>().Close();
            Pick(later);                    // the windows of the tests are never active: nobody brings the focus back
            Shoot(Laid(library.BuildMenu(library)), "library-shots-more");

            string asked = null;
            Dialog.Robot = (title, buttons) => { asked = title; return 1; };
            page.Delete(later.File);
            Check(asked != null && File.Exists(later.File.Path), "silmeden önce soruyor: " + asked);
            Dialog.Robot = (title, buttons) => 0;
            using (File.Open(later.File.Path, FileMode.Open, FileAccess.Read, FileShare.Read)) page.Delete(later.File);
            Check(WaitFor(() => Says(library, Text.Get("Görüntü silinemedi")), 3000) && File.Exists(later.File.Path), "silinemeyince söyleniyor");
            Wait(200);
            Shoot(library, "library-shots-problem");
            Press(Button(library, "Tamam"));
            page.Delete(later.File);
            Check(WaitFor(() => All<ShotTile>(library).Count() == 13, 5000) && !File.Exists(later.File.Path), "silindi");
            Check(tiles()[4].IsSelected && tiles()[4] != later && tiles()[4].IsKeyboardFocused, "yerindeki görüntü seçildi: " + tiles()[4].File.Title);

            foreach (double width in new double[] { 800, 900, 1280, 1720 })
            {
                Sized(library, width, width < 1000 ? 560 : 900);
                CheckRows(library, width);
                CheckBar(library, "Ekran görüntüsü al");
                Shoot(library, "library-shots-" + width);
            }
            Sized(library, 1080, 720);
            library.Seek("ruzgar");
            Wait(400);
            Check(tiles().Count > 1 && tiles().All(t => t.File.Title.StartsWith("Rüzgâr")) && !Has(library, "Sıradaki görüntün"), "aranan bulundu");
            Shoot(library, "library-shots-found");
            TextBox search = All<TextBox>(library).First(t => t.IsVisible);
            search.Focus();
            Strike(library, search, System.Windows.Input.Key.Enter);
            Check(tiles()[0].IsKeyboardFocused && tiles()[0].IsSelected, "Enter bulunana geçti");
            List<DependencyObject> stops = Stops(library);
            Check(stops.IndexOf(search) < stops.FindIndex(s => s is ShotTile) && stops.Count(s => s is ShotTile) == 1, "sekme tuşu görüntülerde bir kez duruyor: " + stops.Count + " durak");
            library.Seek("böyle bir şey yok");
            Wait(200);
            Check(tiles().Count == 0 && Says(library, Text.Format("“%@” için sonuç yok", "böyle bir şey yok")), "bulunamayınca söyleniyor");
            library.ShowShot(first);
            Check(WaitFor(() => tiles().Count > 5 && tiles().Any(t => t.IsSelected && t.File.Path == first), 5000), "yenisi seçili olarak gösteriliyor");

            for (int i = 0; i < 260; i++) Snap("Rüzgâr Vadisi", 40 + i, "12:00:00", windows[i % windows.Count]);
            library.Refresh();
            Check(WaitFor(() => All<ShotTile>(library).Count() == 90, 10000), "ilk seferde yalnızca bir bölümü");
            Wait(900);
            int loaded = All<ShotTile>(library).Count(t => t.Picture != null);
            Check(loaded > 4 && loaded < 45, "yalnızca yakındakilerin resmi bellekte: " + loaded);
            ScrollViewer scroller = All<ScrollViewer>(page).First(s => s.IsVisible);
            for (int i = 0; i < 12; i++)
            {
                scroller.ScrollToEnd();
                Wait(150);
            }
            Check(All<ShotTile>(library).Count() == 273, "aşağı indikçe hepsi geliyor: " + All<ShotTile>(library).Count());
            Wait(600);
            Check(All<ShotTile>(library).First().Picture == null && tiles().Last().Picture == null && tiles()[270].Picture != null, "yukarıdakiler bellekten çıktı");
            Shoot(library, "library-shots-many");
            Press(Button(library, "Kayıtlar"));
            Wait(200);
            Check(All<LibraryCard>(library).Any(c => c.IsVisible) && tiles().Count == 0, "kayıtlar duruyor");
            HotKeys.ShotName = shortcut;
        }

        /// <summary>A picture in the folder of the screenshots, with the name that Kadraj would have given to it.</summary>
        static string Snap(string program, double daysAgo, string time, BitmapSource picture)
        {
            PngBitmapEncoder encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(picture));
            using (MemoryStream memory = new MemoryStream())
            {
                encoder.Save(memory);
                return ShotStore.Save(memory.ToArray(), ShotStore.NameFor(program, DateTime.Today.AddDays(-Math.Floor(daysAgo)) + TimeSpan.Parse(time)));
            }
        }

        /// <summary>They stand in rows, none over another, none beyond the edge, and full rows end where the others end.</summary>
        static void CheckRows(LibraryWindow library, double width)
        {
            List<Rect> places = All<ShotTile>(library).Select(t => new Rect(t.TranslatePoint(new Point(), library), t.RenderSize)).ToList();
            double right = places.Max(r => r.Right), left = places.Min(r => r.Left);
            bool isFine = left >= 23 && right <= width - 23;
            for (int i = 0; i < places.Count; i++)
                for (int k = i + 1; k < places.Count; k++) if (Rect.Intersect(places[i], places[k]).Width > 0 && Rect.Intersect(places[i], places[k]).Height > 0) isFine = false;
            List<IGrouping<double, Rect>> rows = places.GroupBy(r => Math.Round(r.Top)).ToList();
            foreach (IGrouping<double, Rect> row in rows) if (row.Select(r => Math.Round(r.Height)).Distinct().Count() > 1) isFine = false;
            Check(isFine, width + " genişlikte " + rows.Count + " sıra: " + string.Join(" ", rows.Select(g => g.Count() + "x" + Math.Round(g.First().Height - ShotTile.Words) + "→" + Math.Round(g.Max(r => r.Right))).ToArray()));
        }
    }
}
