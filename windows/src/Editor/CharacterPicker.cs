using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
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

        /// <summary>Of a large picture. The ears look out above it and the paws below: in between there has to be some room.</summary>
        const double High = 70, Round = 10, Air = 9;
        /// <summary>Of the round pictures of the colours</summary>
        const double Side = 46;

        /// <summary>What is there without a character: the user before the camera, or an empty place.</summary>
        sealed class OwnPlace : FrameworkElement
        {
            bool isTaken;

            public bool IsTaken
            {
                set
                {
                    if (isTaken == value) return;
                    isTaken = value;
                    InvalidateVisual();
                }
            }

            protected override void OnRender(DrawingContext d)
            {
                if (isTaken) Miniature.Camera(d, new Rect(RenderSize), Round);
                else Miniature.Nobody(d, new Rect(RenderSize), Round);
            }
        }

        public static UIElement Make(CameraPage page, EditorModel model)
        {
            UniformGrid who = Tile.Table(2, true);
            OwnPlace place = new OwnPlace { Height = High };
            Tile nobody = new Tile(place, "", Round, () => model.SetCharacter(null), "") { Margin = new Thickness(0, Air, 0, 0) };
            page.WhenChanged(delegate
            {
                bool hasFilm = model.Project.HasCameraFilm;
                string name = Text.Get(hasFilm ? "Kendi Kameram" : "Yok");
                place.IsTaken = hasFilm;
                nobody.Title = name;
                Ui.Tip(nobody, name);
                nobody.IsChosen = model.Project.Character == null;
            });
            who.Children.Add(nobody);
            foreach (CharacterKind each in Cast.All)
            {
                CharacterKind kind = each;
                CharacterView view = new CharacterView { Height = High, Radius = Round, IsStill = true, Character = new CharacterStyle { Kind = kind } };
                Tile tile = new Tile(view, Cast.NameOf(kind), Round, delegate
                {
                    if (model.Project.Character == null || model.Project.Character.Kind != kind) model.SetCharacter(view.Character);
                }, Cast.NameOf(kind)) { Margin = new Thickness(0, Air, 0, 0) };
                Wake(tile, view);
                page.WhenChanged(delegate
                {
                    CharacterStyle now = model.Project.Character;
                    tile.IsChosen = now != null && now.Kind == kind;
                    // It keeps its colour when somebody looks at another one.
                    if (tile.IsChosen) view.Character = now;
                });
                who.Children.Add(tile);
            }

            UIElement looks = Looks(page, model);
            TextBlock note = PanelPage.Small("");
            page.WhenChanged(delegate
            {
                Project p = model.Project;
                note.Text = p.Character != null && !p.HasMicAudio ? Text.Get("Bu kayıtta mikrofon sesi yok, o yüzden konuşmaz; ama etrafa bakar ve göz kırpar.")
                    : p.Screen.HasPointer ? Text.Get("Kameranın yerine geçer: ağzı senin sesinle oynar, gözü farende olur. Bunun için hiçbir şey internete gitmez.")
                    : Text.Get("Kameranın yerine geçer: ağzı senin sesinle oynar, gözü oyunda olur. Bunun için hiçbir şey internete gitmez.");
            });
            return Ui.Column(14, who, looks, note);
        }

        /// <summary>It moves while the mouse is over it.</summary>
        static void Wake(Tile tile, CharacterView view)
        {
            tile.MouseEnter += delegate { view.IsStill = false; };
            tile.MouseLeave += delegate { view.IsStill = true; };
        }

        /// <summary>The colours of the chosen one: as round as it is in a new video.</summary>
        static UIElement Looks(CameraPage page, EditorModel model)
        {
            Stack row = Ui.Row(4);
            row.Margin = new Thickness(-Tile.Rim, 0, 0, 0);
            Stack all = Ui.Column(9, PanelPage.Caption(Text.Get("Renk")), row);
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
                        CharacterView view = new CharacterView { Width = Side, Height = Side, IsStill = true, Character = new CharacterStyle { Kind = kind, Look = i } };
                        Tile tile = new Tile(view, looks[i].Name, Side / 2, () => model.SetCharacter(new CharacterStyle { Kind = kind, Look = look }));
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
