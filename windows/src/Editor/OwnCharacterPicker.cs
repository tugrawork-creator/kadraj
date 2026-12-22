using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kadraj.App;
using Kadraj.Characters;
using Kadraj.Design;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Editor
{
    /// <summary>
    /// The characters that the user has drawn: one tile for each of them behind others in a table, a last one for bringing
    /// another one, and the pictures of the chosen one. For the camera page, and for whatever else has somebody to choose from.
    /// </summary>
    sealed class OwnCharacterPicker
    {
        /// <summary>One of them in the table</summary>
        sealed class Entry
        {
            public CharacterStyle Who;
            public Tile Tile;
            public CharacterView View;
            public TextBlock Name;
        }

        /// <summary>A place for one of the pictures of the chosen one</summary>
        sealed class Slot
        {
            public OwnFace Face;
            public Button Clear;
            public Image Picture;
            public TextBlock Sign;
            /// <summary>The name of the picture that is seen, or will be in a moment</summary>
            public string Shown;
        }

        readonly Panel table;
        readonly string folder;
        readonly Tile add;
        readonly TextBlock addSign = Ui.Centered(Ui.Icon("", 17, Theme.Text2)), addName = CharacterPicker.Name("");
        readonly List<Entry> entries = new List<Entry>();
        readonly List<Slot> slots = new List<Slot>();
        readonly Button swap;
        readonly TextBlock hint = InspectorPage.Small("");
        readonly ToggleButton mirror;
        CharacterStyle now;
        OwnFigure figure;
        Job coming;

        /// <summary>The user wants this one, or has changed something about the chosen one.</summary>
        public event Action<CharacterStyle> Picked;
        /// <summary>IsPhoto is another one, although the same one is chosen: its pictures had to be read first.</summary>
        public event Action Known;

        /// <summary>The pictures of the chosen one, and what can be done with them. Nobody sees it while somebody else is chosen.</summary>
        public readonly Stack Parts = Ui.Column(8);

        /// <param name="table">Nothing else is added to it later.</param>
        /// <param name="folder">That of the recording, see Cast.Of; null: there is none yet.</param>
        public OwnCharacterPicker(Panel table, string folder)
        {
            this.table = table;
            this.folder = folder;
            table.Background = Brushes.Transparent;     // files can be dropped between the tiles as well
            add = new Tile(Ui.Column(4, new Border { Height = 72, CornerRadius = new CornerRadius(8), Background = Theme.Fill, Child = addSign }, addName), Text.Get("Kendi Resmin"), 8, delegate
            {
                string[] files = PictureFiles.Choose(table, Text.Get("Karakterinin Resimlerini Seç"), true);
                if (files != null) Bring(files);
            });
            Ui.Explain(add, Text.Get("Karakterinin PNG'lerini seç ya da buraya bırak. Arka planı saydam olanlar en güzeli, bir tane bile yeter."));
            table.Children.Add(add);
            PictureFiles.Accept(table, Bring, on => add.IsChosen = on);

            UniformGrid grid = new UniformGrid { Columns = 3, Margin = new Thickness(-3) };
            grid.Children.Add(Place(OwnFace.Quiet, Text.Get("Susarken")));
            grid.Children.Add(Place(OwnFace.Speaking, Text.Get("Konuşurken")));
            grid.Children.Add(Place(OwnFace.Blinking, Text.Get("Göz kırparken")));
            grid.Children.Add(Place(OwnFace.SpeakingBlinking, Text.Get("İkisi birden")));
            grid.Children.Add(Place(OwnFace.Shouting, Text.Get("Bağırınca")));
            Button more = Ui.IconButton(Glyph.More, Text.Get("Diğer"), null, "IconButton", 13);
            more.Click += delegate
            {
                ContextMenu menu = MenuFor(now, OwnCharacters.Find(now.Own.Id) != null);
                menu.PlacementTarget = more;
                menu.Placement = PlacementMode.Bottom;
                menu.IsOpen = true;
            };
            swap = InspectorPage.Wide(Text.Get("Ağızları Değiştir"), Glyph.Swap, delegate { Change(Swap); });
            Ui.Explain(swap, Text.Get("Susarken ve konuşurken görünen resimlerin yerini değiştirir"));
            mirror = Ui.Switch(Text.Get("Aynala"), false, on => Change(o => o.IsFlipped = on));
            mirror.FontSize = 12.5;
            Ui.Explain(mirror, Text.Get("Görüntüyü yatay olarak çevirir"));
            foreach (UIElement e in new UIElement[] { Ui.Row(8, InspectorPage.Caption(Text.Get("Resimleri")), Ui.Spacer(), more), grid, hint, swap, mirror }) Parts.Children.Add(e);
            Ui.Show(Parts, false);

            // Other windows may change the list. It outlives this one, which must not hold on to it.
            table.Loaded += delegate
            {
                OwnCharacters.Changed -= Build;
                OwnCharacters.Changed += Build;
                Build();
            };
            table.Unloaded += delegate
            {
                OwnCharacters.Changed -= Build;
                if (coming != null) coming.Cancel();
                coming = null;
                Update();
            };
            Update();
        }

        /// <summary>The chosen one has a background of its own: it needs its card, and nobody has to ask.</summary>
        public bool IsPhoto { get { return figure != null && figure.IsReady && figure.IsPhoto; } }

        /// <param name="who">The chosen one, whoever it is; null: nobody</param>
        public void Show(CharacterStyle who)
        {
            if (Json.Same(now, who)) return;
            now = Json.Copy(who);
            bool isOwn = now != null && now.Own != null;
            OwnFigure next = isOwn ? OwnFigure.Of(now.Own, folder) : null;
            if (next != figure)
            {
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
            Build();
            Ui.Show(Parts, isOwn);
            if (!isOwn) return;
            foreach (Slot s in slots) if (s.Shown != now.Own[s.Face]) Load(s, now.Own[s.Face]);
            foreach (Slot s in slots) s.Picture.RenderTransform = new ScaleTransform(now.Own.IsFlipped ? -1 : 1, 1);
            Func<OwnFace, bool> has = face => now.Own[face].Length > 0;
            Ui.Show(swap, has(OwnFace.Quiet) && has(OwnFace.Speaking));
            // One thing at a time: what would do the most for it.
            hint.Text = !has(OwnFace.Speaking) ? Text.Get("Ağzı açık bir resim de eklersen, sen konuşunca konuşur.")
                : !has(OwnFace.Blinking) ? Text.Get("Gözü kapalı bir resim de eklersen arada göz kırpar.")
                : !has(OwnFace.Shouting) ? Text.Get("Bağırdığın anlar için de bir resim ekleyebilirsin.") : "";
            Ui.Show(hint, hint.Text.Length > 0);
            mirror.IsChecked = now.Own.IsFlipped;
        }

        // ------------------------------------------------------------------ The list

        void Build()
        {
            List<CharacterStyle> all = OwnCharacters.All();
            HashSet<Guid> listed = new HashSet<Guid>(all.Select(c => c.Own.Id));
            if (now != null && now.Own != null)
            {
                // The recording may have another version of somebody, or somebody who is not in the list.
                int i = all.FindIndex(c => c.Own.Id == now.Own.Id);
                if (i < 0) all.Add(now);
                else all[i] = now;
            }
            if (!all.Select(c => c.Own.Id).SequenceEqual(entries.Select(e => e.Who.Own.Id)))
            {
                foreach (Entry e in entries) table.Children.Remove(e.Tile);
                entries.Clear();
                foreach (CharacterStyle who in all)
                {
                    Entry e = new Entry { View = new CharacterView { Height = 58, Radius = 8, Margin = new Thickness(0, 14, 0, 0), IsStill = true, Folder = folder }, Name = CharacterPicker.Name("") };
                    e.Tile = new Tile(Ui.Column(4, e.View, e.Name), "", 8, () => Choose(e.Who));
                    CharacterPicker.Wake(e.Tile, e.View);
                    entries.Add(e);
                    table.Children.Insert(table.Children.IndexOf(add), e.Tile);
                }
            }
            for (int i = 0; i < all.Count; i++)
            {
                Entry e = entries[i];
                e.Who = all[i];
                e.Name.Text = Cast.NameOf(e.Who);
                Ui.Tip(e.Tile, e.Name.Text);
                e.Tile.IsChosen = now != null && now.Own != null && now.Own.Id == e.Who.Own.Id;
                e.Tile.ContextMenu = MenuFor(e.Who, listed.Contains(e.Who.Own.Id));
                // Here everybody has a card: it tells them apart.
                e.View.Character = new CharacterStyle { Own = e.Who.Own, Look = e.Who.Look };
            }
        }

        void Choose(CharacterStyle who)
        {
            bool isThere = now != null && now.Own != null && now.Own.Id == who.Own.Id;
            CharacterStyle listed = OwnCharacters.Find(who.Own.Id) ?? who;
            if (isThere)
            {
                // It has become another one since this recording was made. How it stands here stays as it is.
                if (Json.Same(now.Own, listed.Own)) return;
                listed.Look = now.Look;
                listed.HasCard = now.HasCard;
            }
            Pick(listed);
        }

        void Pick(CharacterStyle who)
        {
            if (Picked != null) Picked(who);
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
                Dialog.Tell(Window.GetWindow(table), Text.Get("Karakter kaydedilemedi"), e.Message);
                return false;
            }
        }

        ContextMenu MenuFor(CharacterStyle who, bool isListed)
        {
            ContextMenu menu = new ContextMenu();
            menu.Items.Add(Ui.MenuItem(Text.Get("Yeniden Adlandır…"), delegate
            {
                string name = Dialog.Input(Window.GetWindow(table), Text.Get("Karakterin Adı"), Cast.NameOf(who), Text.Get("Kaydet"));
                if (string.IsNullOrEmpty(name)) return;
                CharacterStyle next = Json.Copy(who);
                next.Own.Name = OwnPictures.Short(name);
                Keep(next);
            }, Glyph.Edit));
            menu.Items.Add(new Separator());
            if (!isListed)
            {
                menu.Items.Add(Ui.MenuItem(Text.Get("Listeme Ekle"), delegate { Save(() => OwnCharacters.Adopt(who, folder)); }, Glyph.Add));
                return menu;
            }
            MenuItem remove = Ui.MenuItem(Text.Get("Listemden Kaldır…"), delegate
            {
                string[] answers = { Text.Get("Kaldır"), Text.Get("Vazgeç") };
                if (Dialog.Ask(Window.GetWindow(table), Text.Format("“%@” listenden kaldırılsın mı?", Cast.NameOf(who)), Text.Get("Onu kullanan kayıtlar değişmez, kendi dosyaların da olduğu yerde kalır."), answers, 1, 0) == 0)
                    Save(() => OwnCharacters.Remove(who.Own.Id));
            }, Glyph.Delete);
            Look.SetIsDangerous(remove, true);
            menu.Items.Add(remove);
            return menu;
        }

        /// <summary>If this is somebody in the list, they are like this there from now on. False: that did not work, and the user knows.</summary>
        public bool Remember(CharacterStyle who)
        {
            return who.Own == null || OwnCharacters.Find(who.Own.Id) == null || Save(() => OwnCharacters.Put(who));
        }

        /// <summary>Somebody is another one now: in the list, and in the recording if they are the chosen one.</summary>
        void Keep(CharacterStyle next)
        {
            if (Remember(next) && now != null && now.Own != null && now.Own.Id == next.Own.Id) Pick(next);
        }

        // ------------------------------------------------------------------ Something new

        /// <summary>One thing after the other: what is done with the result belongs to what is chosen then.</summary>
        void Begin(Func<CharacterStyle> work, Action<CharacterStyle> done, string failed)
        {
            if (coming != null) return;
            coming = new Job<CharacterStyle>("Character", (cancel, tell) => work(), delegate(CharacterStyle result, Exception problem)
            {
                coming = null;
                Update();
                if (problem == null)
                {
                    done(result);
                    return;
                }
                if (!(problem is UserException)) CrashLog.Write(problem);
                Dialog.Tell(Window.GetWindow(table), failed, UserException.Describe(problem, Text.Get("Resimler okunamadı.")));
            });
            Update();
        }

        void Update()
        {
            addSign.Text = coming != null ? Glyph.Timer : Glyph.Add;
            addName.Text = coming != null ? Text.Get("Hazırlanıyor…") : Text.Get("Kendi Resmin");
        }

        /// <summary>Somebody new, out of these files</summary>
        void Bring(string[] files)
        {
            Begin(() => OwnCharacters.Make(files), delegate(CharacterStyle who)
            {
                if (Save(() => OwnCharacters.Put(who))) Pick(who);
            }, Text.Get("Karakter eklenemedi"));
        }

        // ------------------------------------------------------------------ The pictures of the chosen one

        UIElement Place(OwnFace face, string name)
        {
            Slot s = new Slot
            {
                Face = face, Sign = Ui.Centered(Ui.Icon(Glyph.Add, 13, Theme.Text3)),
                Picture = new Image { Stretch = Stretch.Uniform, Margin = new Thickness(4), RenderTransformOrigin = new Point(0.5, 0.5) }
            };
            slots.Add(s);
            RenderOptions.SetBitmapScalingMode(s.Picture, BitmapScalingMode.HighQuality);
            Grid box = new Grid { Height = 60 };
            foreach (UIElement e in new UIElement[] { new Border { Background = Theme.Fill, CornerRadius = new CornerRadius(8) }, s.Sign, s.Picture }) box.Children.Add(e);
            TextBlock title = Ui.Text(name, 11);
            title.TextWrapping = TextWrapping.Wrap;
            title.TextAlignment = TextAlignment.Center;
            title.VerticalAlignment = VerticalAlignment.Top;
            Tile tile = new Tile(Ui.Column(4, box, title), name, 8, delegate
            {
                string[] files = PictureFiles.Choose(table, name, false);
                if (files != null && files.Length > 0) Take(face, files[0]);
            });
            PictureFiles.Accept(tile, files => Take(face, files[0]), on => tile.IsChosen = on);
            Grid whole = new Grid();
            whole.Children.Add(tile);
            if (face == OwnFace.Quiet) return whole;
            // The others can be missing: then the next best one is seen.
            s.Clear = new Button
            {
                Style = Theme.Style("PlainButton"), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 6, 6, 0),
                Content = new Border { Width = 16, Height = 16, CornerRadius = new CornerRadius(8), Background = Theme.Brush(0xB3000000), Child = Ui.Centered(Ui.Icon(Glyph.Close, 7.5)) }
            };
            Look.SetRadius(s.Clear, new CornerRadius(8));
            Ui.Tip(s.Clear, name + ": " + Text.Get("Kaldır"));
            s.Clear.Click += delegate { Change(o => o[face] = ""); };
            whole.Children.Add(s.Clear);
            return whole;
        }

        async void Load(Slot s, string name)
        {
            s.Shown = name;
            if (s.Clear != null) Ui.Show(s.Clear, name.Length > 0);
            string[] places = OwnCharacters.PlacesOf(name, folder);
            BitmapSource picture = places == null ? null : await Task.Run(() => OwnCharacters.Open(places, 200));
            if (s.Shown != name) return;
            s.Picture.Source = picture;
            s.Sign.Text = places == null ? Glyph.Add : picture == null ? Glyph.Warning : "";
        }

        void Take(OwnFace face, string file)
        {
            CharacterStyle who = now;
            Begin(() => OwnCharacters.With(who, face, file, folder), delegate(CharacterStyle next)
            {
                if (now == null || now.Own == null || now.Own.Id != who.Own.Id) return;
                CharacterStyle latest = Json.Copy(now);
                latest.Own[face] = next.Own[face];
                latest.HasCard |= next.HasCard;
                Keep(latest);
            }, Text.Get("Resim eklenemedi"));
        }

        void Change(Action<OwnPictures> change)
        {
            CharacterStyle next = Json.Copy(now);
            change(next.Own);
            Keep(next);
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
