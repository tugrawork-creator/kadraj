using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Kadraj.App;
using Kadraj.Capture;
using Kadraj.Design;

namespace Kadraj.Recorder
{
    /// <summary>A card that says in two lines how things stand, and opens to change them.</summary>
    class FoldCard : Border
    {
        const double Head = 64, Slim = 46;

        readonly Fold fold;
        readonly Button header;
        readonly TextBlock sign, name;
        readonly Grid row;
        /// <summary>It opens: another one may have to close for that.</summary>
        public event Action Opens;
        /// <summary>It has opened or closed.</summary>
        public event Action Folded;

        /// <summary>Below the title: how things stand.</summary>
        protected readonly TextBlock Second = Ui.Note("", 13.5);

        /// <param name="right">At the right end of the title</param>
        /// <param name="isPart">The right end belongs to the button that opens the card; otherwise it takes its clicks itself</param>
        protected FoldCard(string glyph, string title, FrameworkElement right, bool isPart, UIElement body)
        {
            CornerRadius = new CornerRadius(Theme.CardRadius);
            Theme.Paint(this, BackgroundProperty, Theme.Card);
            sign = Ui.Icon(glyph, 21);
            name = Ui.Text(title, 15.5, FontWeights.Bold);
            Second.LineHeight = 18;
            right.HorizontalAlignment = HorizontalAlignment.Right;
            right.VerticalAlignment = VerticalAlignment.Center;
            right.Margin = new Thickness(0, 0, isPart ? 18 : 14, 0);
            row = new Grid { MinHeight = Head, Background = Brushes.Transparent };
            Border over = new Border { CornerRadius = new CornerRadius(Theme.CardRadius), Opacity = 0 };
            Theme.Paint(over, BackgroundProperty, Theme.Fill);
            sign.HorizontalAlignment = HorizontalAlignment.Left;
            sign.Margin = new Thickness(17, 0, 0, 0);
            row.Children.Add(over);
            row.Children.Add(sign);
            row.Children.Add(Ui.Margin(Ui.Middle(Ui.Column(0, name, Second)), 52, 9, isPart ? 44 : 70, 9));
            header = new Button { Style = Theme.Style("BareButton"), Content = row, Cursor = Cursors.Hand, FocusVisualStyle = Theme.Style("RoundedFocus") };
            Look.SetRadius(header, CornerRadius);
            header.Click += delegate { OnHeader(); };
            header.MouseEnter += delegate { Ui.Fade(over, 1, 0.1); };
            header.MouseLeave += delegate { Ui.Fade(over, 0, 0.15); };
            AutomationProperties.SetName(header, title);
            Grid head = new Grid();
            head.Children.Add(header);
            if (isPart) row.Children.Add(right);
            else head.Children.Add(right);
            fold = new Fold(body);
            Child = Ui.Column(0, head, fold);
        }

        protected virtual void OnHeader()
        {
            IsOpen = !IsOpen;
        }

        protected virtual void Describe() { }

        /// <summary>Only its title, to make room for one that is open.</summary>
        public bool IsSlim
        {
            set
            {
                row.MinHeight = value ? Slim : Head;
                Ui.Show(Second, !value);
            }
        }

        /// <summary>Whether there is something to do here at all. If not, the second line says why.</summary>
        protected bool IsPossible
        {
            set
            {
                header.IsEnabled = value;
                sign.Opacity = name.Opacity = value ? 1 : 0.5;
            }
        }

        public bool IsOpen
        {
            get { return fold.IsOpen; }
            set
            {
                if (fold.IsOpen == value) return;
                fold.IsOpen = value;
                Describe();
                if (value && Opens != null) Opens();
                if (Folded != null) Folded();
            }
        }
    }

    /// <summary>How it is recorded. Closed it says the most important of it.</summary>
    sealed class OptionsCard : FoldCard
    {
        static Settings Settings { get { return Settings.Shared; } }

        readonly TextBlock chevron;
        readonly FrameworkElement rate, countdown, shortcuts, outputs, zoom, sound;
        /// <summary>This computer has more than one output.</summary>
        bool hasOutputs;
        RecordingKind kind;

        public OptionsCard() : this(Ui.Icon(Glyph.ChevronDown, 12), Ui.Column(0)) { }

        OptionsCard(TextBlock chevron, Stack rows) : base(Glyph.Settings, Text.Get("Ayarlar"), chevron, true, rows)
        {
            this.chevron = chevron;
            rows.Margin = new Thickness(17, 0, 14, 12);
            Segments fps = new Segments(new[] { "30 fps", "60 fps" }, Settings.Fps == 30 ? 0 : 1) { Width = 152, Height = 40 };
            fps.Changed += delegate(int i)
            {
                Settings.Fps = i == 0 ? 30 : 60;
                Describe();
            };
            rate = Ui.Row(12, Ui.Stretch(Ui.Text(Text.Get("Kare hızı"), 14.5, FontWeights.Bold)), fps);
            rate.Height = 48;
            Ui.Explain(rate, Text.Get("Saniyedeki görüntü sayısı. 60 daha akıcı görünür."));
            rate.VerticalAlignment = VerticalAlignment.Top;
            countdown = Row(Text.Get("3 saniye geri sayım"), null, Settings.Countdown, delegate(bool on)
            {
                Settings.Countdown = on;
                Describe();
            });
            shortcuts = Row(Text.Get("Klavye kısayollarını kaydet"), Text.Get("Ctrl+C gibi; yazdıkların kaydedilmez."), Settings.Shortcuts, delegate(bool on) { Settings.Shortcuts = on; });
            outputs = Row(Text.Get("Öteki ses çıkışlarını da kaydet"), Text.Get("Discord ayrı çıkıştaysa o da duyulur."), Settings.OtherOutputs, delegate(bool on) { Settings.OtherOutputs = on; });
            zoom = Row(Text.Get("Tıkladığın yere yakınlaştır"), Text.Get("Yalnızca canlı yayında"), Settings.LiveZoom, delegate(bool on) { Settings.LiveZoom = on; });
            sound = Row(Text.Get("Klip kaydedilince ses çal"), Text.Get("Sorun olunca kapalıyken de çalar."), Settings.ClipSound, delegate(bool on)
            {
                Settings.ClipSound = on;
                if (on) Media.Chime.Good();
            });
            Ui.Explain(sound, Text.Get("Kısa bir tık sesi. Bilgisayarın sesiyle birlikte kayda, kliplere ve yayına da girer."));
            foreach (UIElement e in new UIElement[] { rate, countdown, shortcuts, outputs, zoom, sound }) rows.Children.Add(e);
            Describe();
            // Windows may take its time to answer.
            Task.Run(delegate
            {
                bool has = OtherOutputs.HasOthers();
                Dispatcher.BeginInvoke((Action)delegate
                {
                    hasOutputs = has;
                    ShowOutputs();
                });
            });
        }

        void ShowOutputs()
        {
            Ui.Show(outputs, hasOutputs && kind != RecordingKind.Camera && Settings.SystemAudio);
            // With all five of them, and up to three cards above, there would be no room left for the button that starts.
            bool isBrief = outputs.Visibility == Visibility.Visible && zoom.Visibility == Visibility.Visible;
            rate.Height = isBrief ? 44 : 48;
            foreach (FrameworkElement row in new[] { countdown, shortcuts, outputs, zoom, sound })
            {
                Stack both = ((ToggleButton)row).Content as Stack;
                if (both != null) Ui.Show(both.Children[1], !isBrief);
                row.Height = isBrief ? 40 : both == null ? 44 : 58;
            }
        }

        /// <param name="note">Below the title, and for whoever points at it: there is not always room below</param>
        static ToggleButton Row(string title, string note, bool on, Action<bool> changed)
        {
            ToggleButton b = Ui.Switch(title, on, changed);
            TextBlock name = Ui.Text(title, 14.5, FontWeights.Bold), more = Ui.Note(note ?? "", 13);
            more.LineHeight = 17;
            b.Content = note == null ? (object)name : Ui.Column(1, name, more);
            b.Height = note == null ? 44 : 58;
            if (note != null) Ui.Explain(b, note);
            b.FocusVisualStyle = Theme.Style("LineSwitchFocus");
            return b;
        }

        /// <param name="isStreaming">Whether the recording is streamed as well</param>
        public void Show(RecordingKind kind, bool isStreaming)
        {
            this.kind = kind;
            bool isScreen = kind == RecordingKind.Screen || kind == RecordingKind.Window;
            Ui.Show(rate, kind != RecordingKind.Camera);
            // A game has no countdown in front of it, and nobody listens to its keys.
            Ui.Show(countdown, kind != RecordingKind.Game);
            Ui.Show(shortcuts, isScreen);
            Ui.Show(sound, kind == RecordingKind.Game && Settings.Replay);
            Ui.Show(zoom, isScreen && isStreaming);
            ShowOutputs();
            Describe();
        }

        protected override void Describe()
        {
            chevron.Text = IsOpen ? Glyph.ChevronUp : Glyph.ChevronDown;
            string rate = (Settings.Fps == 30 ? 30 : 60) + " fps", wait = Settings.Countdown ? Text.Get("3 sn geri sayım") : Text.Get("geri sayım yok");
            Second.Text = kind == RecordingKind.Game ? rate + " · " + Text.Get("oyunda geri sayım yok") : kind == RecordingKind.Camera ? wait : rate + " · " + wait;
        }
    }
}
