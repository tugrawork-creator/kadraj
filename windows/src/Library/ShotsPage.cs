using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Interop;

namespace Kadraj.Library
{
    /// <summary>The page of the library with the screenshots: whatever lies in their folder, the newest first.</summary>
    sealed class ShotsPage : Grid
    {
        /// <summary>So many come onto the page at once, and as many again when one has scrolled down to the last of them.</summary>
        const int Portion = 90;

        readonly ShotRows rows;
        readonly ScrollViewer scroller;
        readonly TextBlock nothingFound = Ui.Centered(Ui.Text("", 16, null, Theme.Text2));
        readonly EmptyShots empty;
        readonly Dictionary<ShotFile, ShotTile> tiles = new Dictionary<ShotFile, ShotTile>();
        readonly DispatcherTimer afterCopy = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        List<ShotFile> all = new List<ShotFile>(), found = new List<ShotFile>();
        ShotTile selected, copied;
        string query = "", toShow;
        int most = Portion, reading;
        bool willWatch;

        /// <summary>How many there are.</summary>
        public int Count { get { return all.Count; } }
        /// <summary>There are more or fewer of them, or the first one looks different.</summary>
        public event Action Changed;
        /// <summary>Something did not work: what, and why.</summary>
        public event Action<string, string> Failed;

        /// <summary>For the automatic tests, which leave the programs of the user closed: what would have been opened</summary>
        public static string Opened;

        /// <param name="edge">Free on both sides</param>
        /// <param name="take">Takes a screenshot</param>
        public ShotsPage(double edge, Action take)
        {
            rows = new ShotRows(NextPlace.ForShot(take)) { Margin = new Thickness(edge, 8, edge, 18) };
            rows.Placed += WatchSoon;
            scroller = new ScrollViewer { Content = rows, Background = Brushes.Transparent };
            scroller.ScrollChanged += delegate
            {
                WatchSoon();
                if (most < found.Count && scroller.VerticalOffset + 2 * scroller.ViewportHeight > scroller.ExtentHeight)
                {
                    most += Portion;
                    ShowTiles();
                }
            };
            scroller.MouseLeftButtonDown += delegate { Select(null); };
            KeyboardNavigation.SetDirectionalNavigation(rows, KeyboardNavigationMode.Contained);
            KeyboardNavigation.SetTabNavigation(rows, KeyboardNavigationMode.Once);
            empty = new EmptyShots(take);
            foreach (UIElement e in new UIElement[] { scroller, nothingFound, empty }) Children.Add(e);
            afterCopy.Tick += delegate { ShowCopied(null); };
            IsVisibleChanged += delegate { if (IsVisible) WatchSoon(); };
            ShowTiles();
        }

        // ------------------------------------------------------------------ What there is

        /// <summary>Looks into the folder.</summary>
        /// <param name="path">This one is to be seen afterwards; null: as it is now</param>
        public async void Refresh(string path = null)
        {
            if (path != null) toShow = path;
            int number = ++reading;
            List<ShotFile> now = await Task.Run(delegate { return ShotShelf.All(); });
            if (number != reading) return;
            all = now;
            HashSet<ShotFile> there = new HashSet<ShotFile>(all);
            foreach (ShotFile gone in new List<ShotFile>(tiles.Keys)) if (!there.Contains(gone)) tiles.Remove(gone);
            foreach (ShotTile t in tiles.Values) t.Tell();
            ShowTiles();
        }

        public void Seek(string text)
        {
            query = text.Trim();
            most = Portion;
            ShowTiles();
            scroller.ScrollToTop();
        }

        void ShowTiles()
        {
            string wanted = LibraryWindow.Plain(query);
            found = query.Length == 0 ? all : all.FindAll(delegate(ShotFile f) { return LibraryWindow.Plain(f.Title).Contains(wanted); });
            List<ShotTile> shown = new List<ShotTile>();
            for (int i = 0; i < Math.Min(most, found.Count); i++) shown.Add(TileOf(found[i]));
            int place = selected != null ? rows.IndexOf(selected) : -1;
            bool hasKeyboard = selected != null && selected.IsKeyboardFocused;
            rows.Show(shown, query.Length == 0);
            if (selected != null && !shown.Contains(selected))
            {
                // After deleting it goes on with the one that stands there now.
                bool isGone = !all.Contains(selected.File) && shown.Count > 0;
                Select(isGone ? shown[Math.Max(0, Math.Min(place, shown.Count - 1))] : null);
                if (isGone && hasKeyboard) selected.Focus();
            }
            Ui.Show(empty, all.Count == 0);
            Ui.Show(scroller, shown.Count > 0);
            Ui.Show(nothingFound, all.Count > 0 && shown.Count == 0);
            nothingFound.Text = Text.Format("“%@” için sonuç yok", query);
            ShotTile next = toShow == null ? null : shown.Find(delegate(ShotTile t) { return t.File.Path.Equals(toShow, StringComparison.OrdinalIgnoreCase); });
            if (next != null)
            {
                toShow = null;
                Select(next);
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, (Action)next.BringIntoView);
            }
            WatchSoon();
            if (Changed != null) Changed();
        }

        ShotTile TileOf(ShotFile file)
        {
            ShotTile tile;
            if (tiles.TryGetValue(file, out tile)) return tile;
            tile = tiles[file] = new ShotTile(file);
            tile.Opened += delegate { Edit(file); };
            tile.Wanted += delegate { Copy(file); };
            tile.Asked += delegate(FrameworkElement at)
            {
                tile.Focus();
                OpenMenu(tile, at, PlacementMode.Bottom);
            };
            tile.PictureChanged += delegate { if (rows.First == tile && Changed != null) Changed(); };
            tile.GotKeyboardFocus += delegate { Select(tile); };
            tile.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                e.Handled = true;
                tile.Focus();
                Select(tile);
                if (e.ClickCount == 2) Edit(file);
            };
            tile.MouseRightButtonUp += delegate(object sender, MouseButtonEventArgs e)
            {
                e.Handled = true;
                tile.Focus();
                OpenMenu(tile, tile, PlacementMode.MousePoint);
            };
            return tile;
        }

        void WatchSoon()
        {
            if (willWatch) return;
            willWatch = true;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, (Action)delegate
            {
                willWatch = false;
                if (IsVisible) rows.Watch(scroller.VerticalOffset, Math.Max(1, scroller.ViewportHeight));
            });
        }

        // ------------------------------------------------------------------ The light

        /// <summary>The newest one while nothing is looked for; may be null.</summary>
        public BitmapSource Picture { get { return rows.First == null ? null : rows.First.Picture; } }

        /// <summary>Where it stands, with the page scrolled to its beginning.</summary>
        public Rect PlaceOn(UIElement ground)
        {
            Rect place = rows.FirstPlace;
            Point at = rows.TranslatePoint(place.TopLeft, ground);
            return new Rect(at.X, at.Y + scroller.VerticalOffset, place.Width, place.Height);
        }

        // ------------------------------------------------------------------ What one can do with them

        void Select(ShotTile tile)
        {
            if (selected == tile) return;
            if (selected != null) selected.IsSelected = false;
            selected = tile;
            if (tile != null) tile.IsSelected = true;
        }

        /// <summary>From the search on to what was found.</summary>
        public void FocusFirst()
        {
            if (found.Count > 0) TileOf(found[0]).Focus();
        }

        void OpenMenu(ShotTile tile, FrameworkElement at, PlacementMode where)
        {
            Select(tile);
            ContextMenu menu = MenuFor(tile.File);
            menu.PlacementTarget = at;
            menu.Placement = where;
            menu.IsOpen = true;
        }

        public ContextMenu MenuFor(ShotFile file)
        {
            ContextMenu menu = new ContextMenu();
            menu.Items.Add(Ui.MenuItem(Text.Get("Düzenle"), delegate { Edit(file); }, Glyph.Edit, "Enter"));
            menu.Items.Add(Ui.MenuItem(Text.Get("Kopyala"), delegate { Copy(file); }, Glyph.Copy, "Ctrl+C"));
            menu.Items.Add(new Separator());
            menu.Items.Add(Ui.MenuItem(Text.Get("Varsayılan Uygulamada Aç"), delegate { Open(file); }, Glyph.Outside));
            menu.Items.Add(Ui.MenuItem(Text.Get("Dosya Gezgini'nde Göster"), delegate { ProjectStore.Reveal(file.Path); }, Glyph.Folder));
            menu.Items.Add(new Separator());
            MenuItem delete = Ui.MenuItem(Text.Get("Sil…"), delegate { Delete(file); }, Glyph.Delete, "Delete");
            Look.SetIsDangerous(delete, true);
            menu.Items.Add(delete);
            return menu;
        }

        /// <summary>The keys for the chosen one.</summary>
        public void OnKey(KeyEventArgs e)
        {
            if (selected == null || !selected.IsKeyboardFocused) return;
            if (e.Key == Key.Enter) Edit(selected.File);
            else if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control) Copy(selected.File);
            else if (e.Key == Key.Delete) Delete(selected.File);
            else if (e.Key == Key.Apps || e.SystemKey == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift) OpenMenu(selected, selected, PlacementMode.Center);
            else return;
            e.Handled = true;
        }

        /// <summary>In a window of its own, where one can draw on it.</summary>
        static void Edit(ShotFile file)
        {
            KadrajApp.OpenShot(file.Path);
        }

        /// <summary>With whatever program the user has for pictures.</summary>
        void Open(ShotFile file)
        {
            if (KadrajWindow.IsTest)
            {
                Opened = file.Path;
                return;
            }
            try
            {
                Process.Start(new ProcessStartInfo(file.Path) { UseShellExecute = true });
            }
            catch (System.ComponentModel.Win32Exception)
            {
                // It is gone, or there is no program for it.
                if (System.IO.File.Exists(file.Path)) ProjectStore.Reveal(file.Path);
                else Refresh();
            }
        }

        async void Copy(ShotFile file)
        {
            byte[][] forms = await Task.Run(delegate { return ShotShelf.ForClipboard(file.Path); });
            if (forms == null)
            {
                Tell(Text.Get("Görüntü kopyalanamadı"), Text.Get("Dosya açılamıyor; silinmiş ya da bozulmuş olabilir."));
                Refresh();
                return;
            }
            if (Ui.CopyPicture(forms[0], forms[1], System.IO.Path.GetFileName(file.Path))) ShowCopied(TileOf(file));
            else Tell(Text.Get("Görüntü kopyalanamadı"), Text.Get("Panoyu başka bir program kullanıyor. Biraz sonra yeniden dene."));
        }

        void ShowCopied(ShotTile tile)
        {
            afterCopy.Stop();
            if (copied != null) copied.IsCopied = false;
            copied = tile;
            if (tile == null) return;
            tile.IsCopied = true;
            afterCopy.Start();
        }

        public void Delete(ShotFile file)
        {
            bool isForGood = !RecycleBin.Takes(file.Path);
            string[] answers = { isForGood ? Text.Get("Kalıcı Olarak Sil") : Text.Get("Sil"), Text.Get("Vazgeç") };
            if (Dialog.Ask(Window.GetWindow(this), Text.Format("“%@” silinsin mi?", file.Title), Format.When(file.Time) + "\n\n" + (isForGood
                ? Text.Get("Bu görüntünün bulunduğu yerde Geri Dönüşüm Kutusu yok. Silersen geri alamazsın.")
                : Text.Get("Görüntü Geri Dönüşüm Kutusu'na taşınır; oradan geri alabilirsin.")), answers, 1, 0) != 0) return;
            if (!ShotShelf.Delete(file.Path, isForGood)) Tell(Text.Get("Görüntü silinemedi"), Text.Get("Dosyayı başka bir program kullanıyor olabilir."));
            Refresh();
        }

        void Tell(string title, string detail)
        {
            if (Failed != null) Failed(title, detail);
        }
    }

    /// <summary>There is no screenshot yet. It looks as it does when one takes one: everything is dark but the part one has chosen.</summary>
    sealed class EmptyShots : Grid
    {
        public EmptyShots(Action take)
        {
            Button start = Ui.Button(Text.Get("Ekran Görüntüsü Al"), take, "AccentButton", Glyph.Shot);
            start.Height = 58;
            start.FontSize = 18;
            start.Padding = new Thickness(26, 0, 30, 0);
            start.Resources.MergedDictionaries.Add(Theme.Glass);        // it lies on the drawing, which is always dark
            Look.SetRadius(start, new CornerRadius(29));
            Grid lit = new Grid { Width = 432, Height = 243 };
            lit.Children.Add(new Border { CornerRadius = new CornerRadius(5), Background = Theme.Gradient(0xFF2E2A5C, 0xFF6A3A78, 0xFFB5586A) });
            lit.Children.Add(new Marking(9, 6, 46) { Margin = new Thickness(-7), Color = Theme.Accent });
            Grid stage = new Grid { Width = 640, Height = 428 };
            stage.Resources.MergedDictionaries.Add(Theme.Glass);
            stage.Children.Add(Theme.Paint(new Border { CornerRadius = new CornerRadius(26) }, Border.BackgroundProperty, Theme.Ground));
            stage.Children.Add(Ui.Centered(lit));

            TextBlock title = Ui.Text(Text.Get("Henüz ekran görüntüsü yok"), 26, FontWeights.ExtraBold), text = Ui.Note("", 15);
            title.HorizontalAlignment = HorizontalAlignment.Center;
            text.TextAlignment = TextAlignment.Center;
            // The user can change the shortcut at any time.
            IsVisibleChanged += delegate { Tell(text); };
            Tell(text);
            Margin = new Thickness(24, 8, 24, 24);
            VerticalAlignment = VerticalAlignment.Center;
            RowDefinitions.Add(new RowDefinition());
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            // In a small window the drawing is smaller, but not the button.
            Children.Add(new Viewbox { StretchDirection = StretchDirection.DownOnly, Child = stage });
            Children.Add(Ui.Centered(start));
            Stack words = Ui.Margin(Ui.Column(2, title, text), 0, 20, 0, 0);
            SetRow(words, 1);
            Children.Add(words);
        }

        static void Tell(TextBlock text)
        {
            string hint = Text.Get("Aldığın görüntü panoya kopyalanır, bir eşi de burada durur.");
            Ui.Emphasize(text, hint + (HotKeys.ShotName != null ? " " + Text.Format("%@ her yerden çalışır.", HotKeys.ShotName) : ""), HotKeys.ShotName);
        }
    }
}
