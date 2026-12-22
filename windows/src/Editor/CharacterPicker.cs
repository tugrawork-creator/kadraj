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
            foreach (CharacterKind each in Cast.All)
            {
                CharacterKind kind = each;
                CharacterView view = new CharacterView { Height = 58, Radius = 8, Margin = new Thickness(0, 14, 0, 0), IsStill = true, Character = new CharacterStyle { Kind = kind } };
                Tile tile = new Tile(Ui.Column(4, view, Name(Cast.NameOf(kind))), Cast.NameOf(kind), 8, delegate
                {
                    if (model.Project.Character == null || model.Project.Character.Kind != kind) model.SetCharacter(new CharacterStyle { Kind = kind, Look = view.Character.Look, HasCard = HasCard(model) });
                });
                Wake(tile, view);
                page.WhenChanged(delegate
                {
                    CharacterStyle now = model.Project.Character;
                    tile.IsChosen = now != null && now.Kind == kind;
                    // It keeps its colour when somebody looks at another one.
                    if (tile.IsChosen) view.Character = new CharacterStyle { Kind = kind, Look = now.Look };
                });
                who.Children.Add(tile);
            }

            UIElement looks = Looks(page, model), card = Card(page, model);
            TextBlock note = InspectorPage.Small("");
            page.WhenChanged(delegate
            {
                Project p = model.Project;
                note.Text = p.IsCutOut ? Text.Get("Kartı yokken kaydın önünde durur, köşede videonun alt kenarına yaslanır. Çerçeve verirsen çizgi onun etrafını dolaşır. Yan yana görünümde kartı geri gelir.")
                    : p.Character != null && !p.HasMicAudio ? Text.Get("Bu kayıtta mikrofon sesi yok, o yüzden konuşmaz; ama etrafa bakar ve göz kırpar.")
                    : p.Screen.HasPointer ? Text.Get("Kameranın yerine geçer: ağzı senin sesinle oynar, gözü farende olur. Bunun için hiçbir şey internete gitmez.")
                    : Text.Get("Kameranın yerine geçer: ağzı senin sesinle oynar, gözü oyunda olur. Bunun için hiçbir şey internete gitmez.");
            });
            return Ui.Column(12, who, looks, card, note);
        }

        /// <summary>Whoever comes next stands there as the one before.</summary>
        static bool HasCard(EditorModel model)
        {
            return !model.Project.IsCutOut;
        }

        /// <summary>With its card, or in front of the recording itself</summary>
        static UIElement Card(CameraPage page, EditorModel model)
        {
            ToggleButton card = Ui.Switch(Text.Get("Renkli kart"), true, on => model.Update(Text.Get("Karakterin kartı"), p =>
            {
                if (p.Character != null) p.Character.HasCard = on;
            }, false));
            card.FontSize = 12.5;
            page.WhenChanged(delegate
            {
                Ui.Show(card, model.Project.Character != null);
                card.IsChecked = HasCard(model);
            });
            return card;
        }

        static TextBlock Name(string text)
        {
            TextBlock name = Ui.Text(text, 11.5);
            name.HorizontalAlignment = HorizontalAlignment.Center;
            return name;
        }

        /// <summary>It moves while the mouse is over it.</summary>
        static void Wake(Tile tile, CharacterView view)
        {
            tile.MouseEnter += delegate { view.IsStill = false; };
            tile.MouseLeave += delegate { view.IsStill = true; };
        }

        /// <summary>The colours of the chosen one</summary>
        static UIElement Looks(CameraPage page, EditorModel model)
        {
            Stack row = Ui.Row(4);
            Stack all = Ui.Column(4, InspectorPage.Caption(Text.Get("Renk")), row);
            CharacterKind? shown = null;
            List<Tile> tiles = new List<Tile>();
            page.WhenChanged(delegate
            {
                CharacterStyle now = model.Project.Character;
                Ui.Show(all, now != null && Cast.Of(now.Kind).Looks.Length > 1);
                if (now == null) return;
                if (shown != now.Kind)
                {
                    shown = now.Kind;
                    row.Children.Clear();
                    tiles.Clear();
                    Colouring[] looks = Cast.Of(now.Kind).Looks;
                    for (int i = 0; i < looks.Length; i++)
                    {
                        int look = i;
                        CharacterKind kind = now.Kind;
                        CharacterView view = new CharacterView { Width = 44, Height = 44, Margin = new Thickness(0, 10, 0, 3), IsStill = true, Character = new CharacterStyle { Kind = kind, Look = i } };
                        Tile tile = new Tile(view, looks[i].Name, 22, () => model.SetCharacter(new CharacterStyle { Kind = kind, Look = look, HasCard = HasCard(model) }));
                        Wake(tile, view);
                        tiles.Add(tile);
                        row.Children.Add(tile);
                    }
                }
                Colouring chosen = Cast.LookOf(now);
                for (int i = 0; i < tiles.Count; i++) tiles[i].IsChosen = Cast.Of(now.Kind).Looks[i] == chosen;
            });
            return all;
        }
    }
}
