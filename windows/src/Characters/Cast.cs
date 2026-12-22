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
            return character == null ? null : new CharacterStyle { Kind = character.Kind, Look = character.Look };
        }

        /// <summary>"cat", or "cat 2" for the second of its looks</summary>
        public static string Word(CharacterStyle character)
        {
            string name = character.Kind.ToString().ToLowerInvariant();
            return character.Look <= 0 ? name : name + " " + (character.Look + 1).ToString(CultureInfo.InvariantCulture);
        }

        const string CutOut = "cutout";

        /// <summary>As the settings keep a choice: its word, and "cutout" if it has no card. Empty: nobody.</summary>
        public static string Write(CharacterStyle character)
        {
            return character == null ? "" : character.HasCard ? Word(character) : Word(character) + " " + CutOut;
        }

        /// <summary>Null for nobody, and for one that this version does not know.</summary>
        public static CharacterStyle Read(string text)
        {
            string[] parts = (text ?? "").Trim().Split(' ');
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

        public static Figure Of(CharacterKind kind)
        {
            int i = (int)kind;
            return figures[i >= 0 && i < figures.Length ? i : 0].Value;
        }

        public static Colouring LookOf(CharacterStyle character)
        {
            Colouring[] all = Of(character.Kind).Looks;
            return all[(int)Maths.Clamp(character.Look, 0, all.Length - 1)];
        }
    }
}
