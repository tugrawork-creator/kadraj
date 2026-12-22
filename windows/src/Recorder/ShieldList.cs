using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Live;
using Kadraj.Shield;

namespace Kadraj.Recorder
{
    /// <summary>Which programs a stream may show: those that are open now, and those that were allowed before. Each has a switch.</summary>
    sealed class ShieldList : ScrollViewer
    {
        const double High = 46;
        readonly Stack rows = Ui.Column(0);
        /// <summary>How often the list was asked for: only the last answer counts.</summary>
        int turn;

        /// <summary>The user has allowed something (key, name), or taken it back.</summary>
        public event Action<string, string, bool> Changed;
        /// <summary>The open programs are known.</summary>
        public event Action Known;

        /// <param name="most">So many are seen without scrolling. Half of the next one tells that there are more.</param>
        public ShieldList(double most)
        {
            MaxHeight = High * most;
            Focusable = false;
            Content = Ui.Margin(rows, 0, 0, 10, 0);
        }

        public List<Programs.Shown> All { get; private set; }
        /// <summary>Whether a program (Programs.KeyOf) may be seen. While it streams, a game has been let in that no setting knows.</summary>
        public Func<string, bool> Shows = key => Settings.Shared.ShieldPrograms.Exists(p => p.Key == key);

        /// <summary>Asks Windows which programs are open.</summary>
        public async void Load()
        {
            int own = ++turn;
            List<Programs.Shown> open = await Task.Run(Programs.Open);
            if (own != turn) return;
            foreach (Settings.ShownProgram p in Settings.Shared.ShieldPrograms)
                if (!open.Exists(o => o.Key == p.Key)) open.Insert(Math.Max(0, open.FindIndex(o => o.Key == Programs.TheDesktop)), new Programs.Shown { Key = p.Key, Name = p.Name });
            // What the viewers see comes first. It stays where it is while the user goes through the list.
            All = open.OrderBy(p => p.IsOpen && Shows(p.Key) ? 0 : p.Key == Programs.TheDesktop || p.Key == Programs.TheTaskbar ? 3 : p.IsOpen ? 1 : 2).ToList();
            Fill();
            if (Known != null) Known();
        }

        /// <summary>The switches as things stand.</summary>
        public void Fill()
        {
            if (All == null) return;
            rows.Children.Clear();
            foreach (Programs.Shown p in All) rows.Children.Add(Row(p, Shows(p.Key)));
        }

        ToggleButton Row(Programs.Shown p, bool isShown)
        {
            ToggleButton b = Ui.Switch(p.Name, isShown, delegate(bool on) { if (Changed != null) Changed(p.Key, p.Name, on); });
            TextBlock name = Ui.Text(p.Name, 14.5, FontWeights.Bold);
            UIElement what = name;
            if (!p.IsOpen) what = Ui.Column(0, name, Ui.Text(Text.Get("Şu an açık değil"), 12.5, null, Theme.Text2));
            b.Content = Ui.Row(11, Sign(p, 24), Ui.Stretch(Ui.Middle((FrameworkElement)what)));
            b.Height = High;
            b.FocusVisualStyle = Theme.Style("LineSwitchFocus");
            return b;
        }

        /// <summary>The sign of a program, or one of ours for what has none.</summary>
        public static FrameworkElement Sign(Programs.Shown p, double side)
        {
            Grid g = new Grid { Width = side, Height = side, VerticalAlignment = VerticalAlignment.Center };
            if (p.Sign != null)
            {
                Image picture = new Image { Source = p.Sign, Stretch = Stretch.Uniform };
                RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
                g.Children.Add(picture);
            }
            else g.Children.Add(Ui.Icon(p.Key == Programs.TheDesktop ? Glyph.Display : p.Key == Programs.TheTaskbar ? Glyph.Layout : Glyph.Window, side * 0.75, Theme.Text2));
            return g;
        }
    }

    /// <summary>
    /// Whether to ask the user about a program that they use while the viewers cannot see it. Once for each program and stream,
    /// and not about what only passes.
    /// </summary>
    sealed class ShieldQuestion
    {
        const long Patience = Capture.RecordingClock.Second;
        readonly HashSet<string> answered = new HashSet<string>();
        string front;
        long since;

        /// <returns>The program (Programs.KeyOf); null: there is nothing to ask</returns>
        public string About(ShieldStatus status, long now)
        {
            string key = status == null ? null : status.Front;
            if (key != front)
            {
                front = key;
                since = now;
            }
            return key != null && now - since >= Patience && !answered.Contains(key) ? key : null;
        }

        public void Answer(string key)
        {
            answered.Add(key);
        }
    }

    /// <summary>
    /// While it streams: who may be seen, above the bar or beside the clock. A switch counts at once, also for the moment that
    /// still waits to be sent.
    /// </summary>
    sealed class ShieldPanelWindow : OverlayWindow
    {
        const double Room = 24, Wide = 372, High = 560;
        readonly RecordingCoordinator coordinator;
        readonly ShieldList list = new ShieldList(6.5);
        readonly TextBlock news = Ui.Note("", 13.5);
        /// <summary>See ShieldRules.Game</summary>
        string game;
        /// <summary>Above this it stands (pixels of the desktop); null: where the clock of Windows is</summary>
        readonly Interop.Desktop.PointI? above;

        public ShieldPanelWindow(RecordingCoordinator coordinator, Kadraj.Capture.CaptureSource source, Interop.Desktop.PointI? above) : base(Wide + 2 * Room, High, source)
        {
            this.coordinator = coordinator;
            this.above = above;
            Button close = Ui.IconButton(Glyph.Close, Text.Get("Kapat"), Close);
            close.Focusable = false;
            bool showsAll = coordinator.Shield != null && coordinator.Shield.AllowsAll;
            TextBlock what = Ui.Note(Text.Get(showsAll ? "Her şey görünüyor; e-posta, telefon, kart gibi özel yazılar kapatılıyor." : "Kapalı olanları izleyicin görmez."), 13.5);
            Stack all = Ui.Column(0, Ui.Row(8, Ui.Stretch(Ui.Text(Text.Get("Yayında görünenler"), 17, FontWeights.ExtraBold)), close), what);
            if (!showsAll) all.Children.Add(Ui.Margin(list, 0, 8, -10, 0));
            all.Children.Add(Ui.Margin(news, 0, 8, 0, 0));
            Grid plate = Plate(all, new Thickness(18, 12, 12, 16));
            plate.Width = Wide;
            plate.VerticalAlignment = VerticalAlignment.Bottom;
            plate.Margin = new Thickness(Room);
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
            };
            Update();
            list.Load();
        }

        protected override Interop.Desktop.PointI Position(int width, int height)
        {
            int left = Area.Right - width, top = Area.Bottom - height;
            if (above.HasValue)
            {
                left = above.Value.X - width / 2;
                top = above.Value.Y - height + (int)((Room - 10) * Scale);
            }
            return new Interop.Desktop.PointI(Math.Max(Area.Left, Math.Min(left, Area.Right - width)), Math.Max(Area.Top, Math.Min(top, Area.Bottom - height)));
        }

        void Update()
        {
            ShieldStatus s = coordinator.Status.Shield;
            if (coordinator.Shield != null && coordinator.Shield.Game != game)
            {
                game = coordinator.Shield.Game;
                list.Fill();
            }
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
}
