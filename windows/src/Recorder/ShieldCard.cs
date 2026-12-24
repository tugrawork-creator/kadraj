using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Editor;
using Kadraj.Shield;

namespace Kadraj.Recorder
{
    /// <summary>What of the screen the viewers of a stream get to see.</summary>
    sealed class ShieldCard : FoldCard
    {
        static Settings Settings { get { return Settings.Shared; } }
        /// <summary>So many signs of programs have room on the button.</summary>
        const int Signs = 5;

        readonly Window window;
        readonly ToggleButton power, texts;
        readonly Segments mode;
        readonly Button chosen, words;
        readonly StackPanel signs = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        readonly TextBlock count = Ui.Text("", 14, FontWeights.Bold), note = Ui.Note("", 13);
        readonly ShieldList list = new ShieldList(7.5);
        readonly Popup popup = new Popup { StaysOpen = false, AllowsTransparency = true, Placement = PlacementMode.Bottom, HorizontalOffset = -12, VerticalOffset = 2, PopupAnimation = PopupAnimation.Fade };
        RecordingKind kind;

        public ShieldCard(Window window) : this(window, Ui.Column(0), Ui.Switch(Text.Get("Yayın Kalkanı"), Settings.Shared.Shield, null)) { }

        ShieldCard(Window window, Stack rows, ToggleButton power) : base(Glyph.Shield, Text.Get("Yayın Kalkanı"), power, false, rows)
        {
            this.window = window;
            this.power = power;
            power.Content = null;
            power.Click += delegate { Switch(power.IsChecked == true); };
            rows.Margin = new Thickness(14, 0, 14, 10);
            mode = new Segments(new[] { Text.Get("Seçtiklerim"), Text.Get("Her şey") }, Settings.ShieldShowsAll ? 1 : 0) { Height = 40 };
            mode.Explain(0, Text.Get("İzleyicin yalnızca seçtiğin programları görür, gerisi kapanır"));
            mode.Explain(1, Text.Get("Ekranın tamamı görünür, yalnızca özel yazılar kapanır"));
            mode.Changed += delegate(int i)
            {
                Settings.ShieldShowsAll = i == 1;
                Show();
            };

            chosen = Ui.Button("", OpenList);
            chosen.Height = 46;
            chosen.Padding = new Thickness(12, 0, 13, 0);
            chosen.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            Look.SetRadius(chosen, new CornerRadius(12));
            chosen.Content = Ui.Row(9, signs, Ui.Stretch(Ui.Middle(count)), Ui.Icon(Glyph.ChevronDown, 9));
            list.Known += ShowChosen;
            list.Changed += delegate(string key, string name, bool on)
            {
                Settings.LetStreamsShow(key, name, on);
                ShowChosen();
            };
            FillPopup();

            texts = Ui.Switch(Text.Get("Özel yazıları kapat"), Settings.ShieldTexts, delegate(bool on) { Settings.ShieldTexts = on; });
            TextBlock kinds = Ui.Note(Text.Get("E-posta, telefon, kart gibi"), 13);
            kinds.LineHeight = 17;
            texts.Content = Ui.Column(1, Ui.Text(Text.Get("Özel yazıları kapat"), 14.5, FontWeights.Bold), kinds);
            texts.Height = 56;
            texts.FocusVisualStyle = Theme.Style("LineSwitchFocus");
            Ui.Explain(texts, Text.Get("Görünen programların içindeki e-posta, telefon, IBAN, kart ve anahtarlar bulunup kapatılır. Oyunların ve tarayıcı dışındaki tam ekran programların içi okunmaz. Yardımcıdır, gözden kaçan olabilir."));

            words = Ui.Button("", delegate { if (NeverShown.Edit(window)) Show(); }, "PlainButton");
            words.Height = 32;
            words.Padding = new Thickness(8, 0, 8, 0);
            words.FontWeight = FontWeights.Bold;
            words.HorizontalAlignment = HorizontalAlignment.Left;
            Ui.Explain(words, Text.Get("Adın ya da sokağın gibi, hiç görünmemesini istediğin sözler"));
            note.LineHeight = 18;
            rows.Children.Add(mode);
            rows.Children.Add(Ui.Margin(chosen, 0, 10, 0, 0));
            rows.Children.Add(Ui.Margin(texts, 3, 6, 0, 0));
            rows.Children.Add(Ui.Margin(note, 3, 9, 3, 4));
            rows.Children.Add(Ui.Margin(words, -5, 0, 0, 0));
            Show();
        }

        // ------------------------------------------------------------------ The list

        void FillPopup()
        {
            Border plate = new Border { Margin = new Thickness(12, 2, 14, 18), CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(1) };
            Theme.Paint(plate, Border.BackgroundProperty, Theme.Menu);
            Theme.Paint(plate, Border.BorderBrushProperty, Theme.Line);
            plate.SetResourceReference(EffectProperty, "Shadow");
            Stack content = Ui.Column(4, PanelPage.Caption(Text.Get("Yayında görünenler")), list);
            content.Width = 300;
            Grid board = new Grid { UseLayoutRounding = true, Focusable = true, FocusVisualStyle = null };
            board.Children.Add(plate);
            board.Children.Add(new Border { Margin = plate.Margin, Padding = new Thickness(16, 13, 6, 10), Child = content });
            TextElement.SetFontFamily(board, Theme.Font);
            TextOptions.SetTextFormattingMode(board, TextFormattingMode.Ideal);
            KeyboardNavigation.SetTabNavigation(board, KeyboardNavigationMode.Cycle);
            KeyboardNavigation.SetDirectionalNavigation(board, KeyboardNavigationMode.Contained);
            popup.PlacementTarget = chosen;
            popup.Child = board;
            popup.Opened += delegate
            {
                chosen.IsHitTestVisible = false;        // the click that closes it must not open it again
                board.Focus();
            };
            popup.Closed += delegate { Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(delegate { chosen.IsHitTestVisible = !popup.IsOpen; })); };
            board.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key != Key.Escape) return;
                e.Handled = true;
                popup.IsOpen = false;
                chosen.Focus();
            };
        }

        void OpenList()
        {
            list.Load();
            // In tests no window comes to the front by itself.
            if (!KadrajWindow.IsTest) popup.IsOpen = true;
        }

        // ------------------------------------------------------------------ How it stands

        void Switch(bool on)
        {
            Settings.Shield = on;
            power.IsChecked = on;
            if (on) list.Load();
            Show();
            IsOpen = on;
            Describe();
        }

        protected override void OnHeader()
        {
            if (Settings.Shield) IsOpen = !IsOpen;
            else Switch(true);
        }

        /// <param name="isStreaming">Without a stream there is nobody it would hide something from.</param>
        public void Show(RecordingKind kind, bool isStreaming)
        {
            this.kind = kind;
            Ui.Show(this, isStreaming);
            if (!isStreaming) IsOpen = false;
            else if (Settings.Shield && list.All == null) list.Load();
            Show();
        }

        /// <summary>In a single window nobody else is seen: there it is about texts only.</summary>
        bool IsAboutPrograms { get { return kind != RecordingKind.Window && !Settings.ShieldShowsAll; } }

        void Show()
        {
            bool isWindow = kind == RecordingKind.Window;
            Ui.Show(mode, !isWindow);
            Ui.Show(chosen, IsAboutPrograms);
            Ui.Show(texts, IsAboutPrograms);
            note.Text = isWindow ? Text.Get("Bu pencerede e-posta, telefon, IBAN, kart ve anahtar gibi yazılar bulunup kapatılır. Yardımcıdır, gözden kaçan olabilir.")
                : Settings.ShieldShowsAll ? Text.Get("Ekranın tamamı görünür. E-posta, telefon, IBAN, kart ve anahtar gibi yazılar bulunup kapatılır. Oyunların ve tarayıcı dışındaki tam ekran programların içi okunmaz. Yardımcıdır, gözden kaçan olabilir.")
                : "";
            Ui.Show(note, note.Text.Length > 0);
            string title = NeverShown.Title;
            if (AutomationProperties.GetName(words) != title) Ui.SetContent(words, title, Glyph.Hide);
            ShowChosen();
        }

        void ShowChosen()
        {
            signs.Children.Clear();
            if (list.All != null)
                foreach (Programs.Shown p in list.All.Where(p => Settings.ShieldPrograms.Exists(s => s.Key == p.Key)).Take(Signs))
                    signs.Children.Add(Ui.Margin(ShieldList.Sign(p, 22), 0, 0, 5, 0));
            Ui.Show(signs, signs.Children.Count > 0);
            int many = Settings.ShieldPrograms.Count;
            count.Text = many == 0 ? Text.Get("Programları seç") : Text.Format("%lld program", many);
            AutomationProperties.SetName(chosen, Text.Get("Yayında görünenler") + ": " + count.Text);
            Describe();
        }

        protected override void Describe()
        {
            int many = Settings.ShieldPrograms.Count;
            Second.Text = !Settings.Shield ? Text.Get("Yalnızca seçtiğin görünür") : !IsAboutPrograms ? Text.Get("Özel yazılar kapanır")
                : kind == RecordingKind.Game ? many == 0 ? Text.Get("Yalnızca oyunun görünür") : Text.Format("Oyunun ve %lld program", many)
                : many == 0 ? Text.Get("Henüz program seçilmedi") : Text.Format("%lld program görünür", many);
            if (Settings.Shield && !IsOpen) Second.Inlines.Add(new Run("  " + Glyph.ChevronDown) { FontFamily = Theme.Icons, FontSize = 9 });
        }

        // ------------------------------------------------------------------ For the stream

        /// <summary>False after telling the user that nobody would see anything.</summary>
        public bool IsReady()
        {
            if (!Settings.Shield || !IsAboutPrograms || kind == RecordingKind.Game || Settings.ShieldPrograms.Count > 0) return true;
            Dialog.Tell(window, Text.Get("Yayında ne görünsün?"), Text.Get("Yayın Kalkanı açık, ama henüz bir program seçmedin. Böyle başlarsan izleyicin yalnızca bir kart görür."));
            IsOpen = true;
            OpenList();
            return false;
        }

        /// <summary>What was chosen here, for one stream; null: it goes out as it is.</summary>
        public ShieldRules Rules()
        {
            if (!Settings.Shield) return null;
            bool isAboutPrograms = IsAboutPrograms;
            return new ShieldRules(isAboutPrograms ? Settings.ShieldPrograms.Select(p => p.Key) : null)
            {
                ReadsTexts = !isAboutPrograms || Settings.ShieldTexts, Never = NeverShown.Words, LetsGameIn = isAboutPrograms && kind == RecordingKind.Game
            };
        }
    }
}
