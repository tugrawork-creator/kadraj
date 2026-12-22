using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Kadraj.App;
using Kadraj.Characters;
using Kadraj.Design;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Editor
{
    /// <summary>
    /// The characters that the user has drawn: one tile for each of them behind others in a table, a last one for bringing
    /// another one, and the pictures of the chosen one. A part of CharacterTiles; whoever shows it says where its parts are.
    /// </summary>
    sealed class OwnCharacterPicker
    {
        /// <summary>How high a place for a picture is, and how round; the small button between two of them</summary>
        const double High = 60, Round = 8, Small = 28;

        /// <summary>One of them in the table</summary>
        sealed class Entry
        {
            public CharacterStyle Who;
            public Tile Tile;
            public CharacterView View;
            /// <summary>Behind somebody who has no ground of their own</summary>
            public Border Back;
            /// <summary>There is more behind it, see Edit.</summary>
            public Border Sign;
        }

        /// <summary>A place for one of the pictures of the chosen one</summary>
        sealed class Slot
        {
            public OwnFace Face;
            public Tile Tile;
            public Button Clear;
            public Rectangle Ground;
            public Image Picture;
            public TextBlock Sign;
            /// <summary>The name of the picture that is seen, or will be in a moment; empty: there is none.</summary>
            public string Shown = "";
            /// <summary>It should be there and is not.</summary>
            public bool IsMissing;
        }

        readonly Panel table;
        readonly double high;
        readonly string folder;
        readonly TextBlock addSign = Ui.Centered(Ui.Icon("", 17, Theme.Text2));
        readonly List<Entry> entries = new List<Entry>();
        readonly List<Slot> slots = new List<Slot>();
        /// <summary>What these tiles lie in, also while another page is seen there</summary>
        Window home;
        CharacterStyle now;
        OwnFigure figure;
        Job coming;
        /// <summary>The place for which a picture is made ready, and whose it is; null: somebody new comes.</summary>
        OwnFace? waiting;
        Guid waitingFor;
        /// <summary>What was dropped meanwhile</summary>
        readonly Queue<Action> later = new Queue<Action>();

        /// <summary>The user wants this one, or has changed something about the chosen one. Then also: what that has changed in the list, or null.</summary>
        public event Action<CharacterStyle, OwnCharacters.Turn> Picked;
        /// <summary>IsPhoto is another one, although the same one is chosen: its pictures had to be read first.</summary>
        public event Action Known;
        /// <summary>Somebody new is there, and chosen.</summary>
        public event Action Added;
        /// <summary>What happens when the chosen one is pressed again; null: nothing, its pictures are seen anyway.</summary>
        public Action Edit;
        /// <summary>How a question or a window of Windows opens. What these tiles lie in may have to go away meanwhile.</summary>
        public Action<Action<Window>> Outside;

        /// <summary>The tile for bringing somebody</summary>
        public readonly Tile Add;
        /// <summary>
        /// The places for the pictures of the chosen one: with the mouth closed, open and wide open. Below them, under a heading of
        /// their own, the first two once more with closed eyes.
        /// </summary>
        public readonly Stack Places;
        /// <summary>What would do the most for it. Not there if nothing is missing.</summary>
        public readonly TextBlock Hint = PanelPage.Small("");
        /// <summary>What can be done with it, as with a click of the right button</summary>
        public readonly Button More;
        /// <summary>
        /// Kadraj has only guessed which one speaks. Between those two pictures there is a small button that exchanges them; not as
        /// long as there is nothing to exchange.
        /// </summary>
        public readonly Button Exchange;
        readonly Border exchange;
        public readonly ToggleButton Mirror;

        /// <param name="table">Nothing else is put behind them later.</param>
        /// <param name="high">Of a picture there</param>
        /// <param name="folder">That of the recording, see Cast.Of; null: there is none yet.</param>
        public OwnCharacterPicker(Panel table, double high, string folder)
        {
            this.table = table;
            this.high = high;
            this.folder = folder;
            Outside = open => open(home);
            table.Background = Brushes.Transparent;     // files can be dropped between the tiles as well
            Rectangle ground;
            Add = new Tile(Place(high, CharacterTiles.Round, addSign, out ground), "", CharacterTiles.Round, delegate
            {
                string[] files = null;
                Outside(window => files = PictureFiles.Choose(window, Text.Get("Karakterinin Resimlerini Seç"), true));
                if (files != null) Bring(files);
            }, "");
            Add.Margin = new Thickness(0, CharacterTiles.Air, 0, 0);
            Ui.Explain(Add, Text.Get("Karakterinin PNG'lerini seç ya da buraya bırak. Arka planı saydam olanlar en güzeli, bir tane bile yeter."));
            table.Children.Add(Add);
            PictureFiles.Accept(table, Bring, on => Add.IsChosen = on);

            string quiet = Text.Get("Susarken"), speaks = Text.Get("Konuşurken"), blinks = Text.Get("Göz kırparken");
            UniformGrid eyesOpen = Tile.Table(3, true), eyesClosed = Tile.Table(3, true);
            eyesOpen.Children.Add(PlaceOf(OwnFace.Quiet, quiet, null));
            eyesOpen.Children.Add(PlaceOf(OwnFace.Speaking, speaks, null));
            eyesOpen.Children.Add(PlaceOf(OwnFace.Shouting, Text.Get("Bağırırken"), null));
            eyesClosed.Children.Add(PlaceOf(OwnFace.Blinking, quiet, blinks));
            eyesClosed.Children.Add(PlaceOf(OwnFace.SpeakingBlinking, speaks, blinks));
            Exchange = Ui.IconButton(Glyph.Swap, Text.Get("Susarken ve konuşurken görünen resimlerin yerini değiştirir"), delegate { Change(Swap); }, "IconButton", 11);
            Exchange.Width = Exchange.Height = Small - 2;
            Look.SetRadius(Exchange, new CornerRadius(Small / 2 - 1));
            exchange = new Border { Width = Small, Height = Small, CornerRadius = new CornerRadius(Small / 2), BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, (High - Small) / 2, 0, 0), Child = Exchange };
            Theme.Paint(exchange, Border.BackgroundProperty, Theme.Menu);
            Theme.Paint(exchange, Border.BorderBrushProperty, Theme.Line);
            // As wide as the table, so that its middle column begins where that of the pictures does.
            Grid between = new Grid { Margin = new Thickness(-Tile.Rim, 0, -Tile.Rim, 0) }, above = new Grid();
            for (int i = 0; i < 3; i++) between.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetColumnSpan(exchange, 2);
            between.Children.Add(exchange);
            above.Children.Add(eyesOpen);
            above.Children.Add(between);
            Places = Ui.Column(7, above, Ui.Margin(Ui.Text(blinks, 13.5, FontWeights.SemiBold), 0, 5, 0, 0), eyesClosed);
            More = Ui.IconButton(Glyph.More, Text.Get("Diğer"), delegate
            {
                ContextMenu menu = MenuFor(now, OwnCharacters.Find(now.Own.Id) != null);
                menu.PlacementTarget = More;
                menu.Placement = PlacementMode.Bottom;
                menu.IsOpen = true;
            });
            Mirror = Ui.Switch(Text.Get("Aynala"), false, on => Change(o => o.IsFlipped = on));
            Ui.Explain(Mirror, Text.Get("Görüntüyü yatay olarak çevirir"));

            // Other windows may change the list. It outlives this one, which must not hold on to it.
            table.Loaded += delegate
            {
                home = Window.GetWindow(table);
                OwnCharacters.Changed -= Build;
                OwnCharacters.Changed += Build;
                Build();
            };
            table.Unloaded += delegate { OwnCharacters.Changed -= Build; };
            Update();
        }

        /// <summary>One of the user's own is chosen.</summary>
        public bool IsChosen { get { return now != null && now.Own != null; } }

        /// <summary>Where the keys begin among the pictures</summary>
        public UIElement First { get { return slots[0].Tile; } }

        /// <summary>The chosen one has a background of its own: it needs its card, and nobody has to ask.</summary>
        public bool IsPhoto { get { return figure != null && figure.IsReady && figure.IsPhoto; } }

        /// <param name="who">The chosen one, whoever it is; null: nobody</param>
        public void Show(CharacterStyle who)
        {
            if (Json.Same(now, who)) return;
            now = Json.Copy(who);
            Read();
            Build();
            if (!IsChosen) return;
            foreach (Slot s in slots)
            {
                if (s.Shown != now.Own[s.Face]) Load(s, now.Own[s.Face]);
                else Show(s);
                s.Picture.RenderTransform = new ScaleTransform(now.Own.IsFlipped ? -1 : 1, 1);
            }
            Func<OwnFace, bool> has = face => now.Own[face].Length > 0;
            Ui.Show(exchange, has(OwnFace.Quiet) && has(OwnFace.Speaking));
            // One thing at a time
            Hint.Text = !has(OwnFace.Speaking) ? Text.Get("Ağzı açık bir resim de eklersen, sen konuşunca konuşur.")
                : !has(OwnFace.Blinking) ? Text.Get("Gözü kapalı bir resim de eklersen arada göz kırpar.")
                : !has(OwnFace.Shouting) ? Text.Get("Bağırdığın anlar için de bir resim ekleyebilirsin.")
                : !has(OwnFace.SpeakingBlinking) ? Text.Get("Konuşurken göz kırptığı an için ağzı açık, gözü kapalı bir resim de ekleyebilirsin.") : "";
            Ui.Show(Hint, Hint.Text.Length > 0);
            Mirror.IsChecked = now.Own.IsFlipped;
        }

        /// <summary>What there is to know about the chosen one lies in its pictures.</summary>
        void Read()
        {
            OwnFigure next = IsChosen ? OwnFigure.Of(now.Own, folder) : null;
            if (next == figure) return;
            figure = next;
            if (next != null && !next.IsReady) new Job<OwnFigure>("Character", delegate
            {
                next.GetReady();
                return next;
            }, delegate
            {
                if (figure == next && Known != null) Known();
            });
        }

        // ------------------------------------------------------------------ The list

        void Build()
        {
            List<CharacterStyle> all = OwnCharacters.All();
            HashSet<Guid> listed = new HashSet<Guid>(all.Select(c => c.Own.Id));
            if (IsChosen)
            {
                // The recording may have another version of somebody, or somebody who is not in the list.
                int i = all.FindIndex(IsNow);
                if (i < 0) all.Add(now);
                else all[i] = now;
            }
            if (!all.Select(c => c.Own.Id).SequenceEqual(entries.Select(e => e.Who.Own.Id)))
            {
                bool hadKeys = entries.Exists(e => e.Tile.IsKeyboardFocused);
                foreach (Entry e in entries) table.Children.Remove(e.Tile);
                entries.Clear();
                foreach (CharacterStyle who in all)
                {
                    Entry e = Make();
                    entries.Add(e);
                    table.Children.Insert(table.Children.IndexOf(Add), e.Tile);
                }
                // Whoever goes on with the keys does so from the same place.
                if (hadKeys) Add.Focus();
            }
            for (int i = 0; i < all.Count; i++)
            {
                Entry e = entries[i];
                string name = Cast.NameOf(all[i]);
                e.Who = all[i];
                e.Tile.Title = name;
                e.Tile.IsChosen = IsNow(e.Who);
                string more = Edit != null && e.Tile.IsChosen ? Text.Get("Yeniden basınca resimleri açılır") : "";
                Ui.Show(e.Sign, more.Length > 0);
                Ui.Tip(e.Tile, name);
                AutomationProperties.SetHelpText(e.Tile, more);
                if (more.Length > 0) e.Tile.ToolTip = name + "\n" + more;
                e.Tile.ContextMenu = MenuFor(e.Who, listed.Contains(e.Who.Own.Id));
                // As it is seen in the video: without a ground it only has that of the tile.
                e.View.Character = e.Who;
                Ui.Show(e.Back, !e.Who.HasCard);
            }
        }

        Entry Make()
        {
            Entry e = new Entry
            {
                View = new CharacterView { Height = high, Radius = CharacterTiles.Round, Ground = 0, IsStill = true, Folder = folder },
                Back = Theme.Paint(new Border { CornerRadius = new CornerRadius(CharacterTiles.Round) }, Border.BackgroundProperty, Theme.Fill),
                Sign = Theme.Paint(new Border
                {
                    Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Margin = new Thickness(0, 0, 5, 5), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
                    IsHitTestVisible = false, Visibility = Visibility.Collapsed, Child = Ui.Centered(Ui.Icon(Glyph.Edit, 11, Theme.OnAccent))
                }, Border.BackgroundProperty, Theme.Accent)
            };
            Grid picture = new Grid();
            picture.Children.Add(e.Back);
            picture.Children.Add(e.View);
            picture.Children.Add(e.Sign);
            e.Tile = new Tile(picture, "", CharacterTiles.Round, () => Choose(e.Who), "") { Margin = new Thickness(0, CharacterTiles.Air, 0, 0) };
            CharacterTiles.Wake(e.Tile, e.View);
            return e;
        }

        bool IsNow(CharacterStyle who)
        {
            return IsChosen && now.Own.Id == who.Own.Id;
        }

        void Choose(CharacterStyle who)
        {
            CharacterStyle listed = OwnCharacters.Find(who.Own.Id) ?? who;
            if (!IsNow(who))
            {
                Pick(listed, null);
                return;
            }
            if (!Json.Same(now.Own, listed.Own))
            {
                // It has become another one since this recording was made. How it stands here stays as it is. Only another picture
                // that has a ground keeps that: a photo needs it.
                listed.Look = now.Look;
                listed.HasCard = now.HasCard || listed.HasCard && !now.Own.Files.Contains(listed.Own[OwnFace.Quiet]);
                Pick(listed, null);
            }
            if (Edit != null) Edit();
        }

        void Pick(CharacterStyle who, OwnCharacters.Turn turn)
        {
            if (Picked != null) Picked(who, turn);
        }

        /// <summary>As this one is by now: while a question or a window was open, a picture may have become ready.</summary>
        CharacterStyle Latest(CharacterStyle who)
        {
            return IsNow(who) ? now : OwnCharacters.Find(who.Own.Id) ?? who;
        }

        /// <summary>
        /// Something did not work. While something is recorded this window is not there, and nobody may be disturbed: then it is
        /// said when the window comes back. If it is closed instead, nobody wants to know any more.
        /// </summary>
        void Tell(string title, string text)
        {
            Window hidden = null;
            Outside(delegate(Window window)
            {
                if (window == null || window.IsVisible) Dialog.Tell(window, title, text);
                else hidden = window;
            });
            if (hidden == null) return;
            DependencyPropertyChangedEventHandler comes = null;
            comes = delegate
            {
                if (!hidden.IsVisible) return;
                hidden.IsVisibleChanged -= comes;
                // Not at once: the others are still to come back.
                hidden.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => Tell(title, text)));
            };
            hidden.IsVisibleChanged += comes;
        }

        /// <summary>False: that did not work, and the user knows.</summary>
        bool Save(Action change)
        {
            try
            {
                change();
                return true;
            }
            catch (Exception e)
            {
                if (!(e is IOException) && !(e is UnauthorizedAccessException)) throw;
                Tell(Text.Get("Karakter kaydedilemedi"), e.Message);
                return false;
            }
        }

        ContextMenu MenuFor(CharacterStyle who, bool isListed)
        {
            ContextMenu menu = new ContextMenu();
            menu.Items.Add(Ui.MenuItem(Text.Get("Yeniden Adlandır…"), delegate
            {
                string name = null;
                Outside(window => name = Dialog.Input(window, Text.Get("Karakterin Adı"), Cast.NameOf(who), Text.Get("Kaydet")));
                if (!string.IsNullOrEmpty(name)) Change(who, o => o.Name = OwnPictures.Short(name));
            }, Glyph.Edit));
            menu.Items.Add(new Separator());
            if (!isListed)
            {
                menu.Items.Add(Ui.MenuItem(Text.Get("Listeme Ekle"), delegate { Save(() => OwnCharacters.Adopt(Latest(who), folder)); }, Glyph.Add));
                return menu;
            }
            MenuItem remove = Ui.MenuItem(Text.Get("Listemden Kaldır…"), delegate
            {
                string[] answers = { Text.Get("Kaldır"), Text.Get("Vazgeç") };
                bool isSure = false;
                Outside(window => isSure = Dialog.Ask(window, Text.Format("“%@” listenden kaldırılsın mı?", Cast.NameOf(who)), Text.Get("Onu kullanan kayıtlar değişmez, kendi dosyaların da olduğu yerde kalır."), answers, 1, 0) == 0);
                if (isSure) Save(() => OwnCharacters.Remove(who.Own.Id));
            }, Glyph.Delete);
            Look.SetIsDangerous(remove, true);
            menu.Items.Add(remove);
            return menu;
        }

        /// <summary>If this is somebody in the list, the same is changed there. False: that did not work, and the user knows.</summary>
        /// <param name="turn">What has become of them there; null: nothing</param>
        /// <param name="isFree">See OwnCharacters.Follow</param>
        public bool Remember(CharacterStyle before, CharacterStyle after, out OwnCharacters.Turn turn, bool isFree = false)
        {
            OwnCharacters.Turn made = null;
            bool isDone = after.Own == null || Save(() => made = OwnCharacters.Follow(before, after, folder, isFree));
            turn = made;
            return isDone;
        }

        /// <summary>Somebody is another one now: in the list, and in the recording if they are the chosen one.</summary>
        void Keep(CharacterStyle before, CharacterStyle after, bool isFree = false)
        {
            OwnCharacters.Turn turn;
            if (Remember(before, after, out turn, isFree) && IsNow(after)) Pick(after, turn);
        }

        void Change(CharacterStyle who, Action<OwnPictures> change)
        {
            CharacterStyle before = Latest(who), after = Json.Copy(before);
            change(after.Own);
            Keep(before, after);
        }

        // ------------------------------------------------------------------ Something new

        /// <summary>One thing after the other.</summary>
        /// <param name="face">The place that a picture is for, and whose it is; null: somebody new comes.</param>
        void Begin(OwnFace? face, Guid whose, Func<CharacterStyle> work, Action<CharacterStyle> done, string failed)
        {
            if (coming != null)
            {
                later.Enqueue(() => Begin(face, whose, work, done, failed));
                return;
            }
            waiting = face;
            waitingFor = whose;
            coming = new Job<CharacterStyle>("Character", (cancel, tell) => work(), delegate(CharacterStyle result, Exception problem)
            {
                coming = null;
                Update();
                if (problem == null) done(result);
                else
                {
                    if (!(problem is UserException)) CrashLog.Write(problem);
                    Tell(failed, UserException.Describe(problem, Text.Get("Resimler okunamadı.")));
                }
                if (coming == null && later.Count > 0) later.Dequeue()();
            });
            Update();
        }

        /// <summary>Whoever waits for something new has gone, and nobody wants it any more.</summary>
        public void Forget()
        {
            later.Clear();
            if (coming == null) return;
            coming.Cancel();
            coming = null;
            Update();
        }

        void Update()
        {
            bool isComing = coming != null && waiting == null;
            string title = Text.Get(isComing ? "Hazırlanıyor…" : "Kendi Resmin");
            addSign.Text = isComing ? Glyph.Timer : Glyph.Add;
            Add.Title = title;
            AutomationProperties.SetName(Add, title);
            foreach (Slot s in slots) Show(s);
        }

        /// <summary>Somebody new, out of these files</summary>
        void Bring(string[] files)
        {
            Begin(null, Guid.Empty, () => OwnCharacters.Make(files), delegate(CharacterStyle who)
            {
                if (!Save(() => OwnCharacters.Put(who))) return;
                Pick(who, null);
                if (Added != null) Added();
            }, Text.Get("Karakter eklenemedi"));
        }

        // ------------------------------------------------------------------ The pictures of the chosen one

        /// <summary>Something can be put there: dashes around it, and a sign in the middle.</summary>
        static Grid Place(double high, double round, TextBlock sign, out Rectangle ground)
        {
            ground = new Rectangle { RadiusX = round, RadiusY = round, StrokeThickness = 1.5, StrokeDashArray = new DoubleCollection { 3, 2.5 } };
            Theme.Paint(ground, Shape.FillProperty, Theme.Fill);
            Theme.Paint(ground, Shape.StrokeProperty, Theme.Text3);
            Grid all = new Grid { Height = high };
            all.Children.Add(ground);
            all.Children.Add(sign);
            return all;
        }

        /// <param name="group">The heading above it, for those who do not see that; null: there is none.</param>
        UIElement PlaceOf(OwnFace face, string title, string group)
        {
            string name = group == null ? title : group + ": " + title;
            Slot s = new Slot { Face = face, Sign = Ui.Centered(Ui.Icon("", 13, Theme.Text2)), Picture = new Image { Stretch = Stretch.Uniform, Margin = new Thickness(4), RenderTransformOrigin = new Point(0.5, 0.5) } };
            slots.Add(s);
            RenderOptions.SetBitmapScalingMode(s.Picture, BitmapScalingMode.HighQuality);
            Grid box = Place(High, Round, s.Sign, out s.Ground);
            box.Children.Insert(1, s.Picture);
            s.Tile = new Tile(box, name, Round, delegate
            {
                string[] files = null;
                // Somebody new may be ready before that window is closed.
                CharacterStyle who = now;
                Outside(window => files = PictureFiles.Choose(window, name, false));
                if (files != null && files.Length > 0) Take(who, face, files[0]);
            }, title);
            PictureFiles.Accept(s.Tile, files => Take(now, face, files[0]), on => s.Tile.IsChosen = on);
            Grid whole = new Grid();
            whole.Children.Add(s.Tile);
            // These keys mean something else for the whole window.
            KadrajWindow.SetDeletes(s.Tile, true);
            s.Tile.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key != Key.Delete && e.Key != Key.Back) return;
                e.Handled = true;
                if (s.Clear != null && s.Shown.Length > 0) Change(o => o[face] = "");
            };
            if (face == OwnFace.Quiet) return whole;

            // The others can be missing: then the next best one is seen. The keys have their own way.
            s.Clear = new Button
            {
                Style = Theme.Style("PlainButton"), Focusable = false, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, Tile.Rim + 4, Tile.Rim + 4, 0), Opacity = 0,
                Content = new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(10), Background = Theme.Brush(0xCC101216), Child = Ui.Centered(new TextBlock { Text = Glyph.Close, FontFamily = Theme.Icons, FontSize = 8.5, Foreground = Brushes.White }) }
            };
            Look.SetRadius(s.Clear, new CornerRadius(10));
            Ui.Tip(s.Clear, name + ": " + Text.Get("Kaldır"));
            s.Clear.Click += delegate { Change(o => o[face] = ""); };
            whole.Children.Add(s.Clear);
            Action show = delegate { s.Clear.Opacity = whole.IsMouseOver || s.Tile.IsKeyboardFocused ? 1 : 0; };
            whole.MouseEnter += delegate { show(); };
            whole.MouseLeave += delegate { show(); };
            s.Tile.IsKeyboardFocusedChanged += delegate { show(); };
            return whole;
        }

        void Show(Slot s)
        {
            bool isWaiting = coming != null && waiting == s.Face && IsChosen && now.Own.Id == waitingFor, isFree = s.Shown.Length == 0;
            s.Sign.Text = isWaiting ? Glyph.Timer : isFree ? Glyph.Add : s.IsMissing ? Glyph.Warning : "";
            s.Picture.Opacity = isWaiting ? 0.25 : 1;
            s.Ground.StrokeThickness = isFree ? 1.5 : 0;
            if (s.Clear == null) return;
            Ui.Show(s.Clear, !isFree);
            s.Tile.ContextMenu = null;
            if (isFree) return;
            s.Tile.ContextMenu = new ContextMenu();
            s.Tile.ContextMenu.Items.Add(Ui.MenuItem(Text.Get("Kaldır"), delegate { Change(o => o[s.Face] = ""); }, Glyph.Delete, "Delete"));
        }

        async void Load(Slot s, string name)
        {
            s.Shown = name;
            s.IsMissing = false;
            string[] places = OwnCharacters.PlacesOf(name, folder);
            if (places == null) s.Picture.Source = null;
            Show(s);
            if (places == null) return;
            BitmapSource picture = await Task.Run(() => OwnCharacters.Open(places, 240));
            if (s.Shown != name) return;
            s.Picture.Source = picture;
            s.IsMissing = picture == null;
            Show(s);
        }

        /// <summary>It belongs to this one, also if somebody else is chosen before it is ready.</summary>
        void Take(CharacterStyle who, OwnFace face, string file)
        {
            // Whoever comes without a ground only has one afterwards if it is a photo.
            CharacterStyle free = Json.Copy(who);
            free.HasCard = false;
            Begin(face, who.Own.Id, () => OwnCharacters.With(free, face, file, folder), delegate(CharacterStyle made)
            {
                CharacterStyle before = Latest(who), after = Json.Copy(before);
                after.Own[face] = made.Own[face];
                bool isKnown = after.Own[OwnFace.Quiet] == made.Own[OwnFace.Quiet];
                after.HasCard |= isKnown && made.HasCard;
                Keep(before, after, isKnown && !made.HasCard);
                if (Json.Same(before, after)) Renew(made.Own[face]);
            }, Text.Get("Resim eklenemedi"));
        }

        /// <summary>The same picture as before: one that was missing is there again.</summary>
        void Renew(string name)
        {
            Read();
            foreach (Slot s in slots) if (s.IsMissing && s.Shown == name) Load(s, name);
            foreach (Entry e in entries) if (e.Who.Own.Files.Contains(name)) e.View.Renew();
            // Whoever made it ready may have read it already, and then Read has nothing to tell.
            if (Known != null) Known();
        }

        void Change(Action<OwnPictures> change)
        {
            Change(now, change);
        }

        /// <summary>Those with an open mouth had it closed, and the other way round.</summary>
        static void Swap(OwnPictures own)
        {
            Swap(own, OwnFace.Quiet, OwnFace.Speaking);
            if (own[OwnFace.Blinking].Length > 0 && own[OwnFace.SpeakingBlinking].Length > 0) Swap(own, OwnFace.Blinking, OwnFace.SpeakingBlinking);
        }

        static void Swap(OwnPictures own, OwnFace a, OwnFace b)
        {
            string first = own[a];
            own[a] = own[b];
            own[b] = first;
        }
    }
}
