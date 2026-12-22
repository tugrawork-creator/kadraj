using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls.Primitives;
using Kadraj.App;
using Kadraj.Characters;
using Kadraj.Design;
using Kadraj.Models;

namespace Kadraj.Editor
{
    /// <summary>
    /// Everybody who can stand in for the camera, to choose from, and the colours of the chosen one and its card. For the
    /// camera page, and for what opens on the card of the camera before a recording.
    /// </summary>
    sealed class CharacterTiles
    {
        /// <summary>The corners of a large picture, and the room above it: the ears look out there, and the paws of the one above.</summary>
        public const double Round = 10, Air = 9;

        /// <summary>One picture for each of them, with the name below. Something else may be put before them.</summary>
        public readonly UniformGrid All;
        /// <summary>The colours of the chosen one, as round as it is in a new video</summary>
        public readonly Stack Colours = Ui.Row(4);
        /// <summary>Whether the chosen one looks out of a card in its colours, or stands in front of the recording itself</summary>
        public readonly ToggleButton Card;

        readonly double side;
        readonly Dictionary<CharacterKind, CharacterView> views = new Dictionary<CharacterKind, CharacterView>();
        readonly Dictionary<CharacterKind, Tile> tiles = new Dictionary<CharacterKind, Tile>();
        readonly List<Tile> looks = new List<Tile>();
        CharacterStyle now;
        CharacterKind? shown;
        /// <summary>Whoever comes next stands there as the one before.</summary>
        bool hasCard = true;

        /// <summary>The user wants this one, or the same one with or without its card.</summary>
        public event Action<CharacterStyle> Picked;

        /// <param name="high">Of a large picture</param>
        /// <param name="side">Of a round one</param>
        public CharacterTiles(int columns, double high, double side)
        {
            this.side = side;
            All = Tile.Table(columns, true);
            Ui.OneStop(Colours);
            Colours.Margin = new Thickness(-Tile.Rim, 0, 0, 0);
            Card = Ui.Switch(Text.Get("Renkli kart"), true, delegate(bool on)
            {
                hasCard = on;
                Pick(now);
            });
            foreach (CharacterKind each in Cast.All)
            {
                CharacterKind kind = each;
                CharacterView view = new CharacterView { Height = high, Radius = Round, IsStill = true, Character = new CharacterStyle { Kind = kind } };
                Tile tile = new Tile(view, Cast.NameOf(kind), Round, delegate { if (now == null || now.Kind != kind) Pick(view.Character); }, Cast.NameOf(kind));
                tile.Margin = new Thickness(0, Air, 0, 0);
                Wake(tile, view);
                views[kind] = view;
                tiles[kind] = tile;
                All.Children.Add(tile);
            }
        }

        public bool HasColours { get { return now != null && looks.Count > 1; } }

        void Pick(CharacterStyle who)
        {
            if (who != null && Picked != null) Picked(new CharacterStyle { Kind = who.Kind, Look = who.Look, HasCard = hasCard });
        }

        /// <summary>It moves while the mouse is over it.</summary>
        static void Wake(Tile tile, CharacterView view)
        {
            tile.MouseEnter += delegate { view.IsStill = false; };
            tile.MouseLeave += delegate { view.IsStill = true; };
        }

        /// <param name="who">The chosen one; null: nobody</param>
        public void Show(CharacterStyle who)
        {
            now = who;
            foreach (KeyValuePair<CharacterKind, Tile> t in tiles) t.Value.IsChosen = who != null && who.Kind == t.Key;
            if (who == null) return;
            Card.IsChecked = hasCard = who.HasCard;
            // It keeps its colour when somebody looks at another one. Here everybody has a card: it tells them apart.
            views[who.Kind].Character = Cast.OnCard(who);
            Colouring[] all = Cast.Of(who.Kind).Looks;
            if (shown != who.Kind)
            {
                shown = who.Kind;
                Colours.Children.Clear();
                looks.Clear();
                for (int i = 0; i < all.Length; i++)
                {
                    CharacterStyle style = new CharacterStyle { Kind = who.Kind, Look = i };
                    CharacterView view = new CharacterView { Width = side, Height = side, IsStill = true, Character = style };
                    Tile tile = new Tile(view, all[i].Name, side / 2, delegate { Pick(style); });
                    Wake(tile, view);
                    looks.Add(tile);
                    Colours.Children.Add(tile);
                }
            }
            Colouring chosen = Cast.LookOf(who);
            for (int i = 0; i < looks.Count; i++) looks[i].IsChosen = all[i] == chosen;
        }
    }
}
