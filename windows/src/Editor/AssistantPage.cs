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
    /// The tab where somebody else edits: the user says what they wish for, and ChatGPT or Claude does it, with the account of
    /// the user. What comes of it is one step of undo; clips are only made once the user has chosen them. Below lies the field
    /// for the wish, always in the same place. Nothing is sent because the page is opened, only when a button is pressed.
    /// </summary>
    sealed class AssistantPage : Grid
    {
        readonly AssistantSheet sheet;

        public AssistantPage(EditorModel model, Action<InspectorTab> show, Action<int> showText)
        {
            RowDefinitions.Add(new RowDefinition());
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            sheet = new AssistantSheet(model, show, showText);
            SetRow(sheet.Below, 1);
            Children.Add(sheet);
            Children.Add(sheet.Below);
        }

        /// <summary>Nobody waits any more for what is being done for this window.</summary>
        public void Stop()
        {
            sheet.Stop();
        }

        /// <summary>The user gives up what is being done, or Windows shuts down.</summary>
        public void Cancel()
        {
            sheet.StopConnecting();
            sheet.Cancel();
        }

        internal AssistantSheet Sheet { get { return sheet; } }
    }

    sealed class AssistantSheet : InspectorPage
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
            public bool IsWanted = true;
            /// <summary>It is in the library.</summary>
            public Project Made;
        }

        readonly Action<InspectorTab> show;
        readonly Action<int> showText;
        readonly TextBox field;
        readonly Button send;

        Session session;
        RecordingEvents sessionEvents;
        Job<Finding> job;
        Doing doing;
        double done = double.NaN;
        string wish = "", writing = "";
        Finding finding;
        Project applied;
        Kadraj.Assistant.Trouble trouble;
        double paid;
        readonly List<Choice> choices = new List<Choice>();
        Job<List<Project>> making;
        string makingProblem;
        /// <summary>What Kadraj has done by itself; null = nothing</summary>
        string ownWords;
        bool isCutting;

        // Connecting
        readonly SecretField openAiKey = new SecretField(Text.Get("OpenAI anahtarı"), "sk-…"), claudeKey = new SecretField(Text.Get("Claude anahtarı"), "sk-ant-…");
        Job<object> connecting;
        Way connectingWay, openForm;
        string refusal = "";
        Kadraj.Assistant.Trouble refused;
        bool isChoosing, isStopped;

        /// <summary>The field for the wish, below everything that scrolls</summary>
        public readonly Border Below;

        public AssistantSheet(EditorModel model, Action<InspectorTab> show, Action<int> showText) : base(model)
        {
            this.show = show;
            this.showText = showText;
            field = new TextBox { AcceptsReturn = false, TextWrapping = TextWrapping.Wrap, Height = double.NaN, MinHeight = 62, MaxHeight = 150, MaxLength = 4000, VerticalContentAlignment = VerticalAlignment.Top,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(11, 9, 11, 9) };
            send = Ui.Button(Text.Get("Yaptır"), delegate { Ask(field.Text.Trim(), null); }, "AccentButton", Glyph.Wand);
            Below = Bottom();

            Add(ShownWhile(() => IsReady && !KnowsPlan, PlanNote()),
                ShownWhile(() => IsReady && !HasNews, Section(Text.Get("Yapay Zekâ ile Düzenle"),
                    Lead(Text.Get("Ne istediğini yaz ya da birini seç. Kaydına bakar, kurguyu senin yerine yapar. Beğenmezsen tek tıkla geri alırsın.")))),
                ShownWhile(() => job != null, Running()),
                ShownWhile(() => !isChoosing && job == null && trouble != null, Failed()),
                ShownWhile(() => !isChoosing && job == null && (finding != null || ownWords != null), Result()),
                ShownWhile(() => !isChoosing && job == null && choices.Count > 0, Ideas()),
                ShownWhile(() => IsReady && job == null, Wishes()),
                ShownWhile(() => !IsReady, Beginning()));

            // The accounts belong to all windows, and outlive this one.
            Loaded += delegate
            {
                Accounts.Changed -= OnAccounts;
                Accounts.Changed += OnAccounts;
                OnAccounts();
            };
            Unloaded += delegate { Accounts.Changed -= OnAccounts; };
            Model.Idle.Changed += OnIdle;
        }

        void OnAccounts()
        {
            // Without an account there is nothing to manage: that page is the beginning again.
            if (Accounts.Current == Way.None) isChoosing = false;
            Expire();
        }

        bool IsReady { get { return !isChoosing && Accounts.Current != Way.None; } }
        bool HasNews { get { return job != null || trouble != null || finding != null || ownWords != null; } }
        static bool KnowsPlan { get { return Accounts.Current != Way.ChatGpt || Settings.Shared.KnowsPlan; } }

        public void Stop()
        {
            if (isStopped) return;
            isStopped = true;
            Model.Idle.Changed -= OnIdle;
            Accounts.Changed -= OnAccounts;
            StopConnecting();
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
                send.IsEnabled = job == null && field.Text.Trim().Length > 0;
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
            Grid box = new Grid();
            box.Children.Add(field);
            box.Children.Add(hint);
            Border all = new Border { Padding = new Thickness(16, 13, 15, 13), BorderThickness = new Thickness(0, 1, 0, 0), Child = Ui.Column(9, box, Ui.Row(8, Ui.Middle(who), Ui.Spacer(), send), plan) };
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
            if (session != null) menu.Items.Add(Ui.MenuItem(Text.Get("Yeni Sohbete Başla"), delegate
            {
                End();
                Forget();
            }, Glyph.Refresh));
            menu.Items.Add(Ui.MenuItem(Text.Get("Hesapları Yönet…"), delegate { Choose(true); }, Glyph.Settings));
            menu.IsOpen = true;
        }

        void Choose(bool isOpen)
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
            Stack rows = Section(() => HasNews ? Text.Get("Başka ne yapılsın?") : Text.Get("Hazır istekler"), Tiles(all), Free());
            return rows;
        }

        /// <summary>What Kadraj can do without anybody's help</summary>
        UIElement Free()
        {
            return Ui.Column(9, Small(Text.Get("Bunları Kadraj kendi yapar, hesap gerekmez:")), Tiles(new List<Ready>
            {
                new Ready { Name = Text.Get("Boş Yerleri Kes"), Glyph = Glyph.Cut, Own = CutIdle },
                new Ready { Name = Text.Get("Altyazı Ekle"), Glyph = Glyph.Letters, Own = AddSubtitles }
            }));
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
            if (job != null) return;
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
            if (parts.Count > 0) Model.CutIdle();
            applied = parts.Count > 0 ? Model.Project : null;
            ownWords = parts.Count > 0 ? Text.Format("%lld boş yer kesildi, video %@ kısaldı.", parts.Count, OneDigit(seconds))
                : Text.Get("Kesilecek boş yer yok: görüntü ya da ses hep hareketli.") + (IsReady ? " " + Text.Get("Konuşma aralarını kestirmek istersen aşağıya yaz.") : "");
            Expire();
        }

        void AddSubtitles()
        {
            if (Model.Speech.Spoken != null)
            {
                Change(Text.Get("Altyazıları Göster"), p => SubtitlePage.SetVisible(p, true), false);
                showText(1);
            }
            // The words have to be written down first.
            else show(InspectorTab.Text);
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

        void Forget()
        {
            finding = null;
            applied = null;
            trouble = null;
            ownWords = null;
            isCutting = false;
            makingProblem = null;
            choices.Clear();
            Expire();
        }

        /// <param name="asked">What the model is told</param>
        /// <param name="name">What the user has pressed; null: they have written it themselves</param>
        internal void Ask(string asked, string name)
        {
            Way way = Accounts.Current;
            if (job != null || asked.Length == 0 || way == Way.None || Model.IsDeleted) return;
            Forget();
            bool isWritten = name == null;
            wish = name ?? asked;
            writing = "";
            doing = Doing.Thinking;
            done = double.NaN;
            // A text that was written down since then, another model: the old conversation knows nothing of it.
            if (session != null && (session.IsOver || session.Way != way || session.Mind.Id != Accounts.MindOf(way).Id || sessionEvents != Model.Events)) End();
            if (session == null)
            {
                Talk talk = Accounts.Begin(way, Workbench.Rules(), Workbench.Tools());
                if (talk == null) return;
                session = new Session(way, talk, Model.Folder, Model.Events);
                sessionEvents = Model.Events;
            }
            if (isWritten) field.Text = "";
            Session s = session;
            Project now = Json.Copy(Project);
            double before = s.Cost;
            List<Mind> learnt = null;
            bool knows = Accounts.KnowsMinds(way);
            string soFar = "";
            Job<Finding> mine = null;
            mine = job = new Job<Finding>("Assistant", delegate(CancellationToken cancel, Action<int, double> progress)
            {
                Finding found = s.Fulfil(asked, now, (what, share) => progress((int)what, share), delegate(string more)
                {
                    Dispatcher.BeginInvoke((Action)delegate
                    {
                        if (job != mine) return;
                        writing = more;
                        Expire();
                    });
                }, cancel);
                // Not before: it is only for the menu.
                if (!knows) learnt = PlannedMinds(cancel);
                return found;
            }, delegate(Finding found, Exception e)
            {
                job = null;
                paid = s.Cost - before;
                Accounts.Learn(learnt);
                if (e != null)
                {
                    if (!(e is UserException || e is RefusedException || e is NoAnswerException || e is SignedOutException)) CrashLog.Write(e);
                    trouble = Kadraj.Assistant.Trouble.Of(e, way);
                    if (isWritten && field.Text.Length == 0) field.Text = asked;
                    if (e is SignedOutException) Accounts.Tell();
                }
                else Take(found);
                Expire();
                ScrollToTop();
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
            // What was begun cannot be continued.
            End();
            Expire();
        }

        // ------------------------------------------------------------------ What has come of it

        void Take(Finding found)
        {
            finding = found;
            foreach (ClipIdea idea in found.Clips) choices.Add(new Choice { Idea = idea });
            // Whoever has gone on editing meanwhile decides themselves what counts.
            if (found.Edited != null && Session.IsSame(Project, found.Before)) Apply();
            Ui.Announce(this, found.Words);
        }

        void Apply()
        {
            Project edited = finding.Edited;
            Change(Text.Get("Yapay Zekâ Kurgusu"), p => Session.Take(edited, p), false);
            applied = Project;
        }

        UIElement Result()
        {
            TextBlock words = Theme.Paint(Ui.Note("", 14), TextBlock.ForegroundProperty, Theme.Text), cost = Small(""), asked = Quote("");
            words.LineHeight = 21;
            Button undo = Wide(Text.Get("Geri Al"), Glyph.Undo, delegate { Model.Undo(); }), copy = null;
            copy = Wide(Text.Get("Kopyala"), Glyph.Copy, delegate { Copy(copy, finding.Words); });
            OnUpdate(delegate
            {
                asked.Text = "“" + wish + "”";
                Ui.Show(asked, finding != null);
                words.Text = finding == null ? ownWords ?? "" : finding.Words.Length > 0 ? finding.Words : finding.Edited != null ? Text.Get("Kurgu hazır.")
                    : finding.Clips.Count > 0 ? Text.Get("Klipler hazır.") : Text.Get("Bir şey değişmedi.");
                cost.Text = finding == null ? "" : paid > 0 ? Text.Format("Bu iş yaklaşık %@ tuttu.", Format.Dollars(paid)) : "";
                Ui.Show(cost, cost.Text.Length > 0);
            });
            return Section(() => finding == null ? Text.Get("Kadraj yaptı") : Text.Get("Hazır"), asked, words,
                ShownWhile(() => finding != null && finding.IsCutShort, Hint(Text.Get("İş çok uzadığı için burada durdurdum. Eksik kalanı yeni bir istekle tamamlatabilirsin."), Glyph.Info)),
                ShownWhile(() => finding != null && finding.Edited != null && applied == null, Ui.Column(12,
                    Hint(Text.Get("Bu sırada sen de kurguyu değiştirdin, o yüzden sormadan uygulamadım. Uygularsan seninkinin yerine geçer; geri alabilirsin."), Glyph.Info),
                    Wide(Text.Get("Yine de Uygula"), Glyph.Check, delegate { if (finding != null) Apply(); Expire(); }))),
                // Once something else was changed, the last step is not this one any more.
                ShownWhile(() => applied != null && Project == applied && Model.CanUndo, undo),
                ShownWhile(() => finding != null && finding.Edited == null && choices.Count == 0 && finding.Words.Length > 0, copy), cost);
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
            TextBlock text = Ui.Note("");
            Button way = Wide("", Glyph.Globe, delegate { if (trouble.Page != null) Browse(trouble.Page); }),
                accounts = Wide(Text.Get("Hesapları Yönet…"), Glyph.Settings, delegate { Choose(true); });
            OnUpdate(delegate
            {
                if (trouble == null) return;
                text.Text = trouble.Words;
                Ui.Show(way, trouble.Page != null);
                if (trouble.Page != null) Ui.SetContent(way, trouble.Button, Glyph.Globe);
            });
            return Section(Text.Get("Olmadı"), Hint(text, Ui.Icon(Glyph.Warning, 18, Theme.Warning), null, Ui.Column(8, way, accounts)));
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
            OnUpdate(delegate
            {
                if (!shown.SequenceEqual(choices) || choices.Exists(c => c.Made != null))
                {
                    shown = new List<Choice>(choices);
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
                button = Ui.IconButton(Glyph.Open, Text.Get("Klibi Aç"), delegate { KadrajApp.OpenEditor(choice.Made); });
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
                Project clip = Json.Copy(c.Idea.Project);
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
            making = new Job<List<Project>>("Clips", delegate(CancellationToken cancel, Action<int, double> progress)
            {
                for (int i = 0; i < clips.Count; i++)
                {
                    HighlightClips.Make(root, places[i], folder, clips[i], best[i]);
                    lock (made) made.Add(clips[i]);
                }
                return made;
            }, delegate(List<Project> all, Exception e)
            {
                making = null;
                store.Reload();
                // Those before the one that went wrong are there.
                lock (made)
                    for (int i = 0; i < made.Count; i++) wanted[i].Made = store.Projects.Find(p => p.Id == made[i].Id) ?? made[i];
                if (e != null)
                {
                    if (!(e is UserException)) CrashLog.Write(e);
                    makingProblem = UserException.Describe(e, Text.Get("Klip yapılamadı"));
                    if (isStopped) KadrajApp.Tell(Text.Get("Klip yapılamadı"), makingProblem);
                }
                Expire();
            });
            Expire();
        }

        // ------------------------------------------------------------------ Connecting

        void Browse(string address)
        {
            try
            {
                Outside.Open(address);
            }
            catch (Win32Exception e)
            {
                Dialog.Tell(Window.GetWindow(this), Text.Get("Tarayıcı açılamadı"), e.Message + "\n\n" + address);
            }
        }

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
            Button signIn = Ui.Button(Text.Get("ChatGPT ile Devam Et"), SignIn, "AccentButton");
            signIn.Height = 42;
            Look.SetRadius(signIn, new CornerRadius(14));
            OnUpdate(delegate { signIn.IsEnabled = connecting == null; });
            UIElement chatGpt = Surface(Caption("ChatGPT"),
                ShownWhile(() => !Accounts.Has(Way.ChatGpt), Small(Text.Get("ChatGPT hesabınla girersin, işler planının kullanım hakkından düşer. OpenAI bazı hesaplarda buna izin vermiyor; o zaman kendi anahtarın gerekir."))),
                ShownWhile(() => connecting != null && connectingWay == Way.ChatGpt, Ui.Column(11,
                    Ui.Row(12, Ui.Middle(new Spinner(18)), Ui.Stretch(Small(Text.Get("Tarayıcında OpenAI'ın sayfası açıldı. Girişi orada tamamla, burası kendiliğinden devam eder.")))),
                    Wide(Text.Get("Vazgeç"), Glyph.Close, StopConnecting))),
                ShownWhile(() => !Accounts.Has(Way.ChatGpt) && !(connecting != null && connectingWay == Way.ChatGpt), signIn),
                Refusal(Way.ChatGpt), Bound(Way.ChatGpt), Divider(),
                KeyForm(Way.OpenAi, openAiKey, Text.Get("OpenAI Anahtarı Kullan"),
                    Text.Get("Harcadığın kadar OpenAI hesabındaki bakiyeden düşer; en az 5 $ yüklenir. OpenAI otomatik yüklemeyi açık sunuyor, istemiyorsan kapat."), Accounts.OpenAiKeys));
            UIElement claude = Surface(Caption("Claude"),
                KeyForm(Way.Claude, claudeKey, Text.Get("Claude Anahtarı Kullan"),
                    Text.Get("Harcadığın kadar Claude Console hesabındaki bakiyeden düşer; en az 5 $ yüklenir. Anahtarı oluştururken kapsamını (Scope) tek bir çalışma alanı yap."), Accounts.ClaudeKeys),
                Divider(),
                Small(Text.Get("Claude aboneliğin mi var? O, anahtar yerine Claude uygulamasında geçer: Kadraj'ı oraya tanıt, kurguyu Claude'dan iste.")),
                Wide(Text.Get("Uygulamaya Bağla"), Glyph.Outside, delegate { Introduction.Begin(Window.GetWindow(this)); }));
            Button back = Wide(Text.Get("Geri Dön"), Glyph.Back, delegate { Choose(false); });
            return Ui.Column(22, Section(() => Accounts.Current == Way.None ? Text.Get("Yapay Zekâ ile Düzenle") : Text.Get("Hesapların"),
                    ShownWhile(() => Accounts.Current != Way.None, back),
                    ShownWhile(() => Accounts.Current == Way.None, Lead(Text.Get("Ne istediğini yaz, kurguyu ChatGPT ya da Claude yapsın: keser, kısa klipler çıkarır, dikeye çevirir, altyazıyı ve yakınlaştırmayı ayarlar."))),
                    chatGpt, claude,
                    Hint(Text.Get("Kaydının metni, tıklama ve kısayol zamanları ve videodan küçük resimler seçtiğin şirkete gider: ChatGPT'de OpenAI'a, Claude'da Anthropic'e. Video ve ses dosyaların bilgisayarında kalır. Kadraj ücretsizdir, araya girip para almaz."), Glyph.Lock)),
                ShownWhile(() => Accounts.Current == Way.None, Free()));
        }

        /// <summary>This one is connected, and can be disconnected.</summary>
        UIElement Bound(Way way)
        {
            TextBlock who = Theme.Paint(Value(""), TextBlock.ForegroundProperty, Theme.Text2);
            who.TextTrimming = TextTrimming.CharacterEllipsis;
            OnUpdate(delegate { who.Text = way == Way.ChatGpt ? ChatGpt.Account : ""; });
            return ShownWhile(() => Accounts.Has(way), Ui.Column(11, Ui.Row(9, Ui.Icon(Glyph.Check, 14, Theme.Good), Caption(way == Way.ChatGpt ? Text.Get("Bağlı") : Text.Get("Anahtarın bağlı")), Ui.Spacer(), who),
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
            Accounts.Disconnect(way);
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

        public void StopConnecting()
        {
            if (connecting != null) connecting.Cancel();
            connecting = null;
            Expire();
        }

        void SignIn()
        {
            if (connecting != null) return;
            connectingWay = Way.ChatGpt;
            Say("", null);
            List<Mind> minds = null;
            connecting = new Job<object>("Sign in", delegate(CancellationToken cancel, Action<int, double> progress)
            {
                ChatGpt.SignIn(address => Dispatcher.Invoke((Action)delegate { Outside.Open(address); }), cancel);
                // Whether the plan may be used at all is only seen when it is asked for something.
                minds = OpenAiTalk.MindsOf(OpenAiTalk.Try(ChatGpt.Pass(false, cancel), cancel));
                return null;
            }, delegate(object nothing, Exception e)
            {
                connecting = null;
                if (e == null)
                {
                    isChoosing = false;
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
            string key = WiroKey.Clean(box.Value);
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
