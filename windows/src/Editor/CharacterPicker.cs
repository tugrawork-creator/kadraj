using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Models;

namespace Kadraj.Editor
{
    /// <summary>Who is seen in place of the camera: nobody, or one of the characters, and which of its looks. For the camera page.</summary>
    static class CharacterPicker
    {
        /// <summary>A face, from the signs of Windows</summary>
        public const string Sign = "\uE76E";

        /// <summary>Of a large picture, and of the round ones of the colours</summary>
        const double High = 70, Side = 46;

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
                if (isTaken) Miniature.Camera(d, new Rect(RenderSize), CharacterTiles.Round);
                else Miniature.Nobody(d, new Rect(RenderSize), CharacterTiles.Round);
            }
        }

        public static UIElement Make(CameraPage page, EditorModel model)
        {
            CharacterTiles tiles = new CharacterTiles(2, High, Side);
            tiles.Picked += model.SetCharacter;
            OwnPlace place = new OwnPlace { Height = High };
            Tile nobody = new Tile(place, "", CharacterTiles.Round, () => model.SetCharacter(null), "") { Margin = new Thickness(0, CharacterTiles.Air, 0, 0) };
            tiles.All.Children.Insert(0, nobody);
            Stack looks = Ui.Column(9, PanelPage.Caption(Text.Get("Renk")), tiles.Colours);
            TextBlock note = PanelPage.Small("");
            page.WhenChanged(delegate
            {
                Project p = model.Project;
                string name = Text.Get(p.HasCameraFilm ? "Kendi Kameram" : "Yok");
                place.IsTaken = p.HasCameraFilm;
                nobody.Title = name;
                Ui.Tip(nobody, name);
                nobody.IsChosen = p.Character == null;
                tiles.Show(p.Character);
                Ui.Show(looks, tiles.HasColours);
                note.Text = p.Character != null && !p.HasMicAudio ? Text.Get("Bu kayıtta mikrofon sesi yok, o yüzden konuşmaz; ama etrafa bakar ve göz kırpar.")
                    : p.Screen.HasPointer ? Text.Get("Kameranın yerine geçer: ağzı senin sesinle oynar, gözü farende olur. Bunun için hiçbir şey internete gitmez.")
                    : Text.Get("Kameranın yerine geçer: ağzı senin sesinle oynar, gözü oyunda olur. Bunun için hiçbir şey internete gitmez.");
            });
            return Ui.Column(14, tiles.All, looks, note);
        }
    }
}
