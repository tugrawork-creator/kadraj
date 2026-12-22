using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Highlights;
using Kadraj.Models;
using Kadraj.Recorder;

namespace Kadraj.Library
{
    /// <summary>
    /// The main window. The recordings are the content: a grid of cards on the stage. What one acts with lies in the
    /// title bar.
    /// </summary>
    sealed class LibraryWindow : KadrajWindow
    {
        static ProjectStore Store { get { return ProjectStore.Shared; } }
        static FilmQueue Films { get { return FilmQueue.Shared; } }
        static ChatCopy Chat { get { return ChatCopy.Shared; } }

        readonly AdaptiveGrid grid = new AdaptiveGrid(240, 360, 12);
        readonly ScrollViewer scroller;
        readonly Stack notices = Ui.Column(8);
        readonly Border empty;
        readonly FrameworkElement target = DropTarget();
        readonly TextBlock filmTitle = Ui.Text("", 13.5, FontWeights.SemiBold), filmState = Ui.Note("", 12.5);
        readonly TextBlock chatTitle = Ui.Text("", 13.5, FontWeights.SemiBold), chatState = Ui.Note("", 12.5);
        readonly Border filmNotice, chatNotice;
        readonly TextBlock subtitle = Ui.Text("", 12.5, null, Theme.Text2), nothingFound;
        readonly TextBox search = new TextBox();
        readonly Dictionary<Guid, LibraryCard> cards = new Dictionary<Guid, LibraryCard>();

        LibraryCard selected;
        List<UnfinishedRecording> unfinished = new List<UnfinishedRecording>();
        bool isRecovering, isScanning, isDragWanted;
        string problemTitle, problemDetail;

        public LibraryWindow() : base("Kadraj", ResizeMode.CanResize, 0.44)
        {
            MinWidth = 720;
            MinHeight = 480;
            Settings.Shared.Place(this, "library", 1080, 720);

            // Title bar
            Image icon = new Image { Source = AppIcon(40), Width = 20, Height = 20 };
            RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
            Look.SetPlaceholder(search, Text.Get("Kayıtlarda ara"));
            Look.SetRadius(search, new CornerRadius(15));
            search.Padding = new Thickness(32, 0, 8, 0);
            search.TextChanged += delegate { ShowCards(); };
            Grid searchBox = new Grid { Width = 220, Height = 30 };
            searchBox.Children.Add(search);
            TextBlock lens = Ui.Icon(Glyph.Search, 13, Theme.Text2);
            lens.HorizontalAlignment = HorizontalAlignment.Left;
            lens.Margin = new Thickness(12, 0, 0, 0);
            lens.IsHitTestVisible = false;
            searchBox.Children.Add(lens);
            Button record = Ui.Button(Text.Get("Yeni Kayıt"), KadrajApp.OpenRecorder, "RecordButton", Glyph.Record);
            record.ToolTip = Text.Get("Yeni bir ekran kaydı başlat (Ctrl+N)");
            Button shot = Ui.IconButton(Glyph.Shot, Text.Get("Ekran görüntüsü al"), Shots.ShotTaker.Shared.Begin, "RoundButton");
            shot.ToolTipOpening += delegate { shot.ToolTip = Text.Get("Ekran görüntüsü al") + (HotKeys.ShotName != null ? " (" + HotKeys.ShotName + ")" : ""); };
            Button more = Ui.IconButton(Glyph.More, Text.Get("Diğer"), null, "RoundButton");
            more.Click += delegate { OpenMenu(more); };
            Stack bar = Ui.Row(10, icon, Ui.Text("Kadraj", 14, FontWeights.SemiBold), subtitle, Ui.Spacer(), Clickable(searchBox), Clickable(shot), Clickable(record), Clickable(more));
            bar.Margin = new Thickness(16, 0, CaptionWidth + 12, 0);
            foreach (FrameworkElement e in bar.Children) e.VerticalAlignment = VerticalAlignment.Center;
            TitleBar.Children.Insert(0, bar);

            // Content
            grid.Margin = new Thickness(16, 4, 16, 24);
            scroller = new ScrollViewer { Content = grid, Background = Brushes.Transparent };
            KeyboardNavigation.SetDirectionalNavigation(grid, KeyboardNavigationMode.Contained);
            scroller.MouseLeftButtonDown += delegate { Select(null); };
            nothingFound = Ui.Centered(Ui.Text("", 15, null, Theme.Text2));
            empty = EmptyState();
            filmNotice = Notice(Glyph.Film, filmTitle, filmState, new Spinner(16), Ui.Button(Text.Get("Vazgeç"), Films.Cancel));
            chatNotice = Notice(Glyph.Copy, chatTitle, chatState, new Spinner(16), Ui.Button(Text.Get("Vazgeç"), Chat.Cancel));
            Grid content = new Grid();
            content.Children.Add(scroller);
            content.Children.Add(nothingFound);
            content.Children.Add(empty);
            content.Children.Add(target);
            notices.Margin = new Thickness(16, 4, 16, 6);
            DockPanel all = new DockPanel { Margin = new Thickness(0, TitleHeight, 0, 0) };
            DockPanel.SetDock(notices, Dock.Top);
            all.Children.Add(notices);
            all.Children.Add(content);
            Root.Children.Add(all);

            Store.Changed += ShowCards;
            UpdateChecker.Shared.Changed += ShowNotices;
            Films.Changed += FollowFilms;
            Films.Opened += Open;
            Chat.Changed += FollowChat;
            Closed += delegate
            {
                Store.Changed -= ShowCards;
                UpdateChecker.Shared.Changed -= ShowNotices;
                Films.Changed -= FollowFilms;
                Films.Opened -= Open;
                Chat.Changed -= FollowChat;
            };
            Activated += delegate
            {
                Store.Reload();
                Scan();
            };
            PreviewKeyDown += OnKey;
            AllowDrop = true;
            PreviewDragEnter += delegate(object sender, DragEventArgs e)
            {
                isDragWanted = (e.AllowedEffects & DragDropEffects.Copy) != 0 && FilesIn(e.Data).Count > 0;
                OnDrag(e);
            };
            PreviewDragOver += delegate(object sender, DragEventArgs e) { OnDrag(e); };
            PreviewDragLeave += delegate { Ui.Show(target, false); };
            PreviewDrop += OnDrop;
            ShowCards();
            FollowFilms();
            FollowChat();
        }

        // ------------------------------------------------------------------ Recordings

        void ShowCards()
        {
            string query = search.Text.Trim();
            CompareOptions how = new CompareOptions();
            List<Project> visible = query.Length == 0 ? Store.Projects
                : Store.Projects.FindAll(delegate(Project p) { return how.Contains(p.Name, query); });

            HashSet<Guid> known = new HashSet<Guid>();
            foreach (Project p in Store.Projects) known.Add(p.Id);
            foreach (Guid id in new List<Guid>(cards.Keys)) if (!known.Contains(id)) cards.Remove(id);

            List<UIElement> wanted = new List<UIElement>();
            foreach (Project p in visible)
            {
                LibraryCard card;
                if (!cards.TryGetValue(p.Id, out card))
                {
                    card = cards[p.Id] = new LibraryCard();
                    Connect(card);
                }
                card.Show(p, Store.FolderOf(p));
                wanted.Add(card);
            }
            bool same = wanted.Count == grid.Children.Count;
            for (int i = 0; same && i < wanted.Count; i++) same = grid.Children[i] == wanted[i];
            if (!same)
            {
                grid.Children.Clear();
                foreach (UIElement e in wanted) grid.Children.Add(e);
            }
            if (selected != null && !grid.Children.Contains(selected)) Select(null);

            int count = Store.Projects.Count;
            subtitle.Text = count == 0 ? "" : Text.Format("%lld kayıt", count);
            Ui.Show(empty, count == 0);
            Ui.Show(scroller, visible.Count > 0);
            Ui.Show(nothingFound, count > 0 && visible.Count == 0);
            nothingFound.Text = Text.Format("“%@” için sonuç yok", query);
        }

        /// <summary>Searching does not care about capital letters and, in Turkish, about i and ı.</summary>
        sealed class CompareOptions
        {
            public bool Contains(string text, string part)
            {
                return Text.Culture.CompareInfo.IndexOf(text, part, System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace) >= 0;
            }
        }

        void Connect(LibraryCard card)
        {
            card.Opened += delegate { Open(card.Project); };
            card.GotKeyboardFocus += delegate { Select(card); };
            card.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                e.Handled = true;
                card.Focus();
                Select(card);
                if (e.ClickCount == 2) Open(card.Project);
            };
            card.MouseRightButtonUp += delegate(object sender, MouseButtonEventArgs e)
            {
                e.Handled = true;
                card.Focus();
                Select(card);
                ContextMenu menu = MenuFor(card.Project);
                menu.PlacementTarget = card;
                menu.IsOpen = true;
            };
        }

        public ContextMenu MenuFor(Project p)
        {
            ContextMenu menu = new ContextMenu();
            menu.Items.Add(Ui.MenuItem(Text.Get("Aç"), delegate { Open(p); }, Glyph.Open, "Enter"));
            if (HighlightsWindow.CanOpen(p)) menu.Items.Add(Ui.MenuItem(Text.Get("En İyi Anlar…"), delegate { KadrajApp.OpenHighlights(p); }, HighlightsWindow.Star));
            menu.Items.Add(Ui.MenuItem(Text.Format("Discord için Kopyala (%lld MB)", Settings.Shared.ChatLimit), delegate { CopyForChat(p, Settings.Shared.ChatLimit); }, Glyph.Copy, "Ctrl+C"));
            MenuItem sizes = new MenuItem { Header = Text.Get("Başka Boyutta Kopyala") };
            foreach (int limit in ChatCopy.Limits)
            {
                int chosen = limit;
                MenuItem size = Ui.MenuItem(limit + " MB" + (limit == 20 ? " · " + Text.Get("Discord, ücretsiz") : limit == 50 ? " · Discord Nitro Basic" : ""), delegate { CopyForChat(p, chosen); });
                size.IsChecked = limit == Settings.Shared.ChatLimit;
                sizes.Items.Add(size);
            }
            menu.Items.Add(sizes);
            menu.Items.Add(new Separator());
            menu.Items.Add(Ui.MenuItem(Text.Get("Yeniden Adlandır…"), delegate { Rename(p); }, Glyph.Edit, "F2"));
            menu.Items.Add(Ui.MenuItem(Text.Get("Dosya Gezgini'nde Göster"), delegate { ProjectStore.Reveal(Store.FolderOf(p)); }, Glyph.Folder));
            menu.Items.Add(new Separator());
            MenuItem delete = Ui.MenuItem(Text.Get("Sil…"), delegate { Delete(p); }, Glyph.Delete, "Delete");
            Look.SetIsDangerous(delete, true);
            menu.Items.Add(delete);
            return menu;
        }

        void Select(LibraryCard card)
        {
            if (selected == card) return;
            if (selected != null) selected.IsSelected = false;
            selected = card;
            if (card != null) card.IsSelected = true;
        }

        void OnKey(object sender, KeyEventArgs e)
        {
            bool control = Keyboard.Modifiers == ModifierKeys.Control;
            if (control && e.Key == Key.N) KadrajApp.OpenRecorder();
            else if (control && e.Key == Key.O) ChooseFilms();
            else if (control && e.Key == Key.F) { search.Focus(); search.SelectAll(); }
            else if (e.Key == Key.Escape && search.IsKeyboardFocused)
            {
                search.Text = "";
                scroller.Focus();
            }
            else if (search.IsKeyboardFocused || selected == null || !selected.IsKeyboardFocused) return;
            else if (e.Key == Key.Enter) Open(selected.Project);
            else if (e.Key == Key.F2) Rename(selected.Project);
            else if (control && e.Key == Key.C) CopyForChat(selected.Project, Settings.Shared.ChatLimit);
            else if (e.Key == Key.Delete) Delete(selected.Project);
            else return;
            e.Handled = true;
        }

        // ------------------------------------------------------------------ Films that Kadraj has not made

        void ChooseFilms()
        {
            OpenFileDialog d = new OpenFileDialog
            {
                Title = Text.Get("Video Aç"), Multiselect = true, InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
                Filter = Text.Get("Videolar") + "|*.mp4;*.mov;*.m4v;*.mkv;*.webm|" + Text.Get("Tüm dosyalar") + "|*.*"
            };
            if (d.ShowDialog(this) == true) Films.Add(d.FileNames);
        }

        /// <summary>The files in what is dragged; folders don't count.</summary>
        static List<string> FilesIn(IDataObject data)
        {
            string[] paths = data.GetDataPresent(DataFormats.FileDrop) ? data.GetData(DataFormats.FileDrop) as string[] : null;
            return paths == null ? new List<string>() : new List<string>(Array.FindAll(paths, File.Exists));
        }

        void OnDrag(DragEventArgs e)
        {
            Ui.Show(target, isDragWanted);
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;       // a text for the search
            e.Effects = isDragWanted ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        void OnDrop(object sender, DragEventArgs e)
        {
            Ui.Show(target, false);
            List<string> files = FilesIn(e.Data);
            if (files.Count == 0) return;
            e.Handled = true;
            if (!IsTest) Activate();
            Films.Add(files);
        }

        void FollowFilms()
        {
            if (Films.Current != null)
            {
                double? copied = Films.Copied;
                filmTitle.Text = Text.Format("“%@” ekleniyor", Films.Current);
                filmState.Text = (Films.Count > 1 ? Films.Number + " / " + Films.Count + " · " : "")
                    + (copied.HasValue ? Text.Format("Kopyalanıyor: %@", Text.Percent(Math.Floor(copied.Value * 100) / 100)) : Text.Get("Dosyaya bakılıyor…"));
                // The notice stays the same one: its button must not be exchanged under the mouse.
                if (notices.Children.Contains(filmNotice)) return;
            }
            ShowNotices();
        }

        // ------------------------------------------------------------------ For a chat

        /// <param name="limit">Megabytes; the next one gets as many.</param>
        public void CopyForChat(Project p, int limit)
        {
            if (Settings.Shared.ChatLimit != limit)
            {
                Settings.Shared.ChatLimit = limit;
                Settings.Shared.Save();
            }
            Chat.Start(p, limit);
        }

        void FollowChat()
        {
            if (Chat.IsRunning)
            {
                chatTitle.Text = Text.Format("“%@” Discord için hazırlanıyor", Chat.Name);
                chatState.Text = Text.Format("%lld MB'a sığdırılıyor: %@", Chat.Limit, Text.Percent(Math.Floor(Chat.Progress * 100) / 100));
                if (notices.Children.Contains(chatNotice)) return;
            }
            // Whoever does something else meanwhile wants to know that it can be pasted now.
            else if ((Chat.Ready != null || Chat.Problem != null) && notices.Children.Contains(chatNotice) && !IsActive && !IsTest) Interop.Desktop.Flash(Handle);
            ShowNotices();
        }

        Border ChatNews()
        {
            Button done = Ui.Button(Text.Get("Tamam"), Chat.Forget);
            if (Chat.Problem != null) return Notice(Glyph.Warning, Text.Format("“%@” hazırlanamadı", Chat.Name), Chat.Problem, done);
            ChatVideo made = Chat.Ready;
            Button show = Ui.Button(Text.Get("Klasörde Göster"), delegate { ProjectStore.Reveal(Chat.Path); });
            if (!Chat.IsCopied)
                return Notice(Glyph.Copy, Text.Format("“%@” hazır", Chat.Name), Text.Get("Panoyu başka bir program kullanıyor. Biraz sonra yeniden dene."), Ui.Button(Text.Get("Kopyala"), Chat.CopyAgain, "AccentButton"), show, done);
            return Notice(Glyph.Check, Text.Format("“%@” panoda", Chat.Name),
                Text.Get("Discord'da sohbeti aç, Ctrl+V ile yapıştır.") + " " + Format.FileSize(made.Bytes) + " · " + made.Width + " × " + made.Height + " · " + made.Fps + " fps", show, done);
        }

        static FrameworkElement DropTarget()
        {
            Grid g = new Grid { Margin = new Thickness(16, 4, 16, 16), IsHitTestVisible = false };
            g.Children.Add(new System.Windows.Shapes.Rectangle
            {
                RadiusX = 22, RadiusY = 22, Fill = Theme.Brush(0xF4141420), Stroke = Theme.Accent, StrokeThickness = 2, StrokeDashArray = new DoubleCollection(new double[] { 5, 4 })
            });
            TextBlock text = Ui.Text(Text.Get("Videoyu buraya bırak"), 20, FontWeights.SemiBold), sign = Ui.Icon(Glyph.Film, 40);
            text.HorizontalAlignment = sign.HorizontalAlignment = HorizontalAlignment.Center;
            g.Children.Add(Ui.Centered(Ui.Column(14, sign, text)));
            Ui.Show(g, false);
            return g;
        }

        // ------------------------------------------------------------------ What one can do with them

        static void Open(Project p)
        {
            KadrajApp.OpenEditor(p);
        }

        public void Rename(Project p)
        {
            string name = Dialog.Input(this, Text.Get("Kaydı Yeniden Adlandır"), p.Name, Text.Get("Kaydet"));
            if (string.IsNullOrEmpty(name)) return;
            // An open editor may have changed it meanwhile.
            Project latest = Store.Projects.Find(delegate(Project other) { return other.Id == p.Id; });
            if (latest == null || latest.Name == name) return;
            Exception problem = Store.Rename(latest, name);
            if (problem != null) Report(Text.Get("Kayıt yeniden adlandırılamadı"), problem.Message);
        }

        public void Delete(Project p)
        {
            bool isForGood;
            string described = p.Screen.IsFilm ? Text.Get("Yalnızca Kadraj'daki kopyası silinir; açtığın dosyaya dokunulmaz.") + "\n\n" : "";
            if (AskToDelete(Text.Format("“%@” silinsin mi?", p.Name), described, Store.FolderOf(p), out isForGood) && !Store.Delete(p, isForGood)) ReportKept(isForGood);
        }

        bool AskToDelete(string title, string described, string folder, out bool isForGood)
        {
            isForGood = !Interop.RecycleBin.Takes(folder);
            return Dialog.Ask(this, title, described + (isForGood
                ? Text.Get("Bu kayıt Geri Dönüşüm Kutusu'na gidemiyor: bulunduğu yerin kutusu yok ya da kayıt kutuya sığmıyor. Silersen geri alamazsın.")
                : Text.Get("Kayıt dosyaları Geri Dönüşüm Kutusu'na taşınır; oradan geri alabilirsin.")),
                new[] { isForGood ? Text.Get("Kalıcı Olarak Sil") : Text.Get("Sil"), Text.Get("Vazgeç") }, 1, 0) == 0;
        }

        void ReportKept(bool isForGood)
        {
            Report(isForGood ? Text.Get("Kayıt silinemedi") : Text.Get("Kayıt Geri Dönüşüm Kutusu'na taşınamadı"), Text.Get("Dosyaları başka bir program kullanıyor olabilir."));
        }

        void Report(string title, string detail)
        {
            problemTitle = title;
            problemDetail = detail;
            ShowNotices();
        }

        void OpenMenu(FrameworkElement target)
        {
            BuildMenu(target).IsOpen = true;
        }

        public ContextMenu BuildMenu(FrameworkElement target)
        {
            ContextMenu menu = new ContextMenu { PlacementTarget = target, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            menu.Items.Add(Ui.MenuItem(Text.Get("Video Aç…"), ChooseFilms, Glyph.Film, "Ctrl+O"));
            menu.Items.Add(Ui.MenuItem(Text.Get("Kayıtların Klasörünü Aç"), Store.OpenFolder, Glyph.Folder));
            menu.Items.Add(Ui.MenuItem(Text.Get("Claude'a Bağla…"), delegate { Claude.Introduction.Begin(this); }, Glyph.Wand));
            menu.Items.Add(new Separator());
            menu.Items.Add(KadrajApp.ShotItem());
            menu.Items.Add(KadrajApp.ShotKeyItem(this));
            menu.Items.Add(new Separator());
            KadrajApp.AddUpdateItems(menu);
            menu.Items.Add(new Separator());
            menu.Items.Add(Ui.MenuItem(Text.Get("Kadraj Hakkında"), delegate { KadrajApp.ShowAbout(this); }, Glyph.Info));
            menu.Items.Add(Ui.MenuItem(Text.Get("Kadraj'dan Çık"), KadrajApp.Quit, Glyph.Exit));
            return menu;
        }

        // ------------------------------------------------------------------ Notices

        /// <summary>Looks for recordings that were cut short.</summary>
        async void Scan()
        {
            if (isScanning || isRecovering) return;
            isScanning = true;
            List<string> folders = Store.Folders();
            string root = Store.Root;
            bool undecided = false;
            unfinished = await Task.Run(delegate
            {
                ProjectStore.RemoveUnfinished(root);
                return RecordingRecovery.Find(folders, out undecided);
            });
            isScanning = false;
            ShowNotices();
            if (!undecided || !IsVisible) return;
            // A folder in use: mostly the recording that is just being made.
            await Task.Delay(65000);
            if (IsVisible) Scan();
        }

        /// <summary>Above the recordings: what the user should know. Mostly nothing.</summary>
        void ShowNotices()
        {
            notices.Children.Clear();
            if (problemTitle != null)
                notices.Children.Add(Notice(Glyph.Warning, problemTitle, problemDetail, Ui.Button(Text.Get("Tamam"), delegate { Report(null, null); })));

            if (Films.Current != null) notices.Children.Add(filmNotice);
            else if (Films.News != null) notices.Children.Add(Notice(Glyph.Film, Films.NewsTitle, Films.News, Ui.Button(Text.Get("Tamam"), Films.Forget)));

            if (Chat.IsRunning) notices.Children.Add(chatNotice);
            else if (Chat.Ready != null || Chat.Problem != null) notices.Children.Add(ChatNews());

            string version = UpdateChecker.Shared.AvailableVersion;
            if (version != null)
                notices.Children.Add(Notice(Glyph.Download, Text.Format("Kadraj %@ çıktı", version), Text.Get("Yeni sürümü indirme sayfasından alabilirsin."),
                    Ui.Button(Text.Get("İndir"), UpdateChecker.OpenDownloadPage, "AccentButton"), Ui.Button(Text.Get("Daha Sonra"), UpdateChecker.Shared.Dismiss)));

            if (unfinished.Count > 0)
            {
                UnfinishedRecording newest = unfinished[0];
                string described = Format.Date(newest.Date) + " · " + Format.Bytes(newest.Bytes);
                UIElement[] actions = isRecovering
                    ? new UIElement[] { Ui.Middle(new Spinner(16)), Ui.Text(Text.Get("Kurtarılıyor…"), 13, null, Theme.Text2) }
                    : new UIElement[] { Ui.Button(Text.Get("Kurtar"), delegate { Recover(newest); }, "AccentButton"), Ui.Button(Text.Get("Sil"), delegate { Discard(newest, described); }) };
                notices.Children.Add(Notice(Glyph.Film, unfinished.Count == 1 ? Text.Get("Yarım kalan bir kayıt var") : Text.Format("Yarım kalan %lld kayıt var", unfinished.Count),
                    unfinished.Count == 1 ? described : Text.Format("En yenisi: %@", described), actions));
            }

            int unreadable = Store.Unreadable.Count;
            if (unreadable > 0)
            {
                string folder = Store.Unreadable[0];
                notices.Children.Add(Notice(Glyph.Question, unreadable == 1 ? Text.Get("Bir kayıt okunamıyor") : Text.Format("%lld kayıt okunamıyor", unreadable),
                    Text.Get("Proje dosyası bozulmuş olabilir; videoları klasöründe duruyor."), Ui.Button(Text.Get("Dosya Gezgini'nde Göster"), delegate { ProjectStore.Reveal(folder); })));
            }
            Ui.Show(notices, notices.Children.Count > 0);
        }

        static Border Notice(string glyph, string title, string detail, params UIElement[] actions)
        {
            return Notice(glyph, Ui.Text(title, 13.5, FontWeights.SemiBold), Ui.Note(detail, 12.5), actions);
        }

        static Border Notice(string glyph, TextBlock title, TextBlock detail, params UIElement[] actions)
        {
            Stack row = Ui.Row(8, new Border { Width = 34, Child = Ui.Icon(glyph, 18, Theme.Text2) }, Ui.Stretch(Ui.Middle(Ui.Column(1, title, detail))));
            foreach (UIElement e in actions) row.Children.Add(Ui.Middle((FrameworkElement)e));
            Border b = Ui.Glass(row, Theme.CardRadius, 0);
            b.Padding = new Thickness(12, 10, 14, 10);
            return b;
        }

        async void Recover(UnfinishedRecording r)
        {
            problemTitle = null;
            isRecovering = true;
            ShowNotices();
            Project p = null;
            string problem = null;
            try
            {
                p = await Task.Run(delegate { return RecordingRecovery.Recover(r, Store.Root); });
            }
            catch (UserException e)
            {
                problem = e.Message;
            }
            catch (System.Runtime.InteropServices.COMException e)
            {
                problem = UserException.Describe(e, Text.Get("Bu kaydın videosu yarım kalmış ve açılamıyor. İstersen Geri Dönüşüm Kutusu'na taşıyabilirsin."));
            }
            isRecovering = false;
            Store.Reload();
            if (problem != null) Report(Text.Get("Kayıt kurtarılamadı"), problem);
            else if (p != null) Open(p);
            Scan();
        }

        void Discard(UnfinishedRecording r, string described)
        {
            bool isForGood;
            if (!AskToDelete(Text.Get("Yarım kalan kayıt silinsin mi?"), described + "\n\n", r.Folder, out isForGood)) return;
            if (!ProjectStore.Remove(r.Folder, isForGood)) ReportKept(isForGood);
            Scan();
        }

        // ------------------------------------------------------------------ Nothing there yet

        Border EmptyState()
        {
            Image icon = new Image { Source = AppIcon(256), Width = 104, Height = 104, HorizontalAlignment = HorizontalAlignment.Center };
            RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
            TextBlock title = Ui.Text(Text.Get("Henüz kayıt yok"), 24, FontWeights.Bold);
            title.HorizontalAlignment = HorizontalAlignment.Center;
            TextBlock text = Ui.Note(Text.Get("Ekranını, kameranı ve mikrofonunu aynı anda kaydet; ardından otomatik zoom, kesme ve arka planlarla düzenleyip MP4 ya da GIF olarak dışa aktar."), 14);
            text.TextAlignment = TextAlignment.Center;
            Button record = Ui.Button(Text.Get("İlk Kaydını Başlat"), KadrajApp.OpenRecorder, "RecordButton", Glyph.Record);
            Button film = Ui.Button(Text.Get("Video Aç…"), ChooseFilms, "Button", Glyph.Film);
            film.ToolTip = Text.Get("Hazır bir videoyu buraya sürükleyip de bırakabilirsin (Ctrl+O)");
            foreach (Button b in new[] { record, film })
            {
                b.Height = 42;
                b.FontSize = 15;
                b.Padding = new Thickness(24, 0, 24, 0);
                Look.SetRadius(b, new CornerRadius(21));
            }
            Stack begin = Ui.Row(10, record, film);
            begin.HorizontalAlignment = HorizontalAlignment.Center;
            Stack all = Ui.Column(20, icon, Ui.Column(8, title, text), begin);
            if (HotKeys.IsAvailable)
            {
                Stack keys = Ui.Row(5);
                foreach (string key in HotKeys.RecordKeys)
                    keys.Children.Add(new Border
                    {
                        MinWidth = 24, Height = 24, CornerRadius = new CornerRadius(6), Background = Theme.Fill, BorderBrush = Theme.Line, BorderThickness = new Thickness(1),
                        Padding = new Thickness(7, 0, 7, 0), Child = Ui.Centered(Ui.Text(key, 12, FontWeights.SemiBold))
                    });
                keys.Children.Add(Ui.Margin(Ui.Text(Text.Get("ile istediğin an başlat ve durdur"), 13, null, Theme.Text2), 4, 0, 0, 0));
                keys.HorizontalAlignment = HorizontalAlignment.Center;
                all.Children.Add(keys);
            }
            Border card = Ui.Centered(Ui.Glass(all, 28, 40));
            card.MaxWidth = 560;
            card.Margin = new Thickness(24);
            return card;
        }
    }

    /// <summary>One recording: a still picture, its name, and what is in it.</summary>
    sealed class LibraryCard : Border
    {
        readonly Border picture;
        readonly TextBlock name = Ui.Text("", 14, FontWeights.SemiBold), date = Ui.Text("", 12, null, Theme.Text2), length = Ui.Text("", 12, FontWeights.SemiBold);
        readonly TextBlock opened, camera, microphone, speaker, film = Ui.Icon(Glyph.Film, 30, Theme.Text3);
        readonly Button play;
        bool isSelected;
        string loaded;

        public Project Project { get; private set; }
        public event Action Opened;

        public LibraryCard()
        {
            CornerRadius = new CornerRadius(18);
            Padding = new Thickness(8);
            BorderThickness = new Thickness(1);
            Background = Brushes.Transparent;
            BorderBrush = Brushes.Transparent;
            Focusable = true;
            FocusVisualStyle = null;
            Cursor = Cursors.Hand;

            opened = Sign(Glyph.Open, Text.Get("Sonradan açılan video"));
            camera = Sign(Glyph.Video, Text.Get("Kamera kaydı var"));
            microphone = Sign(Glyph.Microphone, Text.Get("Mikrofon kaydı var"));
            speaker = Sign(Glyph.Speaker, Text.Get("Sistem sesi var"));
            play = Ui.IconButton(Glyph.Play, Text.Get("Düzenleyicide aç"), delegate { if (Opened != null) Opened(); }, "RoundButton", 20);
            play.Width = play.Height = 54;
            play.Focusable = false;
            play.Background = Theme.Brush(0xB8181822);
            play.BorderBrush = Theme.Brush(0x4DFFFFFF);
            Look.SetRadius(play, new CornerRadius(27));
            Ui.Centered(play);
            Ui.Show(play, false);

            picture = new Border { CornerRadius = new CornerRadius(12), Background = Brushes.Black };
            Border rim = new Border { CornerRadius = new CornerRadius(12), BorderBrush = Theme.Brush(0x24FFFFFF), BorderThickness = new Thickness(1) };
            Border badge = new Border
            {
                Background = Theme.Brush(0xB3101018), CornerRadius = new CornerRadius(9), Padding = new Thickness(8, 2, 8, 3), Margin = new Thickness(8), Child = length,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom
            };
            Grid top = new Grid();
            top.Children.Add(picture);
            top.Children.Add(film);
            top.Children.Add(rim);
            top.Children.Add(badge);
            top.Children.Add(play);
            Child = Ui.Column(9, new AspectBox(16.0 / 10, top),
                Ui.Margin(Ui.Column(2, name, Ui.Row(7, date, opened, camera, microphone, speaker)), 6, 0, 6, 3));

            MouseEnter += delegate { Look_(); };
            MouseLeave += delegate { Look_(); };
        }

        static TextBlock Sign(string glyph, string tip)
        {
            return Ui.Tip(Ui.Icon(glyph, 12, Theme.Text2), tip);
        }

        public void Show(Project p, string folder)
        {
            Project = p;
            name.Text = p.Name;
            name.ToolTip = p.Name;
            date.Text = Format.Date(p.CreatedAt);
            length.Text = Format.Clock(p.OutputDuration);
            Ui.Show(camera, p.HasCameraVideo || p.Screen.IsCamera);
            Ui.Show(opened, p.Screen.IsFilm);
            Ui.Show(microphone, p.HasMicAudio && !p.Screen.IsFilm);
            Ui.Show(speaker, p.Screen.HasSystemAudio);
            string file = Path.Combine(folder, Project.ThumbnailFileName);
            if (loaded == file) return;
            loaded = file;
            Load(file);
        }

        async void Load(string file)
        {
            BitmapSource b = await Task.Run(delegate { return Thumbnail(file); });
            if (loaded != file || b == null) return;
            ImageBrush brush = new ImageBrush(b) { Stretch = Stretch.UniformToFill };
            RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality);
            picture.Background = brush;
            Ui.Show(film, false);
        }

        static BitmapSource Thumbnail(string file)
        {
            try
            {
                BitmapImage b = new BitmapImage();
                b.BeginInit();
                b.StreamSource = new MemoryStream(File.ReadAllBytes(file));
                b.CacheOption = BitmapCacheOption.OnLoad;
                b.DecodePixelWidth = 720;
                b.EndInit();
                b.Freeze();
                return b;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (NotSupportedException) { }
            catch (FileFormatException) { }
            return null;
        }

        public bool IsSelected
        {
            get { return isSelected; }
            set
            {
                isSelected = value;
                Look_();
            }
        }

        void Look_()
        {
            Background = isSelected ? Theme.Brush(0x3D2F86FF) : IsMouseOver ? Theme.Brush(0x14FFFFFF) : Brushes.Transparent;
            BorderBrush = isSelected ? Theme.Brush(0xC02F86FF) : IsMouseOver ? Theme.Brush(0x24FFFFFF) : Brushes.Transparent;
            Ui.Show(play, IsMouseOver);
        }

        // For screen readers: an item that can be opened.
        protected override AutomationPeer OnCreateAutomationPeer()
        {
            return new Peer(this);
        }

        sealed class Peer : FrameworkElementAutomationPeer, System.Windows.Automation.Provider.IInvokeProvider
        {
            public Peer(LibraryCard card) : base(card) { }

            protected override AutomationControlType GetAutomationControlTypeCore() { return AutomationControlType.ListItem; }
            protected override string GetNameCore() { return ((LibraryCard)Owner).name.Text; }
            protected override bool IsControlElementCore() { return true; }
            public override object GetPattern(PatternInterface pattern) { return pattern == PatternInterface.Invoke ? this : base.GetPattern(pattern); }

            public void Invoke()
            {
                LibraryCard card = (LibraryCard)Owner;
                card.Dispatcher.BeginInvoke((Action)delegate { if (card.Opened != null) card.Opened(); });
            }
        }
    }

    /// <summary>As high as its width demands.</summary>
    sealed class AspectBox : Decorator
    {
        readonly double ratio;

        public AspectBox(double ratio, UIElement child)
        {
            this.ratio = ratio;
            Child = child;
        }

        protected override Size MeasureOverride(Size available)
        {
            double w = double.IsInfinity(available.Width) ? 240 : available.Width;
            Size s = new Size(w, Math.Round(w / ratio));
            Child.Measure(s);
            return s;
        }

        protected override Size ArrangeOverride(Size final)
        {
            Child.Arrange(new Rect(final));
            return final;
        }
    }
}
