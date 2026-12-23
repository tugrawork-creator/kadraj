using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Editor;
using Kadraj.Highlights;
using Kadraj.Library;
using Kadraj.Models;

namespace Kadraj.Attempts
{
    /// <summary>
    /// "A Thousand Tries": many tries at the same thing become one film in which all of them play at once. The user goes to where
    /// one of them begins, Kadraj finds the others that begin like it, and what it got wrong is put right with a click.
    /// </summary>
    sealed class AttemptsWindow : KadrajWindow
    {
        const double ListWidth = 356, PlaySize = 44, Narrow = 1240;

        /// <summary>Its sign wherever it can be opened</summary>
        public static readonly string Tiles = Glyph.Exists("\uF0E2") ? "\uF0E2" : Glyph.Layout;

        readonly AttemptModel model;
        readonly string folder;
        readonly RecordingEvents events;
        readonly HighlightPictures pictures;
        readonly PreviewPlayer preview;
        readonly ClipPlayer player;
        readonly HighlightStage stage;
        readonly AttemptStrip strip;
        readonly HeadBar bar;
        readonly ToolButton library, begin, end;
        readonly Button play, find, make, clear, cancel;
        readonly Segments speeds;
        readonly TextBlock name, about, time, total, count, film = Ui.Text("", 14, FontWeights.Bold), note = Ui.Note("", 13), state = Ui.Note("", 13);
        readonly ProgressBar progress = new ProgressBar { Maximum = 1, Height = 4 };
        readonly FrameworkElement empty, filmRow, stateRow;
        readonly WrapPanel list = new WrapPanel();
        readonly ScrollViewer scroller;
        readonly List<AttemptTile> tiles = new List<AttemptTile>();
        Job<List<Beginning>> finding;
        Job<Project> making;
        Beginning shown;
        bool isClosed;

        /// <summary>It is a recording of the screen, and long enough for several tries.</summary>
        public static bool CanOpen(Project p)
        {
            return HighlightsWindow.CanOpen(p);
        }

        /// <summary>For the automatic tests</summary>
        public AttemptModel Model { get { return model; } }
        public ClipPlayer Player { get { return player; } }
        public HighlightStage Stage { get { return stage; } }
        public IList<AttemptTile> Shown { get { return tiles.AsReadOnly(); } }
        public bool IsFinding { get { return finding != null; } }
        public bool IsMaking { get { return making != null; } }
        /// <summary>The film that was made last</summary>
        public Guid Made { get; private set; }
        /// <summary>From what that was, see AttemptModel.Key</summary>
        string madeOf;

        public AttemptsWindow(Project recording) : base(Text.Get("Bin Deneme"), ResizeMode.CanResize, Theme.Studio, HeadBar.Room)
        {
            MinWidth = 1000;
            MinHeight = 640;
            Settings.Shared.Place(this, "attempts", 1280, 840);
            folder = ProjectStore.Shared.FolderOf(recording);
            model = new AttemptModel(recording);
            pictures = new HighlightPictures(Path.Combine(folder, recording.Screen.File));
            events = ProjectStore.Shared.EventsOf(recording);
            preview = new PreviewPlayer(folder, events);
            player = new ClipPlayer(preview);

            // Title bar
            library = new ToolButton(Text.Get("Kütüphane"), Glyph.Library, KadrajApp.OpenLibrary) { Height = HeadBar.ToolHeight };
            Ui.Explain(library, Text.Get("Bütün kayıtlarını gösterir"));
            name = Ui.Text("", 15, FontWeights.Bold);
            ShowName(recording);
            about = Ui.Text(Text.Get("Bin Deneme"), 14, null, Theme.Text2);
            make = HeadBar.Main(Text.Get("Filmi Yap"), Glyph.Film, Make, "AccentButton");
            Ui.Explain(make, Text.Get("Bütün denemeleri tek filmde aynı anda oynatır; kaydın olduğu gibi kalır (Enter)"));
            foreach (FrameworkElement e in new FrameworkElement[] { library, make }) Clickable(Ui.Middle(e));
            bar = new HeadBar(Ui.Row(12, library, name, about), null, make)
            {
                Height = HeadBar.Room, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(HeadBar.Edge, 0, CaptionWidth + 16, 0)
            };
            bar.Give(ToolButton.Bare, library);
            Root.Children.Add(bar);
            SizeChanged += delegate { Fit(); };

            // The recording, and what is said about the moment that is seen
            stage = new HighlightStage(recording, preview, player);
            play = Ui.IconButton(Glyph.Play, "", player.Toggle, "AccentButton", 18);
            play.Width = play.Height = PlaySize;
            play.Padding = new Thickness(0);
            Look.SetRadius(play, new CornerRadius(PlaySize / 2));
            AutomationProperties.SetHelpText(play, Text.Get("← ve → ile kayıtta gezinirsin, Shift ile daha hızlı. Virgül ve nokta tek tek kareleri gösterir. ↑ ve ↓ denemelere götürür."));
            time = Ui.Text("", 22, FontWeights.ExtraBold);
            total = Ui.Text("", 15, null, Theme.Text2);
            foreach (TextBlock t in new[] { time, total }) Typography.SetNumeralAlignment(t, FontNumeralAlignment.Tabular);
            begin = new ToolButton(Text.Get("Buradan Başlasın"), Glyph.Add, BeginHere);
            Ui.Explain(begin, Text.Get("Gördüğün yerde bir deneme başlar (I)"));
            end = new ToolButton(Text.Get("Burada Bitsin"), Glyph.Flag, EndHere);
            Ui.Explain(end, Text.Get("Bu deneme gördüğün yerde biter, gerisi filme girmez (O)"));
            find = Ui.Button(Text.Get("Böyle Başlayanları Bul"), Find, "AccentButton", Glyph.Search);
            find.Height = 38;
            Look.SetRadius(find, new CornerRadius(12));
            Ui.Explain(find, Text.Get("Kayıtta gördüğün yer gibi başlayan bütün denemeleri arar (B)"));
            strip = new AttemptStrip(model, player);
            Stack above = Ui.Row(8, play, Ui.Margin(Ui.Middle(Ui.Row(8, time, total)), 6, 0, 0, 0), Ui.Spacer(), Ui.Middle(begin), Ui.Middle(end), Ui.Middle(find));
            FrameworkElement transport = Ui.Column(13 - AttemptStrip.Above, Ui.Margin(above, HighlightStage.Side, 0, HighlightStage.Side, 0), Ui.Margin(strip, HighlightStage.Side - AttemptStrip.Side, 0, HighlightStage.Side - AttemptStrip.Side, 0));
            transport.Margin = new Thickness(0, 0, 0, 14);
            // Whoever came to its buttons with the Tab key goes through the recording from there.
            transport.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                bool isFar = Keyboard.Modifiers == ModifierKeys.Shift;
                if (!e.Handled && (isFar || Keyboard.Modifiers == ModifierKeys.None)) e.Handled = Go(e.Key, isFar);
            };
            Grid well = new Grid();
            well.RowDefinitions.Add(new RowDefinition());
            well.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Border ground = new Border { Background = Theme.Well, CornerRadius = new CornerRadius(Theme.PanelRadius) };
            Grid.SetRowSpan(ground, 2);
            Grid.SetRow(transport, 1);
            foreach (UIElement e in new UIElement[] { ground, stage, transport }) well.Children.Add(e);
            // The light of the picture ends where the well does.
            well.SizeChanged += delegate { well.Clip = new RectangleGeometry(new Rect(well.RenderSize), Theme.PanelRadius, Theme.PanelRadius); };

            // The list
            count = Ui.Text("", 17, FontWeights.ExtraBold, Theme.Text2);
            clear = Ui.IconButton(Glyph.Delete, Text.Get("Listeyi boşalt"), Clear, "IconButton", 14);
            clear.Width = clear.Height = 32;
            Look.SetRadius(clear, new CornerRadius(9));
            Stack head = Ui.Row(8, Ui.Middle(PanelPage.Heading(Text.Get("Denemeler"))), Ui.Middle(count), Ui.Spacer(), clear);
            head.Height = 32;
            head.Margin = new Thickness(18, 14, 14, 8);
            empty = Steps();
            scroller = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = Ui.Margin(list, 12, 0, 8, 12), Focusable = false };
            KeyboardNavigation.SetTabNavigation(list, KeyboardNavigationMode.Once);
            KeyboardNavigation.SetDirectionalNavigation(list, KeyboardNavigationMode.Contained);
            speeds = new Segments(Array.ConvertAll(AttemptModel.Speeds, s => Format.Factor(s)), 0);
            for (int i = 0; i < AttemptModel.Speeds.Length; i++)
                speeds.Explain(i, i == 0 ? Text.Get("Denemeler olduğu hızda oynar") : Text.Format("Denemeler %@ hızda oynar", Format.Factor(AttemptModel.Speeds[i])));
            AutomationProperties.SetName(speeds, Text.Get("Filmin hızı"));
            speeds.Changed += delegate(int i) { model.Speed = AttemptModel.Speeds[i]; };
            film.TextWrapping = note.TextWrapping = TextWrapping.Wrap;
            Typography.SetNumeralAlignment(film, FontNumeralAlignment.Tabular);
            filmRow = Foot(Ui.Column(10, speeds, Ui.Column(2, film, note)));
            AutomationProperties.SetLabeledBy(progress, state);
            cancel = Ui.Button(Text.Get("Vazgeç"), Cancel);
            cancel.Height = 32;
            Look.SetRadius(cancel, new CornerRadius(10));
            stateRow = Foot(Ui.Column(10, Ui.Row(8, Ui.Stretch(Ui.Middle(state)), cancel), progress));
            DockPanel side = new DockPanel();
            DockPanel.SetDock(head, Dock.Top);
            DockPanel.SetDock(stateRow, Dock.Bottom);
            DockPanel.SetDock(filmRow, Dock.Bottom);
            foreach (UIElement e in new UIElement[] { head, stateRow, filmRow }) side.Children.Add(e);
            Grid rest = new Grid();
            rest.Children.Add(scroller);
            rest.Children.Add(empty);
            side.Children.Add(rest);
            Border listPanel = Theme.Paint(new Border { CornerRadius = new CornerRadius(Theme.PanelRadius), Child = side, Width = ListWidth, Margin = new Thickness(Theme.Gap, 0, 0, 0) }, Border.BackgroundProperty, Theme.Card);

            Grid workspace = new Grid { Margin = new Thickness(HeadBar.Edge, HeadBar.Room, HeadBar.Edge, HeadBar.Edge) };
            workspace.ColumnDefinitions.Add(new ColumnDefinition());
            workspace.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(listPanel, 1);
            workspace.Children.Add(well);
            workspace.Children.Add(listPanel);
            Root.Children.Add(workspace);

            model.Changed += Update;
            player.Moved += ShowTime;
            player.Changed += ShowTime;
            pictures.Added += delegate { foreach (AttemptTile t in tiles) t.Renew(pictures); };
            strip.Sought += at => player.Seek(PlaceOf(at));
            ProjectStore.Shared.Renamed += OnRenamed;
            ProjectStore.Shared.Deleted += OnDeleted;
            PreviewKeyDown += delegate(object sender, KeyEventArgs e) { e.Handled = React(e.Key, Keyboard.Modifiers, IsHeld(e)); };
            Loaded += delegate { Focus(); };
            Activated += delegate { LookAgain(); };
            // A recording that begins hides all windows of Kadraj. Then nothing is to be looked for or played.
            IsVisibleChanged += delegate
            {
                if (IsVisible || isClosed) return;
                player.Pause();
                StopFinding();
            };
            Closed += delegate { OnClosed(); };
            player.Show(recording, 0, false);
            Update();
        }

        static Border Foot(UIElement content)
        {
            return Theme.Paint(new Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(18, 14, 18, 16), Child = content }, Border.BorderBrushProperty, Theme.Line);
        }

        /// <summary>What to do here, as long as there is nothing in the list</summary>
        static FrameworkElement Steps()
        {
            Stack all = Ui.Column(16);
            string[] steps =
            {
                Text.Get("Kayıtta bir denemenin başladığı yere git."),
                Text.Get("“Böyle Başlayanları Bul”a bas. Kadraj öbür denemeleri kendisi bulur."),
                Text.Get("Filmi yap: hepsi aynı anda başlar, ölenler söner, son deneme ekranı kaplar.")
            };
            for (int i = 0; i < steps.Length; i++)
            {
                NumberSign sign = new NumberSign { VerticalAlignment = VerticalAlignment.Top };
                sign.Show(i + 1, false);
                TextBlock t = Ui.Text(steps[i], 14);
                t.TextWrapping = TextWrapping.Wrap;
                t.LineHeight = 20;
                all.Children.Add(Ui.Row(12, sign, Ui.Stretch(Ui.Margin(t, 0, 2, 0, 0))));
            }
            TextBlock how = Ui.Text(Text.Get("Kaç kere denedin?"), 20, FontWeights.ExtraBold);
            TextBlock last = Ui.Note(Text.Get("Bulamazsa başlangıçları tek tek de ekleyebilirsin. Her şey bu bilgisayarda kalıyor."), 13);
            return Ui.Margin(Ui.Column(18, how, all, last), 18, 14, 22, 18);
        }

        void Fit()
        {
            int words = ActualWidth < Narrow ? ToolButton.Bare : ToolButton.Whole;
            begin.Words = end.Words = words;
            const double between = 12;
            double taken = library.WidthWith(ToolButton.Bare) + between + 16 + HeadBar.WidthOf(AutomationProperties.GetName(make)), own = between + ToolButton.WidthOf(about.Text, about.FontSize);
            double free = ActualWidth - bar.Margin.Left - bar.Margin.Right - taken;
            name.MaxWidth = Math.Max(120, Math.Min(640, free - own));
            bar.UpdateLayout();             // it reckons with the widths of now
            bar.MakeRoom();
        }

        // ------------------------------------------------------------------ Times

        /// <summary>What is seen now, in seconds of the recording</summary>
        double Now { get { return model.Recording.TimeMap.SourceTime(player.Time); } }

        /// <summary>Where a second of the recording is in what is played. Between two pictures the later one is meant.</summary>
        double PlaceOf(double at)
        {
            return model.Recording.TimeMap.NearestOutputTime(at);
        }

        void ShowTime()
        {
            time.Text = Format.Clock(player.Time);
            total.Text = "/ " + Format.Clock(Math.Round(player.Duration));
            Beginning now = model.At(Now);
            if (now != shown)
            {
                shown = now;
                strip.Shown = now;
                ShowTiles();
            }
            string sign = player.IsPlaying ? Glyph.Pause : Glyph.Play;
            TextBlock seen = (TextBlock)play.Content;
            // While it plays this is called with every picture.
            if (seen.Text == sign && !string.IsNullOrEmpty(play.ToolTip as string)) return;
            seen.Text = sign;
            Ui.Tip(play, player.IsPlaying ? Text.Get("Duraklat (Boşluk)") : Text.Get("Oynat (Boşluk)"));
        }

        // ------------------------------------------------------------------ What the user does

        /// <summary>All that begin like what is seen now.</summary>
        public void Find()
        {
            if (finding != null || making != null) return;
            player.Pause();
            double example = Now, duration = model.Recording.Duration;
            string path = Path.Combine(folder, model.Recording.Screen.File);
            finding = new Job<List<Beginning>>("Attempts", (cancel, tell) => AttemptFinder.Find(path, duration, example, done => tell(0, done), cancel), delegate(List<Beginning> found, Exception problem)
            {
                finding = null;
                if (problem != null)
                {
                    if (!(problem is UserException)) CrashLog.Write(problem);
                    Update();
                    stage.Tell(stage.Notice(Glyph.Warning, Text.Get("Denemeler aranamadı"), UserException.Describe(problem, Text.Get("Beklenmedik bir sorun oluştu"))), 12);
                    return;
                }
                model.Add(found);
                if (found.Count < 2)
                    stage.Tell(stage.Notice(Glyph.Info, Text.Get("Böyle başlayan başka yer bulunamadı"), Text.Get("Denemenin tam başladığı ana gidip yeniden dene ya da başlangıçları tek tek ekle.")), 12);
                else stage.Tell(stage.Notice(Glyph.Check, Text.Format("%lld deneme bulundu", found.Count), Text.Get("Yanlış olan varsa yuvarlağına tıklayıp çıkar.")), 7);
            });
            finding.Changed += ShowWork;
            ShowWork();
        }

        void StopFinding()
        {
            if (finding == null) return;
            finding.Cancel();
            finding = null;
            ShowWork();
        }

        void Cancel()
        {
            bool had = cancel.IsKeyboardFocused;
            StopFinding();
            if (making != null) making.Cancel();
            making = null;
            ShowWork();
            // The button is gone now.
            if (had) play.Focus();
        }

        void BeginHere()
        {
            if (making == null) model.Begin(Now);
        }

        void EndHere()
        {
            if (making == null) model.End(Now);
        }

        void Clear()
        {
            if (making != null || model.Beginnings.Count == 0) return;
            if (Dialog.Ask(this, Text.Get("Liste boşaltılsın mı?"), Text.Get("Bulunan ve eklediğin bütün başlangıçlar listeden çıkar. Kaydına bir şey olmaz."), new[] { Text.Get("Boşalt"), Text.Get("Vazgeç") }, 1, 0) != 0) return;
            model.Clear();
            play.Focus();
        }

        void Choose(Beginning b, bool plays)
        {
            player.Show(model.Recording, PlaceOf(b.At), plays);
        }

        void Step(int way)
        {
            IList<Beginning> all = model.Beginnings;
            // Where they are in what is played: all that lie in a part that the user has cut out are at the same place there.
            double now = player.Time;
            // Back goes to where this one begins, and only from there to the one before.
            Beginning next = way > 0 ? all.FirstOrDefault(b => PlaceOf(b.At) > now + 0.05) : all.LastOrDefault(b => PlaceOf(b.At) < now - (player.IsPlaying ? 1 : 0.05));
            if (next == null) return;
            Choose(next, player.IsPlaying);
            AttemptTile tile = tiles.Find(t => t.Beginning == next);
            if (tile != null) tile.BringIntoView();
        }

        void OpenMenu(AttemptTile tile)
        {
            Beginning b = tile.Beginning;
            ContextMenu menu = new ContextMenu { PlacementTarget = tile };
            foreach (MenuItem i in ItemsFor(b)) menu.Items.Add(i);
            menu.IsOpen = true;
        }

        public IEnumerable<MenuItem> ItemsFor(Beginning b)
        {
            yield return Ui.MenuItem(b.IsOut ? Text.Get("Filme Girsin") : Text.Get("Filme Girmesin"), delegate { model.Leave(b, !b.IsOut); }, b.IsOut ? Glyph.Check : Glyph.Hide);
            yield return Ui.MenuItem(Text.Get("Burada Yeni Deneme Başlamıyor"), delegate { model.Remove(b); }, Glyph.Delete, Text.Get("Sil"));
        }

        // ------------------------------------------------------------------ The film

        public void Make()
        {
            if (making != null || finding != null || !model.CanMake) return;
            player.Pause();
            ProjectStore store = ProjectStore.Shared;
            Project recording = Json.Copy(model.Recording);
            RecordingEvents own = store.EventsOf(recording);
            List<Attempt> attempts = model.InFilm;
            string root = store.Root, key = model.Key + Json.Write(Json.From(recording));
            // The same film is not made a second time.
            Project same = key == madeOf ? store.Projects.Find(p => p.Id == Made) : null;
            if (same != null)
            {
                TellMade(same);
                return;
            }
            making = new Job<Project>("Attempts film", (cancel, tell) => AttemptFilm.Make(recording, own, folder, attempts, root, done => tell(0, done), cancel), delegate(Project done, Exception problem)
            {
                making = null;
                ShowWork();
                if (problem != null)
                {
                    if (!(problem is UserException)) CrashLog.Write(problem);
                    string title = Text.Get("Film yapılamadı"), reason = UserException.Describe(problem, Text.Get("Beklenmedik bir sorun oluştu"));
                    if (IsVisible) Dialog.Tell(this, title, reason);
                    // Something is being recorded: a dialog would lie on top of the game.
                    else stage.Tell(stage.Notice(Glyph.Warning, title, reason), 12);
                    return;
                }
                store.Reload();
                Made = done.Id;
                madeOf = key;
                TellMade(store.Projects.Find(p => p.Id == done.Id) ?? done);
            }, delegate { store.Reload(); });
            making.Changed += ShowWork;
            ShowWork();
        }

        void TellMade(Project done)
        {
            Func<EditorWindow> open = delegate
            {
                Project there = ProjectStore.Shared.Projects.Find(p => p.Id == done.Id);
                if (there == null) return null;
                player.Pause();
                return KadrajApp.OpenEditor(there);
            };
            Button watch = Ui.Button(Text.Get("İzle"), delegate { open(); }), export = Ui.Button(Text.Get("Dışa Aktar"), delegate
            {
                EditorWindow editor = open();
                if (editor != null) editor.ExportSoon();
            }, "AccentButton");
            stage.Tell(stage.Notice(Glyph.Check, Text.Get("Filmin kütüphanende"), done.Name, watch, export), 0);
        }

        // ------------------------------------------------------------------ What is seen

        void Update()
        {
            shown = model.At(Now);
            strip.Shown = shown;
            ShowTiles();
            WantPictures();
            ShowWork();
        }

        void ShowTiles()
        {
            IList<Beginning> all = model.Beginnings;
            if (tiles.Count != all.Count)
            {
                while (tiles.Count > all.Count) tiles.RemoveAt(tiles.Count - 1);
                while (tiles.Count < all.Count) tiles.Add(MakeTile());
                Ui.SetChildren(list, tiles.ToArray());
            }
            for (int i = 0; i < all.Count; i++)
            {
                Attempt a = model.Of(all[i]);
                tiles[i].Show(all[i], a, model.UntilOf(all[i]), all[i] == shown);
                tiles[i].Renew(pictures);
            }
        }

        AttemptTile MakeTile()
        {
            AttemptTile tile = new AttemptTile();
            tile.Chosen += delegate { Choose(tile.Beginning, true); };
            tile.Ticked += delegate(bool isIn) { model.Leave(tile.Beginning, !isIn); };
            tile.Removed += delegate
            {
                int i = tiles.IndexOf(tile);
                model.Remove(tile.Beginning);
                // The keyboard stays in the list as long as there is one.
                if (tiles.Count > 0) tiles[Math.Min(i, tiles.Count - 1)].Circle.Focus();
                else play.Focus();
            };
            tile.MouseRightButtonUp += delegate(object sender, MouseButtonEventArgs e)
            {
                e.Handled = true;
                OpenMenu(tile);
            };
            return tile;
        }

        void WantPictures()
        {
            // A picture may be of a moment nearby, but not of another try.
            const double edge = 0.02;
            List<Clip> kept = new List<Clip>();
            foreach (Beginning b in model.Beginnings)
            {
                double until = model.UntilOf(b);
                foreach (Clip c in model.Recording.Clips)
                {
                    double from = Math.Max(b.At, c.SourceStart) + edge, to = Math.Min(until, c.SourceEnd) - edge;
                    if (to > from) kept.Add(new Clip { SourceStart = from, SourceEnd = to });
                }
            }
            pictures.Want(tiles.Select(t => t.At), kept);
        }

        /// <summary>What can be done now, what is being done, and what the film will be</summary>
        void ShowWork()
        {
            int beginnings = model.Beginnings.Count, n = model.Attempts.Count;
            Job job = (Job)finding ?? making;
            Ui.Show(empty, beginnings == 0);
            Ui.Show(scroller, beginnings > 0);
            Ui.Show(clear, beginnings > 0);
            count.Text = n > 0 ? n.ToString(Text.Culture) : "";
            clear.IsEnabled = speeds.IsEnabled = list.IsEnabled = making == null;
            begin.IsEnabled = end.IsEnabled = making == null;
            find.IsEnabled = job == null;
            // Only what comes next is bright.
            Style look = Theme.Style(beginnings < 2 ? "AccentButton" : "Button");
            if (find.Style != look) find.Style = look;
            make.IsEnabled = job == null && model.CanMake;
            Ui.Show(stateRow, job != null);
            if (job != null)
            {
                string percent = Text.Percent(Math.Floor(job.Progress * 100) / 100);
                state.Text = finding != null ? Text.Format("Denemeler aranıyor… %@", percent) : Text.Format("Film yapılıyor… %@", percent);
                progress.Value = job.Progress;
            }
            Ui.Show(filmRow, beginnings > 0 && job == null);
            film.Text = !model.CanMake ? Text.Get("Film için en az iki deneme gerekiyor") : Text.Format("Film %@ sürecek", Format.Length(model.Length));
            note.Text = !model.CanMake ? "" : model.HasLongEnd ? Text.Get("Son deneme kaydın sonuna kadar sürüyor. Başardığın yere gidip “Burada Bitsin”e bas.")
                : n > AttemptPlan.Most ? Text.Format("Filme son %lld deneme girer.", AttemptPlan.Most) : "";
            Ui.Show(note, note.Text.Length > 0);
        }

        // ------------------------------------------------------------------ Keyboard

        /// <summary>True if the key means something here.</summary>
        /// <param name="isHeld">It went down some time ago, and repeats itself.</param>
        public bool React(Key key, ModifierKeys modifiers, bool isHeld = false)
        {
            bool shift = modifiers == ModifierKeys.Shift;
            if (modifiers != ModifierKeys.None && !shift || IsForControl(key)) return false;
            switch (key)
            {
                case Key.Space:
                    if (!isHeld) player.Toggle();
                    break;
                case Key.Enter:
                    if (!isHeld) Make();
                    break;
                case Key.OemComma:
                case Key.OemPeriod:
                    // For the very picture with which it begins
                    player.Pause();
                    player.Seek(player.Time + (key == Key.OemComma ? -1 : 1) / 30.0);
                    break;
                case Key.B:
                    if (!isHeld) Find();
                    break;
                case Key.I:
                    if (!isHeld) BeginHere();
                    break;
                case Key.O:
                    if (!isHeld) EndHere();
                    break;
                case Key.Delete:
                    if (isHeld || shown == null || making != null) return false;
                    model.Remove(shown);
                    break;
                default: return Go(key, shift);
            }
            return true;
        }

        /// <summary>The keys that go through the recording. True if it is one of them.</summary>
        bool Go(Key key, bool isFar)
        {
            double step = isFar ? 5 : 1;
            switch (key)
            {
                case Key.Left: player.Seek(player.Time - step); break;
                case Key.Right: player.Seek(player.Time + step); break;
                case Key.Home: player.Seek(0); break;
                case Key.End: player.Seek(player.Duration); break;
                case Key.Up: Step(-1); break;
                case Key.Down: Step(1); break;
                default: return false;
            }
            return true;
        }

        // ------------------------------------------------------------------ The recording

        /// <summary>It may have been changed in the editor meanwhile.</summary>
        void LookAgain()
        {
            if (isClosed) return;
            // Whoever comes straight from there is faster than it is saved.
            KadrajApp.SaveEditors();
            Follow();
        }

        void Follow()
        {
            if (isClosed) return;
            Project latest = ProjectStore.Shared.Latest(model.Recording);
            ShowName(latest);
            if (Json.Same(latest, model.Recording)) return;
            double now = Now;
            events.LoadText(latest, folder);
            model.Recording = latest;
            player.Show(latest, PlaceOf(now), false);
        }

        void ShowName(Project p)
        {
            name.Text = p.Name;
            name.ToolTip = p.Name;
        }

        void OnRenamed(Project p)
        {
            if (p.Id == model.Recording.Id) Follow();
        }

        /// <summary>The folder moves as soon as this returns: all files have to be closed by then.</summary>
        void OnDeleted(Project p)
        {
            if (p.Id == Made) stage.Quiet();
            if (p.Id != model.Recording.Id) return;
            EndJobs();
            Close();
        }

        void EndJobs()
        {
            foreach (Job job in new Job[] { finding, making })
            {
                if (job == null) continue;
                job.Cancel();
                job.Wait(10000);
            }
            finding = null;
            making = null;
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            base.OnClosing(e);
            if (e.Cancel || making == null) return;
            e.Cancel = Dialog.Ask(this, Text.Get("Film henüz bitmedi"), Text.Get("Pencereyi kapatırsan film yarım kalır ve silinir."), new[] { Text.Get("Durdur ve Kapat"), Text.Get("Vazgeç") }, 1, 0) != 0;
        }

        void OnClosed()
        {
            isClosed = true;
            ProjectStore.Shared.Renamed -= OnRenamed;
            ProjectStore.Shared.Deleted -= OnDeleted;
            EndJobs();
            pictures.Dispose();
            preview.Dispose();
        }
    }
}
