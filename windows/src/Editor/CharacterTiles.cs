using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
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
        /// <summary>
        /// The colours of the chosen one, as round as it is in a new video. One of the user's own has the ones that it was drawn with:
        /// then these are the grounds that can be behind it, and before them that there is none.
        /// </summary>
        public readonly Stack Colours = Ui.Row(Gap);
        /// <summary>
        /// Whether one of Kadraj looks out of a card in its colours, or stands in front of the recording itself. Users read of a
        /// ground: "card" is what they call the thing that draws their games.
        /// </summary>
        public readonly ToggleButton Card;
        /// <summary>Those of the user, and the pictures of the chosen one</summary>
        public readonly OwnCharacterPicker Own;

        readonly double side, wide;
        readonly Dictionary<CharacterKind, CharacterView> views = new Dictionary<CharacterKind, CharacterView>();
        readonly Dictionary<CharacterKind, Tile> tiles = new Dictionary<CharacterKind, Tile>();
        readonly List<Tile> looks = new List<Tile>();
        readonly List<CharacterView> faces = new List<CharacterView>();
        Tile without;
        /// <summary>The chosen one, and the one whose colours are there.</summary>
        CharacterStyle now, shown;
        /// <summary>Whoever comes next stands there as the last one did. The user's own say for themselves how they want to stand.</summary>
        bool hasCard = true;

        /// <summary>The user wants this one, or the same one in another way. Then also: what that has changed in their own list, or null.</summary>
        public event Action<CharacterStyle, OwnCharacters.Turn> Picked;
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
            All = Tile.Table(columns, true);
            Ui.OneStop(Colours);
            Colours.Margin = new Thickness(-Tile.Rim, 0, 0, 0);
            Card = Ui.Switch(Text.Get("Renkli zemin"), true, on => Pick(now, now.Look, on));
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
            Own.Picked += delegate(CharacterStyle who, OwnCharacters.Turn turn) { if (Picked != null) Picked(who, turn); };
            Own.Known += delegate
            {
                ShowChosen();
                if (Known != null) Known();
            };
        }

        /// <summary>Whether there is something to choose. Behind a photo nobody would see the ground, and it cannot do without.</summary>
        public bool HasColours { get { return now != null && !Own.IsPhoto && looks.Count > 1; } }
        /// <summary>Among the grounds for one of the user's own there is none at all: then nobody needs the switch.</summary>
        public bool HasSwitch { get { return now != null && now.Own == null; } }

        static bool Is(CharacterStyle who, CharacterKind kind)
        {
            return who != null && who.Own == null && who.Kind == kind;
        }

        void Pick(CharacterStyle who, int look, bool hasCard)
        {
            CharacterStyle next = Json.Copy(who);
            next.Look = look;
            next.HasCard = hasCard;
            OwnCharacters.Turn turn;
            // One of the user's own is like this everywhere from now on. If that does not work, everything stays as it was.
            if (!Own.Remember(who, next, out turn)) ShowChosen();
            else if (Picked != null) Picked(next, turn);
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
            bool isOwn = now.Own != null;
            Card.IsChecked = now.HasCard;
            Colouring[] all = Cast.LooksOf(now);
            if (shown == null || shown.Kind != now.Kind || (shown.Own != null) != isOwn) Fill(all, isOwn);
            shown = now;
            Colouring chosen = Cast.LookOf(now);
            if (isOwn) without.IsChosen = !now.HasCard;
            for (int i = 0; i < looks.Count; i++)
            {
                if (!isOwn) faces[i].Character = new CharacterStyle { Kind = now.Kind, Look = i };
                looks[i].IsChosen = all[i] == chosen && (now.HasCard || !isOwn);
            }
        }

        void Fill(Colouring[] all, bool isOwn)
        {
            Colours.Children.Clear();
            looks.Clear();
            faces.Clear();
            int count = all.Length + (isOwn ? 1 : 0);
            double size = Math.Min(side, Math.Floor((wide + Tile.Rim + Gap) / count - Gap - 2 * Tile.Rim));
            if (isOwn) Colours.Children.Add(without = new Tile(new Sample(null, size), Text.Get("Zeminsiz"), size / 2, () => Pick(now, now.Look, false)));
            for (int i = 0; i < all.Length; i++)
            {
                int look = i;
                CharacterView view = isOwn ? null : new CharacterView { Width = size, Height = size, IsStill = true };
                Tile tile = new Tile(view ?? (UIElement)new Sample(all[i], size), all[i].Name, size / 2, () => Pick(now, look, isOwn || now.HasCard));
                if (view != null)
                {
                    Wake(tile, view);
                    faces.Add(view);
                }
                looks.Add(tile);
                Colours.Children.Add(tile);
            }
        }

        /// <summary>A ground that can be behind somebody, small and round. One that is crossed out: none.</summary>
        sealed class Sample : FrameworkElement
        {
            static readonly DependencyProperty LineProperty = DependencyProperty.Register("Line", typeof(Brush), typeof(Sample), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
            readonly Brush fill;

            public Sample(Colouring colour, double size)
            {
                Width = Height = size;
                fill = colour == null ? null : CharacterView.GroundOf(colour);
                Theme.Paint(this, LineProperty, colour == null ? Theme.Text2 : Theme.Line);
            }

            protected override void OnRender(DrawingContext d)
            {
                double thick = fill == null ? 1.5 : 1, middle = ActualWidth / 2, reach = middle - thick / 2, slant = reach * Math.Sqrt(0.5);
                Pen pen = new Pen((Brush)GetValue(LineProperty), thick);
                d.DrawEllipse(fill ?? Brushes.Transparent, pen, new Point(middle, middle), reach, reach);
                if (fill == null) d.DrawLine(pen, new Point(middle - slant, middle + slant), new Point(middle + slant, middle - slant));
            }
        }
    }
}
