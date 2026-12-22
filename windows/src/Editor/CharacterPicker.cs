using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Kadraj.App;
using Kadraj.Characters;
using Kadraj.Design;
using Kadraj.Models;

namespace Kadraj.Editor
{
    /// <summary>Who is seen in place of the camera: nobody, or one of the characters, and which of its looks. For the camera page.</summary>
    static class CharacterPicker
    {
        /// <summary>A face, from the signs of Windows</summary>
        public const string Sign = "\uE76E";

        public static UIElement Make(CameraPage page, EditorModel model)
        {
            UniformGrid who = new UniformGrid { Columns = 3, Margin = new Thickness(-3) };
            TextBlock own = Name("");
            TextBlock sign = Ui.Centered(Ui.Icon("", 17, Theme.Text2));
            Tile nobody = new Tile(Ui.Column(4, new Border { Height = 72, CornerRadius = new CornerRadius(8), Background = Theme.Fill, Child = sign }, own), "", 8, () => model.SetCharacter(null));
            page.WhenChanged(delegate
            {
                bool hasFilm = model.Project.HasCameraFilm;
                own.Text = Text.Get(hasFilm ? "Kendi Kameram" : "Yok");
                sign.Text = hasFilm ? Glyph.Video : Glyph.Close;
                Ui.Tip(nobody, own.Text);
                nobody.IsChosen = model.Project.Character == null;
            });
            who.Children.Add(nobody);
            Func<CharacterKind, bool> isChosen = k => model.Project.Character != null && model.Project.Character.Own == null && model.Project.Character.Kind == k;
            foreach (CharacterKind each in Cast.All)
            {
                CharacterKind kind = each;
                CharacterView view = new CharacterView { Height = 58, Radius = 8, Margin = new Thickness(0, 14, 0, 0), IsStill = true, Character = new CharacterStyle { Kind = kind } };
                Tile tile = new Tile(Ui.Column(4, view, Name(Cast.NameOf(kind))), Cast.NameOf(kind), 8, delegate
                {
                    if (!isChosen(kind)) model.SetCharacter(new CharacterStyle { Kind = kind, Look = view.Character.Look, HasCard = Cast.HasCardAfter(model.Project.Character) });
                });
                Wake(tile, view);
                page.WhenChanged(delegate
                {
                    tile.IsChosen = isChosen(kind);
                    // It keeps its colour when somebody looks at another one.
                    if (tile.IsChosen) view.Character = new CharacterStyle { Kind = kind, Look = model.Project.Character.Look };
                });
                who.Children.Add(tile);
            }

            OwnCharacterPicker mine = new OwnCharacterPicker(who, model.Folder);
            mine.Picked += model.SetCharacter;
            page.WhenChanged(() => mine.Show(model.Project.Character));

            // What is changed about one of the user's own is so everywhere from then on.
            Action<string, Action<CharacterStyle>> change = delegate(string name, Action<CharacterStyle> with)
            {
                CharacterStyle next = Json.Copy(model.Project.Character);
                with(next);
                if (mine.Remember(next)) model.Update(name, p => p.Character = next, false);
            };
            UIElement looks = Looks(page, model, mine, change);
            ToggleButton card = Ui.Switch(Text.Get("Renkli kart"), true, on => change(Text.Get("Karakterin kartı"), c => c.HasCard = on));
            card.FontSize = 12.5;
            TextBlock note = InspectorPage.Small("");
            Action tell = delegate
            {
                Project p = model.Project;
                Ui.Show(card, p.Character != null && !mine.IsPhoto);
                card.IsChecked = !p.IsCutOut;
                note.Text = mine.IsPhoto ? Text.Get("Resmin arka planı olduğu için kartın içinde duruyor. Arka planı saydam bir PNG, kaydın önünde kartsız da durabilir.")
                    : p.IsCutOut ? Text.Get("Kartı yokken kaydın önünde durur, köşede videonun alt kenarına yaslanır. Çerçeve verirsen çizgi onun etrafını dolaşır. Yan yana görünümde kartı geri gelir.")
                    : p.HasOwnCharacter && !p.HasMicAudio ? Text.Get("Bu kayıtta mikrofon sesi yok, o yüzden ağzı kapalı kalır.")
                    : p.Character != null && !p.HasMicAudio ? Text.Get("Bu kayıtta mikrofon sesi yok, o yüzden konuşmaz; ama etrafa bakar ve göz kırpar.")
                    : p.HasOwnCharacter ? Text.Get("Kameranın yerine geçer ve senin sesinle konuşur. Bundan sonra bütün kayıtlarında hazır. Resimlerin ve sesin bu bilgisayarda kalır.")
                    : p.Screen.HasPointer ? Text.Get("Kameranın yerine geçer: ağzı senin sesinle oynar, gözü farende olur. Bunun için hiçbir şey internete gitmez.")
                    : Text.Get("Kameranın yerine geçer: ağzı senin sesinle oynar, gözü oyunda olur. Bunun için hiçbir şey internete gitmez.");
            };
            page.WhenChanged(tell);
            mine.Known += tell;
            return Ui.Column(12, who, mine.Parts, looks, card, note);
        }

        internal static TextBlock Name(string text)
        {
            TextBlock name = Ui.Text(text, 11.5);
            name.HorizontalAlignment = HorizontalAlignment.Center;
            return name;
        }

        /// <summary>It moves while the mouse is over it.</summary>
        internal static void Wake(Tile tile, CharacterView view)
        {
            tile.MouseEnter += delegate { view.IsStill = false; };
            tile.MouseLeave += delegate { view.IsStill = true; };
        }

        /// <summary>The colours of the chosen one, or of the card behind one of the user's own</summary>
        static UIElement Looks(CameraPage page, EditorModel model, OwnCharacterPicker mine, Action<string, Action<CharacterStyle>> change)
        {
            Stack row = Ui.Row(4);
            TextBlock title = InspectorPage.Caption("");
            Stack all = Ui.Column(4, title, row);
            CharacterStyle shown = null;
            List<Tile> tiles = new List<Tile>();
            Action show = delegate
            {
                CharacterStyle now = model.Project.Character;
                // Nobody would see the card behind a photo.
                Ui.Show(all, now != null && (now.Own == null || now.HasCard && !mine.IsPhoto) && Cast.LooksOf(now).Length > 1);
                if (now == null) return;
                title.Text = Text.Get(now.Own == null ? "Renk" : "Kartın rengi");
                Colouring[] looks = Cast.LooksOf(now);
                if (shown == null || shown.Kind != now.Kind || !Json.Same(shown.Own, now.Own))
                {
                    shown = now;
                    row.Children.Clear();
                    tiles.Clear();
                    double side = looks.Length > 4 ? 40 : 44;
                    for (int i = 0; i < looks.Length; i++)
                    {
                        int look = i;
                        CharacterView view = new CharacterView
                        {
                            Width = side, Height = side, Margin = new Thickness(0, 10, 0, 3), IsStill = true, Folder = model.Folder, Character = new CharacterStyle { Kind = now.Kind, Own = now.Own, Look = i }
                        };
                        Tile tile = new Tile(view, looks[i].Name, 22, () => change(Text.Get("Karakter"), c => c.Look = look));
                        Wake(tile, view);
                        tiles.Add(tile);
                        row.Children.Add(tile);
                    }
                }
                Colouring chosen = Cast.LookOf(now);
                for (int i = 0; i < tiles.Count; i++) tiles[i].IsChosen = looks[i] == chosen;
            };
            page.WhenChanged(show);
            mine.Known += show;
            return all;
        }
    }
}
