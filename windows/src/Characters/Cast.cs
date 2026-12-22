using System;
using System.Globalization;
using Kadraj.App;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Characters
{
    /// <summary>All the characters. Each one is made when somebody wants to see it, and only once.</summary>
    static class Cast
    {
        /// <summary>In the order of CharacterKind</summary>
        static readonly Lazy<Figure>[] figures =
        {
            new Lazy<Figure>(() => new CatFigure()), new Lazy<Figure>(() => new FoxFigure()), new Lazy<Figure>(() => new RobotFigure()),
            new Lazy<Figure>(() => new FrogFigure()), new Lazy<Figure>(() => new GhostFigure()), new Lazy<Figure>(() => new SkullFigure())
        };

        /// <summary>For lists: what can be chosen, in this order.</summary>
        public static readonly CharacterKind[] All = (CharacterKind[])Enum.GetValues(typeof(CharacterKind));

        /// <summary>In the language of the interface</summary>
        public static string NameOf(CharacterStyle character)
        {
            return character.Own == null ? NameOf(character.Kind) : character.Own.Name.Length > 0 ? character.Own.Name : Text.Get("Karakterim");
        }

        public static string NameOf(CharacterKind kind)
        {
            switch (kind)
            {
                case CharacterKind.Fox: return Text.Get("Tilki");
                case CharacterKind.Robot: return Text.Get("Robot");
                case CharacterKind.Frog: return Text.Get("Kurbağa");
                case CharacterKind.Ghost: return Text.Get("Hayalet");
                case CharacterKind.Skull: return Text.Get("Kuru Kafa");
                default: return Text.Get("Kedi");
            }
        }

        /// <summary>Puts somebody in place of the camera, or gives the place back (null).</summary>
        public static void Put(Project p, CharacterStyle who)
        {
            bool wasThere = p.Character != null;
            p.Character = who;
            if (!p.HasCameraVideo) p.CameraStyle.Visible = false;
            if (who == null || wasThere) return;
            // Whoever chooses one wants to see it, and what it is about as well.
            p.CameraStyle.Visible = true;
            if (((IPlacement)p.CameraStyle).Kind == LayoutKind.Camera) p.CameraStyle.Layout = LayoutKind.Bubble;
        }

        /// <summary>The same one with its card, for small pictures of it. Null: nobody.</summary>
        public static CharacterStyle OnCard(CharacterStyle character)
        {
            return character == null ? null : new CharacterStyle { Kind = character.Kind, Own = character.Own, Look = character.Look };
        }

        /// <summary>
        /// Whoever is chosen next stands there as the one before, with a card or without. The user's own say for themselves how they
        /// want to stand, so that tells nothing about the others.
        /// </summary>
        public static bool HasCardAfter(CharacterStyle before)
        {
            return before == null || before.Own != null || before.HasCard;
        }

        /// <summary>"cat", or "cat 2" for the second of its looks; "own" for one of the user's own</summary>
        public static string Word(CharacterStyle character)
        {
            string name = character.Own != null ? Own : character.Kind.ToString().ToLowerInvariant();
            return character.Look <= 0 ? name : name + " " + (character.Look + 1).ToString(CultureInfo.InvariantCulture);
        }

        const string CutOut = "cutout", Own = "own";

        /// <summary>
        /// As the settings keep a choice: its word, and "cutout" if it has no card. One of the user's own: "own" and its number, the
        /// rest is in their list. Empty: nobody.
        /// </summary>
        public static string Write(CharacterStyle character)
        {
            if (character == null) return "";
            if (character.Own != null) return Own + " " + character.Own.Id.ToString("N");
            return character.HasCard ? Word(character) : Word(character) + " " + CutOut;
        }

        /// <summary>Null for nobody, and for one that this version does not know or that the user has removed.</summary>
        public static CharacterStyle Read(string text)
        {
            string[] parts = (text ?? "").Trim().Split(' ');
            Guid id;
            if (string.Equals(parts[0], Own, StringComparison.OrdinalIgnoreCase)) return parts.Length > 1 && Guid.TryParse(parts[1], out id) ? OwnCharacters.Find(id) : null;
            foreach (CharacterKind kind in All)
            {
                if (!string.Equals(parts[0], kind.ToString(), StringComparison.OrdinalIgnoreCase)) continue;
                int look;
                if (parts.Length < 2 || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out look)) look = 1;
                bool hasCard = !string.Equals(parts[parts.Length - 1], CutOut, StringComparison.OrdinalIgnoreCase);
                return new CharacterStyle { Kind = kind, Look = (int)Maths.Clamp(look - 1, 0, Of(kind).Looks.Length - 1), HasCard = hasCard };
            }
            return null;
        }

        /// <param name="folder">That of the recording, where the pictures of one of the user's own may lie; null: there is none yet.</param>
        public static Figure Of(CharacterStyle character, string folder)
        {
            return character.Own != null ? OwnFigure.Of(character.Own, folder) : Of(character.Kind);
        }

        public static Figure Of(CharacterKind kind)
        {
            int i = (int)kind;
            return figures[i >= 0 && i < figures.Length ? i : 0].Value;
        }

        public static Colouring[] LooksOf(CharacterStyle character)
        {
            return character.Own != null ? OwnFigure.Cards : Of(character.Kind).Looks;
        }

        public static Colouring LookOf(CharacterStyle character)
        {
            Colouring[] all = LooksOf(character);
            return all[(int)Maths.Clamp(character.Look, 0, all.Length - 1)];
        }
    }
}
