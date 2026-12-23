using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kadraj.App;
using Kadraj.Capture;
using Kadraj.Design;
using Kadraj.Interop;
using Kadraj.Live;
using Kadraj.Shield;

namespace Kadraj.Recorder
{
    /// <summary>
    /// The desk of a stream: the picture that viewers get, who may be seen in it, and what is heard. Above the bar; or on
    /// another display than the recorded one, where it can stay open during a game. A switch counts at once.
    /// </summary>
    sealed class DeskWindow : OverlayWindow
    {
        const double Room = 24, Wide = 372, High = 706, Inside = Wide - 36, Seen = 4.5, Row = 46;
        readonly RecordingCoordinator coordinator;
        readonly LivePreview preview;
        readonly LiveBadge live = new LiveBadge(11, 21);
        readonly TextBlock replayWord = new TextBlock();
        readonly Button replay;
        readonly TextBlock clock = Ui.Text("", 14, FontWeights.Bold), rate = Ui.Text("", 14, FontWeights.SemiBold, Theme.Text2);
        readonly ShieldList list;
        readonly SoundList sounds;
        readonly TextBlock news = Ui.Note("", 13.5);
        /// <summary>See ShieldRules.Game</summary>
        string game;
        /// <summary>Above this it stands (pixels of the desktop); null: where the clock of Windows is</summary>
        readonly Desktop.PointI? above;

        /// <param name="source">It appears on the display where that is.</param>
        public DeskWindow(RecordingCoordinator coordinator, CaptureSource source, Desktop.PointI? above) : base(Wide + 2 * Room, High, source)
        {
            this.coordinator = coordinator;
            this.above = above;
            // On a small display first the lists get shorter, then the picture gets smaller.
            double free = above.HasValue ? (above.Value.Y - Area.Top) / Scale + Room - 10 : Area.Height / Scale, missing = Math.Max(0, High - free);
            Height = High - missing;
            double rows = Math.Max(2.5, Seen - missing / Row);
            preview = new LivePreview(coordinator.Mirror, Math.Max(90, Inside * 9 / 16 - Math.Max(0, missing - (Seen - rows) * Row)), Scale);
            list = new ShieldList(rows);
            sounds = new SoundList(coordinator, rows);

            Button close = Ui.IconButton(Glyph.Close, Text.Get("Kapat"), delegate { coordinator.ToggleDesk(); });
            close.Focusable = false;
            foreach (TextBlock t in new[] { clock, rate }) System.Windows.Documents.Typography.SetNumeralAlignment(t, FontNumeralAlignment.Tabular);
            replay = new Button
            {
                Style = Theme.Style("Button"), Height = 30, MinHeight = 0, Padding = new Thickness(11, 0, 12, 0), FontSize = 13, Focusable = false, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(8),
                Content = Ui.Row(6, Ui.Middle(new TextBlock { Text = Glyph.History, FontFamily = Theme.Icons, FontSize = 13 }), Ui.Middle(replayWord))
            };
            Look.SetRadius(replay, new CornerRadius(15));
            replay.Click += delegate { coordinator.ToggleReplay(); };
            Grid film = new Grid();
            film.Children.Add(preview);
            film.Children.Add(replay);
            Stack all = Ui.Column(0, Ui.Row(9, Ui.Middle(Ui.Text(Text.Get("Yayın masası"), 17, FontWeights.ExtraBold)), Ui.Stretch(live), close), Ui.Margin(film, 0, 6, 6, 0),
                Ui.Margin(coordinator.HasDirector ? Ui.Row(12, Ui.Middle(clock), Ui.Stretch(Ui.Middle(rate)), Director()) : Ui.Row(12, clock, rate), 0, 8, 6, 0));
            live.HorizontalAlignment = HorizontalAlignment.Left;

            Stack seen = Ui.Column(0);
            if (coordinator.Shield != null)
            {
                bool showsAll = coordinator.Shield.AllowsAll;
                seen.Children.Add(Ui.Note(Text.Get(showsAll ? "Her şey görünüyor; e-posta, telefon, kart gibi özel yazılar kapatılıyor." : "Kapalı olanları izleyicin görmez."), 13.5));
                if (!showsAll) seen.Children.Add(Ui.Margin(list, 0, 6, -4, 0));
                seen.Children.Add(Ui.Margin(news, 0, 8, 6, 0));
            }
            if (coordinator.Shield != null && coordinator.Sounds != null)
            {
                Segments pages = new Segments(new[] { Text.Get("Görünenler"), Text.Get("Duyulanlar") }, 0);
                pages.Changed += delegate(int page)
                {
                    Ui.Show(seen, page == 0);
                    Ui.Show(sounds, page == 1);
                };
                all.Children.Add(Ui.Margin(pages, 0, 12, 6, 10));
                Ui.Show(sounds, false);
            }
            else sounds.Margin = new Thickness(0, 10, 0, 0);
            all.Children.Add(seen);
            if (coordinator.Sounds != null) all.Children.Add(sounds);

            Grid plate = Plate(all, new Thickness(18, 12, 12, 16));
            plate.Width = Wide;
            plate.VerticalAlignment = VerticalAlignment.Bottom;
            plate.Margin = new Thickness(Room);
            plate.MouseLeftButtonDown += delegate { DragMove(); };
            Content = plate;
            Corner = 20;
            Shade = Room;
            list.Shows = key => coordinator.Shield != null && coordinator.Shield.Allows(key);
            list.Changed += coordinator.LetStreamShow;
            coordinator.StatusChanged += Update;
            coordinator.ShieldChanged += list.Fill;
            Closed += delegate
            {
                coordinator.StatusChanged -= Update;
                coordinator.ShieldChanged -= list.Fill;
                preview.End();
            };
            Update();
            if (coordinator.Shield != null) list.Load();
        }

        /// <summary>While something matters the user may want to have their own look back, without stopping anything.</summary>
        UIElement Director()
        {
            string title = Text.Get("Yönetmen");
            ToggleButton b = new SwitchButton
            {
                Style = Theme.Style("Chip"), Height = 28, FontSize = 13, IsChecked = !coordinator.IsDirectorOff, Focusable = false,
                Content = Ui.Row(6, Ui.Middle(new TextBlock { Text = Glyph.Wand, FontFamily = Theme.Icons, FontSize = 13 }), Ui.Middle(new TextBlock { Text = title }))
            };
            AutomationProperties.SetName(b, title);
            Look.SetRadius(b, new CornerRadius(14));
            Ui.Explain(b, Text.Get("Kameran sen konuşunca büyür, oyun kızışınca köşesine döner. Kapatırsan yayının sonuna kadar yerinde durur."));
            b.Click += delegate { coordinator.IsDirectorOff = b.IsChecked != true; };
            return b;
        }

        protected override Desktop.PointI Position(int width, int height)
        {
            int left = Area.Right - width, top = Area.Bottom - height;
            if (above.HasValue)
            {
                left = above.Value.X - width / 2;
                top = above.Value.Y - height + (int)((Room - 10) * Scale);
            }
            return new Desktop.PointI(Math.Max(Area.Left, Math.Min(left, Area.Right - width)), Math.Max(Area.Top, Math.Min(top, Area.Bottom - height)));
        }

        void Update()
        {
            RecordingStatus status = coordinator.Status;
            live.Show(status);
            string time = Format.Clock(status.Elapsed), speed = status.Live == LiveState.Live ? Text.Format("%@ Mb/sn", status.LiveRate.ToString("0.0", Text.Culture)) : "";
            if (clock.Text != time) clock.Text = time;
            if (rate.Text != speed) rate.Text = speed;
            preview.IsOver = status.Live == LiveState.Failed;
            sounds.Update();
            bool runs = status.Replay == ReplayState.Runs;
            string word = Text.Get(runs ? "Canlıya Dön" : "Tekrar Göster");
            if (replayWord.Text != word)
            {
                replayWord.Text = word;
                AutomationProperties.SetName(replay, word);
                Ui.Explain(replay, (runs ? Text.Get("İzleyicin tekrarı görüyor. Basarsan hemen canlıya dönersin.") : Text.Get("Son 4 saniye izleyicine ağır çekimde bir kez daha gösterilir. Mikrofonun canlı kalır."))
                    + (HotKeys.ReplayName != null ? " (" + HotKeys.ReplayName + ")" : ""));
            }
            Ui.Show(replay, status.Replay != ReplayState.None);

            ShieldStatus s = status.Shield;
            if (coordinator.Shield != null && coordinator.Shield.Game != game)
            {
                game = coordinator.Shield.Game;
                list.Fill();
            }
            // Started since: whoever comes to the desk for it finds it there.
            if (coordinator.Shield != null) list.Meet(s != null && s.Front != null ? s.Front : game);
            List<string> lines = new List<string>();
            if (s != null)
            {
                if (s.IsAway) lines.Add(Text.Get("İzleyicin şu an yalnızca “Birazdan dönüyorum” kartını görüyor."));
                if (s.CannotRead) lines.Add(PrivatePlaces.CannotRead);
                else if (s.Texts > 0) lines.Add(Text.Format("Şu an %lld özel yazı kapalı.", s.Texts));
                // What draws over a game cannot be told apart from it.
                if (s.Glasses.Length > 0 && !s.IsAway) lines.Add(Text.Format("Başkalarının üstüne çizdiği için kapatılamıyor: %@", string.Join(", ", s.Glasses.Select(Programs.NameOf).Distinct())));
            }
            string text = string.Join("\n", lines);
            if (news.Text != text) news.Text = text;
            Ui.Show(news, text.Length > 0);
        }
    }

    /// <summary>What viewers get, small. Asks for pictures only as long as it is there.</summary>
    sealed class LivePreview : Border
    {
        readonly LiveMirror mirror;
        readonly MovingPicture picture = new MovingPicture();
        readonly TextBlock word = Ui.Text("", 13.5, FontWeights.SemiBold, Theme.Text2);
        readonly Border film = new Border { CornerRadius = new CornerRadius(12) };
        readonly double high;
        bool isOver;

        /// <param name="mirror">null: there are no pictures.</param>
        /// <param name="scale">Of the display</param>
        public LivePreview(LiveMirror mirror, double high, double scale)
        {
            this.mirror = mirror;
            this.high = high;
            Height = high;
            CornerRadius = new CornerRadius(12);
            Theme.Paint(this, BackgroundProperty, Theme.Fill);
            word.HorizontalAlignment = HorizontalAlignment.Center;
            word.VerticalAlignment = VerticalAlignment.Center;
            word.Text = Text.Get("Görüntü birazdan burada");
            film.HorizontalAlignment = HorizontalAlignment.Center;
            Grid g = new Grid();
            g.Children.Add(word);
            g.Children.Add(film);
            Child = g;
            AutomationProperties.SetName(this, Text.Get("İzleyicinin gördüğü görüntü"));
            ToolTip = Text.Get("İzleyicinin gördüğü görüntü");
            picture.Changed += Show;
            if (mirror == null) return;
            mirror.Seen += picture.Give;
            mirror.Rows = (int)Math.Ceiling(high * scale);
        }

        void Show()
        {
            WriteableBitmap b = picture.Bitmap;
            if (b == null) return;
            film.Width = Math.Round(high * b.PixelWidth / b.PixelHeight);
            film.Background = new ImageBrush(b) { Stretch = Stretch.UniformToFill };
        }

        /// <summary>Nobody gets a picture any more.</summary>
        public bool IsOver
        {
            set
            {
                if (isOver == value) return;
                isOver = value;
                film.Opacity = value ? 0 : 1;
                word.Text = Text.Get(value ? "Yayın durdu" : "Görüntü birazdan burada");
            }
        }

        public void End()
        {
            if (mirror == null) return;
            mirror.Rows = 0;
            mirror.Seen -= picture.Give;
        }
    }

    /// <summary>What viewers hear: the microphone, and every program that has made a sound. The recording has all of it.</summary>
    sealed class SoundList : StackPanel
    {
        readonly RecordingCoordinator coordinator;
        readonly Stack rows = Ui.Column(0);
        readonly TextBlock note = Ui.Note("", 13.5);
        readonly Dictionary<string, BitmapSource> signs = new Dictionary<string, BitmapSource>();
        /// <summary>One for each of the rows</summary>
        readonly List<Line> lines = new List<Line>();
        int version = -1;
        /// <summary>What the lines were made for: whether there is a microphone, and what of the computer</summary>
        string made;

        sealed class Line
        {
            /// <summary>See LiveSounds; null: the microphone</summary>
            public string Key;
            public bool Plays;
            public ToggleButton Switch;
        }

        /// <param name="most">So many are seen without scrolling</param>
        public SoundList(RecordingCoordinator coordinator, double most)
        {
            this.coordinator = coordinator;
            Children.Add(Ui.Margin(Ui.Note(Text.Get("Kapattığın kayıtta kalır, izleyicin duymaz."), 13.5), 0, 0, 6, 0));
            Children.Add(new ScrollViewer { MaxHeight = ShieldList.High * most, Focusable = false, Content = Ui.Margin(Ui.Column(0, rows, Ui.Margin(note, 0, 8, 0, 6)), 0, 0, 10, 0), Margin = new Thickness(0, 6, -4, 0) });
        }

        /// <summary>
        /// Looks whether there is something new. Often. A line stays where it is, and a new program comes last: nobody presses
        /// the wrong one because another has begun to play.
        /// </summary>
        public void Update()
        {
            LiveSounds s = coordinator.Sounds;
            if (s == null) return;
            bool hasMicrophone = coordinator.Status.Microphone != DeviceState.Off, hasComputer = coordinator.LastOptions == null || coordinator.LastOptions.SystemAudio, isWhole = s.CannotSeparate;
            string wanted = (hasMicrophone ? "M" : "") + (!hasComputer ? "" : isWhole ? "W" : "P");
            if (s.Version == version && wanted == made) return;
            version = s.Version;
            if (wanted != made)
            {
                made = wanted;
                rows.Children.Clear();
                lines.Clear();
                if (hasMicrophone) Put(-1, new Line { Switch = ShieldList.Line(Text.Get("Mikrofon"), null, Icon(Glyph.Microphone), !s.IsMicrophoneOff, on => s.IsMicrophoneOff = !on) });
                if (hasComputer && isWhole) Put(-1, new Line { Key = LiveSounds.Everything, Switch = ShieldList.Line(Text.Get("Bilgisayarın sesi"), null, Icon(Glyph.Speaker), s.Allows(LiveSounds.Everything), on => coordinator.LetStreamHear(LiveSounds.Everything, "", on)) });
            }
            LiveSounds.Heard[] all = hasComputer && !isWhole ? s.All : new LiveSounds.Heard[0];
            foreach (LiveSounds.Heard h in all.OrderByDescending(h => h.Plays).ThenBy(h => h.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                int at = lines.FindIndex(l => l.Key == h.Key);
                if (at < 0 || lines[at].Plays != h.Plays) Put(at, new Line { Key = h.Key, Plays = h.Plays, Switch = RowOf(h, s) });
            }
            foreach (Line l in lines) l.Switch.IsChecked = l.Key == null ? !s.IsMicrophoneOff : s.Allows(l.Key);
            note.Text = !hasComputer ? Text.Get("Bilgisayarın sesi kaydedilmiyor.") : Text.Get("Ses çıkaran programlar burada görünecek.");
            Ui.Show((UIElement)note, !hasComputer || !isWhole && !all.Any(h => h.Plays));
        }

        /// <param name="at">In place of that one; below zero: at the end</param>
        void Put(int at, Line line)
        {
            if (at < 0)
            {
                lines.Add(line);
                rows.Children.Add(line.Switch);
                return;
            }
            lines[at] = line;
            rows.Children.RemoveAt(at);
            rows.Children.Insert(at, line.Switch);
        }

        ToggleButton RowOf(LiveSounds.Heard h, LiveSounds s)
        {
            ContentControl sign = new ContentControl { Focusable = false, Content = Icon(Glyph.Speaker) };
            BitmapSource known;
            if (signs.TryGetValue(h.Key, out known)) Give(sign, known);
            else Find(h.Key, sign);
            return ShieldList.Line(h.Name, h.Plays ? null : Text.Get("Henüz ses çıkarmadı"), sign, s.Allows(h.Key), on => coordinator.LetStreamHear(h.Key, h.Name, on));
        }

        async void Find(string key, ContentControl sign)
        {
            BitmapSource found = await Task.Run(() => Programs.Sign(key));
            signs[key] = found;
            Give(sign, found);
        }

        static void Give(ContentControl sign, BitmapSource picture)
        {
            if (picture != null) sign.Content = ShieldList.Sign(new Programs.Shown { Sign = picture }, 24);
        }

        static FrameworkElement Icon(string glyph)
        {
            Grid g = new Grid { Width = 24, Height = 24, VerticalAlignment = VerticalAlignment.Center };
            g.Children.Add(Ui.Icon(glyph, 18, Theme.Text2));
            return g;
        }
    }
}
