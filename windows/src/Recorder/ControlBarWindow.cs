using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Kadraj.App;
using Kadraj.Capture;
using Kadraj.Design;
using Kadraj.Interop;
using Kadraj.Live;
using Kadraj.Shield;

namespace Kadraj.Recorder
{
    /// <summary>Whether a stream is on air, as a coloured sign with a word.</summary>
    sealed class LiveBadge : Border
    {
        readonly TextBlock word;

        public LiveBadge(double size, double height)
        {
            word = Ui.Text("", size, FontWeights.ExtraBold);
            Height = height;
            CornerRadius = new CornerRadius(height * 0.29);
            Padding = new Thickness(size * 0.62, 0, size * 0.62, 0);
            VerticalAlignment = VerticalAlignment.Center;
            Child = word;
            Ui.Show(this, false);
        }

        public void Show(RecordingStatus s)
        {
            Ui.Show(this, s.Live != null);
            if (s.Live == null) return;
            string tip;
            switch (s.Live.Value)
            {
                case LiveState.Connecting:
                    Say(Text.Get("BAĞLANIYOR"), Theme.Warning, Theme.OnRecord);
                    tip = s.LiveProblem != null ? Text.Format("%@ ile bağlantı kurulamadı, yeniden deneniyor. %@", s.LiveName, s.LiveProblem) : Text.Format("%@ ile bağlantı kuruluyor…", s.LiveName);
                    break;
                case LiveState.Live:
                    Say(Text.Get("CANLI"), Theme.Record, Theme.OnRecord);
                    tip = Text.Format("%@ yayında: %@ Mb/sn, %@ kare gönderilemedi", s.LiveName, s.LiveRate.ToString("0.0", Text.Culture), s.LiveDropped.ToString(Text.Culture));
                    break;
                case LiveState.Reconnecting:
                    Say(Text.Get("BAĞLANIYOR"), Theme.Warning, Theme.OnRecord);
                    tip = s.LiveProblem != null ? Text.Format("%@ ile bağlantı koptu, yeniden deneniyor. %@", s.LiveName, s.LiveProblem) : Text.Format("%@ ile bağlantı koptu, yeniden deneniyor", s.LiveName);
                    break;
                default:
                    Say(Text.Get("YAYIN DURDU"), Theme.FillStrong, Theme.Text);
                    tip = s.LiveProblem != null ? Text.Format("Yayın durdu: %@", s.LiveProblem) : Text.Get("Yayın durdu");
                    break;
            }
            if (s.LiveParts.Length > 1) tip = string.Join("\n", s.LiveParts.Select(Tell)) + (s.Live == LiveState.Live ? "\n" + Text.Format("Toplam %@ Mb/sn", s.LiveRate.ToString("0.0", Text.Culture)) : "");
            if (s.Live == LiveState.Live && s.LiveIsLowered) tip += "\n" + Text.Get("İnternetin hepsini taşıyamıyor. Yayın takılmasın diye görüntü şimdilik daha az ayrıntılı gidiyor, bağlantı düzelince kendiliğinden netleşir. Kaydın bundan etkilenmez.");
            if ((string)ToolTip != tip) ToolTip = tip;
        }

        /// <summary>One of several services</summary>
        static string Tell(LivePart p)
        {
            switch (p.State)
            {
                case LiveState.Connecting: return p.Name + ": " + (p.Problem != null ? Text.Format("bağlantı kurulamadı, yeniden deneniyor. %@", p.Problem) : Text.Get("bağlantı kuruluyor…"));
                case LiveState.Live: return p.Name + ": " + (p.Dropped > 0 ? Text.Format("yayında, %@ kare gönderilemedi", p.Dropped.ToString(Text.Culture)) : Text.Get("yayında"));
                case LiveState.Reconnecting: return p.Name + ": " + (p.Problem != null ? Text.Format("bağlantı koptu, yeniden deneniyor. %@", p.Problem) : Text.Get("bağlantı koptu, yeniden deneniyor"));
                default: return p.Name + ": " + (p.Problem != null ? Text.Format("durdu. %@", p.Problem) : Text.Get("durdu"));
            }
        }

        void Say(string text, Brush back, Brush color)
        {
            if (word.Text == text) return;
            word.Text = text;
            Theme.Paint(word, TextBlock.ForegroundProperty, color);
            Theme.Paint(this, BackgroundProperty, back);
        }
    }

    /// <summary>
    /// The bar at the lower edge while it records: for how long already, whether the stream and the devices are well, and what
    /// can be done. All of it has a name; only "stop" is large and red.
    /// </summary>
    sealed class ControlBarWindow : OverlayWindow
    {
        const double Room = 26, High = 64, Strip = 38, Asked = 50, Radius = 20;
        /// <summary>On a display that is narrower than this, how much the stream sends is told by a tip only.</summary>
        const double Wide = 1500;

        /// <summary>A sign with its name below it. Lit: it works.</summary>
        sealed class Cell
        {
            public readonly TextBlock Sign, Name;
            public readonly Stack All;
            /// <summary>What was told last.</summary>
            public DeviceState? State;

            public Cell(string glyph, string name, UIElement beside)
            {
                Sign = Ui.Icon(glyph, 17);
                Name = Ui.Text(name, 12, FontWeights.Medium, Theme.Text2);
                Name.HorizontalAlignment = HorizontalAlignment.Center;
                UIElement above = beside == null ? (UIElement)Sign : Ui.Row(7, Sign, beside);
                ((FrameworkElement)above).HorizontalAlignment = HorizontalAlignment.Center;
                ((FrameworkElement)above).Height = 20;
                Sign.LineHeight = 20;
                All = Ui.Column(1, above, Name);
                All.VerticalAlignment = VerticalAlignment.Center;
                All.Background = Brushes.Transparent;
            }
        }

        readonly RecordingCoordinator coordinator;
        readonly Ellipse dot = Ui.Middle(Theme.Paint(new Ellipse { Width = 11, Height = 11 }, Shape.FillProperty, Theme.Record));
        readonly TextBlock waits = Ui.Icon(Glyph.Pause, 15), clock = Ui.Text("00:00", 25, FontWeights.ExtraBold), paused = Ui.Text(Text.Get("Duraklatıldı"), 14, FontWeights.Bold);
        readonly LiveBadge live = new LiveBadge(12.5, 26);
        readonly TextBlock liveRate = Ui.Text("", 14, FontWeights.Bold);
        readonly LevelMeter meter = new LevelMeter();
        readonly Cell microphone, camera, mark, pause, desk;
        readonly Button pauseButton, deskButton;
        /// <summary>Whether the viewers may see the program that the user has just gone to</summary>
        readonly Border shieldRow;
        readonly TextBlock shieldTitle = Ui.Text("", 14, FontWeights.Bold);
        readonly ShieldQuestion shieldQuestion = new ShieldQuestion();
        string askedAbout;
        bool? wasAway, wasUnheard;
        readonly TextBlock markCount = Ui.Text("", 11, FontWeights.ExtraBold, Theme.OnRecord);
        readonly Border markBadge, warningRow;
        readonly TextBlock warning = Ui.Text("", 14, FontWeights.Bold, Theme.OnRecord);
        readonly Stack normal, question;
        readonly bool isWide;
        /// <summary>What ShowPaused was last told.</summary>
        bool? wasPaused;
        readonly TextBlock questionTitle = Ui.Text("", 15, FontWeights.Bold);
        /// <summary>A question that nobody answers goes away: later, somebody who wants to stop would find it in place of the button.</summary>
        const double Patience = 12;
        long asksUntil;

        public ControlBarWindow(RecordingCoordinator coordinator, CaptureSource source) : base(960, High + Strip + Asked + 2 * Room, source)
        {
            this.coordinator = coordinator;
            isWide = Area.Width / Scale >= Wide;
            System.Windows.Documents.Typography.SetNumeralAlignment(clock, FontNumeralAlignment.Tabular);
            System.Windows.Documents.Typography.SetNumeralAlignment(liveRate, FontNumeralAlignment.Tabular);
            Grid sign = new Grid { Width = 15 };
            sign.Children.Add(dot);
            sign.Children.Add(waits);
            Stack time = Ui.Row(11, sign, clock, paused), stream = Ui.Row(9, live, liveRate);
            stream.Margin = new Thickness(16, 0, 0, 0);

            microphone = new Cell(Glyph.Microphone, Text.Get("Mikrofon"), meter);
            camera = new Cell(Glyph.Video, Text.Get("Kamera"), null);
            mark = new Cell(Glyph.Flag, Text.Get("İşaretle"), null);
            pause = new Cell(Glyph.Pause, Text.Get("Duraklat"), null);
            markBadge = new Border
            {
                Child = markCount, MinWidth = 18, Height = 18, CornerRadius = new CornerRadius(9), Padding = new Thickness(5, 0, 5, 0), Margin = new Thickness(0, -5, -5, 0),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top
            };
            markCount.HorizontalAlignment = HorizontalAlignment.Center;
            Theme.Paint(markBadge, Border.BackgroundProperty, Theme.Orange);
            Grid marks = new Grid();
            marks.Children.Add(Explained(Tile(mark, coordinator.Mark), Text.Get("Bu anı işaretler; düzenleyicide kolayca bulursun."), HotKeys.CanMark ? HotKeys.MarkName : null));
            marks.Children.Add(markBadge);
            pauseButton = Tile(pause, coordinator.TogglePause);
            desk = new Cell(Glyph.Live, Text.Get("Masa"), null);
            deskButton = Tile(desk, OpenDesk);

            Button stop = Ui.Button(Text.Get("Durdur"), delegate { Task t = coordinator.Stop(); }, "RecordButton");
            Border square = Ui.Middle(new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(3.5), Background = Theme.OnRecord });
            TextBlock stopName = Ui.Text(Text.Get("Durdur"), 16, FontWeights.ExtraBold, Theme.OnRecord);
            stop.Content = Ui.Row(10, square, stopName);
            Enlarge(stop, 20);
            Explained(stop, Text.Get("Kaydı durdurur ve düzenleyicide açar"), HotKeys.IsAvailable ? HotKeys.RecordName : null);
            Button remove = Tile(new Cell(Glyph.Delete, Text.Get("Kaydı sil"), null), delegate { Ask(true); });
            remove.Background = Brushes.Transparent;
            Ui.Explain(remove, Text.Get("Geri Dönüşüm Kutusu'na taşır; önce sorar"));
            normal = Ui.Row(0, Ui.Margin(microphone.All, 0, 0, 18, 0), Ui.Margin(camera.All, 0, 0, 18, 0), Ui.Margin(deskButton, 0, 0, 6, 0), marks, Ui.Margin(pauseButton, 6, 0, 0, 0), Ui.Margin(stop, 8, 0, 0, 0),
                Ui.Margin(Ui.VerticalLine(28), 9, 0, 3, 0), remove);

            Button yes = Ui.Button(Text.Get("Sil"), delegate { Task t = coordinator.Cancel(); }, "Button", Glyph.Delete), no = Ui.Button(Text.Get("Vazgeç"), delegate { Ask(false); });
            Enlarge(yes, 20);
            Enlarge(no, 20);
            // It lies about where the red "stop" was: only its letters are red. And the second click of somebody in a hurry
            // meets the other one, at the end, where the first was made.
            Theme.Paint(yes, BackgroundProperty, Theme.Fill);
            Theme.Paint(yes, ForegroundProperty, Theme.Danger);
            Stack asked = Ui.Margin(Ui.Column(0, questionTitle, Ui.Text(Text.Get("Geri Dönüşüm Kutusu'ndan geri alabilirsin."), 13, null, Theme.Text2)), 0, 0, 12, 0);
            asked.VerticalAlignment = VerticalAlignment.Center;
            question = Ui.Row(8, Ui.Stretch(asked), yes, no);
            foreach (UIElement e in new UIElement[] { question, waits, paused, markBadge, liveRate, deskButton }) Ui.Show(e, false);

            Grid bar = Plate(Ui.Row(0, time, stream, Ui.Stretch(new Border { MinWidth = 26 }), normal, question), new Thickness(20, 0, 8, 0));
            bar.Height = High;
            // What is wrong, on a strip that looks out from behind the bar.
            warningRow = new Border { CornerRadius = new CornerRadius(Radius, Radius, 0, 0), Margin = new Thickness(0, 0, 0, -Radius), Padding = new Thickness(20, 0, 20, Radius), MinHeight = Strip + Radius };
            Theme.Paint(warningRow, Border.BackgroundProperty, Theme.Warning);
            Stack told = Ui.Row(9, Ui.Icon(Glyph.Warning, 16, Theme.OnRecord), warning);
            told.HorizontalAlignment = HorizontalAlignment.Center;
            warningRow.Child = told;
            Ui.Show(warningRow, false);
            Button show = Ui.Button(Text.Get("Göster"), delegate { AnswerShield(true); }), hide = Ui.Button(Text.Get("Gizli Kalsın"), delegate { AnswerShield(false); });
            foreach (Button b in new[] { show, hide })
            {
                b.Height = 34;
                b.Padding = new Thickness(14, 0, 14, 0);
                b.FontSize = 13.5;
                b.Focusable = false;
                Look.SetRadius(b, new CornerRadius(10));
            }
            Ui.Explain(show, Text.Get("İzleyicin bu programı görür, sonraki yayınlarda da"));
            Ui.Explain(hide, Text.Get("Bu yayında bir daha sorulmaz"));
            shieldRow = new Border { CornerRadius = new CornerRadius(Radius, Radius, 0, 0), BorderThickness = new Thickness(1, 1, 1, 0), Margin = new Thickness(0, 0, 0, -Radius), Padding = new Thickness(20, 0, 8, Radius), MinHeight = Asked + Radius };
            Theme.Paint(shieldRow, Border.BackgroundProperty, Theme.Ground);
            Theme.Paint(shieldRow, Border.BorderBrushProperty, Theme.Rim);
            shieldRow.Child = Ui.Row(8, Ui.Icon(Glyph.Shield, 16, Theme.Good), Ui.Stretch(Ui.Middle(shieldTitle)), hide, show);
            Ui.Show(shieldRow, false);
            Stack all = Ui.Column(0, shieldRow, warningRow, bar);
            all.HorizontalAlignment = HorizontalAlignment.Center;
            all.VerticalAlignment = VerticalAlignment.Bottom;
            all.Margin = new Thickness(Room, 0, Room, Room);
            all.MouseLeftButtonDown += delegate { DragMove(); };
            Content = all;
            Corner = Radius;
            Shade = Room;

            coordinator.StatusChanged += Update;
            Closed += delegate { coordinator.StatusChanged -= Update; };
            Update();
        }

        void OpenDesk()
        {
            Point p = deskButton.PointToScreen(new Point(deskButton.ActualWidth / 2, 0));
            coordinator.ToggleDesk(new Desktop.PointI((int)p.X, (int)p.Y));
        }

        void AnswerShield(bool isShown)
        {
            if (askedAbout == null) return;
            shieldQuestion.Answer(askedAbout);
            if (isShown) coordinator.LetStreamShow(askedAbout, Programs.NameOf(askedAbout), true);
            askedAbout = null;
            Ui.Show(shieldRow, false);
        }

        /// <summary>What the viewers see is told where one looks anyway; a question comes only about something in front of the user.</summary>
        void ShowShield(ShieldStatus s)
        {
            string about = shieldQuestion.About(s, RecordingClock.Now);
            if (about != askedAbout)
            {
                askedAbout = about;
                if (about != null) shieldTitle.Text = Text.Format("%@ yayında gizli", Programs.NameOf(about));
                Ui.Show(shieldRow, about != null);
            }
            bool isAway = s != null && s.IsAway;
            if (wasAway != isAway)
            {
                wasAway = isAway;
                desk.Name.Text = isAway ? Text.Get("Gizlisin") : Text.Get("Masa");
                Theme.Paint(deskButton, BackgroundProperty, isAway ? Theme.Warning : Theme.Fill);
                Theme.Paint(deskButton, ForegroundProperty, isAway ? Theme.OnRecord : Theme.Text);
            }
            string[] names = s == null ? new string[0] : s.Hidden.Where(k => k != null).Select(Programs.NameOf).Distinct().Take(6).ToArray();
            string tip = isAway ? Text.Get("İzleyicin şu an yalnızca “Birazdan dönüyorum” kartını görüyor.") : names.Length > 0 ? Text.Format("Yayında gizli: %@", string.Join(", ", names))
                : Text.Get("İzleyicinin gördüğü ve duyduğu");
            if ((string)deskButton.ToolTip != tip) deskButton.ToolTip = tip;
        }

        static void Enlarge(Button b, double padding)
        {
            b.Height = 48;
            b.Padding = new Thickness(padding, 0, padding, 0);
            b.FontSize = 15;
            b.Focusable = false;
            Look.SetRadius(b, new CornerRadius(14));
        }

        /// <summary>A button with a sign and its name below.</summary>
        static Button Tile(Cell cell, Action action)
        {
            Button b = Ui.Button(cell.Name.Text, action);
            // Everything in it has the colour of the button, which is another one when that is lit.
            cell.Sign.ClearValue(TextBlock.ForegroundProperty);
            cell.Name.ClearValue(TextBlock.ForegroundProperty);
            b.Content = cell.All;
            Enlarge(b, 8);
            b.MinWidth = 66;
            Theme.Paint(b, BackgroundProperty, Theme.Fill);
            return b;
        }

        /// <param name="keys">The shortcut that does the same; null: there is none</param>
        static Button Explained(Button b, string text, string keys)
        {
            return Ui.Explain(b, keys == null ? text : text + " (" + keys + ")");
        }

        protected override Desktop.PointI Position(int width, int height)
        {
            return new Desktop.PointI(Area.Left + (Area.Width - width) / 2, Area.Bottom - height + (int)((Room - 20) * Scale));
        }

        void Ask(bool ask)
        {
            if (ask)
            {
                LiveState? stream = coordinator.Status.Live;
                questionTitle.Text = stream == null || stream == LiveState.Failed ? Text.Get("Kayıt silinsin mi?") : Text.Get("Kayıt silinsin mi? Yayın da biter.");
                asksUntil = RecordingClock.Now + (long)(Patience * RecordingClock.Second);
                // The bar does not become smaller below the mouse.
                question.MinWidth = normal.ActualWidth;
            }
            Ui.Show(question, ask);
            Ui.Show(normal, !ask);
        }

        void Update()
        {
            RecordingStatus s = coordinator.Status;
            string text = Format.Clock(s.Elapsed);
            if (clock.Text != text) clock.Text = text;
            // Ten times a second is enough for a pulse, and an animation would keep the processor busy all the time.
            dot.Opacity = 0.65 + 0.35 * Math.Cos(s.Elapsed / 1.6 * 2 * Math.PI);
            if (wasPaused != s.IsPaused) ShowPaused(s.IsPaused);
            if (question.Visibility == Visibility.Visible && RecordingClock.Now > asksUntil) Ask(false);

            if (wasUnheard != s.IsUnheard)
            {
                // Somebody who has forgotten it would talk to nobody.
                wasUnheard = s.IsUnheard;
                microphone.State = null;
                microphone.Name.Text = s.IsUnheard ? Text.Get("Sessizsin") : Text.Get("Mikrofon");
            }
            Tell(microphone, s.Microphone, Glyph.Microphone, Glyph.MicrophoneOff, s.IsUnheard ? Text.Get("Kaydediliyor, ama izleyicin duymuyor") : Text.Get("Mikrofon kaydediliyor"), Text.Get("Mikrofon kaydedilmiyor"), s.IsUnheard);
            Tell(camera, s.Camera, Glyph.Video, Glyph.VideoOff, Text.Get("Kamera kaydediliyor"), Text.Get("Kamera kaydedilmiyor"));
            Ui.Show(meter, s.Microphone == DeviceState.On);
            if (!s.IsPaused) meter.Feed(s.Peak);
            Ui.Show(camera.All, s.Camera != DeviceState.Off);
            Ui.Show(markBadge, s.Marks > 0);
            if (markCount.Text != s.Marks.ToString()) markCount.Text = s.Marks.ToString();

            live.Show(s);
            Ui.Show(deskButton, s.Live != null);
            ShowShield(s.Shield);
            // How much goes out tells at a glance whether the stream flows.
            Ui.Show(liveRate, isWide && s.Live == LiveState.Live);
            string rate = Text.Format("%@ Mb/sn", s.LiveRate.ToString("0.0", Text.Culture));
            if (s.Live == LiveState.Live && liveRate.Text != rate) liveRate.Text = rate;
            liveRate.ToolTip = live.ToolTip;
            string problem = s.Warning;
            // The strip must not say that the recording goes on while it does not.
            if (s.IsPaused && s.Live == LiveState.Failed && problem == Text.Get("Yayın durdu, kayıt sürüyor")) problem = Text.Get("Yayın durdu, kayıt duraklatıldı");
            // Why the stream has trouble is told by the badge; the warning about it tells the same.
            warningRow.ToolTip = s.WarnsOfLive ? live.ToolTip : null;
            Ui.Show(warningRow, problem != null);
            if (problem != null && warning.Text != problem) warning.Text = problem;
        }

        void ShowPaused(bool isPaused)
        {
            wasPaused = isPaused;
            Ui.Show(dot, !isPaused);
            Ui.Show(waits, isPaused);
            Ui.Show(paused, isPaused);
            Theme.Paint(clock, TextBlock.ForegroundProperty, isPaused ? Theme.Text2 : Theme.Text);
            pause.Sign.Text = isPaused ? Glyph.Play : Glyph.Pause;
            pause.Name.Text = isPaused ? Text.Get("Devam Et") : Text.Get("Duraklat");
            AutomationProperties.SetName(pauseButton, pause.Name.Text);
            Explained(pauseButton, isPaused ? Text.Get("Kayıt kaldığı yerden sürer") : Text.Get("Kaydı durdurmadan ara verir"), HotKeys.CanPause ? HotKeys.PauseName : null);
            Theme.Paint(pauseButton, BackgroundProperty, isPaused ? Theme.Accent : Theme.Fill);
            Theme.Paint(pauseButton, ForegroundProperty, isPaused ? Theme.OnAccent : Theme.Text);
        }

        static void Tell(Cell cell, DeviceState state, string on, string off, string works, string doesNot, bool isMuted = false)
        {
            if (cell.State == state) return;
            cell.State = state;
            Brush color = state == DeviceState.Lost || isMuted ? Theme.Warning : state == DeviceState.On ? Theme.Text : Theme.Text3;
            cell.Sign.Text = state == DeviceState.On && !isMuted ? on : off;
            cell.All.ToolTip = state == DeviceState.On ? works : doesNot;
            Theme.Paint(cell.Sign, TextBlock.ForegroundProperty, color);
            Theme.Paint(cell.Name, TextBlock.ForegroundProperty, state == DeviceState.On && !isMuted ? Theme.Text2 : color);
        }
    }

    /// <summary>Five bars that show how loud the microphone is. They fall one at a time.</summary>
    sealed class LevelMeter : FrameworkElement
    {
        static readonly double[] Limits = { 0.003, 0.012, 0.04, 0.12, 0.35 };
        static readonly DependencyProperty OnProperty = Register("On"), OffProperty = Register("Off");
        int level;

        public LevelMeter()
        {
            Width = 29;
            Height = 16;
            VerticalAlignment = VerticalAlignment.Center;
            Theme.Paint(this, OnProperty, Theme.Good);
            Theme.Paint(this, OffProperty, Theme.Silent);
        }

        static DependencyProperty Register(string name)
        {
            return DependencyProperty.Register(name, typeof(Brush), typeof(LevelMeter), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
        }

        public void Feed(float peak)
        {
            int now = 0;
            while (now < Limits.Length && peak >= Limits[now]) now++;
            now = Math.Max(now, level - 1);
            if (now == level) return;
            level = now;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext d)
        {
            for (int i = 0; i < Limits.Length; i++) d.DrawRoundedRectangle((Brush)GetValue(i < level ? OnProperty : OffProperty), null, new Rect(i * 6.25, 0, 4, 16), 2, 2);
        }
    }
}
