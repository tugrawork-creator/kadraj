using Kadraj.App;
using Kadraj.Design;

namespace Kadraj.Recorder
{
    /// <summary>What somebody wants to record, as they would say it.</summary>
    enum RecordingKind
    {
        Screen,
        Window,
        /// <summary>A display or a window, recorded as games are (see RecordingOptions.Game).</summary>
        Game,
        /// <summary>Not the screen: the camera alone, whose film is the video then.</summary>
        Camera
    }

    /// <summary>The kinds of recordings side by side, in the order of RecordingKind.</summary>
    sealed class KindRow : PillRow
    {
        public RecordingKind Selected { get { return (RecordingKind)Chosen; } }

        public KindRow(RecordingKind selected) : base((int)selected)
        {
            Add(Glyph.Display, Text.Get("Ekran"), Text.Get("Bütün ekranı kaydeder"));
            Add(Glyph.Window, Text.Get("Pencere"), Text.Get("Yalnızca seçtiğin pencereyi kaydeder"));
            Add(Glyph.Game, Text.Get("Oyun"), Text.Get("Oyunun üstünde yalnızca küçük bir işaret durur; istersen yalnızca son saniyeler saklanır"));
            Add(Glyph.Video, Text.Get("Yalnızca Kamera"), Text.Get("Ekran kaydedilmez, video kameranın gördüğü olur"));
        }
    }
}
