using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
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
        const double ListWidth = 392;
        /// <summary>Whoever has recorded less than that has seen it all (seconds).</summary>
        const double Least = 30;
        /// <summary>A star. In both sets of signs that Windows has had.</summary>
        public const string Star = "\uE735";

        readonly string folder;
        readonly HighlightModel model;
        readonly HighlightSearch search;
        readonly HighlightPictures pictures;
        readonly PreviewPlayer preview;
        readonly ClipPlayer player;
        readonly HighlightStage stage;
        readonly ClipStrip strip;
        readonly PulseStrip pulse;
        readonly Segments shapes;
        readonly ToggleButton face;
        readonly Button play, make, copy, summary, together, clear;
        readonly TextBlock name, clock, heading, state = Ui.Note("", 12);
        readonly FrameworkElement headRow, stateRow, faceRow, hint, listPanel;
        readonly StackPanel list = new StackPanel();
        readonly ScrollViewer scroller;
        readonly List<HighlightCard> cards = new List<HighlightCard>();
        readonly TextBlock chatState = Ui.Text("", 12.5, null, Theme.Text2);
        /// <summary>What was made here already: what is seen → which clip it is in the library</summary>
        readonly Dictionary<string, Guid> made = new Dictionary<string, Guid>();
        HighlightReport taken;
        bool wasRunning;
        string lastProblem;
        /// <summary>Whoever changes something decides what is seen next.</summary>
        bool isChanging;
        Job<Project> making;
        Job<Crop> looking;
        bool hasLooked, wasPlaying, isFocusFromKeys, isClosed;
        /// <summary>The clip that is on its way to the clipboard; and whether its news is there already</summary>
        Guid copied;
        bool tellsProgress;
        string saying;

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
        public Segments Shapes { get { return shapes; } }
        public IList<HighlightCard> Cards { get { return cards.AsReadOnly(); } }
        public bool IsMaking { get { return making != null; } }

        public HighlightsWindow(Project recording) : base(Text.Get("En İyi Anlar"), ResizeMode.CanResize)
        {
            MinWidth = 1000;
            MinHeight = 640;
            Settings.Shared.Place(this, "highlights", 1280, 840);
            folder = ProjectStore.Shared.FolderOf(recording);
            model = new HighlightModel(recording);
            search = new HighlightSearch(recording, folder);
            pictures = new HighlightPictures(Path.Combine(folder, recording.Screen.File));
            preview = new PreviewPlayer(folder, ProjectStore.Shared.EventsOf(recording));
            player = new ClipPlayer(preview);

            // Title bar
            name = Ui.Text(recording.Name, 13, null, Theme.Text2);
            Stack bar = Ui.Row(9, Ui.Icon(Star, 14, Theme.Orange), Ui.Text(Text.Get("En İyi Anlar"), 13.5, FontWeights.SemiBold), Ui.Stretch(name));
            bar.Margin = new Thickness(18, 0, CaptionWidth + 12, 0);
            TitleBar.Children.Insert(0, bar);

            // The clip
            stage = new HighlightStage(recording, preview, player);
            play = Ui.IconButton(Glyph.Play, "", player.Toggle, "AccentButton", 15);
            play.Width = play.Height = 40;
            play.Padding = new Thickness(0);
            play.Focusable = false;
            Look.SetRadius(play, new CornerRadius(20));
            clock = Ui.Text("", 13, FontWeights.SemiBold);
            clock.Width = 100;
            strip = new ClipStrip(model, player, pictures);
            Grid film = new Grid { Margin = new Thickness(18, 0, 8, 0) };
            foreach (GridLength w in new[] { GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star) }) film.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
            Grid.SetColumn(clock, 1);
            Grid.SetColumn(strip, 2);
            film.Children.Add(play);
            film.Children.Add(Ui.Margin(clock, 14, 0, 0, 0));
            film.Children.Add(strip);

            // What becomes of it
            shapes = new Segments(new[] { Text.Get("Yatay"), Text.Get("Dikey"), Text.Get("Dikey, kırpmadan") }, 0);
            shapes.VerticalAlignment = VerticalAlignment.Center;
            shapes.MinWidth = 384;
            shapes.Changed += delegate(int i)
            {
                Change(delegate { model.Shape = (ClipShape)i; }, () => player.Time, player.IsPlaying);
                LookForFace();
            };
            face = Ui.Switch(Text.Get("Yüzün üstte"), true, on => Change(delegate { model.ShowsFace = on; }, () => player.Time, player.IsPlaying));
            faceRow = Ui.Middle(face);
            copy = Ui.Button(Text.Get("Discord'a Kopyala"), Copy, "Button", Glyph.Copy);
            Ui.Explain(copy, Text.Get("Discord'a sığacak kadar küçültüp panoya koyar; sohbete yapıştırman yeter (Ctrl+C)"));
            make = Ui.Button(Text.Get("Klip Yap"), Make, "AccentButton", Glyph.Film);
            Ui.Explain(make, Text.Get("Gördüğün gibi kütüphanene ekler; kaydın olduğu gibi kalır (Enter)"));
            TwoEnds work = new TwoEnds(Ui.Row(12, shapes, faceRow), Ui.Row(10, copy, make)) { Margin = new Thickness(18, 12, 8, 12) };

            // The list
            heading = Ui.Text("", 15, FontWeights.SemiBold);
            summary = Ui.Button(Text.Get("60 sn Özet"), Summarize, "Button", Glyph.Wand);
            Ui.Explain(summary, Text.Get("En iyi anları bir dakikayı geçmeyen tek videoda birleştirir"));
            together = Ui.Button(Text.Get("Hepsini İzle"), delegate { Change(model.Join, () => 0, true); });
            clear = Ui.IconButton(Glyph.Close, Text.Get("Seçimi temizle (Esc)"), delegate { Change(model.TickNone, () => 0, false); }, "IconButton", 12);
            Stack top = Ui.Row(6, Ui.Stretch(heading), summary, together, clear);
            top.Height = 32;
            headRow = Ui.Margin(top, 16, 0, 12, 8);
            stateRow = Ui.Margin(Ui.Row(9, new Spinner(14), Ui.Stretch(state)), 16, 4, 14, 8);
            TextBlock more = Ui.Note(Text.Get("Gözden kaçan bir yer mi var? Aşağıdaki nabızda oraya tıkla."), 12);
            more.TextAlignment = TextAlignment.Center;
            more.MaxWidth = 205;
            hint = Ui.Margin(more, 0, 14, 0, 6);
            Stack rows = Ui.Column(0, list, hint);
            rows.Margin = new Thickness(8, 0, 8, 10);
            scroller = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = rows, Focusable = false };
            DockPanel side = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
            DockPanel.SetDock(headRow, Dock.Top);
            DockPanel.SetDock(stateRow, Dock.Top);
            side.Children.Add(headRow);
            side.Children.Add(stateRow);
            side.Children.Add(scroller);
            listPanel = Surface(side);
            listPanel.Width = ListWidth;
            listPanel.Margin = new Thickness(Theme.Gap, 0, 0, 0);

            // The whole recording
            pulse = new PulseStrip(model, player);
            Border below = Surface(pulse);
            below.Margin = new Thickness(0, Theme.Gap, 0, 0);

            Grid workspace = new Grid { Margin = new Thickness(Theme.Gap, TitleHeight + 2, Theme.Gap, Theme.Gap) };
            workspace.ColumnDefinitions.Add(new ColumnDefinition());
            workspace.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            workspace.RowDefinitions.Add(new RowDefinition());
            for (int i = 0; i < 3; i++) workspace.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(film, 1);
            Grid.SetRow(work, 2);
            Grid.SetColumn(listPanel, 1);
            Grid.SetRowSpan(listPanel, 3);
            Grid.SetRow(below, 3);
            Grid.SetColumnSpan(below, 2);
            foreach (UIElement e in new UIElement[] { stage, film, work, listPanel, below }) workspace.Children.Add(e);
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
            GotKeyboardFocus += delegate { isFocusFromKeys = InputManager.Current.MostRecentInputDevice is KeyboardDevice; };
            Loaded += delegate { Focus(); };
            Activated += delegate { LookAgain(); };
            IsVisibleChanged += delegate { OnVisible(); };
            Closed += delegate { OnClosed(); };
            OnSearch();
            OnModel();
            ShowTime();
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
            if (player.Clip != model.Clip) player.Show(model.Clip, model.Clip == null ? 0 : time(), plays);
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
        }

        /// <summary>What was going on there? Kadraj may have missed something.</summary>
        void LookAt(double at)
        {
            if (!search.IsComplete && model.Moments.Count == 0) return;     // it is still listening
            bool isThere = false;
            Change(delegate { isThere = model.Point(at); }, () => 0, true);
            if (!isThere) stage.Tell(News(Glyph.Cut, Text.Get("Burayı düzenlerken kesmişsin"), Text.Get("Geri getirmek için kaydı düzenleyicide aç."), Ui.Button(Text.Get("Düzenle"), delegate
            {
                player.Pause();
                KadrajApp.OpenEditor(model.Recording);
            })), 7);
        }

        void Tick(Highlight h, bool isTicked)
        {
            Change(delegate { model.Tick(h, isTicked); }, () => model.IsJoined && isTicked ? model.Clip.TimeMap.OutputTime(h.From + 0.01) ?? 0 : 0, player.IsPlaying);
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
            player.Show(model.Clip, time, wasPlaying);
        }

        /// <summary>The picture shows where it begins or ends now.</summary>
        void OnStretched(Highlight h, double from, double until, bool isBeginning)
        {
            isChanging = true;
            model.Stretch(h, from, until);
            isChanging = false;
            if (model.Clip != null) player.Show(model.Clip, isBeginning ? 0 : Math.Max(0, model.Clip.OutputDuration - 0.02), false);
        }

        void ShowTime()
        {
            clock.Text = player.Clip == null ? "" : Format.Clock(player.Time) + " / " + Format.Clock(Math.Round(player.Duration));
            ((TextBlock)play.Content).Text = player.IsPlaying ? Glyph.Pause : Glyph.Play;
            Ui.Tip(play, player.IsPlaying ? Text.Get("Duraklat (Boşluk)") : Text.Get("Oynat (Boşluk)"));
            play.IsEnabled = player.Clip != null;
        }

        // ------------------------------------------------------------------ The list

        void OnSearch()
        {
            string percent = Text.Percent(Math.Floor(search.Progress * 100) / 100);
            state.Text = search.Found != null ? Text.Format("Ekrandaki yazılara da bakılıyor, sıra değişebilir… %@", percent) : Text.Format("Kaydın dinleniyor… %@", percent);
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
            Stack all = Ui.Column(12);
            bool isBusy = next == "listening" || next == "reading";
            if (isBusy) all.Children.Add(new Spinner(34));
            else all.Children.Add(Ui.Icon(next == "problem" ? Glyph.Warning : Star, 34, next == "problem" ? Theme.Warning : Theme.Text3));
            string title = next == "problem" ? Text.Get("Kayda bakılamadı") : next == "nothing" ? Text.Get("Öne çıkan bir an bulamadım") : next == "reading" ? Text.Get("Ekrandaki yazılara bakılıyor…") : Text.Get("En iyi anların aranıyor…");
            string detail = next == "problem" ? search.Problem
                : next == "nothing" ? Text.Get("Aşağıdaki nabızda bir yere tıkla, kendi anını seç.")
                    + (HotKeys.CanMark ? "\n" + Text.Format("Oynarken %@ ile işaretlediğin anlar burada hep en başta çıkar.", HotKeys.MarkName) : "")
                : Text.Get("Sesin, oyunun sesi ve ekranda olanlar birlikte değerlendiriliyor. Her şey bu bilgisayarda kalıyor.");
            TextBlock large = Ui.Text(title, 20, FontWeights.SemiBold), small = Ui.Note(detail, 13);
            large.HorizontalAlignment = HorizontalAlignment.Center;
            small.TextAlignment = TextAlignment.Center;
            all.Children.Add(large);
            all.Children.Add(small);
            if (next == "problem") all.Children.Add(Ui.Centered(Ui.Button(Text.Get("Tekrar Dene"), search.Start, "AccentButton")));
            all.MaxWidth = 460;
            stage.Message = Ui.Centered(all);
        }

        void UpdateList()
        {
            IList<Highlight> moments = model.Moments;
            int ticked = model.TickedCount;
            heading.Text = ticked > 0 ? Text.Format("%lld an seçili", ticked) + " · " + Format.Clock(Math.Round(model.TickedLength)) : moments.Count > 0 ? Text.Format("%lld an", moments.Count) : "";
            Ui.Show(summary, ticked == 0 && model.CanSummarize);
            Ui.Show(together, ticked > 1 && !model.IsJoined);
            Ui.Show(clear, ticked > 0);
            Ui.Show(headRow, moments.Count > 0);
            Ui.Show(hint, search.IsComplete && moments.Count > 0);
            // Without a list the stage has all the room.
            Ui.Show(listPanel, moments.Count > 0 || search.IsRunning);
            int coming = moments.Count == 0 && search.IsRunning ? 5 : 0;
            if (cards.Count != moments.Count || list.Children.Count != cards.Count + coming)
            {
                while (cards.Count > moments.Count) cards.RemoveAt(cards.Count - 1);
                while (cards.Count < moments.Count) cards.Add(MakeCard());
                list.Children.Clear();
                foreach (HighlightCard c in cards) list.Children.Add(c);
                for (int i = 0; i < coming; i++) list.Children.Add(Placeholder(i));
            }
            for (int i = 0; i < cards.Count; i++)
            {
                Highlight h = moments[i];
                cards[i].Show(h, i + 1, model.Shown.Contains(h), model.IsTicked(h));
                cards[i].Renew(pictures);
            }
            WantPictures();
        }

        HighlightCard MakeCard()
        {
            HighlightCard card = new HighlightCard { Focusable = false, Margin = new Thickness(0, 0, 0, 2) };
            card.Chosen += delegate { Choose(card.Moment); };
            card.Ticked += delegate(bool isTicked) { Tick(card.Moment, isTicked); };
            return card;
        }

        /// <summary>There will be something here soon.</summary>
        static UIElement Placeholder(int number)
        {
            Grid g = new Grid { Height = 88, Margin = new Thickness(52, 9, 9, 11), Opacity = 1 - number * 0.18 };
            g.Children.Add(new Border { Width = 156, HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(10), Background = Theme.Fill });
            Stack lines = Ui.Column(9, new Border { Width = 96, Height = 11, CornerRadius = new CornerRadius(5), Background = Theme.Fill }, new Border { Width = 46, Height = 11, CornerRadius = new CornerRadius(5), Background = Theme.Fill });
            foreach (FrameworkElement line in lines.Children) line.HorizontalAlignment = HorizontalAlignment.Left;
            g.Children.Add(Ui.Margin(Ui.Middle(lines), 168, 0, 0, 0));
            return g;
        }

        /// <summary>What is seen first comes first.</summary>
        void WantPictures()
        {
            List<double> times = cards.Select(c => c.First).ToList();
            times.AddRange(strip.Wanted);
            foreach (HighlightCard c in cards) times.AddRange(c.Others);
            pictures.Want(times);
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
            Ui.Show(faceRow, model.Shape == ClipShape.Upright && model.HasFace);
            Ui.SetContent(make, model.IsJoined ? Text.Format("%lld Anı Birleştir", model.TickedCount) : Text.Get("Klip Yap"), Glyph.Film);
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

        public void Make()
        {
            Make(delegate(Project clip)
            {
                Button edit = Ui.Button(Text.Get("Düzenle"), delegate
                {
                    Project there = ProjectStore.Shared.Projects.Find(p => p.Id == clip.Id);
                    if (there == null) return;
                    player.Pause();
                    KadrajApp.OpenEditor(there);
                });
                stage.Tell(News(Glyph.Check, Text.Format("“%@” kütüphanende", clip.Name), null, edit), 9);
            });
        }

        /// <summary>The clip as it is seen, small enough for a chat and on the clipboard. It is in the library, too.</summary>
        public void Copy()
        {
            Make(delegate(Project clip)
            {
                copied = clip.Id;
                tellsProgress = false;
                ChatCopy.Shared.Start(clip, Settings.Shared.ChatLimit);
            });
        }

        /// <summary>Puts what is seen into the library. If it is there already, it is not made a second time.</summary>
        void Make(Action<Project> then)
        {
            if (making != null || model.Clip == null) return;
            string seen = model.Key;
            Guid known;
            Project there = made.TryGetValue(seen, out known) ? ProjectStore.Shared.Projects.Find(p => p.Id == known) : null;
            if (there != null)
            {
                then(there);
                return;
            }
            ProjectStore store = ProjectStore.Shared;
            Project clip = Json.Copy(model.Clip);
            clip.Id = Guid.NewGuid();
            clip.Name = Versions.FreeName(store, model.Name);
            clip.CreatedAt = Timestamp.Now;
            string root = store.Root, place = store.FolderOf(clip.Id);
            double best = model.Best;
            making = new Job<Project>("Clip", delegate(System.Threading.CancellationToken cancel, Action<int, double> progress)
            {
                HighlightClips.Make(root, place, folder, clip, best);
                return clip;
            }, delegate(Project done, Exception problem)
            {
                making = null;
                store.Reload();
                if (isClosed) return;
                UpdateWork();
                if (problem != null)
                {
                    if (!(problem is UserException)) CrashLog.Write(problem);
                    Dialog.Tell(this, Text.Get("Klip yapılamadı"), UserException.Describe(problem, Text.Get("Beklenmedik bir sorun oluştu")));
                    return;
                }
                made[seen] = clip.Id;
                then(store.Projects.Find(p => p.Id == clip.Id) ?? clip);
            });
            UpdateWork();
        }

        static UIElement News(string glyph, string title, string detail, params UIElement[] buttons)
        {
            TextBlock t = Ui.Text(title, 13, FontWeights.SemiBold);
            t.MaxWidth = 340;
            Stack words = Ui.Column(2, t);
            if (detail != null)
            {
                TextBlock note = Ui.Note(detail, 12);
                note.MaxWidth = 340;
                note.HorizontalAlignment = HorizontalAlignment.Left;
                words.Children.Add(note);
            }
            Stack row = Ui.Row(11, glyph == null ? (UIElement)new Spinner(18) : Ui.Icon(glyph, 15, glyph == Glyph.Warning ? Theme.Warning : Theme.Accent), Ui.Middle(words));
            foreach (UIElement b in buttons) row.Children.Add(b);
            if (buttons.Length == 0) row.Margin = new Thickness(0, 0, 6, 0);
            return row;
        }

        void FollowChat()
        {
            ChatCopy chat = ChatCopy.Shared;
            if (copied == Guid.Empty) return;
            if (chat.Id != copied)
            {
                // Somebody has asked for another one meanwhile, in the library.
                copied = Guid.Empty;
                if (tellsProgress) stage.Quiet();
                tellsProgress = false;
                return;
            }
            if (chat.IsRunning)
            {
                chatState.Text = Text.Format("%lld MB'a sığdırılıyor: %@", chat.Limit, Text.Percent(Math.Floor(chat.Progress * 100) / 100));
                if (tellsProgress) return;
                tellsProgress = true;
                Panel before = chatState.Parent as Panel;
                if (before != null) before.Children.Remove(chatState);
                Stack words = Ui.Column(2, Ui.Text(Text.Get("Discord için hazırlanıyor"), 13, FontWeights.SemiBold), chatState);
                stage.Tell(Ui.Row(11, new Spinner(18), Ui.Middle(words), Ui.Button(Text.Get("Vazgeç"), chat.Cancel)), 0);
                return;
            }
            tellsProgress = false;
            if (chat.Problem != null) stage.Tell(News(Glyph.Warning, Text.Get("Discord için hazırlanamadı"), chat.Problem), 12);
            else if (chat.Ready == null)
            {
                copied = Guid.Empty;
                stage.Quiet();
            }
            else if (!chat.IsCopied)
                stage.Tell(News(Glyph.Copy, Text.Get("Video hazır"), Text.Get("Panoyu başka bir program kullanıyor. Biraz sonra yeniden dene."), Ui.Button(Text.Get("Kopyala"), chat.CopyAgain, "AccentButton")), 0);
            else stage.Tell(News(Glyph.Check, Text.Get("Panoda, yapıştırman yeter"), Text.Get("Discord'da sohbeti aç, Ctrl+V ile yapıştır.") + " " + Format.FileSize(chat.Ready.Bytes)), 12);
        }

        /// <summary>The library does not have to tell it once more.</summary>
        void OnNewsSeen()
        {
            if (copied == Guid.Empty || ChatCopy.Shared.Id != copied || ChatCopy.Shared.IsRunning) return;
            copied = Guid.Empty;
            ChatCopy.Shared.Forget();
        }

        // ------------------------------------------------------------------ Keyboard

        /// <summary>True if the key means something here.</summary>
        /// <param name="isHeld">It went down some time ago, and repeats itself.</param>
        public bool React(Key key, ModifierKeys modifiers, bool isHeld = false)
        {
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
            if (modifiers != ModifierKeys.None && !shift || IsForControl(key)) return false;
            double step = shift ? 5 : 1;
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
                    int at = model.Moments.IndexOf(model.Selected);
                    if (at >= 0 && at < cards.Count) cards[at].BringIntoView();
                    break;
                case Key.Left:
                    player.Seek(player.Time - step);
                    break;
                case Key.Right:
                    player.Seek(player.Time + step);
                    break;
                case Key.Home:
                    player.Seek(0);
                    break;
                case Key.End:
                    player.Seek(player.Duration);
                    break;
                case Key.I:
                case Key.O:
                    CutHere(key == Key.I);
                    break;
                case Key.Escape:
                    if (model.TickedCount == 0) return false;       // the window stays
                    Change(model.TickNone, () => 0, false);
                    break;
                default: return false;
            }
            return true;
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

        /// <summary>Somebody who goes from control to control with the Tab key wants to use them with the keys.</summary>
        bool IsForControl(Key key)
        {
            if (!isFocusFromKeys || !(Keyboard.FocusedElement is Control) || Keyboard.FocusedElement == this) return false;
            return key == Key.Space || key == Key.Enter || key == Key.Left || key == Key.Right || key == Key.Up || key == Key.Down;
        }

        // ------------------------------------------------------------------ The recording

        /// <summary>It may have been changed in the editor meanwhile.</summary>
        public void LookAgain()
        {
            if (isClosed) return;
            Project latest = ProjectStore.Shared.Latest(model.Recording);
            if (Json.Same(latest, model.Recording)) return;
            Change(delegate { model.Recording = latest; }, () => 0, false);
        }

        void OnRenamed(Project p)
        {
            if (p.Id != model.Recording.Id) return;
            name.Text = p.Name;
            LookAgain();
        }

        /// <summary>The folder moves as soon as this returns: all files have to be closed by then.</summary>
        void OnDeleted(Project p)
        {
            if (p.Id != model.Recording.Id) return;
            if (making != null) making.Wait(10000);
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

    /// <summary>Something at the left of a row and something at its right. Where there is no room for both, the second one lies below.</summary>
    sealed class TwoEnds : Panel
    {
        const double Between = 12, Below = 10;
        readonly UIElement left, right;

        public TwoEnds(UIElement left, UIElement right)
        {
            this.left = left;
            this.right = right;
            Children.Add(left);
            Children.Add(right);
        }

        bool IsOneRow(double width)
        {
            return left.DesiredSize.Width + Between + right.DesiredSize.Width <= width;
        }

        protected override Size MeasureOverride(Size available)
        {
            left.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            right.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Size a = left.DesiredSize, b = right.DesiredSize;
            return IsOneRow(available.Width) ? new Size(a.Width + Between + b.Width, Math.Max(a.Height, b.Height)) : new Size(Math.Min(available.Width, Math.Max(a.Width, b.Width)), a.Height + Below + b.Height);
        }

        protected override Size ArrangeOverride(Size final)
        {
            Size a = left.DesiredSize, b = right.DesiredSize;
            bool isOneRow = IsOneRow(final.Width);
            left.Arrange(new Rect(0, isOneRow ? (final.Height - a.Height) / 2 : 0, a.Width, a.Height));
            right.Arrange(new Rect(Math.Max(0, final.Width - b.Width), isOneRow ? (final.Height - b.Height) / 2 : a.Height + Below, b.Width, b.Height));
            return final;
        }
    }
}
