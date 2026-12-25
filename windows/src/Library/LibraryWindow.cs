using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using Kadraj.App;
using Kadraj.Attempts;
using Kadraj.Design;
using Kadraj.Export;
using Kadraj.Highlights;
using Kadraj.Models;
using Kadraj.Recorder;

namespace Kadraj.Library
{
    /// <summary>
    /// The main window, with a page for the recordings and one for the screenshots. They are the content: the newest one large,
    /// the others around it. What one acts with lies in the title bar.
    /// </summary>
    sealed class LibraryWindow : KadrajWindow
    {
        const double Head = 72, Edge = 24;
        /// <summary>From that many recordings on one can choose the kind one wants to see.</summary>
        const int Many = 12;

        static ProjectStore Store { get { return ProjectStore.Shared; } }
        static FilmQueue Films { get { return FilmQueue.Shared; } }
        static ChatCopy Chat { get { return ChatCopy.Shared; } }

        readonly LitGround ground = new LitGround();
        /// <summary>The recordings and, second, the screenshots</summary>
        readonly PillRow pages = new PillRow(0, true);
        readonly Showcase showcase = new Showcase(NextPlace.ForRecording(KadrajApp.OpenRecorder));
        readonly ScrollViewer scroller;
        readonly Stack notices = Ui.Column(10);
        readonly WrapPanel sorts = Ui.OneStop(new WrapPanel());
        readonly Dictionary<RecordingSort, RadioButton> sortChips = new Dictionary<RecordingSort, RadioButton>();
        readonly RadioButton allSorts;
        /// <summary>The recordings, or what is said when there are none.</summary>
        readonly Grid shown = new Grid();
        readonly FrameworkElement empty, target = new DropTarget(), searchBox;
        /// <summary>What makes something new for the page, and as a sign only what does so for the other one.</summary>
        readonly Button record, shot, smallRecord, smallShot;
        readonly ShotsPage shots;
        readonly TextBlock filmTitle = Ui.Text("", 14.5, FontWeights.Bold), filmState = Ui.Note("", 13.5);
        readonly TextBlock chatTitle = Ui.Text("", 14.5, FontWeights.Bold), chatState = Ui.Note("", 13.5);
        readonly Border filmNotice, chatNotice;
        readonly TextBlock nothingFound = Ui.Text("", 16, null, Theme.Text2);
        /// <summary>What was looked for is not among the chosen kind, but elsewhere.</summary>
        readonly Button inAllSorts;
        readonly Stack nothing;
        readonly TextBox search = new TextBox();
        /// <summary>The title bar, and what stands in it on both sides of the search.</summary>
        readonly Grid bar;
        readonly FrameworkElement atLeft, atRight;
        readonly DispatcherTimer settling;
        readonly Dictionary<Guid, LibraryCard> cards = new Dictionary<Guid, LibraryCard>();
        readonly LibraryCard large = new LibraryCard(true);

        LibraryCard selected;
        /// <summary>The chosen recording got another card while the window was in the back. The keyboard goes there when it comes back.</summary>
        LibraryCard moved;
        RecordingSort sort;
        /// <summary>All recordings that have ever been here; null before the first look.</summary>
        HashSet<Guid> seen;
        List<UnfinishedRecording> unfinished = new List<UnfinishedRecording>();
        bool isRecovering, isScanning, willScan, isDragWanted, willWatch, isWhole;
        /// <summary>The next screenshot was asked for here: it is shown as soon as it is there.</summary>
        bool isOurShot;
        string problemTitle, problemDetail;

        public LibraryWindow() : base("Kadraj", ResizeMode.CanResize, null, Head)
        {
            MinWidth = 800;
            MinHeight = 480;
            Settings.Shared.Place(this, "library", 1080, 720);

            // Title bar
            pages.Add(Glyph.Film, Text.Get("Kayıtlar"), Text.Get("Kaydettiğin videolar"));
            pages.Add(Glyph.Picture, Text.Get("Görüntüler"), Text.Get("Aldığın ekran görüntüleri"));
            pages.Changed += ShowPage;
            Look.SetRadius(search, new CornerRadius(22));
            search.Height = 44;
            search.Padding = new Thickness(42, 0, 14, 0);
            Look.SetPlaceholder(search, Text.Get("Ara"));
            search.TextChanged += delegate
            {
                ShowCards();
                scroller.ScrollToTop();
                if (IsOnShots) shots.Seek(search.Text);
            };
            TextBlock lens = Ui.Icon(Glyph.Search, 15, Theme.Text2);
            lens.HorizontalAlignment = HorizontalAlignment.Left;
            lens.Margin = new Thickness(17, 0, 0, 0);
            lens.IsHitTestVisible = false;
            Grid field = new Grid { VerticalAlignment = VerticalAlignment.Center };
            field.Children.Add(search);
            field.Children.Add(lens);
            field.Margin = new Thickness(18, 0, 0, 0);
            searchBox = Clickable(field);
            record = InBar(Ui.Button(Text.Get("Yeni Kayıt"), KadrajApp.OpenRecorder, "RecordButton", Glyph.Record), Text.Get("Yeni bir ekran kaydı başlat (Ctrl+N)"));
            smallRecord = InBar(Ui.IconButton(Glyph.Record, Text.Get("Yeni Kayıt"), KadrajApp.OpenRecorder, "RoundButton", 16), Text.Get("Yeni bir ekran kaydı başlat (Ctrl+N)"));
            Theme.Paint(smallRecord, ForegroundProperty, Theme.Record);
            string takeShot = Text.Get("Ekran görüntüsü al");
            shot = InBar(Ui.Button(takeShot, TakeShot, "AccentButton", Glyph.Shot), takeShot);
            smallShot = InBar(Ui.IconButton(Glyph.Shot, takeShot, TakeShot, "RoundButton", 17), takeShot);
            // The user can change the shortcut at any time.
            foreach (Button b in new[] { shot, smallShot })
                b.ToolTipOpening += delegate(object sender, ToolTipEventArgs e) { ((Button)sender).ToolTip = takeShot + (HotKeys.ShotName != null ? " (" + HotKeys.ShotName + ")" : ""); };
            Button more = InBar(Ui.IconButton(Glyph.More, Text.Get("Diğer"), null, "RoundButton", 16), Text.Get("Diğer"));
            more.Click += delegate { OpenMenu(more); };
            bar = new Grid { Margin = new Thickness(26, 0, CaptionWidth + 20, 0) };
            // The field for the search is the first to give way in a narrow window.
            GridLength[] widths = { GridLength.Auto, new GridLength(1, GridUnitType.Star), new GridLength(1000, GridUnitType.Star), GridLength.Auto };
            foreach (GridLength width in widths) bar.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
            bar.ColumnDefinitions[2].MaxWidth = 268;
            atLeft = Ui.Row(14, new Mark(24), Clickable(pages));
            atRight = Ui.Row(0, smallShot, smallRecord, record, shot, more);
            FrameworkElement[] inBar = { atLeft, null, searchBox, atRight };
            for (int i = 0; i < inBar.Length; i++)
            {
                if (inBar[i] == null) continue;
                inBar[i].VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(inBar[i], i);
                bar.Children.Add(inBar[i]);
            }
            TitleBar.Children.Insert(0, bar);

            // Which kind
            allSorts = Chip(Text.Get("Hepsi"), null);
            sorts.Children.Add(allSorts);
            foreach (RecordingSort s in RecordingSort.All) sorts.Children.Add(sortChips[s] = Chip(s.Name, s));

            // Content
            // A new window is just high enough for nine recordings.
            showcase.Margin = new Thickness(Edge, 8, Edge, 18);
            showcase.Placed += WatchSoon;
            scroller = new ScrollViewer { Content = showcase, Background = Brushes.Transparent };
            scroller.ScrollChanged += delegate { WatchSoon(); };
            // The arrows go from one to the next. With the Tab key they are one stop, however many there are.
            KeyboardNavigation.SetDirectionalNavigation(showcase, KeyboardNavigationMode.Contained);
            KeyboardNavigation.SetTabNavigation(showcase, KeyboardNavigationMode.Once);
            scroller.MouseLeftButtonDown += delegate { Select(null); };
            Connect(large);
            large.PictureChanged += Shine;
            nothingFound.HorizontalAlignment = HorizontalAlignment.Center;
            inAllSorts = Ui.Button("", delegate { allSorts.IsChecked = true; });
            inAllSorts.Height = 44;
            inAllSorts.FontSize = 15;
            inAllSorts.Padding = new Thickness(22, 0, 22, 0);
            inAllSorts.HorizontalAlignment = HorizontalAlignment.Center;
            Look.SetRadius(inAllSorts, new CornerRadius(22));
            nothing = Ui.Centered(Ui.Column(16, nothingFound, inAllSorts));
            empty = new EmptyLibrary(KadrajApp.OpenRecorder, ChooseFilms);
            filmNotice = Notice(Glyph.Film, filmTitle, filmState, new Spinner(16), Ui.Button(Text.Get("Vazgeç"), Films.Cancel));
            chatNotice = Notice(Glyph.Copy, chatTitle, chatState, new Spinner(16), Ui.Button(Text.Get("Vazgeç"), Chat.Cancel));
            foreach (UIElement e in new UIElement[] { scroller, nothing, empty }) shown.Children.Add(e);
            shots = new ShotsPage(Edge, TakeShot);
            shots.Changed += delegate
            {
                FitBar();
                if (IsOnShots) Shine();
            };
            shots.Failed += Report;
            Grid content = new Grid();
            foreach (UIElement e in new UIElement[] { shown, shots, target }) content.Children.Add(e);
            notices.Margin = new Thickness(Edge, 4, Edge, 6);
            sorts.Margin = new Thickness(Edge, 2, Edge - 8, -2);
            DockPanel all = new DockPanel { Margin = new Thickness(0, Head, 0, 0) };
            foreach (UIElement e in new UIElement[] { notices, sorts })
            {
                DockPanel.SetDock(e, Dock.Top);
                all.Children.Add(e);
            }
            all.Children.Add(content);
            Root.Children.Add(ground);
            Root.Children.Add(all);

            settling = new DispatcherTimer(TimeSpan.FromSeconds(0.25), DispatcherPriority.Background, delegate { Shine(); }, Dispatcher) { IsEnabled = false };
            SizeChanged += delegate { FitBar(); };
            // Also when a notice comes or goes: everything below it moves.
            content.SizeChanged += delegate
            {
                settling.Stop();
                settling.Start();
            };
            Action themeChanged = delegate { Shine(); };
            Theme.Changed += themeChanged;
            Store.Changed += FollowStore;
            UpdateChecker.Shared.Changed += ShowNotices;
            Films.Changed += FollowFilms;
            Films.Opened += Open;
            Chat.Changed += FollowChat;
            Shots.ShotTaker.Shared.Saved += OnShot;
            Closed += delegate
            {
                Shots.ShotTaker.Shared.Saved -= OnShot;
                settling.Stop();
                Theme.Changed -= themeChanged;
                Store.Changed -= FollowStore;
                UpdateChecker.Shared.Changed -= ShowNotices;
                Films.Changed -= FollowFilms;
                Films.Opened -= Open;
                Chat.Changed -= FollowChat;
            };
            Activated += delegate
            {
                // First Windows gives the keyboard back to the card that had it.
                Dispatcher.BeginInvoke(DispatcherPriority.Input, (Action)delegate
                {
                    if (moved != null && large.IsKeyboardFocused && showcase.Cards.Contains(moved)) moved.Focus();
                    moved = null;
                    Refresh();
                });
            };
            PreviewKeyDown += OnKey;
            AllowDrop = true;
            PreviewDragEnter += delegate(object sender, DragEventArgs e)
            {
                isDragWanted = (e.AllowedEffects & DragDropEffects.Copy) != 0 && FilesIn(e.Data).Count > 0;
                OnDrag(e);
            };
            PreviewDragOver += delegate(object sender, DragEventArgs e) { OnDrag(e); };
            PreviewDragLeave += delegate { ShowTarget(false); };
            PreviewDrop += OnDrop;
            ShowPage();
            shots.Refresh();
            FollowFilms();
            FollowChat();
        }

        /// <summary>A button in the title bar, as high as all of them.</summary>
        Button InBar(Button button, string tip)
        {
            button.Height = 44;
            if (button.Content is TextBlock) button.Width = 44;
            else
            {
                button.FontSize = 15;
                button.Padding = new Thickness(18, 0, 20, 0);
            }
            button.Margin = new Thickness(10, 0, 0, 0);
            Look.SetRadius(button, new CornerRadius(22));
            return Clickable(Ui.Explain(button, tip));
        }

        // ------------------------------------------------------------------ Pages

        bool IsOnShots { get { return pages.Chosen == 1; } }

        void ShowPage()
        {
            Ui.Show(shown, !IsOnShots);
            Ui.Show(shots, IsOnShots);
            string hint = IsOnShots ? Text.Get("Görüntülerde ara") : Text.Get("Kayıtlarda ara");
            AutomationProperties.SetName(search, hint);
            Ui.Explain(search, hint + " (Ctrl+F)");
            // What one is looking for stays the same.
            if (IsOnShots) shots.Seek(search.Text);
            ShowCards();
            Shine();
        }

        /// <summary>What the title bar has room for, and what of it belongs to the page.</summary>
        void FitBar()
        {
            int recordings = Store.Projects.Count;
            bool isWide = ActualWidth >= 1000, hasAny = IsOnShots ? shots.Count > 0 : recordings > 0;
            pages.HasSigns = ActualWidth >= 880;
            pages.Count(0, isWide && recordings > 0 ? recordings : (int?)null);
            pages.Count(1, isWide && shots.Count > 0 ? shots.Count : (int?)null);
            Ui.SetContent(shot, ActualWidth >= 1080 ? Text.Get("Ekran Görüntüsü Al") : Text.Get("Görüntü Al"), Glyph.Shot);
            AutomationProperties.SetName(shot, AutomationProperties.GetName(smallShot));
            // An empty page has a large button in its middle.
            Ui.Show(record, hasAny && !IsOnShots);
            Ui.Show(shot, hasAny && IsOnShots);
            Ui.Show(smallShot, isWide && !IsOnShots);
            Ui.Show(smallRecord, isWide && IsOnShots);
            Ui.Show(searchBox, hasAny);
            // Too little to read what is looked for: the pages are known by their words, and the button by its sign.
            if (!hasAny || RoomForSearch() >= 150) return;
            pages.HasSigns = false;
            if (RoomForSearch() >= 150) return;
            Ui.Show(IsOnShots ? shot : record, false);
            Ui.Show(IsOnShots ? smallShot : smallRecord, true);
        }

        /// <summary>How wide the field for the search would be with what stands beside it now.</summary>
        double RoomForSearch()
        {
            return ActualWidth - bar.Margin.Left - bar.Margin.Right - searchBox.Margin.Left - Ui.WidthOf(atLeft) - Ui.WidthOf(atRight);
        }

        async void TakeShot()
        {
            isOurShot = true;
            // This window is back before the picture is saved.
            await Shots.ShotTaker.Shared.Choose();
            isOurShot = false;
        }

        void OnShot(string path)
        {
            if (isOurShot) ShowShot(path);
            else shots.Refresh();
            isOurShot = false;
        }

        /// <summary>Turns to the page of the screenshots, with this one chosen.</summary>
        public void ShowShot(string path)
        {
            search.Text = "";
            pages.Choose(1);
            shots.Refresh(path);
        }

        /// <summary>There is another one, or one looks different.</summary>
        public void RefreshShots()
        {
            shots.Refresh();
        }

        // ------------------------------------------------------------------ Recordings

        public void Refresh()
        {
            Store.Reload();
            Scan();
            shots.Refresh();
        }

        public void Seek(string name)
        {
            search.Text = name;
        }

        void FollowStore()
        {
            ShowCards(true);
        }

        /// <param name="isNews">Something has changed on the disk</param>
        void ShowCards(bool isNews = false)
        {
            List<Project> all = Store.Projects;
            // By what it is and not by its date: the clock of the computer may have been wrong once.
            bool isFirst = seen == null, hasCome = false;
            if (isFirst) seen = new HashSet<Guid>();
            foreach (Project p in all) hasCome |= seen.Add(p.Id) && !p.Screen.IsFilm;
            if (hasCome && !isFirst && !search.IsKeyboardFocused)
            {
                // Whatever one was looking for: what has just been recorded has to be seen. A notice tells about a video that was
                // opened, and nobody loses the word that they are just typing.
                sort = null;
                search.Text = "";
                pages.Choose(0);
                scroller.ScrollToTop();
            }

            Guid chosen = selected != null ? selected.Project.Id : Guid.Empty;
            int place = selected != null ? showcase.Cards.IndexOf(selected) : -1;
            bool hasKeyboard = selected != null && selected.IsKeyboardFocused;
            string query = search.Text.Trim(), wanted = Plain(query);
            ShowSorts(all);
            List<Project> visible = query.Length == 0 && sort == null ? all : all.FindAll(delegate(Project p)
            {
                return (sort == null || RecordingSort.Of(p) == sort) && Plain(p.Name).Contains(wanted);
            });

            HashSet<Guid> known = new HashSet<Guid>();
            foreach (Project p in all) known.Add(p.Id);
            foreach (Guid id in new List<Guid>(cards.Keys)) if (!known.Contains(id)) cards.Remove(id);

            // Who looks for something gets all of them in the same size.
            LibraryCard first = visible == all && all.Count > 0 ? large : null;
            List<LibraryCard> others = new List<LibraryCard>();
            foreach (Project p in visible)
            {
                LibraryCard card = first != null && p == visible[0] ? large : null;
                if (card == null)
                {
                    if (!cards.TryGetValue(p.Id, out card))
                    {
                        card = cards[p.Id] = new LibraryCard();
                        Connect(card);
                    }
                    others.Add(card);
                }
                card.Show(p, Store.FolderOf(p), isNews);
                ShowChatOn(card);
            }
            showcase.Show(first, others);
            if (selected != null) FollowSelected(chosen, known.Contains(chosen) ? -1 : place, hasKeyboard);

            Ui.Show(empty, all.Count == 0);
            Ui.Show(scroller, visible.Count > 0);
            FitBar();
            Ui.Show(nothing, all.Count > 0 && visible.Count == 0);
            nothingFound.Text = sort == null ? Text.Format("“%@” için sonuç yok", query) : Text.Format("“%@” için %@ türünde sonuç yok", query, sort.Name);
            int elsewhere = sort == null || visible.Count > 0 ? 0 : all.FindAll(delegate(Project p) { return Plain(p.Name).Contains(wanted); }).Count;
            Ui.Show(inAllSorts, elsewhere > 0);
            if (elsewhere > 0) Ui.SetContent(inAllSorts, Text.Format("Bütün Türlerde Göster (%lld)", elsewhere), null);
            if (isWhole != (first != null))
            {
                isWhole = first != null;
                Shine();
            }
            WatchSoon();
        }

        /// <summary>
        /// The newest recording stands on another card while one is looking for something, and as soon as there is a newer one: the
        /// chosen recording stays the same.
        /// </summary>
        /// <param name="instead">It was deleted: it goes on with the one that stands at this place now. Otherwise -1</param>
        void FollowSelected(Guid chosen, int instead, bool hasKeyboard)
        {
            LibraryCard before = selected;
            List<LibraryCard> there = showcase.Cards;
            LibraryCard now = there.Find(delegate(LibraryCard c) { return c.Project.Id == chosen; });
            if (now == null && instead >= 0 && there.Count > 0) now = there[Math.Min(instead, there.Count - 1)];
            Select(now);
            if (now == null || now == before) return;
            if (hasKeyboard) now.Focus();
            else if (!IsActive && FocusManager.GetFocusedElement(this) == before) moved = now;
        }

        RadioButton Chip(string name, RecordingSort of)
        {
            TextBlock title = Ui.Text(name, 13);
            title.ClearValue(TextBlock.ForegroundProperty);
            Ellipse dot = of == null ? null : new Ellipse { Width = 10, Height = 10, Fill = of.Color, VerticalAlignment = VerticalAlignment.Center };
            RadioButton b = new RadioButton { Style = Theme.Style("Chip"), Height = 40, Margin = new Thickness(0, 0, 8, 8), Content = dot == null ? (object)title : Ui.Row(8, dot, title) };
            Look.SetRadius(b, new CornerRadius(20));
            AutomationProperties.SetName(b, name);
            b.Checked += delegate
            {
                if (sort == of) return;
                sort = of;
                ShowCards();
                scroller.ScrollToTop();
            };
            return b;
        }

        /// <summary>Only the kinds that there are, and only if there is something to choose from.</summary>
        void ShowSorts(List<Project> all)
        {
            HashSet<RecordingSort> found = new HashSet<RecordingSort>();
            foreach (Project p in all) found.Add(RecordingSort.Of(p));
            bool isUseful = all.Count >= Many && found.Count > 1;
            if (!isUseful || sort != null && !found.Contains(sort)) sort = null;
            Ui.Show(sorts, isUseful && !IsOnShots);
            allSorts.IsChecked = sort == null;
            foreach (KeyValuePair<RecordingSort, RadioButton> chip in sortChips)
            {
                Ui.Show(chip.Value, found.Contains(chip.Key));
                chip.Value.IsChecked = chip.Key == sort;
            }
        }

        /// <summary>The large picture throws its light on the window.</summary>
        void Shine()
        {
            settling.Stop();
            if (IsOnShots)
            {
                ground.Take(shots.Picture, shots.PlaceOn(ground));
                return;
            }
            Rect place = showcase.LargePlace;
            Point at = showcase.TranslatePoint(place.TopLeft, ground);
            ground.Take(isWhole ? large.Picture : null, new Rect(at.X, at.Y + scroller.VerticalOffset, place.Width, Math.Max(1, place.Height - LibraryCard.LargeWords)));
        }

        void WatchSoon()
        {
            if (willWatch) return;
            willWatch = true;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, (Action)delegate
            {
                willWatch = false;
                showcase.Watch(scroller.VerticalOffset, Math.Max(1, scroller.ViewportHeight));
            });
        }

        /// <summary>Searching does not care about capital letters and accents: "ruzgar" finds "Rüzgâr".</summary>
        public static string Plain(string name)
        {
            StringBuilder plain = new StringBuilder();
            string apart = name.ToLower(Text.Culture);
            try
            {
                apart = apart.Normalize(NormalizationForm.FormD);
            }
            catch (ArgumentException) { }       // half a character, from a file with a strange name
            foreach (char c in apart) if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) plain.Append(c == 'ı' ? 'i' : c);
            return plain.ToString();
        }

        void Connect(LibraryCard card)
        {
            card.Opened += delegate { Open(card.Project); };
            card.Asked += delegate(FrameworkElement at)
            {
                // The keys that the menu names work on the card afterwards.
                card.Focus();
                OpenMenu(card, at, PlacementMode.Bottom);
            };
            card.Wanted += delegate { CopyForChat(card.Project, Settings.Shared.ChatLimit); };
            card.MomentsWanted += delegate { KadrajApp.OpenHighlights(card.Project); };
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
                OpenMenu(card, card, PlacementMode.MousePoint);
            };
        }

        void OpenMenu(LibraryCard card, FrameworkElement at, PlacementMode where)
        {
            Select(card);
            ContextMenu menu = MenuFor(card.Project);
            menu.PlacementTarget = at;
            menu.Placement = where;
            menu.IsOpen = true;
        }

        public ContextMenu MenuFor(Project p)
        {
            ContextMenu menu = new ContextMenu();
            menu.Items.Add(Ui.MenuItem(Text.Get("Düzenle"), delegate { Open(p); }, Glyph.Edit, "Enter"));
            if (HighlightsWindow.CanOpen(p)) menu.Items.Add(Ui.MenuItem(Text.Get("En İyi Anlar…"), delegate { KadrajApp.OpenHighlights(p); }, HighlightsWindow.Star));
            if (AttemptsWindow.CanOpen(p)) menu.Items.Add(Ui.MenuItem(Text.Get("Bin Deneme…"), delegate { KadrajApp.OpenAttempts(p); }, AttemptsWindow.Tiles));
            menu.Items.Add(ChatItem(p, Text.Format("Discord için Kopyala (%lld MB)", Settings.Shared.ChatLimit), Settings.Shared.ChatLimit, Glyph.Copy, "Ctrl+C"));
            MenuItem sizes = new MenuItem { Header = Text.Get("Başka Boyutta Kopyala") };
            foreach (int limit in ChatCopy.Limits)
            {
                MenuItem size = ChatItem(p, limit + " MB" + (limit == 20 ? " · " + Text.Get("Discord, ücretsiz") : limit == 50 ? " · Discord Nitro Basic" : ""), limit, null, null);
                size.IsChecked = limit == Settings.Shared.ChatLimit;
                sizes.Items.Add(size);
            }
            menu.Items.Add(sizes);
            menu.Items.Add(new Separator());
            menu.Items.Add(Ui.MenuItem(Text.Get("Yeniden Adlandır…"), delegate { Rename(p); }, Glyph.Letters, "F2"));
            menu.Items.Add(Ui.MenuItem(Text.Get("Dosya Gezgini'nde Göster"), delegate { ProjectStore.Reveal(Store.FolderOf(p)); }, Glyph.Folder));
            menu.Items.Add(new Separator());
            MenuItem delete = Ui.MenuItem(Text.Get("Sil…"), delegate { Delete(p); }, Glyph.Delete, "Delete");
            Look.SetIsDangerous(delete, true);
            menu.Items.Add(delete);
            return menu;
        }

        MenuItem ChatItem(Project p, string title, int limit, string glyph, string keys)
        {
            MenuItem item = Ui.MenuItem(title, delegate { CopyForChat(p, limit); }, glyph, keys);
            long most = limit * Exporter.Megabyte;
            item.IsEnabled = !Fit.IsTooLong(most, p.OutputDuration);
            return item.IsEnabled ? item : Ui.Explain(item, Fit.WhyTooLong(most));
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
            else if (search.IsKeyboardFocused && (e.Key == Key.Escape || e.Key == Key.Enter || e.Key == Key.Down))
            {
                // On to what was found, or back to all of them.
                if (e.Key == Key.Escape) search.Text = "";
                if (IsOnShots) shots.FocusFirst();
                // Whoever has found one and chosen it stays there.
                else if (e.Key == Key.Escape && selected != null) selected.Focus();
                else if (showcase.Cards.Count > 0) showcase.Cards[0].Focus();
            }
            else if (IsOnShots && !search.IsKeyboardFocused)
            {
                shots.OnKey(e);
                return;
            }
            else if (search.IsKeyboardFocused || selected == null || !selected.IsKeyboardFocused) return;
            else if (e.Key == Key.Enter) Open(selected.Project);
            else if (e.Key == Key.F2) Rename(selected.Project);
            else if (control && e.Key == Key.C) CopyForChat(selected.Project, Settings.Shared.ChatLimit);
            else if (e.Key == Key.Delete) Delete(selected.Project);
            else if (e.Key == Key.Apps || e.SystemKey == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift) OpenMenu(selected, selected, PlacementMode.Center);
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
            if (d.ShowDialog(this) == true) Add(d.FileNames);
        }

        /// <summary>Whatever one was looking for until now: what is added now shall be seen.</summary>
        void Add(IEnumerable<string> files)
        {
            sort = null;
            search.Text = "";
            pages.Choose(0);
            ShowCards();
            scroller.ScrollToTop();
            Films.Add(files);
        }

        /// <summary>The files in what is dragged; folders don't count.</summary>
        static List<string> FilesIn(IDataObject data)
        {
            string[] paths = !DragOut.IsRunning && data.GetDataPresent(DataFormats.FileDrop) ? data.GetData(DataFormats.FileDrop) as string[] : null;
            return paths == null ? new List<string>() : new List<string>(Array.FindAll(paths, File.Exists));
        }

        void OnDrag(DragEventArgs e)
        {
            ShowTarget(isDragWanted);
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;       // a text for the search
            e.Effects = isDragWanted ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        void ShowTarget(bool isWanted)
        {
            Ui.Show(target, isWanted);
            (IsOnShots ? shots : shown).Visibility = isWanted ? Visibility.Hidden : Visibility.Visible;
        }

        void OnDrop(object sender, DragEventArgs e)
        {
            ShowTarget(false);
            List<string> files = FilesIn(e.Data);
            if (files.Count == 0) return;
            e.Handled = true;
            if (!IsTest) Activate();
            Add(files);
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
            bool isNew = Settings.Shared.ChatLimit != limit;
            if (isNew)
            {
                Settings.Shared.ChatLimit = limit;
                Settings.Shared.Save();
            }
            Chat.Start(p, limit);
            if (isNew) ShowChatOnAll();
        }

        void ShowChatOnAll()
        {
            ShowChatOn(large);
            foreach (LibraryCard card in cards.Values) ShowChatOn(card);
        }

        static void ShowChatOn(LibraryCard card)
        {
            bool isIt = card.Project != null && card.Project.Id == Chat.Id;
            card.ShowChat(isIt && Chat.IsRunning ? ChatButton.Condition.Works : isIt && Chat.Ready != null && Chat.IsCopied ? ChatButton.Condition.IsReady : ChatButton.Condition.Rests, Chat.Progress, Settings.Shared.ChatLimit);
        }

        void FollowChat()
        {
            ShowChatOnAll();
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
            string title, text;
            Chat.Describe(out title, out text);
            Button done = Ui.Button(Text.Get("Tamam"), Chat.Forget);
            if (Chat.Problem != null) return Notice(Glyph.Warning, title, text, done);
            ChatVideo made = Chat.Ready;
            Button show = Ui.Button(Text.Get("Klasörde Göster"), delegate { ProjectStore.Reveal(Chat.Path); });
            if (!Chat.IsCopied) return Notice(Glyph.Copy, title, text, Ui.Button(Text.Get("Kopyala"), Chat.CopyAgain, "AccentButton"), show, done);
            return Notice(Glyph.Check, title, text + " " + Format.FileSize(made.Bytes) + " · " + made.Width + " × " + made.Height + " · " + made.Fps + " fps", show, done);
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
            if (!AskToDelete(Text.Format("“%@” silinsin mi?", p.Name), described, Store.FolderOf(p), out isForGood)) return;
            if (!Store.Delete(p, isForGood)) ReportKept(isForGood);
            // The keys go on with what is chosen now.
            if (selected != null) selected.Focus();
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
            menu.Items.Add(KadrajApp.ShotItem());
            menu.Items.Add(KadrajApp.ShotKeyItem(this));
            menu.Items.Add(new Separator());
            menu.Items.Add(Ui.MenuItem(Text.Get("Kayıtların Klasörünü Aç"), Store.OpenFolder, Glyph.Folder));
            if (shots.Count > 0) menu.Items.Add(Ui.MenuItem(Text.Get("Görüntülerin Klasörünü Aç"), delegate { ProjectStore.OpenFolder(Kadraj.Shots.ShotStore.Folder); }, Glyph.Folder));
            menu.Items.Add(Ui.MenuItem(Text.Get("Claude'a Bağla…"), delegate { Claude.Introduction.Begin(this); }, Glyph.Wand));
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
            if (!undecided || !IsVisible || willScan) return;
            // A folder in use: mostly the recording that is just being made. One look later is enough, however often this one is asked for.
            willScan = true;
            await Task.Delay(65000);
            willScan = false;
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
                Button discard = Ui.Button(Text.Get("Sil"), delegate { Discard(newest, described); });
                Theme.Paint(discard, ForegroundProperty, Theme.Danger);
                UIElement[] actions = isRecovering
                    ? new UIElement[] { Ui.Middle(new Spinner(16)), Ui.Text(Text.Get("Kurtarılıyor…"), 13.5, null, Theme.Text2) }
                    : new UIElement[] { Ui.Button(Text.Get("Kurtar"), delegate { Recover(newest); }, "AccentButton"), discard };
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
            return Notice(glyph, Ui.Text(title, 14.5, FontWeights.Bold), Ui.Note(detail, 13.5), actions);
        }

        static Border Notice(string glyph, TextBlock title, TextBlock detail, params UIElement[] actions)
        {
            TextBlock icon = Ui.Icon(glyph, 18, glyph == Glyph.Check ? Theme.Good : glyph == Glyph.Warning ? Theme.Warning : null);
            Border sign = Theme.Paint(new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(20), Child = icon }, Border.BackgroundProperty, Theme.Fill);
            Stack row = Ui.Row(12, Ui.Middle(sign), Ui.Stretch(Ui.Middle(Ui.Column(1, title, detail))));
            foreach (UIElement e in actions) row.Children.Add(Ui.Middle((FrameworkElement)e));
            Border b = Ui.Panel(row, 16, 0);
            b.Padding = new Thickness(14, 11, 14, 11);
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
    }
}
