using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Kadraj.App;
using Kadraj.Assistant;
using Kadraj.Claude;
using Kadraj.Design;
using Kadraj.Highlights;
using Kadraj.Interop;
using Kadraj.Library;
using Kadraj.Models;
using Kadraj.Speech;

namespace Kadraj.Editor
{
    /// <summary>
    /// The tab where somebody else edits. First what Kadraj does by itself, on this computer and for nothing: a clip that is ready,
    /// subtitles, cuts. Then what ChatGPT or Claude do with the account of the user, who says what they wish for. What comes of it
    /// is one step of undo; the clips that those propose are only made once the user has chosen them. Below lies the field for the
    /// wish, always in the same place. Nothing is sent because the page is opened, only when a button is pressed.
    /// </summary>
    sealed class AssistantPage : Grid
    {
        readonly AssistantSheet sheet;

        public AssistantPage(EditorModel model, Thumbnails thumbnails, Action<InspectorTab> show, Action<int> showText)
        {
            RowDefinitions.Add(new RowDefinition());
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            sheet = new AssistantSheet(model, thumbnails, show, showText);
            SetRow(sheet.Below, 1);
            Children.Add(sheet);
            Children.Add(sheet.Below);
        }

        /// <summary>Nobody waits any more for what is being done for this window.</summary>
        public void Stop()
        {
            sheet.Stop();
        }

        /// <summary>The ways to connect an account are shown.</summary>
        public void Connect()
        {
            sheet.Choose(true);
        }

        /// <summary>The user gives up what is being done, or Windows shuts down.</summary>
        public void Cancel()
        {
            sheet.StopConnecting();
            sheet.StopClipping(false);
            sheet.Cancel();
        }

        /// <summary>A wish is being fulfilled. Whoever closes the window now loses what is done of it.</summary>
        public bool IsUnfinished { get { return sheet.IsUnfinished; } }
        /// <summary>What has to be paid for that wish so far (US dollars); 0 if nothing extra is</summary>
        public double Spent { get { return sheet.Spent; } }
        /// <summary>Kadraj makes a clip by itself. That is lost, too.</summary>
        public bool IsClipping { get { return sheet.IsClipping; } }

        /// <summary>
        /// The window asks whether it may close. What is finished behind the question is not applied until Release, so that
        /// whoever closes the window does not find an edit in the recording that they have never seen.
        /// </summary>
        public void Hold()
        {
            sheet.Hold();
        }

        /// <summary>The window stays.</summary>
        public void Release()
        {
            sheet.Release();
        }

        internal AssistantSheet Sheet { get { return sheet; } }
    }

    sealed partial class AssistantSheet : InspectorPage
    {
        /// <summary>A wish that needs no writing. What the model hears is in English, like everything else that it is told.</summary>
        sealed class Ready
        {
            public string Name, Glyph, Wish;
            /// <summary>Kadraj does it by itself.</summary>
            public Action Own;
        }

        /// <summary>What a clip that was proposed has become</summary>
        sealed class Choice
        {
            public ClipIdea Idea;
            /// <summary>The conversation it was proposed in</summary>
            public Session From;
            public bool IsWanted = true;
            /// <summary>It is in the library.</summary>
            public Project Made;
        }

        readonly Action<InspectorTab> show;
        readonly Action<int> showText;
        readonly TextBox field;
        readonly Button send;

        Session session;
        /// <summary>The text that this conversation knows, and which account or key it goes over (see Accounts.Turn)</summary>
        SpokenText sessionSpoken;
        int sessionTurn;
        /// <summary>What the conversation had cost before the wish that is being fulfilled</summary>
        double begun;
        Job<Finding> job;
        Job<List<Mind>> learning;
        Doing doing;
        double done = double.NaN;
        string wish = "", writing = "";
        /// <summary>The user has written the wish themselves; not one of the buttons.</summary>
        bool isWritten;
        Finding finding;
        Project applied;
        /// <summary>
        /// An edit that waits for the user to apply it, and what it was made from. If its wish broke off (isHalf) it outlives the next
        /// one, too: whoever tries again shall not lose what is paid already.
        /// </summary>
        Project left, leftBefore;
        bool isHalf;
        /// <summary>Nothing may be applied at the moment, see Hold. / It would have been, otherwise. / Something has been finished
        /// since, and the user has not seen it.</summary>
        bool isHeld, isDue, isUnseen;
        /// <summary>The edit that was last compared with leftBefore, and whether it is still the same</summary>
        Project compared;
        bool isUntouched;
        /// <summary>The edit was to be applied, but was like that already.</summary>
        bool isSame;
        /// <summary>What went wrong; and what has ended a wish of which a part is there nevertheless</summary>
        Kadraj.Assistant.Trouble trouble, halt;
        /// <summary>That was the sign-in with ChatGPT, which has ended.</summary>
        bool wasSignedOut;
        /// <summary>US dollars: what the last wish has cost, and what one has cost at least that the user gave up</summary>
        double paid, lost;
        readonly List<Choice> choices = new List<Choice>();
        Job<List<Project>> making;
        string makingProblem;
        /// <summary>The recording is being deleted: no further clip is made of it.</summary>
        volatile bool isGone;
        /// <summary>What Kadraj has done by itself; null = nothing</summary>
        string ownWords;
        bool isCutting;

        // Connecting
        readonly SecretField openAiKey = new SecretField(Text.Get("OpenAI anahtarı"), "sk-…"), claudeKey = new SecretField(Text.Get("Claude anahtarı"), "sk-ant-…");
        Job<object> connecting;
        /// <summary>The one that signs in with ChatGPT at the moment: one for all windows, for they all get the same account.</summary>
        static AssistantSheet signer;
        Way connectingWay, openForm;
        string refusal = "";
        Kadraj.Assistant.Trouble refused;
        bool isChoosing, isStopped, wasNobody;

        /// <summary>The field for the wish, below everything that scrolls</summary>
        public readonly Border Below;

        public AssistantSheet(EditorModel model, Thumbnails thumbnails, Action<InspectorTab> show, Action<int> showText) : base(model)
        {
            this.thumbnails = thumbnails;
            this.show = show;
            this.showText = showText;
            field = new TextBox { AcceptsReturn = false, TextWrapping = TextWrapping.Wrap, Height = double.NaN, MinHeight = 62, MaxHeight = 150, MaxLength = 4000, VerticalContentAlignment = VerticalAlignment.Top,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(11, 9, 11, 9) };
            send = Ui.Button(Text.Get("Yaptır"), delegate { Ask(field.Text.Trim(), null); }, "AccentButton", Glyph.Wand);
            Below = Bottom();

            Add(ShownWhile(() => IsReady && !KnowsPlan, PlanNote()),
                ShownWhile(() => job != null, Running()),
                ShownWhile(() => clipping != null || isSubtitling, RunningOwn()),
                ShownWhile(() => !isChoosing && !IsAtWork && ready != null, ReadyCard()),
                ShownWhile(() => !isChoosing && job == null && trouble != null, Failed()),
                ShownWhile(() => !isChoosing && job == null && lost > 0, GivenUp()),
                ShownWhile(() => !isChoosing && job == null && (finding != null || ownWords != null), Result()),
                ShownWhile(() => !isChoosing && job == null && (left != null || finding == null && ownWords == null && (isSame || CanTakeBack)), Waiting()),
                ShownWhile(() => !isChoosing && job == null && choices.Count > 0, Ideas()),
                ShownWhile(() => !isChoosing && job == null && (finding != null || choices.Count > 0 || left != null || ownWords == null && CanTakeBack), AiNote.Below(Text.Get("Yapay Zekâ ile Düzenle"))),
                ShownWhile(() => !isChoosing && !IsAtWork, ByItself()),
                ShownWhile(() => IsReady && !IsAtWork, Wishes()),
                ShownWhile(() => Accounts.Current == Way.None && !IsConnecting && !IsAtWork, Invitation()),
                ShownWhile(() => IsConnecting, Beginning()));

            // The accounts belong to all windows, and outlive this one. It also has to be heard while another tab is shown.
            Accounts.Changed += OnAccounts;
            Loaded += delegate { OnAccounts(); };
            Model.Idle.Changed += OnIdle;
            Model.Speech.Changed += OnSpeech;
        }

        void OnAccounts()
        {
            // In whatever window that was done: nothing more goes over an account or a key that the user has taken away.
            if (session != null && sessionTurn != Accounts.Turn(session.Way))
            {
                Cancel();
                End();
            }
            if (wasSignedOut && Accounts.Has(Way.ChatGpt))
            {
                // That is settled, in whatever window.
                wasSignedOut = false;
                trouble = null;
                if (halt != null) halt = new Kadraj.Assistant.Trouble { Words = Text.Get("ChatGPT bağlantısı o sırada kapandığı için iş yarıda kaldı.") };
            }
            // Somebody has connected an account in another window: this one waits for nothing more.
            if (isChoosing && wasNobody && Accounts.Current != Way.None && connecting == null) isChoosing = false;
            wasNobody = Accounts.Current == Way.None;
            Expire();
        }

        public bool IsUnfinished { get { return job != null || isUnseen; } }
        /// <summary>The model or Kadraj itself does something for this page.</summary>
        bool IsAtWork { get { return job != null || clipping != null || isSubtitling; } }
        public double Spent { get { return !IsUnfinished || session == null ? 0 : session.Cost - begun; } }
        bool IsReady { get { return !isChoosing && Accounts.Current != Way.None; } }
        /// <summary>The ways to connect are shown: somebody wants to see them, or the sign-in has run out in the middle of something.</summary>
        bool IsConnecting { get { return isChoosing || wasSignedOut && job == null && Accounts.Current == Way.None; } }
        bool HasNews { get { return job != null || trouble != null || finding != null || ownWords != null || ready != null || lost > 0; } }
        static bool KnowsPlan { get { return Accounts.Current != Way.ChatGpt || Settings.Shared.KnowsPlan; } }

        public void Stop()
        {
            if (isStopped) return;
            isStopped = true;
            Model.Idle.Changed -= OnIdle;
            Model.Speech.Changed -= OnSpeech;
            Accounts.Changed -= OnAccounts;
            StopConnecting();
            if (learning != null) learning.Cancel();
            if (Model.IsDeleted)
            {
                // The recording goes to the recycle bin as soon as this returns: all of its files have to be closed.
                isGone = true;
                if (job != null)
                {
                    job.Cancel();
                    job.Wait(5000);
                    job = null;
                }
                if (session != null) session.Dispose();
                session = null;
                if (making != null) making.Wait(10000);
                StopClipping(true);
                return;
            }
            StopClipping(false);
            Cancel();
            End();
        }

        /// <summary>What was said is forgotten. It may still be listening to the recording: that ends first.</summary>
        void End()
        {
            Session old = session;
            session = null;
            if (old != null) new Job<object>("End", delegate { old.Dispose(); return null; }, delegate { });
        }

        static TextBlock Quote(string text)
        {
            return Theme.Paint(Ui.Note(text, 13.5), TextBlock.ForegroundProperty, Theme.Text2);
        }

        // ------------------------------------------------------------------ The field

        Border Bottom()
        {
            AutomationProperties.SetName(field, Text.Get("Ne yapılsın?"));
            TextBlock hint = Ui.Note(Text.Get("Ne yapılsın? Örneğin: “Kazandığım yere yakınlaş.”"), 13.5);
            Theme.Paint(hint, TextBlock.ForegroundProperty, Theme.Text3);
            hint.Margin = new Thickness(14, 10, 14, 0);
            hint.IsHitTestVisible = false;
            Action update = delegate
            {
                Ui.Show(hint, field.Text.Length == 0);
                send.IsEnabled = !IsAtWork && field.Text.Trim().Length > 0;
            };
            field.TextChanged += delegate { update(); };
            field.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key != Key.Enter) return;
                e.Handled = true;
                if (Keyboard.Modifiers == ModifierKeys.Shift)
                {
                    int at = field.SelectionStart;
                    field.SelectedText = "\n";
                    field.Select(at + 1, 0);
                }
                else if (send.IsEnabled) Ask(field.Text.Trim(), null);
            };
            send.Height = 36;
            send.Padding = new Thickness(14, 0, 16, 0);
            Button who = null;
            who = Ui.Button("", delegate { OpenMenu(who); }, "IconButton");
            TextBlock name = Ui.Text("", 13.5), arrow = Ui.Icon(Glyph.ChevronDown, 9);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            foreach (TextBlock t in new[] { name, arrow }) t.ClearValue(TextBlock.ForegroundProperty);
            who.Content = Ui.Row(7, name, arrow);
            who.Width = double.NaN;
            who.Height = 32;
            who.Padding = new Thickness(9, 0, 9, 0);
            who.Margin = new Thickness(-9, 0, 0, 0);
            Theme.Paint(who, ForegroundProperty, Theme.Text2);
            Look.SetRadius(who, new CornerRadius(10));
            Button manage = Ui.Button(Text.Get("Kullanımı Yönet"), delegate { Browse(ChatGpt.Usage); }, "PlainButton");
            manage.FontSize = 12;
            Theme.Paint(manage, ForegroundProperty, Theme.Text);
            UIElement plan = ShownWhile(() => Accounts.Current == Way.ChatGpt, Ui.Row(4, Ui.Text(Text.Get("ChatGPT planın kullanılıyor"), 12, null, Theme.Text2), Ui.Spacer(), Ui.Middle(manage)));
            // The same model may be there in both ways, and only one of them costs extra.
            TextBlock own = Ui.Text("", 12, null, Theme.Text2);
            OnUpdate(delegate { own.Text = Text.Format("Kendi %@ anahtarın kullanılıyor", Accounts.NameOf(Accounts.Current)); });
            UIElement key = ShownWhile(() => Accounts.Current == Way.OpenAi || Accounts.Current == Way.Claude, own);
            Grid box = new Grid();
            box.Children.Add(field);
            box.Children.Add(hint);
            Border all = new Border { Padding = new Thickness(16, 13, 15, 13), BorderThickness = new Thickness(0, 1, 0, 0), Child = Ui.Column(9, box, Ui.Row(8, Ui.Middle(who), Ui.Spacer(), send), plan, key) };
            Theme.Paint(all, Border.BorderBrushProperty, Theme.Line);
            OnUpdate(delegate
            {
                Ui.Show(all, IsReady);
                Way way = Accounts.Current;
                if (way != Way.None) name.Text = Accounts.MindOf(way).Name;
                AutomationProperties.SetName(who, Text.Get("Kim yapsın?") + " " + name.Text);
                who.IsEnabled = job == null;
                update();
            });
            return all;
        }

        void OpenMenu(Button button)
        {
            Way way = Accounts.Current;
            ContextMenu menu = new ContextMenu { PlacementTarget = button, Placement = PlacementMode.Top };
            foreach (Way other in new[] { Way.ChatGpt, Way.Claude, Way.OpenAi })
            {
                if (!Accounts.Has(other)) continue;
                Way whose = other;
                foreach (Mind m in Accounts.Minds(other))
                {
                    Mind mind = m;
                    bool isChosen = other == way && Accounts.MindOf(way).Id == m.Id;
                    // The same model may be paid in two ways.
                    string name = other == Way.OpenAi && Accounts.Has(Way.ChatGpt) ? Text.Format("%@ (kendi anahtarın)", m.Name) : m.Name;
                    menu.Items.Add(Ui.MenuItem(name, delegate
                    {
                        Accounts.Choose(whose, mind);
                        Accounts.Choose(whose);
                    }, isChosen ? Glyph.Check : null));
                }
                menu.Items.Add(new Separator());
            }
            if (session != null || choices.Count > 0 || left != null) menu.Items.Add(Ui.MenuItem(Text.Get("Yeni Sohbete Başla"), delegate
            {
                End();
                choices.Clear();
                left = null;
                Forget();
            }, Glyph.Refresh));
            menu.Items.Add(Ui.MenuItem(Text.Get("Hesapları Yönet…"), delegate { Choose(true); }, Glyph.Settings));
            menu.IsOpen = true;
        }

        internal void Choose(bool isOpen)
        {
            isChoosing = isOpen;
            openForm = Way.None;
            Say("", null);
            ScrollToTop();
        }

        // ------------------------------------------------------------------ What can be wished for

        const string Upright = "vertical (9:16, for Shorts, Reels and TikTok)";

        UIElement Wishes()
        {
            List<Ready> all = new List<Ready>
            {
                new Ready { Name = Text.Get("Kısa Klipler Çıkar"), Glyph = Glyph.Film, Wish = "Find the best moments of the recording and propose three to five short " + Upright
                    + " clips of them, each 15 to 45 seconds long; fewer if there are not so many good ones. Leave the open video as it is." },
                new Ready { Name = Text.Get("Baştan Sona Düzenle"), Glyph = Glyph.Wand, Wish = "Edit the whole video, from the beginning to the end: cut out what does not belong to it at the beginning and at the end, "
                    + "long pauses and what went wrong and was done again; place the camera well, enlarge what matters, and set the sound. Keep everything that somebody would miss." },
                new Ready { Name = Text.Get("En İyi Anları Birleştir"), Glyph = Glyph.Flag, Wish = "Make the open video a summary of its best moments, in their order and at most two minutes long. Each needs its beginning, its best moment and the reaction." },
                new Ready { Name = Text.Get("Bir Dakikaya İndir"), Glyph = Glyph.Timer, Wish = "Shorten the open video to about one minute, or to half if it is shorter than two minutes. It has to make sense by itself, with a beginning and an end." },
                new Ready { Name = Text.Get("Dikey Yap"), Glyph = Glyph.Phone, Wish = "Make the open video " + Upright + ". What matters has to fill it and be readable on a phone; the camera, or a face inside of the recording, belongs above it. Cut nothing out." },
                new Ready { Name = Text.Get("Başlık ve Açıklama Yaz"), Glyph = Glyph.Edit, Wish = "Write three titles, a description of two to four sentences and, if the video is longer than three minutes, chapters with their times in the video as it is edited now. "
                    + "Nothing but that, ready to be copied. Change nothing and propose no clips." }
            };
            return Section(Text.Get("Yapay Zekâya Yaptır"),
                Lead(Text.Get("Ne istediğini aşağıya yaz ya da birini seç. Kaydına bakar, kurguyu senin yerine yapar. Beğenmezsen tek tıkla geri alırsın.")), Tiles(all));
        }

        /// <summary>Two beside each other, all of a row equally high.</summary>
        UIElement Tiles(List<Ready> all)
        {
            Grid tiles = new Grid();
            tiles.ColumnDefinitions.Add(new ColumnDefinition());
            tiles.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            tiles.ColumnDefinitions.Add(new ColumnDefinition());
            for (int i = 0; i < all.Count; i++)
            {
                if (i % 2 == 0) tiles.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                Ready ready = all[i];
                TextBlock name = Ui.Text(ready.Name, 13.5, FontWeights.Bold), sign = Ui.Icon(ready.Glyph, 18);
                name.TextWrapping = TextWrapping.Wrap;
                name.LineHeight = 18;
                sign.HorizontalAlignment = HorizontalAlignment.Left;
                Button b = Ui.Button("", delegate
                {
                    if (ready.Own != null) ready.Own();
                    else Ask(ready.Wish, ready.Name);
                });
                b.Content = Ui.Column(9, sign, name);
                b.Height = double.NaN;
                b.MinHeight = 82;
                b.Padding = new Thickness(13, 12, 10, 12);
                b.HorizontalContentAlignment = HorizontalAlignment.Left;
                b.VerticalContentAlignment = VerticalAlignment.Top;
                b.Margin = new Thickness(0, i < 2 ? 0 : 8, 0, 0);
                Look.SetRadius(b, new CornerRadius(14));
                AutomationProperties.SetName(b, ready.Name);
                SetRow(b, i / 2);
                SetColumn(b, i % 2 * 2);
                tiles.Children.Add(b);
            }
            return tiles;
        }

        static void SetRow(UIElement e, int row)
        {
            Grid.SetRow(e, row);
        }

        static void SetColumn(UIElement e, int column)
        {
            Grid.SetColumn(e, column);
        }

        // ------------------------------------------------------------------ What Kadraj does by itself

        void CutIdle()
        {
            if (IsAtWork) return;
            Forget();
            isCutting = true;
            ownWords = Text.Get("Boş yerler aranıyor…");
            Expire();
            Model.Idle.Look(Project, Model.ShortestPause);
            OnIdle();
        }

        void OnIdle()
        {
            if (!isCutting || Model.Idle.Parts == null) return;
            isCutting = false;
            List<IdlePart> parts = Model.IdleInVideo();
            double seconds = parts.Sum(p => p.Length);
            Project before = Project;
            if (parts.Count > 0) Model.CutIdle();
            bool isCut = Project != before;
            applied = isCut ? Project : null;
            ownWords = isCut ? Text.Format("%lld boş yer kesildi, video %@ kısaldı.", parts.Count, OneDigit(seconds))
                : parts.Count > 0 ? Text.Get("Videonun tamamı hareketsiz ve sessiz. Kessem geriye bir şey kalmazdı, o yüzden dokunmadım.")
                : Text.Get("Kesilecek boş yer yok: görüntü ya da ses hep hareketli.") + (IsReady ? " " + Text.Get("Konuşma aralarını kestirmek istersen aşağıya yaz.") : "");
            Expire();
        }

        // ------------------------------------------------------------------ While it is being done

        UIElement Running()
        {
            TextBlock asked = Quote(""), now = Caption(""), said = Ui.Note("", 14);
            now.TextWrapping = TextWrapping.Wrap;
            ProgressBar bar = new ProgressBar { Maximum = 1, Height = 4 };
            OnUpdate(delegate
            {
                asked.Text = "“" + wish + "”";
                now.Text = DoingNow();
                bar.Value = double.IsNaN(done) ? 0 : done;
                Ui.Show(bar, !double.IsNaN(done));
                said.Text = writing;
                Ui.Show(said, writing.Length > 0);
            });
            return Section(Text.Get("Çalışıyor"), asked, Ui.Row(12, Ui.Middle(new Spinner(18)), Ui.Stretch(now)), bar, said,
                Small(Text.Get("Bu sırada düzenlemeye devam edebilirsin.")), Wide(Text.Get("Vazgeç"), Glyph.Close, Cancel));
        }

        string DoingNow()
        {
            switch (doing)
            {
                case Doing.Listening: return Text.Get("Kayıt dinleniyor…");
                case Doing.Looking: return Text.Get("Görüntülere bakıyor…");
                case Doing.Editing: return Text.Get("Kurguluyor…");
                case Doing.Clipping: return Text.Get("Klip hazırlıyor…");
                default: return Text.Get("Düşünüyor…");
            }
        }

        /// <summary>
        /// What was said about the last wish. The clips that were proposed stay, for the next wish may be about one of them, and so
        /// does an edit that was only half done.
        /// </summary>
        void Forget()
        {
            finding = null;
            applied = null;
            if (!isHalf) left = null;
            isSame = wasSignedOut = false;
            trouble = halt = null;
            lost = 0;
            Fail(null);
            ready = null;
            isCutting = false;
            makingProblem = null;
            Expire();
        }

        /// <param name="asked">What the model is told</param>
        /// <param name="name">What the user has pressed; null: they have written it themselves</param>
        internal void Ask(string asked, string name)
        {
            Way way = Accounts.Current;
            if (IsAtWork || asked.Length == 0 || way == Way.None || Model.IsDeleted) return;
            Forget();
            isWritten = name == null;
            wish = name ?? asked;
            writing = "";
            doing = Doing.Thinking;
            done = double.NaN;
            // A text that was written down since then, another model or key: the old conversation knows nothing of it.
            if (session != null && (session.IsOver || session.Way != way || session.Mind.Id != Accounts.MindOf(way).Id || sessionTurn != Accounts.Turn(way) || sessionSpoken != Model.Events.Spoken)) End();
            if (session == null)
            {
                Talk talk = Accounts.Begin(way, Workbench.Rules(), Workbench.Tools());
                if (talk == null) return;
                session = new Session(way, talk, Model.Folder, Model.Events);
                sessionSpoken = Model.Events.Spoken;
                sessionTurn = Accounts.Turn(way);
                // The user still sees these, and may mean one of them.
                foreach (Choice c in choices)
                {
                    if (!session.Know(c.Idea)) break;
                    c.From = session;
                }
            }
            if (isWritten) field.Text = "";
            Session s = session;
            Project now = Json.Copy(Project);
            EditorModel open = Model;
            begun = s.Cost;
            Job<Finding> mine = null;
            mine = job = new Job<Finding>("Assistant", delegate(CancellationToken cancel, Action<int, double> progress)
            {
                // Every step of the user makes another Project, so what is read here does not change.
                return s.Fulfil(asked, now, () => open.Project.Masks, (what, share) => progress((int)what, share), delegate(string more)
                {
                    Dispatcher.BeginInvoke((Action)delegate
                    {
                        if (job != mine) return;
                        writing = more;
                        Expire();
                    });
                }, cancel);
            }, delegate(Finding found, Exception e)
            {
                job = null;
                paid = s.Cost - begun;
                if (e != null)
                {
                    if (!(e is UserException || e is RefusedException || e is NoAnswerException || e is SignedOutException)) CrashLog.Write(e);
                    trouble = Kadraj.Assistant.Trouble.Of(e, way);
                }
                else Take(found, s, way);
                Exception problem = e ?? found.Problem;
                if (problem != null) GiveBack();
                wasSignedOut = problem is SignedOutException;
                if (wasSignedOut) Accounts.Tell();
                Expire();
                ScrollToTop();
                if (problem == null) LearnMinds(way);
            });
            job.Changed += delegate
            {
                doing = (Doing)mine.Stage;
                done = mine.Progress;
                Expire();
            };
            Expire();
            ScrollToTop();
        }

        /// <summary>A wish that somebody has written is not lost because nothing came of it.</summary>
        void GiveBack()
        {
            if (isWritten && field.Text.Length == 0) field.Text = wish;
        }

        /// <summary>What the plan includes, once since Kadraj began. Only for the menu, so nobody waits for it.</summary>
        void LearnMinds(Way way)
        {
            if (learning != null || isStopped || Accounts.KnowsMinds(way)) return;
            int turn = Accounts.Turn(way);
            learning = new Job<List<Mind>>("Models", (cancel, progress) => PlannedMinds(cancel), delegate(List<Mind> found, Exception e)
            {
                learning = null;
                if (e != null) CrashLog.Write(e);
                else if (turn == Accounts.Turn(way)) Accounts.Learn(found);
            });
        }

        /// <summary>Null: that is not known, and does not matter.</summary>
        static List<Mind> PlannedMinds(CancellationToken cancel)
        {
            try
            {
                return OpenAiTalk.MindsOf(OpenAiTalk.Try(ChatGpt.Pass(false, cancel), cancel));
            }
            catch (RefusedException) { }
            catch (NoAnswerException) { }
            catch (SignedOutException) { }
            catch (OperationCanceledException) { }
            catch (UserException) { }
            return null;
        }

        public void Cancel()
        {
            if (job == null) return;
            job.Cancel();
            job = null;
            // The question that is on its way is paid, too, but nobody knows yet how much that is.
            lost = session == null ? 0 : session.Cost - begun;
            GiveBack();
            // What was begun cannot be continued.
            End();
            Expire();
        }

        // ------------------------------------------------------------------ What has come of it

        void Take(Finding found, Session from, Way way)
        {
            finding = found;
            isUnseen = isHeld;
            // Those of this conversation in the order in which the model counts them; then what is left of earlier ones.
            List<Choice> now = found.Clips.ConvertAll(idea => choices.Find(c => c.Idea == idea) ?? new Choice { Idea = idea, From = from });
            now.AddRange(choices.FindAll(c => c.From != from));
            choices.Clear();
            choices.AddRange(now);
            if (found.Problem != null) halt = Kadraj.Assistant.Trouble.Of(found.Problem, way);
            if (found.Edited != null)
            {
                left = found.Edited;
                leftBefore = found.Before;
                isHalf = halt != null;
                compared = null;
                // Whoever has gone on editing meanwhile decides themselves what counts, and what is only half done nobody has seen yet.
                if (!isHalf && IsUntouched)
                {
                    if (isHeld) isDue = true;
                    else Apply();
                }
            }
            Ui.Announce(this, halt != null ? halt.Words : found.Words);
        }

        /// <summary>The user has not changed the edit since the one that waits was begun.</summary>
        bool IsUntouched
        {
            get
            {
                // Every step makes another Project, so this is only worked out once for each.
                if (compared != Project)
                {
                    compared = Project;
                    isUntouched = Session.IsSame(Project, leftBefore);
                }
                return isUntouched;
            }
        }

        /// <summary>Once something else was changed, the last step is not this one any more.</summary>
        bool CanTakeBack { get { return applied != null && Project == applied && Model.CanUndo; } }

        public void Hold()
        {
            isHeld = true;
        }

        public void Release()
        {
            isHeld = false;
            bool wasDue = isDue;
            isDue = isUnseen = false;
            if (wasDue && left != null && IsUntouched) Apply();
            OnSpeech();
        }

        void Apply()
        {
            if (left == null) return;
            Project edited = Json.Copy(left), before = Project;
            Session.KeepCovered(edited, before.Masks, leftBefore.Masks);
            left = null;
            // What Kadraj has cut by itself is not the last thing that was done any more.
            ownWords = null;
            Change(Text.Get("Yapay Zekâ Kurgusu"), p => Session.Take(edited, p), false);
            if (Project != before)
            {
                applied = Project;
                isSame = false;
            }
            // There is no step to be taken back: the last one belongs to the user.
            else isSame = true;
            Expire();
        }

        /// <summary>
        /// The edit that waits for the user. If it was left by an earlier wish, nothing else on the page tells what came of applying it.
        /// </summary>
        UIElement Waiting()
        {
            TextBlock text = Ui.Note("");
            Button apply = Wide("", Glyph.Check, Apply);
            OnUpdate(delegate
            {
                if (left == null) return;
                text.Text = !isHalf ? Text.Get("Bu sırada sen de kurguyu değiştirdin, o yüzden sormadan uygulamadım. Uygularsan seninkinin yerine geçer; geri alabilirsin.")
                    : IsUntouched ? Text.Get("Yarıda kalan işin o ana kadarki kurgusu duruyor. Uygulayıp bakabilir, beğenmezsen geri alabilirsin.")
                    : Text.Get("Yarıda kalan işin o ana kadarki kurgusu duruyor, ama sen kurguyu sonradan değiştirdin. Uygularsan seninkinin yerine geçer; geri alabilirsin.");
                Ui.SetContent(apply, isHalf ? Text.Get("Buraya Kadarını Uygula") : Text.Get("Yine de Uygula"), Glyph.Check);
            });
            return Ui.Column(12, ShownWhile(() => left != null, Ui.Column(12, Hint(text, Ui.Icon(Glyph.Info, 18), null, null), apply)),
                ShownWhile(() => left == null && isSame, Hint(Text.Get("Kurgu zaten böyle, değişen bir şey yok."), Glyph.Info)),
                ShownWhile(() => left == null && CanTakeBack, Wide(Text.Get("Geri Al"), Glyph.Undo, delegate { Model.Undo(); })));
        }

        UIElement Result()
        {
            TextBlock words = Theme.Paint(Ui.Note("", 14), TextBlock.ForegroundProperty, Theme.Text), cost = Small(""), asked = Quote("");
            words.LineHeight = 21;
            Button undo = Wide(Text.Get("Geri Al"), Glyph.Undo, delegate { Model.Undo(); }), copy = null,
                help = Wide("", Glyph.Globe, delegate { if (halt != null && halt.Page != null) Browse(halt.Page); });
            copy = Wide(Text.Get("Kopyala"), Glyph.Copy, delegate { Copy(copy, finding.Words); });
            OnUpdate(delegate
            {
                asked.Text = "“" + wish + "”";
                Ui.Show(asked, finding != null);
                Ui.Show(help, halt != null && halt.Page != null);
                if (halt != null && halt.Page != null) Ui.SetContent(help, halt.Button, Glyph.Globe);
                words.Text = finding == null ? ownWords ?? "" : halt != null ? halt.Words : finding.Words.Length > 0 ? finding.Words : finding.Edited != null ? Text.Get("Kurgu hazır.")
                    : finding.HasProposed ? Text.Get("Klipler hazır.") : Text.Get("Bir şey değişmedi.");
                cost.Text = finding == null ? "" : paid > 0 ? Text.Format("Bu iş yaklaşık %@ tuttu.", Format.Dollars(paid)) : "";
                Ui.Show(cost, cost.Text.Length > 0);
            });
            return Section(() => finding == null ? Text.Get(hasFailed ? "Olmadı" : "Kadraj yaptı") : halt != null ? Text.Get("Yarıda Kaldı") : Text.Get("Hazır"), asked, words, help,
                ShownWhile(() => isSame, Hint(Text.Get("Kurgu zaten böyle, değişen bir şey yok."), Glyph.Info)),
                ShownWhile(() => finding != null && finding.IsCutShort && halt == null, Hint(Text.Get("İş çok uzadığı için burada durdurdum. Eksik kalanı yeni bir istekle tamamlatabilirsin."), Glyph.Info)),
                ShownWhile(() => CanTakeBack, undo),
                ShownWhile(() => finding != null && finding.Edited == null && !finding.HasProposed && finding.Words.Length > 0, copy), cost);
        }

        async void Copy(Button button, string text)
        {
            if (!Ui.Copy(text)) return;
            Ui.SetContent(button, Text.Get("Kopyalandı"), Glyph.Check);
            await Task.Delay(1800);
            Ui.SetContent(button, Text.Get("Kopyala"), Glyph.Copy);
        }

        UIElement Failed()
        {
            TextBlock text = Ui.Note(""), cost = Small("");
            Button way = Wide("", Glyph.Globe, delegate { if (trouble.Page != null) Browse(trouble.Page); }),
                accounts = Wide(Text.Get("Hesapları Yönet…"), Glyph.Settings, delegate { Choose(true); });
            OnUpdate(delegate
            {
                if (trouble == null) return;
                text.Text = trouble.Words;
                Ui.Show(way, trouble.Page != null);
                if (trouble.Page != null) Ui.SetContent(way, trouble.Button, Glyph.Globe);
                // Where nobody is connected, the accounts are right below.
                Ui.Show(accounts, Accounts.Current != Way.None);
                cost.Text = paid > 0 ? Text.Format("Bu deneme yaklaşık %@ tuttu.", Format.Dollars(paid)) : "";
                Ui.Show(cost, paid > 0);
            });
            return Section(Text.Get("Olmadı"), Hint(text, Ui.Icon(Glyph.Warning, 18, Theme.Warning), null, Ui.Column(8, way, accounts)), cost);
        }

        /// <summary>Whoever gives up has nevertheless paid for what was asked until then.</summary>
        UIElement GivenUp()
        {
            TextBlock text = Ui.Note("");
            OnUpdate(delegate { text.Text = Text.Format("Vazgeçtin, kurgun olduğu gibi duruyor. O ana kadarki kısım en az %@ tuttu.", Format.Dollars(lost)); });
            return Hint(text, Ui.Icon(Glyph.Info, 18), null, null);
        }

        // ------------------------------------------------------------------ Clips

        /// <summary>The clips that were proposed: which of them does the user want?</summary>
        UIElement Ideas()
        {
            Stack rows = Ui.Column(8);
            Button make = Ui.Button("", MakeClips, "AccentButton");
            make.Height = 42;
            Look.SetRadius(make, new CornerRadius(14));
            List<Choice> shown = new List<Choice>();
            List<Project> made = new List<Project>();
            OnUpdate(delegate
            {
                List<Project> now = choices.ConvertAll(c => c.Made);
                if (!shown.SequenceEqual(choices) || !made.SequenceEqual(now))
                {
                    shown = new List<Choice>(choices);
                    made = now;
                    rows.Children.Clear();
                    foreach (Choice c in choices) rows.Children.Add(Row(c));
                }
                int wanted = choices.Count(c => c.IsWanted && c.Made == null);
                Ui.SetContent(make, making != null ? Text.Get("Yapılıyor…") : wanted < 2 ? Text.Get("Klibi Yap") : Text.Format("%lld Klibi Yap", wanted), making != null ? null : Glyph.Film);
                make.IsEnabled = making == null && wanted > 0;
                Ui.Show(make, making != null || choices.Exists(c => c.Made == null));
            });
            TextBlock problem = Ui.Note("");
            OnUpdate(delegate { problem.Text = makingProblem ?? ""; });
            return Section(() => Text.Format("%lld klip önerisi", choices.Count), rows,
                ShownWhile(() => makingProblem != null, Hint(problem, Ui.Icon(Glyph.Warning, 18, Theme.Warning), null, null)), make,
                Small(Text.Get("Her klip kütüphanende ayrı bir kayıt olur. Bu kayıt olduğu gibi kalır.")));
        }

        UIElement Row(Choice choice)
        {
            ClipIdea idea = choice.Idea;
            TextBlock times = Ui.Text(Format.Length(idea.Length) + " · " + Format.Timecode(idea.Start) + " – " + Format.Timecode(idea.End), 12.5, null, Theme.Text2);
            times.TextWrapping = TextWrapping.Wrap;
            UIElement head;
            Button button;
            if (choice.Made != null)
            {
                TextBlock sign = Ui.Icon(Glyph.Check, 14, Theme.Good), name = Caption(idea.Name);
                name.TextWrapping = TextWrapping.Wrap;
                head = Ui.Row(9, Ui.Middle(sign), Ui.Stretch(name));
                button = Ui.IconButton(Glyph.Open, Text.Get("Klibi Aç"), delegate { Open(choice); });
                AutomationProperties.SetName(button, Text.Get("Klibi Aç") + ": " + idea.Name);
            }
            else
            {
                ToggleButton wanted = Ui.Switch(idea.Name, choice.IsWanted, delegate(bool on)
                {
                    choice.IsWanted = on;
                    Expire();
                });
                TextBlock name = (TextBlock)wanted.Content;
                name.FontWeight = FontWeights.Bold;
                name.TextWrapping = TextWrapping.Wrap;
                head = wanted;
                button = Ui.IconButton(Glyph.Play, Text.Get("Kayıttaki yerini oynat"), delegate
                {
                    Model.Seek(Model.Map.NearestOutputTime(idea.Start));
                    Model.Play();
                });
                AutomationProperties.SetName(button, Text.Get("Kayıttaki yerini oynat") + ": " + idea.Name);
            }
            Stack all = Ui.Column(3, head, Ui.Row(8, Ui.Stretch(Ui.Middle(times)), Ui.Margin(button, 0, 0, -9, 0)));
            if (idea.Why.Length > 0) all.Children.Add(Small(idea.Why));
            return Theme.Paint(new Border { CornerRadius = new CornerRadius(14), Padding = new Thickness(14, 11, 14, 13), Child = all }, Border.BackgroundProperty, Theme.Fill);
        }

        void Open(Choice choice)
        {
            Guid id = choice.Made.Id;
            Project there = ProjectStore.Shared.Projects.Find(p => p.Id == id);
            if (there != null)
            {
                KadrajApp.OpenEditor(there);
                return;
            }
            // It was deleted since. Its proposal is still good.
            choice.Made = null;
            makingProblem = Text.Get("Bu klip kütüphanende artık yok. İstersen yeniden yapabilirsin.");
            Expire();
        }

        /// <summary>Each becomes a recording of its own in the library.</summary>
        void MakeClips()
        {
            List<Choice> wanted = choices.FindAll(c => c.IsWanted && c.Made == null);
            if (making != null || wanted.Count == 0) return;
            ProjectStore store = ProjectStore.Shared;
            List<Project> clips = new List<Project>();
            List<double> best = new List<double>();
            List<string> places = new List<string>();
            foreach (Choice c in wanted)
            {
                Project clip = c.Idea.CoveredAs(Project);
                clip.Id = Guid.NewGuid();
                clip.Name = Versions.FreeName(store, c.Idea.Name);
                for (int i = 2; clips.Exists(x => string.Equals(x.Name, clip.Name, StringComparison.OrdinalIgnoreCase)); i++) clip.Name = c.Idea.Name + " " + i;
                clip.CreatedAt = Timestamp.Now;
                // Title and chapters are those of the long video.
                clip.VideoTexts = null;
                clip.Export = Json.Copy(Project.Export);
                clips.Add(clip);
                places.Add(store.FolderOf(clip.Id));
                best.Add(c.Idea.Best);
            }
            string root = store.Root, folder = Model.Folder;
            makingProblem = null;
            List<Project> made = new List<Project>();
            HighlightClips.Making++;
            making = new Job<List<Project>>("Clips", delegate(CancellationToken cancel, Action<int, double> progress)
            {
                for (int i = 0; i < clips.Count && !isGone; i++)
                {
                    HighlightClips.Make(root, places[i], folder, clips[i], best[i]);
                    lock (made) made.Add(clips[i]);
                }
                return made;
            }, delegate(List<Project> all, Exception e)
            {
                HighlightClips.Making--;
                making = null;
                store.Reload();
                // Those before the one that went wrong are there.
                lock (made)
                    for (int i = 0; i < made.Count; i++) wanted[i].Made = store.Projects.Find(p => p.Id == made[i].Id) ?? made[i];
                if (e != null)
                {
                    if (!(e is UserException)) CrashLog.Write(e);
                    string problem = UserException.Describe(e, Text.Get("Klip yapılamadı"));
                    // Where they were proposed nobody looks any more, or something else stands there now.
                    if (isStopped || !choices.Exists(wanted.Contains)) KadrajApp.Tell(Text.Get("Klip yapılamadı"), problem);
                    else makingProblem = problem;
                }
                Expire();
            });
            Expire();
        }

        // ------------------------------------------------------------------ Connecting

        /// <summary>OpenAI wants the user to be told once, as soon as they are back from signing in.</summary>
        UIElement PlanNote()
        {
            Button ok = Wide(Text.Get("Tamam"), Glyph.Check, delegate
            {
                Settings.Shared.KnowsPlan = true;
                Settings.Shared.Save();
                Expire();
            });
            TextBlock text = Ui.Note(Text.Get("ChatGPT hesabın bağlandı. Burada yaptırdığın her iş ChatGPT planının kullanım hakkından düşer."));
            return Hint(text, Ui.Icon(Glyph.Info, 18), null, ok);
        }

        static Border Surface(params UIElement[] rows)
        {
            return Theme.Paint(new Border { CornerRadius = new CornerRadius(14), Padding = new Thickness(14, 13, 14, 14), Child = Ui.Column(11, rows) }, Border.BackgroundProperty, Theme.Fill);
        }

        UIElement Beginning()
        {
            Button signIn = Ui.Button(Text.Get("ChatGPT ile Devam Et"), delegate { SignIn(false); }, "AccentButton"),
                other = Wide(Text.Get("Başka Bir Hesapla Gir"), Glyph.Refresh, delegate { SignIn(true); });
            signIn.Height = 42;
            Look.SetRadius(signIn, new CornerRadius(14));
            OnUpdate(delegate { signIn.IsEnabled = connecting == null; });
            UIElement chatGpt = Surface(Caption("ChatGPT"),
                ShownWhile(() => !Accounts.Has(Way.ChatGpt), Small(Text.Get("ChatGPT hesabınla girersin, işler planının kullanım hakkından düşer. OpenAI bazı hesaplarda buna izin vermiyor; o zaman kendi anahtarın gerekir."))),
                ShownWhile(() => connecting != null && connectingWay == Way.ChatGpt, Ui.Column(11,
                    Ui.Row(12, Ui.Middle(new Spinner(18)), Ui.Stretch(Small(Text.Get("Tarayıcında OpenAI'ın sayfası açıldı. Girişi orada tamamla, burası kendiliğinden devam eder.")))),
                    Wide(Text.Get("Vazgeç"), Glyph.Close, GiveUpConnecting))),
                ShownWhile(() => !Accounts.Has(Way.ChatGpt) && !(connecting != null && connectingWay == Way.ChatGpt), Ui.Column(8, signIn,
                    // OpenAI expects the account that was here before. Without this nobody could ever change it.
                    ShownWhile(() => ChatGpt.KnowsAccount && connecting == null, other))),
                Refusal(Way.ChatGpt), Bound(Way.ChatGpt), Divider(),
                KeyForm(Way.OpenAi, openAiKey, Text.Get("OpenAI Anahtarı Kullan"),
                    Text.Get("Harcadığın kadar OpenAI hesabındaki bakiyeden düşer; en az 5 $ yüklenir. OpenAI otomatik yüklemeyi açık sunuyor, istemiyorsan kapat."), Accounts.OpenAiKeys));
            UIElement claude = Surface(Caption("Claude"),
                KeyForm(Way.Claude, claudeKey, Text.Get("Claude Anahtarı Kullan"),
                    Text.Get("Harcadığın kadar Claude Console hesabındaki bakiyeden düşer; en az 5 $ yüklenir. Anahtarı oluştururken kapsamını (Scope) tek bir çalışma alanı yap."), Accounts.ClaudeKeys),
                Divider(),
                Small(Text.Get("Claude aboneliğin mi var? O, anahtar yerine Claude uygulamasında geçer: Kadraj'ı oraya tanıt, kurguyu Claude'dan iste.")),
                Wide(Text.Get("Uygulamaya Bağla"), Glyph.Outside, delegate { Introduction.Begin(Window.GetWindow(this)); }));
            UIElement back = ShownWhile(() => isChoosing, Wide(Text.Get("Geri Dön"), Glyph.Back, delegate { Choose(false); }));
            return Section(() => Accounts.Current == Way.None ? Text.Get("Yapay Zekâya Yaptır") : Text.Get("Hesapların"), back,
                    ShownWhile(() => Accounts.Current == Way.None, Lead(Text.Get("Ne istediğini yaz, kurguyu yapay zekâ yapsın: keser, kısa klipler çıkarır, dikeye çevirir, altyazıyı ve yakınlaştırmayı ayarlar."))),
                    chatGpt, claude,
                    Hint(Text.Get("Yazdığın istek, kaydının adı, tarihi, metni ve kurgusu, kendi yaptığın karakterlerin adları, işaretlerin, farenin yeri, tıklamaların ve kısayolların, sesin nerede yükseldiği ve ekranından ya da kamerandan resimler seçtiğin şirkete gider: ChatGPT'de OpenAI'a, Claude'da Anthropic'e. Kaydın tamamı sayılır, kesip attığın yerler de; kapattığın yerler resimlerde de kapalıdır. Video ve ses dosyaların bilgisayarında kalır. Kadraj ücretsizdir, araya girip para almaz."), Glyph.Lock));
        }

        /// <summary>This one is connected, and can be disconnected.</summary>
        UIElement Bound(Way way)
        {
            TextBlock who = Theme.Paint(Value(""), TextBlock.ForegroundProperty, Theme.Text2);
            who.TextTrimming = TextTrimming.CharacterEllipsis;
            OnUpdate(delegate { who.Text = way == Way.ChatGpt ? ChatGpt.Account : ""; });
            return ShownWhile(() => Accounts.Has(way), Ui.Column(11, Ui.Row(9, Ui.Icon(Glyph.Check, 14, Theme.Good), Caption(way == Way.ChatGpt ? Text.Get("Bağlı") : Text.Get("Anahtarın bağlı")), Ui.Spacer(), who),
                ShownWhile(() => Accounts.Current != way && connecting == null, Wide(Text.Get("Bununla Devam Et"), Glyph.Check, delegate
                {
                    isChoosing = false;
                    trouble = null;
                    Accounts.Choose(way);
                    ScrollToTop();
                })),
                Wide(Text.Get("Bağlantıyı Kaldır"), Glyph.Exit, delegate { Disconnect(way); })));
        }

        void Disconnect(Way way)
        {
            if (Dialog.Ask(Window.GetWindow(this), Text.Format("%@ bağlantısı kaldırılsın mı?", Accounts.NameOf(way)),
                way == Way.ChatGpt ? Text.Get("Kadraj bu bilgisayardaki girişi unutur. ChatGPT hesabın olduğu gibi kalır.") : Text.Get("Anahtar bu bilgisayardan silinir. Hesabında açık kalır; istersen onu orada da silebilirsin."),
                new[] { Text.Get("Bağlantıyı Kaldır"), Text.Get("Vazgeç") }, 1, 0) != 0) return;
            if (session != null && session.Way == way)
            {
                Cancel();
                End();
            }
            bool isGone = Accounts.Disconnect(way, delegate
            {
                Dispatcher.BeginInvoke((Action)delegate
                {
                    if (connecting == null && !Accounts.Has(way)) Remark(way, Text.Get("OpenAI, girişin kapatıldığını doğrulamadı. İstersen ChatGPT'nin ayarlarından Kadraj'ın erişimini de kaldır."));
                });
            });
            if (!isGone) Remark(way, Text.Get("Bağlantı kapandı, ama giriş dosyası bu bilgisayardan silinemedi. Kadraj'ı kapatıp açtıktan sonra yeniden dene."));
        }

        /// <summary>Something that belongs to one of the accounts</summary>
        void Remark(Way way, string text)
        {
            connectingWay = way;
            Say(text, null);
        }

        /// <param name="known">There is a button for this page beside it already.</param>
        UIElement Refusal(Way way, string known = null)
        {
            TextBlock sign = Ui.Icon(Glyph.Warning, 15, Theme.Warning), text = Theme.Paint(Small(""), TextBlock.ForegroundProperty, Theme.Text);
            sign.VerticalAlignment = VerticalAlignment.Top;
            sign.Margin = new Thickness(0, 2, 0, 0);
            Button page = Wide("", Glyph.Globe, delegate { if (refused != null && refused.Page != null) Browse(refused.Page); });
            OnUpdate(delegate
            {
                text.Text = refusal;
                Ui.Show(page, refused != null && refused.Page != null && refused.Page != known);
                if (refused != null && refused.Page != null) Ui.SetContent(page, refused.Button, Glyph.Globe);
            });
            return ShownWhile(() => refusal.Length > 0 && connectingWay == way, Ui.Column(9, Ui.Row(9, sign, Ui.Stretch(text)), page));
        }

        /// <summary>A key of the user's own: how to get one, who is paid, and where it goes.</summary>
        UIElement KeyForm(Way way, SecretField key, string title, string money, string page)
        {
            Button connect = Ui.Button(Text.Get("Bağla"), null, "AccentButton");
            connect.Click += delegate { Connect(way, key); };
            connect.Height = 38;
            Look.SetRadius(connect, new CornerRadius(12));
            key.Entered += delegate { Connect(way, key); };
            OnUpdate(delegate
            {
                bool isTrying = connecting != null && connectingWay == way;
                connect.IsEnabled = connecting == null;
                Ui.SetContent(connect, isTrying ? Text.Get("Deneniyor…") : Text.Get("Bağla"), null);
            });
            TextBlock safe = Ui.Icon(Glyph.Lock, 14, Theme.Text2);
            safe.VerticalAlignment = VerticalAlignment.Top;
            safe.Margin = new Thickness(0, 2, 0, 0);
            Button open = Wide(title, Glyph.Lock, delegate
            {
                openForm = openForm == way ? Way.None : way;
                Say("", null);
            });
            Stack form = Ui.Column(11, Small(money), Wide(Text.Get("Anahtar Sayfasını Aç"), Glyph.Globe, delegate { Browse(page); }), key, Refusal(way, page), connect,
                Ui.Row(9, safe, Ui.Stretch(Small(Text.Format("Anahtar bu bilgisayarda, Windows'un kimlik kasasında durur ve yalnızca %@ şirketine gönderilir.", Accounts.CompanyOf(way))))));
            return Ui.Column(11, ShownWhile(() => !Accounts.Has(way) && openForm != way, open), ShownWhile(() => !Accounts.Has(way) && openForm == way, form), Bound(way));
        }

        void Say(string text, Kadraj.Assistant.Trouble why)
        {
            refusal = text;
            refused = why;
            Expire();
        }

        /// <summary>Nobody waits for it any more. Who was signed in a moment ago wanted that, and stays it.</summary>
        public void StopConnecting()
        {
            bool wasSigningIn = connecting != null && connectingWay == Way.ChatGpt;
            if (connecting != null) connecting.Cancel();
            connecting = null;
            if (signer == this) signer = null;
            if (wasSigningIn && ChatGpt.IsConnected) Accounts.ConnectPlan(null);
            Expire();
        }

        /// <summary>The user has changed their mind. If OpenAI was faster, that is taken back.</summary>
        void GiveUpConnecting()
        {
            bool wasSigningIn = connecting != null && connectingWay == Way.ChatGpt;
            if (connecting != null) connecting.Cancel();
            connecting = null;
            if (signer == this) signer = null;
            if (wasSigningIn && ChatGpt.IsConnected) Accounts.Disconnect(Way.ChatGpt);
            Expire();
        }

        /// <param name="isOther">Not with the account that was connected before</param>
        void SignIn(bool isOther)
        {
            if (connecting != null) return;
            connectingWay = Way.ChatGpt;
            if (signer != null)
            {
                Say(Text.Get("ChatGPT girişi başka bir pencerede zaten açık. Onu tamamla ya da vazgeç."), null);
                return;
            }
            signer = this;
            Say("", null);
            List<Mind> minds = null;
            connecting = new Job<object>("Sign in", delegate(CancellationToken cancel, Action<int, double> progress)
            {
                ChatGpt.SignIn(address => Dispatcher.Invoke((Action)delegate { Outside.Open(address); }), cancel, isOther);
                // Whether the plan may be used at all is only seen when it is asked for something.
                minds = OpenAiTalk.MindsOf(OpenAiTalk.Try(ChatGpt.Pass(false, cancel), cancel));
                return null;
            }, delegate(object nothing, Exception e)
            {
                connecting = null;
                signer = null;
                if (e == null)
                {
                    isChoosing = false;
                    trouble = null;
                    Accounts.ConnectPlan(minds);
                    return;
                }
                RefusedException answer = e as RefusedException;
                // Signed in, but it is no use: then it is better not to be.
                if (answer != null && (answer.Status == 401 || answer.Status == 403) && ChatGpt.IsConnected) ChatGpt.SignOut();
                else if (ChatGpt.IsConnected) Accounts.ConnectPlan(null);
                Refuse(e, Way.ChatGpt);
            });
            Expire();
        }

        void Refuse(Exception e, Way way)
        {
            if (e is OperationCanceledException)
            {
                Say(way == Way.ChatGpt ? Text.Get("Giriş yarıda kaldı.") : "", null);
                return;
            }
            Win32Exception refusedByWindows = e as Win32Exception;
            if (!(e is UserException || e is RefusedException || e is NoAnswerException || e is SignedOutException || refusedByWindows != null)) CrashLog.Write(e);
            Kadraj.Assistant.Trouble why = Kadraj.Assistant.Trouble.Of(e, way);
            Say(why.Words, why);
        }

        void Connect(Way field, SecretField box)
        {
            if (connecting != null) return;
            connectingWay = field;
            string key = Accounts.Clean(box.Value);
            if (key == null)
            {
                Say(Text.Get("Bu bir API anahtarına benzemiyor. Anahtarı oluşturduğun sayfadan kopyalayıp olduğu gibi yapıştır."), null);
                return;
            }
            // Pasted into the wrong field: nobody gets the key of somebody else.
            Way way = Accounts.Owner(key, field);
            Say("", null);
            connecting = new Job<object>("Connect", delegate(CancellationToken cancel, Action<int, double> progress)
            {
                Accounts.Try(way, key, cancel);
                return null;
            }, delegate(object nothing, Exception e)
            {
                connecting = null;
                if (e == null)
                    try
                    {
                        Accounts.Connect(way, key);
                        box.Value = "";
                        openForm = Way.None;
                        isChoosing = false;
                        trouble = null;
                        Expire();
                        return;
                    }
                    catch (Win32Exception problem)
                    {
                        Say(UserException.Describe(problem, Text.Get("Anahtar Windows'un kimlik kasasına yazılamadı.")), null);
                        return;
                    }
                Refuse(e, way);
            });
            Expire();
        }
    }
}
