using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls.Primitives;
using Kadraj.App;
using Kadraj.Characters;
using Kadraj.Design;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Editor
{
    /// <summary>
    /// Everybody who can stand in for the camera, to choose from: the characters of Kadraj, those that the user has brought along,
    /// and a place for another one. And the colours of the chosen one and its card. For the camera page, and for what opens on the
    /// card of the camera before a recording.
    /// </summary>
    sealed class CharacterTiles
    {
        /// <summary>The corners of a large picture, and the room above it: the ears look out there, and the paws of the one above.</summary>
        public const double Round = 10, Air = 9;
        /// <summary>Between the round ones, beside the room that they have around themselves</summary>
        const double Gap = 4;

        /// <summary>One picture for each of them, with the name below. Something else may be put before them.</summary>
        public readonly UniformGrid All;
        /// <summary>The colours of the chosen one, or of the card behind one of the user's own; as round as it is in a new video</summary>
        public readonly Stack Colours = Ui.Row(Gap);
        /// <summary>Whether the chosen one looks out of a card in its colours, or stands in front of the recording itself</summary>
        public readonly ToggleButton Card;
        /// <summary>Those of the user, and the pictures of the chosen one</summary>
        public readonly OwnCharacterPicker Own;

        readonly double side, wide;
        readonly string folder;
        readonly Dictionary<CharacterKind, CharacterView> views = new Dictionary<CharacterKind, CharacterView>();
        readonly Dictionary<CharacterKind, Tile> tiles = new Dictionary<CharacterKind, Tile>();
        readonly List<Tile> looks = new List<Tile>();
        readonly List<CharacterView> faces = new List<CharacterView>();
        /// <summary>The chosen one, and the one whose colours are there.</summary>
        CharacterStyle now, shown;
        /// <summary>Whoever comes next stands there as the last one did. The user's own say for themselves how they want to stand.</summary>
        bool hasCard = true;

        /// <summary>The user wants this one, or the same one in another way.</summary>
        public event Action<CharacterStyle> Picked;
        /// <summary>There is something else to say about the chosen one, although it is the same: its pictures had to be read first.</summary>
        public event Action Known;

        /// <param name="high">Of a large picture</param>
        /// <param name="side">Of a round one</param>
        /// <param name="wide">There is so much room for the round ones beside each other. If they need more they are smaller.</param>
        /// <param name="folder">That of the recording, see Cast.Of; null: there is none yet.</param>
        public CharacterTiles(int columns, double high, double side, double wide, string folder = null)
        {
            this.side = side;
            this.wide = wide;
            this.folder = folder;
            All = Tile.Table(columns, true);
            Ui.OneStop(Colours);
            Colours.Margin = new Thickness(-Tile.Rim, 0, 0, 0);
            Card = Ui.Switch(Text.Get("Renkli kart"), true, on => Pick(now, now.Look, on));
            foreach (CharacterKind each in Cast.All)
            {
                CharacterKind kind = each;
                CharacterView view = new CharacterView { Height = high, Radius = Round, IsStill = true, Character = new CharacterStyle { Kind = kind } };
                Tile tile = new Tile(view, Cast.NameOf(kind), Round, delegate { if (!Is(now, kind)) Pick(view.Character, view.Character.Look, hasCard); }, Cast.NameOf(kind));
                tile.Margin = new Thickness(0, Air, 0, 0);
                Wake(tile, view);
                views[kind] = view;
                tiles[kind] = tile;
                All.Children.Add(tile);
            }
            Own = new OwnCharacterPicker(All, high, folder);
            Own.Picked += delegate(CharacterStyle who) { if (Picked != null) Picked(who); };
            Own.Known += delegate
            {
                ShowChosen();
                if (Known != null) Known();
            };
        }

        /// <summary>Whether there is something to choose. Behind a photo nobody would see the card, and it cannot do without.</summary>
        public bool HasColours { get { return now != null && !Own.IsPhoto && looks.Count > 1; } }
        public bool CanDoWithoutCard { get { return now != null && !Own.IsPhoto; } }

        static bool Is(CharacterStyle who, CharacterKind kind)
        {
            return who != null && who.Own == null && who.Kind == kind;
        }

        void Pick(CharacterStyle who, int look, bool hasCard)
        {
            CharacterStyle next = Json.Copy(who);
            next.Look = look;
            next.HasCard = hasCard;
            // One of the user's own is like this everywhere from now on. If that does not work, everything stays as it was.
            if (!Own.Remember(next)) ShowChosen();
            else if (Picked != null) Picked(next);
        }

        /// <summary>It moves while the mouse is over it.</summary>
        internal static void Wake(Tile tile, CharacterView view)
        {
            tile.MouseEnter += delegate { view.IsStill = false; };
            tile.MouseLeave += delegate { view.IsStill = true; };
        }

        /// <param name="who">The chosen one; null: nobody</param>
        public void Show(CharacterStyle who)
        {
            now = who;
            foreach (KeyValuePair<CharacterKind, Tile> t in tiles) t.Value.IsChosen = Is(who, t.Key);
            if (who != null && who.Own == null)
            {
                hasCard = who.HasCard;
                // It keeps its colour when somebody looks at another one. Here everybody has a card: it tells them apart.
                views[who.Kind].Character = Cast.OnCard(who);
            }
            Own.Show(who);
            ShowChosen();
        }

        void ShowChosen()
        {
            if (now == null) return;
            Card.IsChecked = now.HasCard;
            Colouring[] all = Cast.LooksOf(now);
            if (shown == null || shown.Kind != now.Kind || (shown.Own == null) != (now.Own == null))
            {
                Colours.Children.Clear();
                looks.Clear();
                faces.Clear();
                double size = Math.Min(side, Math.Floor((wide + Tile.Rim + Gap) / all.Length - Gap - 2 * Tile.Rim));
                for (int i = 0; i < all.Length; i++)
                {
                    int look = i;
                    CharacterView view = new CharacterView { Width = size, Height = size, IsStill = true, Folder = folder };
                    // The colour of a card: whoever chooses that wants the card.
                    Tile tile = new Tile(view, all[i].Name, size / 2, () => Pick(now, look, now.HasCard || now.Own != null));
                    Wake(tile, view);
                    looks.Add(tile);
                    faces.Add(view);
                    Colours.Children.Add(tile);
                }
            }
            shown = now;
            Colouring chosen = Cast.LookOf(now);
            for (int i = 0; i < looks.Count; i++)
            {
                faces[i].Character = new CharacterStyle { Kind = now.Kind, Own = now.Own, Look = i };
                looks[i].IsChosen = all[i] == chosen && (now.HasCard || now.Own == null);
            }
        }
    }
}
