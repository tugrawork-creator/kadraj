using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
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

        /// <summary>Of a large picture, and of the round ones of the colours; the width of the page</summary>
        const double High = 70, Side = 46, Wide = 255;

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
            CharacterTiles tiles = new CharacterTiles(2, High, Side, Wide, model.Folder);
            OwnCharacterPicker own = tiles.Own;
            tiles.Picked += delegate(CharacterStyle who, OwnCharacters.Turn turn)
            {
                CharacterStyle now = model.Project.Character;
                if (now == null || !Json.Same(Cast.OnCard(now), Cast.OnCard(who))) model.SetCharacter(who, turn);
                else if (now.HasCard != who.HasCard) model.Update(Text.Get("Karakterin zemini"), p => p.Character = who, false, turn);
            };
            // Whoever closes the editor meanwhile does not want it any more.
            RoutedEventHandler begin = null;
            begin = delegate
            {
                tiles.All.Loaded -= begin;
                Window.GetWindow(tiles.All).Closed += delegate { own.Forget(); };
            };
            tiles.All.Loaded += begin;
            foreach (ContentControl c in new ContentControl[] { tiles.Card, own.Mirror }) ((TextBlock)c.Content).FontWeight = FontWeights.Bold;
            OwnPlace place = new OwnPlace { Height = High };
            Tile nobody = new Tile(place, "", CharacterTiles.Round, () => model.SetCharacter(null), "") { Margin = new Thickness(0, CharacterTiles.Air, 0, 0) };
            tiles.All.Children.Insert(0, nobody);

            Stack pictures = Ui.Column(9, Ui.Row(8, PanelPage.Caption(Text.Get("Karakterin resimleri")), Ui.Spacer(), own.More), own.Places, own.Hint, own.Mirror);
            // Which picture is which was only a guess: one should see what came out.
            own.Added += delegate { page.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(pictures.BringIntoView)); };
            TextBlock colour = PanelPage.Caption(""), note = PanelPage.Small("");
            Stack looks = Ui.Column(9, colour, tiles.Colours);
            Action tell = delegate
            {
                Project p = model.Project;
                Ui.Show(pictures, own.IsChosen);
                Ui.Show(looks, tiles.HasColours);
                Ui.Show(tiles.Card, tiles.HasSwitch);
                colour.Text = Text.Get(own.IsChosen ? "Zemin" : "Renk");
                note.Text = own.IsPhoto ? Text.Get("Resmin arka planı olduğu için balonun içinde duruyor. Arka planı saydam bir PNG seçersen doğrudan kaydın önünde de durabilir.")
                    : p.IsCutOut ? Text.Get("Zemini yokken doğrudan kaydın önünde, videonun alt kenarında durur. Yan yana görünümde zemini geri gelir.")
                    : p.HasOwnCharacter && !p.HasMicAudio ? Text.Get("Bu kayıtta mikrofon sesi yok, o yüzden ağzı kapalı kalır.")
                    : p.Character != null && !p.HasMicAudio ? Text.Get("Bu kayıtta mikrofon sesi yok, o yüzden konuşmaz; ama etrafa bakar ve göz kırpar.")
                    : p.HasOwnCharacter ? Text.Get("Kameranın yerine geçer ve senin sesinle konuşur. Bundan sonra bütün kayıtlarında hazır. Resimlerin ve sesin bu bilgisayarda kalır.")
                    : p.Screen.HasPointer ? Text.Get("Kameranın yerine geçer: ağzı senin sesinle oynar, gözü farende olur. Bunun için hiçbir şey internete gitmez.")
                    : Text.Get("Kameranın yerine geçer: ağzı senin sesinle oynar, gözü oyunda olur. Bunun için hiçbir şey internete gitmez.");
            };
            tiles.Known += tell;
            tiles.Known += model.ShowAgain;
            page.WhenChanged(delegate
            {
                Project p = model.Project;
                string name = Text.Get(p.HasCameraFilm ? "Kendi Kameran" : "Yok");
                place.IsTaken = p.HasCameraFilm;
                nobody.Title = name;
                Ui.Tip(nobody, name);
                nobody.IsChosen = p.Character == null;
                tiles.Show(p.Character);
                tell();
            });
            return Ui.Column(16, tiles.All, pictures, looks, tiles.Card, note);
        }
    }
}
