using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Kadraj.App;
using Kadraj.Claude;
using Kadraj.Design;
using Kadraj.Editor;
using Kadraj.Library;
using Kadraj.Media;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Highlights
{
    /// <summary>
    /// The best moments of a recording, the best one first. Whatever is looked at becomes a clip with one click: in the library,
    /// or on the clipboard and small enough for Discord. The recording itself stays as it is.
    /// </summary>
    sealed class HighlightsWindow : KadrajWindow
    {
        const double ListWidth = 374, PlaySize = 46;
        /// <summary>Whoever has recorded less than that has seen it all (seconds).</summary>
        const double Least = 30;
        /// <summary>A star. In both sets of signs that Windows has had.</summary>
        public const string Star = "\uE735";

        readonly string folder;
        readonly RecordingEvents events;
        readonly HighlightModel model;
        readonly HighlightSearch search;
        readonly HighlightPictures pictures;
        readonly PreviewPlayer preview;
        readonly ClipPlayer player;
        readonly HighlightStage stage;
        readonly ClipStrip strip;
        readonly PulseStrip pulse;
        readonly ShapeRail shapes;
        readonly HeadBar bar;
        readonly ToolButton library;
        readonly Button play, make, copy, summary, together, clear;
        readonly TextBlock name, about, time, total, count, chosen, state = Ui.Note("", 13);
        readonly ProgressBar progress;
        readonly FrameworkElement order, pick, chosenRow, stateRow, transport, edges, hint, listPanel;
        readonly StackPanel list = new StackPanel();
        readonly ScrollViewer scroller;
        readonly List<HighlightCard> cards = new List<HighlightCard>();
        readonly TextBlock chatState = Ui.Text("", 13, null, Theme.Text2);
        /// <summary>What was made already since Kadraj was started: what is seen → which clip it is in the library, and what that one looked like</summary>
        static readonly Dictionary<string, KeyValuePair<Guid, string>> made = new Dictionary<string, KeyValuePair<Guid, string>>();
        /// <summary>The clips of a single moment that were made here, and where that one is (seconds of the recording)</summary>
        readonly Dictionary<Guid, double> clipped = new Dictionary<Guid, double>();
        /// <summary>What was made of the same film before, whatever that is</summary>
        readonly List<Project> relatives;
        HighlightReport taken;
        bool wasRunning;
        string lastProblem;
        /// <summary>Whoever changes something decides what is seen next.</summary>
        bool isChanging;
        Job<Project> making;
        Job<Crop> looking;
        bool hasLooked, wasPlaying, isClosed;
        /// <summary>The clip that is on its way to the clipboard; and whether it is told already how far it is</summary>
        Guid copied;
        bool tellsProgress;
        /// <summary>What was said last about the clipboard. It is not true any more as soon as something else is copied.</summary>
        UIElement chatNews;
        /// <summary>What was said last about a clip that was made, and which one that is</summary>
        KeyValuePair<Guid, UIElement> clipNews;
        string saying;
        /// <summary>Clips that are being made, also those whose windows were closed since</summary>
        static int makingCount;

        /// <summary>It is long enough for having best moments, and more than somebody who talks to a camera.</summary>
        public static bool CanOpen(Project p)
        {
            return p.OutputDuration >= Least && !p.Screen.IsCamera;
        }

        /// <summary>For the automatic tests</summary>
        public HighlightModel Model { get { return model; } }
        public HighlightSearch Search { get { return search; } }
        public HighlightPictures Pictures { get { return pictures; } }
        public ClipPlayer Player { get { return player; } }
        public PreviewPlayer Preview { get { return preview; } }
        public HighlightStage Stage { get { return stage; } }
        public ClipStrip Strip { get { return strip; } }
        public PulseStrip Pulse { get { return pulse; } }
        public ShapeRail Shapes { get { return shapes; } }
        public IList<HighlightCard> Cards { get { return cards.AsReadOnly(); } }
        public bool IsMaking { get { return making != null; } }

        /// <summary>It says how the last copy for a chat has ended.</summary>
        public bool TellsOfCopy { get { return copied != Guid.Empty && copied == ChatCopy.Shared.Id; } }

        /// <summary>A clip is not in the library yet. Its window may be closed already.</summary>
        public static bool IsAnyMaking { get { return makingCount > 0; } }

        public HighlightsWindow(Project recording) : base(Text.Get("En İyi Anlar"), ResizeMode.CanResize, Theme.Studio, HeadBar.Room)
        {
            MinWidth = 1000;
            MinHeight = 640;
            Settings.Shared.Place(this, "highlights", 1280, 840);
            folder = ProjectStore.Shared.FolderOf(recording);
            model = new HighlightModel(recording) { SpokenAt = SpokenAt };
            relatives = ProjectStore.Shared.Projects.Where(p => HighlightClips.IsOfSameFilm(p, recording)).ToList();
            search = new HighlightSearch(recording, folder);
            pictures = new HighlightPictures(Path.Combine(folder, recording.Screen.File));
            events = ProjectStore.Shared.EventsOf(recording);
            preview = new PreviewPlayer(folder, events);
            player = new ClipPlayer(preview);

            // Title bar
            library = new ToolButton(Text.Get("Kütüphane"), Glyph.Library, KadrajApp.OpenLibrary) { Height = HeadBar.ToolHeight };
            Ui.Explain(library, Text.Get("Bütün kayıtlarını gösterir"));
            name = Ui.Text("", 15, FontWeights.Bold);
            ShowName(recording);
            copy = HeadBar.Main(Text.Get("Discord için Kopyala"), Glyph.Copy, Copy, "Button");
            Ui.Explain(copy, Text.Get("Discord'a sığacak kadar küçültüp panoya koyar; klip kütüphanene de eklenir (Ctrl+C)"));
            make = HeadBar.Main(Text.Get("Klip Yap"), Glyph.Film, Make, "AccentButton");
            Ui.Explain(make, Text.Get("Klibi gördüğün hâliyle kütüphanene ekler; kaydın olduğu gibi kalır (Enter)"));
            foreach (FrameworkElement e in new FrameworkElement[] { library, copy, make }) Clickable(Ui.Middle(e));
            about = OnLineOf(name, Ui.Text(Text.Get("En İyi Anlar"), 14, null, Theme.Text2));
            bar = new HeadBar(Ui.Row(12, library, name, about), null, Ui.Row(8, copy, make))
            {
                Height = HeadBar.Room, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(HeadBar.Edge, 0, CaptionWidth + 16, 0)
            };
            bar.Give(ToolButton.Bare, library);
            Root.Children.Add(bar);
            SizeChanged += delegate
            {
                // In a low window the clip needs the room more than the pulse does.
                pulse.Height = ActualHeight < 720 ? PulseStrip.Low : PulseStrip.Tall;
                FitBar();
            };

            // Which shape the clip gets
            shapes = new ShapeRail();
            shapes.Changed += delegate(int i)
            {
                Change(delegate { model.Shape = (ClipShape)i; }, () => player.Time, player.IsPlaying);
                LookForFace();
            };
            shapes.FaceChanged += on => Change(delegate { model.ShowsFace = on; }, () => player.Time, player.IsPlaying);

            // The clip
            stage = new HighlightStage(recording, preview, player);
            play = Ui.IconButton(Glyph.Play, "", player.Toggle, "AccentButton", 18);
            play.Width = play.Height = PlaySize;
            play.Padding = new Thickness(0);
            Look.SetRadius(play, new CornerRadius(PlaySize / 2));
            time = Ui.Text("", 22, FontWeights.ExtraBold);
            total = Ui.Text("", 15, null, Theme.Text2);
            foreach (TextBlock t in new[] { time, total }) Typography.SetNumeralAlignment(t, FontNumeralAlignment.Tabular);
            OnLineOf(time, total);
            edges = Ui.GivesWay(OnLineOf(time, Ui.Text(Text.Get("Uçlarından çekerek klibi uzat ya da kısalt"), 13, null, Theme.Text2)), 1);
            strip = new ClipStrip(model, player, pictures);
            string keys = Text.Get("← ve → ile klipte gezinirsin. I: klip gördüğün yerden başlasın. O: orada bitsin. Shift+I ve Shift+O klibi birer saniye uzatır.");
            Ui.Explain(strip, keys);
            // The film itself cannot be reached with the keys, and its keys work everywhere in the window.
            AutomationProperties.SetHelpText(play, keys);
            transport = Ui.Column(13 - ClipStrip.Above, Ui.Margin(Ui.Row(14, play, Ui.Middle(Ui.Row(8, time, total)), Ui.Spacer(), edges), HighlightStage.Side, 0, HighlightStage.Side, 0),
                Ui.Margin(strip, HighlightStage.Side - ClipStrip.Side, 0, HighlightStage.Side - ClipStrip.Side, 0));
            transport.Margin = new Thickness(0, 0, 0, 14);
            // Whoever came to its button with the Tab key goes through the clip from there.
            transport.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                bool isFar = Keyboard.Modifiers == ModifierKeys.Shift;
                if (!e.Handled && (isFar || Keyboard.Modifiers == ModifierKeys.None)) e.Handled = Go(e.Key, isFar);
            };
            Grid well = new Grid { Margin = new Thickness(Theme.Gap, 0, 0, 0) };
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
            TextBlock heading = PanelPage.Heading(Text.Get("Anlar"));
            order = OnLineOf(heading, Ui.Text(Text.Get("en iyisi üstte"), 13, null, Theme.Text2));
            pick = Ui.GivesWay(OnLineOf(heading, Ui.Text(Text.Get("birleştirmek için seç"), 13, null, Theme.Text2)), 1);
            Stack head = Ui.Row(8, heading, count, order, Ui.Spacer(), pick);
            summary = PanelPage.Wide("", Glyph.Wand, Summarize);
            chosen = Ui.Text("", 14, FontWeights.Bold);
            Typography.SetNumeralAlignment(chosen, FontNumeralAlignment.Tabular);
            together = Ui.Button(Text.Get("Hepsini İzle"), delegate { Change(model.Join, () => 0, true); });
            together.Height = 30;
            Look.SetRadius(together, new CornerRadius(9));
            clear = Ui.IconButton(Glyph.Close, Text.Get("Seçimi temizle (Esc)"), delegate { Change(model.TickNone, () => 0, false); }, "IconButton", 12);
            clear.Width = clear.Height = 30;
            Look.SetRadius(clear, new CornerRadius(9));
            chosenRow = Theme.Paint(new Border { Height = summary.Height, CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 0, 4, 0), Child = Ui.Row(4, Ui.Stretch(chosen), together, clear) }, Border.BackgroundProperty, Theme.Fill);
            progress = new ProgressBar { Maximum = 1, Height = 4 };
            AutomationProperties.SetLabeledBy(progress, state);
            // At the foot: when it goes, nothing moves away under the mouse.
            stateRow = Theme.Paint(new Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(18, 12, 22, 16), Child = Ui.Column(8, state, progress) }, Border.BorderBrushProperty, Theme.Line);
            // The words about the circles stand above the first of them.
            Stack above = Ui.Column(14, summary, chosenRow, head);
            above.Margin = new Thickness(18, 16, 22, 9);
            TextBlock more = Ui.Note(Text.Get("Gözden kaçan bir yer mi var? Aşağıdaki nabızda oraya tıkla."), 13);
            more.TextAlignment = TextAlignment.Center;
            more.MaxWidth = 250;
            hint = Ui.Margin(more, 0, 16, 0, 8);
            scroller = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = Ui.Margin(Ui.Column(0, list, hint), 8, 0, 12, 12), Focusable = false };
            // One stop for the Tab key. Inside of it the arrows go from circle to circle.
            KeyboardNavigation.SetTabNavigation(list, KeyboardNavigationMode.Once);
            KeyboardNavigation.SetDirectionalNavigation(list, KeyboardNavigationMode.Contained);
            // Cards that have been scrolled up go under something.
            FrameworkElement seam = PanelPage.Divider();
            seam.Opacity = 0;
            scroller.ScrollChanged += delegate { seam.Opacity = scroller.VerticalOffset > 0 ? 1 : 0; };
            DockPanel side = new DockPanel();
            DockPanel.SetDock(above, Dock.Top);
            DockPanel.SetDock(seam, Dock.Top);
            DockPanel.SetDock(stateRow, Dock.Bottom);
            side.Children.Add(above);
            side.Children.Add(seam);
            side.Children.Add(stateRow);
            side.Children.Add(scroller);
            listPanel = Surface(side);
            listPanel.Width = ListWidth;
            listPanel.Margin = new Thickness(Theme.Gap, 0, 0, 0);

            // The whole recording. Its name is as wide as what lies above it.
            pulse = new PulseStrip(model, player);
            TextBlock pulseName = Ui.Text(Text.Get("Kaydın nabzı"), 13, null, Theme.Text2);
            pulseName.TextAlignment = TextAlignment.Center;
            pulseName.TextWrapping = TextWrapping.Wrap;
            pulseName.HorizontalAlignment = HorizontalAlignment.Center;
            pulseName.MaxWidth = 80;
            Stack label = Ui.Middle(Ui.Column(8, new Beat(38, false), pulseName));
            label.Width = ShapeRail.Wide;
            Border below = Surface(Ui.Row(0, label, Ui.Stretch(pulse)));
            below.Margin = new Thickness(0, Theme.Gap, 0, 0);

            Grid workspace = new Grid { Margin = new Thickness(HeadBar.Edge, HeadBar.Room, HeadBar.Edge, HeadBar.Edge) };
            workspace.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            workspace.ColumnDefinitions.Add(new ColumnDefinition());
            workspace.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            workspace.RowDefinitions.Add(new RowDefinition());
            workspace.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetColumn(well, 1);
            Grid.SetColumn(listPanel, 2);
            Grid.SetRow(below, 1);
            Grid.SetColumnSpan(below, 3);
            foreach (UIElement e in new UIElement[] { shapes, well, listPanel, below }) workspace.Children.Add(e);
            Root.Children.Add(workspace);

            model.Changed += OnModel;
            search.Changed += OnSearch;
            player.Moved += ShowTime;
            player.Changed += ShowTime;
            pictures.Added += RenewPictures;
            strip.WantsPictures += WantPictures;
            strip.Sought += player.Seek;
            strip.Held += OnHeld;
            strip.Stretched += OnStretched;
            pulse.Chosen += Choose;
            pulse.Asked += LookAt;
            stage.NewsSeen += OnNewsSeen;
            ChatCopy.Shared.Changed += FollowChat;
            ProjectStore.Shared.Renamed += OnRenamed;
            ProjectStore.Shared.Deleted += OnDeleted;
            PreviewKeyDown += delegate(object sender, KeyEventArgs e) { e.Handled = React(e.Key, Keyboard.Modifiers, e.IsRepeat); };
            Loaded += delegate { Focus(); };
            Activated += delegate { LookAgain(); };
            IsVisibleChanged += delegate { OnVisible(); };
            Closed += delegate { OnClosed(); };
            OnSearch();
            OnModel();
            ShowTime();
        }

        /// <summary>Smaller letters on one line with the larger ones beside them, not in their middle</summary>
        static TextBlock OnLineOf(TextBlock larger, TextBlock smaller)
        {
            smaller.Margin = new Thickness(0, 2 * (larger.FontSize - smaller.FontSize) * (Theme.Font.Baseline - Theme.Font.LineSpacing / 2), 0, 0);
            return smaller;
        }

        /// <summary>
        /// The name of the recording gets what the rest of the title bar leaves. Where that is little, it does not share it with
        /// the name of the window.
        /// </summary>
        void FitBar()
        {
            const double between = 12, enough = 240;
            double taken = library.WidthWith(ToolButton.Bare) + between + 16 + 8 + HeadBar.WidthOf(AutomationProperties.GetName(copy)) + HeadBar.WidthOf(AutomationProperties.GetName(make));
            double free = ActualWidth - bar.Margin.Left - bar.Margin.Right - taken, own = between + ToolButton.WidthOf(about.Text, about.FontSize);
            bool hasRoom = free - own >= enough;
            Ui.Show(about, hasRoom);
            name.MaxWidth = Math.Max(120, Math.Min(640, hasRoom ? free - own : free));
            bar.UpdateLayout();             // it reckons with the widths of now
            bar.MakeRoom();
        }

        static Border Surface(UIElement content)
        {
            return Theme.Paint(new Border { CornerRadius = new CornerRadius(Theme.PanelRadius), Child = content }, Border.BackgroundProperty, Theme.Card);
        }

        // ------------------------------------------------------------------ What is looked at

        /// <summary>Changes something about what is looked at, and shows it from there.</summary>
        void Change(Action change, Func<double> time, bool plays)
        {
            isChanging = true;
            change();
            isChanging = false;
            if (player.Clip == model.Clip) return;
            stage.Forget();
            player.Show(model.Clip, model.Clip == null ? 0 : time(), plays);
        }

        void OnModel()
        {
            if (!isChanging && player.Clip != model.Clip) player.Show(model.Clip, player.Time, player.IsPlaying);
            UpdateList();
            UpdateWork();
        }

        /// <summary>Whoever clicks on a moment wants to see it.</summary>
        void Choose(Highlight h)
        {
            Change(delegate { model.Select(h); }, () => 0, true);
            if (player.Clip != null && !(player.IsPlaying && player.Time < 0.5)) player.Show(model.Clip, 0, true);
            ShowCard();
        }

        /// <summary>The card of what is looked at may be outside of what is seen of the list.</summary>
        void ShowCard()
        {
            int at = model.Moments.IndexOf(model.Selected);
            if (at < 0 || at >= cards.Count) return;
            scroller.UpdateLayout();        // it may be new
            cards[at].BringIntoView(new Rect(0, -8, cards[at].ActualWidth, cards[at].ActualHeight + 16));
        }

        /// <summary>What was going on there? Kadraj may have missed something.</summary>
        void LookAt(double at)
        {
            if (taken == null) return;      // it is still listening
            bool isThere = false;
            Change(delegate { isThere = model.Point(at); }, () => 0, true);
            if (!isThere) stage.Tell(News(Glyph.Cut, Text.Get("Burayı düzenlerken kesmişsin"), Text.Get("Geri getirmek için kaydı düzenleyicide aç."), Ui.Button(Text.Get("Düzenle"), delegate
            {
                player.Pause();
                KadrajApp.OpenEditor(model.Recording);
            })), 7, true);
            else ShowCard();
        }

        void Tick(Highlight h, bool isTicked)
        {
            Change(delegate { model.Tick(h, isTicked); }, () => model.IsJoined && isTicked ? model.Clip.TimeMap.NearestOutputTime(h.From + 0.01) : 0, player.IsPlaying);
        }

        void Summarize()
        {
            Change(model.Summarize, () => 0, true);
            if (cards.Count > 0) scroller.ScrollToTop();
        }

        void OnHeld(bool isHeld)
        {
            if (isHeld) wasPlaying = player.IsPlaying;
            stage.IsHeld = isHeld;
            if (isHeld || model.Clip == null) return;
            // The end is judged by what leads to it.
            double time = player.Time < player.Duration / 2 ? 0 : Math.Max(0, player.Duration - 2);
            // A recording that begins hides the window, and that lets go of the end, too.
            player.Show(model.Clip, time, wasPlaying && IsVisible);
        }

        /// <summary>The picture shows where it begins or ends now.</summary>
        void OnStretched(Highlight h, double from, double until, bool isBeginning)
        {
            // Where all of it is cut out, nothing would be left to take hold of. The end stays where it is.
            if (!(HighlightClips.Length(model.Recording, new[] { new Highlight { From = from, Until = until } }) > 0)) return;
            isChanging = true;
            model.Stretch(h, from, until);
            isChanging = false;
            stage.Forget();
            if (model.Clip != null) player.Show(model.Clip, isBeginning ? 0 : Math.Max(0, model.Clip.OutputDuration - 0.02), false);
        }

        void ShowTime()
        {
            time.Text = Format.Clock(player.Time);
            total.Text = "/ " + Format.Clock(Math.Round(player.Duration));
            string sign = player.IsPlaying ? Glyph.Pause : Glyph.Play;
            TextBlock seen = (TextBlock)play.Content;
            // While it plays this is called with every picture.
            if (seen.Text == sign && !string.IsNullOrEmpty(play.ToolTip as string)) return;
            seen.Text = sign;
            Ui.Tip(play, player.IsPlaying ? Text.Get("Duraklat (Boşluk)") : Text.Get("Oynat (Boşluk)"));
        }

        // ------------------------------------------------------------------ The list

        void OnSearch()
        {
            string percent = Text.Percent(Math.Floor(search.Progress * 100) / 100);
            state.Text = search.IsReading ? Text.Format("Ekrandaki yazılara da bakılıyor, liste değişebilir… %@", percent) : Text.Format("Kaydının sesine bakılıyor… %@", percent);
            progress.Value = search.Progress;
            pulse.Progress = search.IsRunning && search.Found == null ? search.Progress : 1;
            // Most of the time it has only got a bit further.
            if (search.Found == taken && search.IsRunning == wasRunning && search.Problem == lastProblem) return;
            wasRunning = search.IsRunning;
            lastProblem = search.Problem;
            Ui.Show(stateRow, wasRunning);
            if (search.Found != taken)
            {
                taken = search.Found;
                pulse.Curve = taken.Curve;
                if (player.IsPlaying || player.Time > 0) model.Hold();
                Change(delegate { model.Take(taken.Moments); }, () => player.Time, player.IsPlaying);
                if (IsLoaded && model.Moments.Count > 0) Ui.Announce(count, Text.Format("%lld an bulundu", model.Moments.Count));
            }
            UpdateList();
            UpdateWork();
        }

        /// <summary>What the stage says as long as there is nothing to be seen</summary>
        void ShowMessage()
        {
            string next = model.Clip != null ? null : search.Problem != null ? "problem" : search.IsComplete ? "nothing" : search.IsRunning && taken != null ? "reading" : "listening";
            if (next == saying) return;
            saying = next;
            if (next == null)
            {
                stage.Message = null;
                return;
            }
            Stack all = Ui.Column(16);
            bool isBusy = next == "listening" || next == "reading";
            if (isBusy) all.Children.Add(new Beat(150, true));
            else all.Children.Add(Ui.Icon(next == "problem" ? Glyph.Warning : Star, 34, next == "problem" ? Theme.Warning : Theme.Text3));
            string title = next == "problem" ? Text.Get("Kayda bakılamadı") : next == "nothing" ? Text.Get("Öne çıkan bir an bulunamadı") : next == "reading" ? Text.Get("Ekrandaki yazılara bakılıyor…") : Text.Get("En iyi anların aranıyor…");
            string detail = next == "problem" ? search.Problem
                : next == "nothing" ? Text.Get("Aşağıdaki nabızda bir yere tıkla, kendi anını seç.")
                    + (HotKeys.CanMark ? "\n" + Text.Format("Kaydederken %@ ile işaretlediğin anlar burada en başta çıkar.", HotKeys.MarkName) : "")
                : Text.Get("Nerede ses yükselmiş, ekranda neler olmuş, hepsine bakılıyor. Her şey bu bilgisayarda kalıyor.");
            TextBlock large = Ui.Text(title, 22, FontWeights.ExtraBold), small = Ui.Note(detail, 14);
            large.TextAlignment = small.TextAlignment = TextAlignment.Center;
            large.TextWrapping = TextWrapping.Wrap;
            large.Loaded += delegate { Ui.Announce(large, isBusy ? title : title + ". " + detail); };
            all.Children.Add(Ui.Column(6, large, small));
            if (next == "problem")
            {
                Button again = HeadBar.Main(Text.Get("Tekrar Dene"), Glyph.Refresh, search.Start, "AccentButton");
                all.Children.Add(Ui.Centered(again));
            }
            all.MaxWidth = 470;
            stage.Message = Ui.Centered(all);
        }

        void UpdateList()
        {
            IList<Highlight> moments = model.Moments;
            int ticked = model.TickedCount;
            // The button that was pressed may be hidden now.
            Button had = new[] { summary, together, clear }.FirstOrDefault(b => b.IsKeyboardFocused);
            count.Text = moments.Count > 0 ? moments.Count.ToString(Text.Culture) : "";
            Ui.Show(order, moments.Count > 1);
            Ui.Show(pick, ticked == 0 && moments.Count > 1);
            // Where a minute has room for everything, a summary of one minute would promise something else.
            bool isAll = model.HasRoomForAll;
            string what = Text.Get(isAll ? "Hepsini Birleştir" : "1 Dakikalık Özet");
            if (AutomationProperties.GetName(summary) != what)
            {
                Ui.SetContent(summary, what, Glyph.Wand);
                Ui.Explain(summary, Text.Get(isAll ? "Bütün anları tek videoda art arda oynatır" : "En iyi anlardan bir dakikaya sığanları seçer, art arda oynatır"));
            }
            Ui.Show(summary, ticked == 0 && model.CanSummarize);
            Ui.Show(chosenRow, ticked > 0);
            chosen.Text = Text.Format("%lld an seçili", ticked) + " · " + Format.Clock(Math.Round(model.TickedLength));
            Ui.Show(together, ticked > 1 && !model.IsJoined);
            // On any button of the list the next Space or Enter would undo what was just chosen. There they do what they do everywhere.
            if (had != null && !had.IsVisible) play.Focus();
            Ui.Show(hint, search.IsComplete && moments.Count > 0);
            // Without a list the stage has all the room.
            Ui.Show(listPanel, moments.Count > 0 || search.IsRunning);
            int coming = moments.Count == 0 && search.IsRunning ? 5 : 0;
            if (cards.Count != moments.Count || list.Children.Count != cards.Count + coming)
            {
                while (cards.Count > moments.Count) cards.RemoveAt(cards.Count - 1);
                while (cards.Count < moments.Count) cards.Add(MakeCard());
                List<UIElement> rows = new List<UIElement>(cards);
                for (int i = 0; i < coming; i++) rows.Add(Placeholder(i));
                Ui.SetChildren(list, rows);
            }
            HashSet<Highlight> done = Clipped();
            for (int i = 0; i < cards.Count; i++)
            {
                Highlight h = moments[i];
                cards[i].Show(h, model.NumberOf(h), model.Shown.Contains(h), model.IsTicked(h), done.Contains(h), HighlightClips.Length(model.Recording, new[] { h }), at => model.Kept(h, at));
                cards[i].Renew(pictures);
            }
            WantPictures();
        }

        /// <summary>The moments of which there is a clip by now. Two of them may lie over each other: it is of the nearer one.</summary>
        HashSet<Highlight> Clipped()
        {
            HashSet<Highlight> all = new HashSet<Highlight>();
            foreach (double? at in relatives.Select(p => HighlightClips.MiddleOf(p, model.Recording, model.Moments)).Concat(clipped.Values.Select(best => (double?)best)))
            {
                if (at == null) continue;
                Highlight h = model.Moments.OrderBy(m => Math.Abs(m.Best - at.Value)).FirstOrDefault();
                if (h != null && at >= h.From && at <= h.Until) all.Add(h);
            }
            return all;
        }

        HighlightCard MakeCard()
        {
            HighlightCard card = new HighlightCard(model.Recording.Screen) { Margin = new Thickness(0, 0, 0, 4) };
            card.Chosen += delegate { Choose(card.Moment); };
            card.Ticked += delegate(bool isTicked) { Tick(card.Moment, isTicked); };
            return card;
        }

        /// <summary>There will be something here soon.</summary>
        static UIElement Placeholder(int number)
        {
            Stack lines = Ui.Column(10, Blank(104, 12, 6), Blank(52, 12, 6));
            Stack all = Ui.Row(14, Blank(HighlightCard.PictureWidth, HighlightCard.PictureHeight, HighlightCard.Round), Ui.Middle(lines));
            all.Margin = new Thickness(HighlightCard.Room, HighlightCard.Room, HighlightCard.Room, HighlightCard.Room + 4);
            all.Opacity = 1 - number * 0.18;
            return all;
        }

        static Border Blank(double width, double height, double round)
        {
            return Theme.Paint(new Border { Width = width, Height = height, CornerRadius = new CornerRadius(round), HorizontalAlignment = HorizontalAlignment.Left }, Border.BackgroundProperty, Theme.Fill);
        }

        /// <summary>What is seen first comes first.</summary>
        void WantPictures()
        {
            List<double> times = cards.Select(c => c.First).ToList();
            times.AddRange(strip.Wanted);
            foreach (HighlightCard c in cards) times.AddRange(c.Others);
            pictures.Want(times, model.Recording.Clips);
        }

        void RenewPictures()
        {
            foreach (HighlightCard c in cards) c.Renew(pictures);
        }

        // ------------------------------------------------------------------ What becomes of it

        void UpdateWork()
        {
            bool isThere = model.Clip != null;
            Ui.Show(shapes, model.CanTurn);
            shapes.IsEnabled = isThere;
            shapes.ShowFace(model.Shape == ClipShape.Upright && model.HasFace, model.HasFace && model.ShowsFace, model.Recording.Character != null);
            Ui.Show(transport, isThere);
            Ui.Show(edges, !model.IsJoined);
            ToolTipService.SetIsEnabled(strip, !model.IsJoined);
            pulse.IsEnabled = taken != null;
            // Whoever has ticked others would take a mere "make a clip" for a clip of them.
            bool isOnlyThis = model.TickedCount > (model.IsTicked(model.Selected) ? 1 : 0);
            string title = model.IsJoined ? Text.Format("%lld Andan Tek Klip Yap", model.TickedCount) : isOnlyThis ? Text.Get("Bunu Klip Yap") : Text.Get("Klip Yap");
            string send = model.IsJoined ? Text.Get("Hepsini Discord için Kopyala") : isOnlyThis ? Text.Get("Bunu Discord için Kopyala") : Text.Get("Discord için Kopyala");
            if (AutomationProperties.GetName(make) != title || AutomationProperties.GetName(copy) != send)
            {
                HeadBar.Say(make, title, Glyph.Film);
                HeadBar.Say(copy, send, Glyph.Copy);
                FitBar();
            }
            make.IsEnabled = copy.IsEnabled = isThere && making == null;
            ShowMessage();
        }

        /// <summary>In a film that shows a game and a face, the face can be above the game, too. Somebody has to find it first.</summary>
        void LookForFace()
        {
            if (hasLooked || model.Shape != ClipShape.Upright || !model.MayHaveFace) return;
            hasLooked = true;
            string film = Path.Combine(folder, model.Recording.Screen.File);
            List<double> moments = FaceFinder.Moments(model.Recording);
            looking = new Job<Crop>("Face", delegate(System.Threading.CancellationToken cancel, Action<int, double> progress)
            {
                Area? found = FaceFinder.Find(film, moments, cancel);
                return found.HasValue ? found.Value.ToCrop() : null;
            }, delegate(Crop found, Exception problem)
            {
                looking = null;
                if (problem != null) CrashLog.Write(problem);
                if (found != null) Change(delegate { model.FoundFace = found; }, () => player.Time, player.IsPlaying);
            });
        }

        bool CanMake { get { return making == null && model.Clip != null; } }

        /// <summary>The clip as it is seen, in the library.</summary>
        public void Make()
        {
            Make(TellMade);
        }

        /// <summary>It is in the library, and what one can do with it there.</summary>
        void TellMade(Project clip)
        {
            Func<EditorWindow> open = delegate
            {
                Project there = ProjectStore.Shared.Projects.Find(p => p.Id == clip.Id);
                if (there == null) return null;
                player.Pause();
                return KadrajApp.OpenEditor(there);
            };
            Button edit = Ui.Button(Text.Get("Düzenle"), delegate { open(); }), export = Ui.Button(Text.Get("Dışa Aktar"), delegate
            {
                EditorWindow editor = open();
                if (editor != null) editor.ExportSoon();
            }, "AccentButton");
            Ui.Explain(export, Text.Get("TikTok ya da YouTube'a yüklemek için video dosyası yapar"));
            clipNews = new KeyValuePair<Guid, UIElement>(clip.Id, News(Glyph.Check, Text.Get("Klip kütüphanende"), clip.Name, edit, export));
            stage.Tell(clipNews.Value, 12, true);
        }

        /// <summary>The clip as it is seen, small enough for a chat and on the clipboard. It is in the library, too.</summary>
        public void Copy()
        {
            if (!CanMake) return;
            ChatCopy chat = ChatCopy.Shared;
            int limit = Settings.Shared.ChatLimit, wish = chat.Ask();
            Make(delegate(Project clip)
            {
                if (chat.Wish != wish)
                {
                    TellMade(clip);
                    return;
                }
                // Another one may be on its way still. That it is given up is told before the new one begins.
                copied = Guid.Empty;
                tellsProgress = false;
                chat.Start(clip, limit);
                copied = clip.Id;
                FollowChat();
            }, delegate(Project clip)
            {
                if (chat.Wish == wish) chat.Start(clip, limit);
            });
        }

        /// <summary>Puts what is seen into the library. If it is there already, it is not made a second time.</summary>
        /// <param name="late">If the window is closed before it is there: what still has to be done; null = nothing</param>
        void Make(Action<Project> then, Action<Project> late = null)
        {
            if (!CanMake) return;
            model.Hold();
            string seen = model.Key;
            ProjectStore store = ProjectStore.Shared;
            KeyValuePair<Guid, string> known;
            Project there = made.TryGetValue(seen, out known) ? store.Projects.Find(p => p.Id == known.Key) : null;
            // One that was changed in the editor since is not what is seen here.
            if (there != null && HighlightClips.PrintOf(there) == known.Value)
            {
                then(there);
                return;
            }
            Project clip = Json.Copy(model.Clip);
            clip.Id = Guid.NewGuid();
            clip.Name = Versions.FreeName(store, model.Name);
            clip.CreatedAt = Timestamp.Now;
            // How the recording is exported may have changed since. For the picture that is no matter.
            clip.Export = Json.Copy(model.Recording.Export);
            string root = store.Root, place = store.FolderOf(clip.Id);
            double best = model.Best;
            bool isSingle = !model.IsJoined;
            // Both cannot be pressed meanwhile, and lose the keyboard.
            Button pressed = make.IsKeyboardFocused ? make : copy.IsKeyboardFocused ? copy : null;
            makingCount++;
            making = new Job<Project>("Clip", delegate(System.Threading.CancellationToken cancel, Action<int, double> progress)
            {
                HighlightClips.Make(root, place, folder, clip, best);
                return clip;
            }, delegate(Project done, Exception problem)
            {
                making = null;
                makingCount--;
                store.Reload();
                if (!isClosed)
                {
                    UpdateWork();
                    if (pressed != null && IsActive && (Keyboard.FocusedElement == null || IsKeyboardFocused)) pressed.Focus();
                }
                if (problem != null)
                {
                    if (!(problem is UserException)) CrashLog.Write(problem);
                    string title = Text.Get("Klip yapılamadı"), reason = UserException.Describe(problem, Text.Get("Beklenmedik bir sorun oluştu"));
                    if (isClosed) KadrajApp.Tell(title, reason);
                    else if (IsVisible) Dialog.Tell(this, title, reason);
                    // Something is being recorded: a dialog would lie on top of the game.
                    else stage.Tell(News(Glyph.Warning, title, reason), 12);
                    return;
                }
                Project ready = store.Projects.Find(p => p.Id == clip.Id) ?? clip;
                made[seen] = new KeyValuePair<Guid, string>(ready.Id, HighlightClips.PrintOf(ready));
                if (isClosed)
                {
                    // The library tells how that ends.
                    if (late != null && !KadrajApp.IsQuitting) late(ready);
                    return;
                }
                if (isSingle) clipped[ready.Id] = best;
                UpdateList();
                then(ready);
            });
            UpdateWork();
        }

        /// <summary>What has just happened, and what can be done about it</summary>
        UIElement News(string glyph, string title, string detail, params Button[] buttons)
        {
            return NewsOf(Ui.Icon(glyph, 18, glyph == Glyph.Warning ? Theme.Warning : glyph == Glyph.Check ? Theme.Good : Theme.Text), title, new[] { Ui.Note(detail, 13) }, buttons);
        }

        UIElement NewsOf(UIElement sign, string title, TextBlock[] notes, params Button[] buttons)
        {
            // The words get what the rest leaves on the stage, but not more than one likes to read in a line.
            double widest = stage.ActualWidth - 84;
            foreach (Button b in buttons)
            {
                b.Height = 40;
                b.FontFamily = Theme.Font;
                Look.SetRadius(b, new CornerRadius(20));
                b.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                widest -= b.DesiredSize.Width + 8;
            }
            widest = Math.Max(150, Math.Min(buttons.Length == 0 ? 400 : 320, widest));
            TextBlock t = Ui.Text(title, 14.5, FontWeights.Bold);
            t.MaxWidth = widest;
            t.HorizontalAlignment = HorizontalAlignment.Left;
            string all = title + ". " + string.Join(". ", notes.Select(n => n.Text));
            t.Loaded += delegate { Ui.Announce(t, all); };
            Stack words = Ui.Column(1, t);
            foreach (TextBlock note in notes)
            {
                note.MaxWidth = widest;
                // Not more than two lines of a name that somebody has given.
                note.MaxHeight = 2 * 18 + 1;
                note.TextTrimming = TextTrimming.CharacterEllipsis;
                note.HorizontalAlignment = HorizontalAlignment.Left;
                words.Children.Add(note);
            }
            Stack row = Ui.Row(14, sign, Ui.Margin(Ui.Middle(words), 0, 0, buttons.Length == 0 ? 10 : 6, 0));
            if (buttons.Length > 0) row.Children.Add(Ui.Middle(Ui.Row(8, buttons)));
            return row;
        }

        void FollowChat()
        {
            ChatCopy chat = ChatCopy.Shared;
            if (copied == Guid.Empty) return;
            if (chat.Id != copied)
            {
                // Somebody has asked for another one meanwhile, in the library. The button would copy that one, and Ctrl+V paste it.
                copied = Guid.Empty;
                tellsProgress = false;
                QuietChat();
                return;
            }
            if (chat.IsRunning)
            {
                chatState.Text = Text.Format("%lld MB'a sığdırılıyor: %@", chat.Limit, Text.Percent(Math.Floor(chat.Progress * 100) / 100));
                if (tellsProgress) return;
                tellsProgress = true;
                Panel before = chatState.Parent as Panel;
                if (before != null) before.Children.Remove(chatState);
                Button cancel = Ui.Button(Text.Get("Vazgeç"), delegate
                {
                    // It goes with its news.
                    bool had = stage.News.IsKeyboardFocusWithin;
                    chat.Cancel();
                    if (had) copy.Focus();
                });
                chatNews = NewsOf(new Spinner(22), Text.Get("Discord için hazırlanıyor"), new[] { chatState }, cancel);
                stage.Tell(chatNews, 0);
                return;
            }
            tellsProgress = false;
            if (chat.Problem != null) stage.Tell(News(Glyph.Warning, Text.Get("Discord için hazırlanamadı"), chat.Problem), 12);
            else if (chat.Ready == null)
            {
                copied = Guid.Empty;
                QuietChat();
            }
            else if (!chat.IsCopied)
            {
                chatNews = News(Glyph.Copy, Text.Get("Klip hazır"), Text.Get("Panoyu başka bir program kullanıyor. Biraz sonra yeniden dene."), Ui.Button(Text.Get("Kopyala"), chat.CopyAgain, "AccentButton"));
                stage.Tell(chatNews, 0);
            }
            else
            {
                chatNews = News(Glyph.Check, Text.Get("Klip panoda ve kütüphanende"), Text.Get("Discord'da sohbeti aç, Ctrl+V ile yapıştır.") + " " + Format.FileSize(chat.Ready.Bytes));
                stage.Tell(chatNews, 12);
            }
        }

        /// <summary>What was said about the clipboard is not true any more. Other news stays.</summary>
        void QuietChat()
        {
            if (chatNews != null && stage.Told == chatNews) stage.Quiet();
            chatNews = null;
        }

        /// <summary>The library does not have to tell it once more.</summary>
        void OnNewsSeen()
        {
            ChatCopy chat = ChatCopy.Shared;
            if (copied == Guid.Empty || chat.Id != copied) return;
            if (chat.IsRunning)
            {
                // Something else was more important for a while. The next step is told again.
                tellsProgress = false;
                return;
            }
            if (chat.Ready != null && !chat.IsCopied)
            {
                // Something else was: the clip still has to get onto the clipboard.
                FollowChat();
                return;
            }
            copied = Guid.Empty;
            chat.Forget();
        }

        // ------------------------------------------------------------------ Keyboard

        /// <summary>True if the key means something here.</summary>
        /// <param name="isHeld">It went down some time ago, and repeats itself.</param>
        public bool React(Key key, ModifierKeys modifiers, bool isHeld = false)
        {
            // The mouse is changing the clip.
            if (strip.IsEndHeld) return key != Key.System;
            bool control = modifiers == ModifierKeys.Control, shift = modifiers == ModifierKeys.Shift;
            if (control && key == Key.C)
            {
                if (!isHeld) Copy();
                return true;
            }
            if (control && key == Key.Space)
            {
                if (!isHeld && model.Selected != null && !model.IsJoined) Tick(model.Selected, !model.IsTicked(model.Selected));
                return true;
            }
            // The pulse is no button, but Enter means the place to which the arrows have led.
            if (key == Key.Enter && (RobotFocus ?? Keyboard.FocusedElement as DependencyObject) == pulse && IsForControl(Key.Left)) return false;
            if (modifiers != ModifierKeys.None && !shift || IsForControl(key)) return false;
            switch (key)
            {
                case Key.Space:
                    if (!isHeld) player.Toggle();
                    break;
                case Key.Enter:
                    if (!isHeld) Make();
                    break;
                case Key.Up:
                case Key.Down:
                    if (model.Moments.Count == 0) return false;
                    Change(delegate { model.Step(key == Key.Up ? -1 : 1); }, () => 0, true);
                    ShowCard();
                    break;
                case Key.Left:
                case Key.Right:
                case Key.Home:
                case Key.End:
                    return Go(key, shift);
                case Key.D1:
                case Key.D2:
                case Key.D3:
                    if (!model.CanTurn || model.Clip == null) return false;
                    shapes.Choose(key - Key.D1);
                    break;
                case Key.I:
                case Key.O:
                    if (shift) Lengthen(key == Key.I);
                    // Held down, O would go on cutting: what is seen then is a little before the end.
                    else if (!isHeld) CutHere(key == Key.I);
                    break;
                case Key.Escape:
                    if (model.TickedCount == 0) return false;       // the window stays
                    Change(model.TickNone, () => 0, false);
                    break;
                default: return false;
            }
            return true;
        }

        /// <summary>The arrows go through the clip, with Shift in larger steps. True if the key is one of them.</summary>
        bool Go(Key key, bool isFar)
        {
            double step = isFar ? 5 : 1;
            switch (key)
            {
                case Key.Left: player.Seek(player.Time - step); return true;
                case Key.Right: player.Seek(player.Time + step); return true;
                case Key.Home: player.Seek(0); return true;
                case Key.End: player.Seek(player.Duration); return true;
                default: return false;
            }
        }

        /// <summary>What was before and after the clip cannot be seen in it, so the end does not go to a picture but a second further.</summary>
        void Lengthen(bool isBeginning)
        {
            if (model.Clip == null || model.IsJoined) return;
            Highlight h = model.Selected;
            OnStretched(h, isBeginning ? h.From - 1 : h.From, isBeginning ? h.Until : h.Until + 1, isBeginning);
        }

        /// <summary>The moment begins or ends with the picture that is seen now.</summary>
        void CutHere(bool isBeginning)
        {
            if (model.Clip == null || model.IsJoined) return;
            Highlight h = model.Selected;
            double at = model.Clip.TimeMap.SourceTime(player.Time);
            if (isBeginning && at > h.Until - HighlightModel.Shortest || !isBeginning && at < h.From + HighlightModel.Shortest) return;
            OnStretched(h, isBeginning ? at : h.From, isBeginning ? h.Until : at, isBeginning);
        }

        // ------------------------------------------------------------------ The recording

        /// <summary>When what is said in it was written down; long ago if nobody has done that.</summary>
        DateTime SpokenAt { get { return File.GetLastWriteTimeUtc(Path.Combine(folder, Project.TranscriptFileName)); } }

        /// <summary>It may have been changed in the editor meanwhile, or what is said in it was written down.</summary>
        public void LookAgain()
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
            DateTime spoken = SpokenAt;
            ShowName(latest);
            if (Json.Same(latest, model.Recording) && spoken == model.SpokenAt) return;
            events.LoadText(latest, folder);
            Change(delegate
            {
                model.SpokenAt = spoken;
                model.Recording = latest;
            }, () => 0, false);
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
            if (p.Id != model.Recording.Id)
            {
                if (clipped.Remove(p.Id) || relatives.RemoveAll(r => r.Id == p.Id) > 0) UpdateList();
                if (clipNews.Key == p.Id && stage.Told == clipNews.Value) stage.Quiet();
                return;
            }
            if (making != null) making.Wait(10000);
            // A window that closes is hidden first, and then the search would be stopped without waiting for it.
            search.Stop(true);
            Close();
        }

        /// <summary>A recording that begins hides all windows of Kadraj. Then nothing is to be looked for or played.</summary>
        void OnVisible()
        {
            if (isClosed) return;
            if (IsVisible) search.Start();
            else
            {
                player.Pause();
                search.Stop();
            }
        }

        void OnClosed()
        {
            isClosed = true;
            ProjectStore.Shared.Renamed -= OnRenamed;
            ProjectStore.Shared.Deleted -= OnDeleted;
            ChatCopy.Shared.Changed -= FollowChat;
            search.Changed -= OnSearch;
            search.Stop(true);
            if (looking != null)
            {
                looking.Cancel();
                looking.Wait(5000);
            }
            pictures.Dispose();
            preview.Dispose();
        }
    }
}
