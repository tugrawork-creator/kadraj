using System;

namespace Kadraj.Characters
{
    /// <summary>What a character does at one moment. Everything is 0 when it rests.</summary>
    struct CharacterPose
    {
        /// <summary>The mouth: how far open (0 ... 1), round or wide (-1 ... 1), teeth as with s and f (0 ... 1), corners (-1 ... 1)</summary>
        public double Open, Wide, Teeth, Smile;
        /// <summary>For a mouth that can only be open (1) or closed: it follows the syllables, but never faster than one can see.</summary>
        public double Speaks;
        /// <summary>The eyes: closed (0 ... 1) left and right, laughing (0 ... 1), torn open (0 ... 1)</summary>
        public double LeftLid, RightLid, Laugh, Wonder;
        /// <summary>Where it looks: right and up (-1 ... 1)</summary>
        public double GazeX, GazeY;
        /// <summary>The head (radians): to the right, up, tilted to its right</summary>
        public double Turn, Nod, Tilt;
        /// <summary>The ears twitch (0 ... 1).</summary>
        public double LeftEar, RightEar;
        /// <summary>How far the paws are up (0 ... 1).</summary>
        public double LeftPaw, RightPaw;
        /// <summary>The whole body: up, breath (0 ... 1), leaning to the side (radians)</summary>
        public double Rise, Breath, Lean;
        /// <summary>How much brighter its light is than usual (0 ... 1).</summary>
        public double Glow;
    }

    /// <summary>A turn and a move: three rows of four numbers.</summary>
    struct Placement
    {
        public Vec3 X, Y, Z;
        public Vec3 Move;

        public static readonly Placement None = new Placement { X = new Vec3(1, 0, 0), Y = new Vec3(0, 1, 0), Z = new Vec3(0, 0, 1) };

        public Vec3 Of(Vec3 p)
        {
            return new Vec3(Vec3.Dot(X, p) + Move.X, Vec3.Dot(Y, p) + Move.Y, Vec3.Dot(Z, p) + Move.Z);
        }

        Vec3 Direction(Vec3 p)
        {
            return new Vec3(Vec3.Dot(X, p), Vec3.Dot(Y, p), Vec3.Dot(Z, p));
        }

        /// <summary>First the other one, then this one.</summary>
        public Placement After(Placement other)
        {
            // Rows of the product: columns of the other one, turned.
            Vec3 a = Direction(new Vec3(other.X.X, other.Y.X, other.Z.X)), b = Direction(new Vec3(other.X.Y, other.Y.Y, other.Z.Y)),
                c = Direction(new Vec3(other.X.Z, other.Y.Z, other.Z.Z));
            return new Placement { X = new Vec3(a.X, b.X, c.X), Y = new Vec3(a.Y, b.Y, c.Y), Z = new Vec3(a.Z, b.Z, c.Z), Move = Of(other.Move) };
        }

        /// <summary>Turned around a point (radians): to its side, then up or down, then left or right; then moved.</summary>
        public static Placement Around(Vec3 pivot, double turn, double nod, double tilt, Vec3 move = default(Vec3), double wide = 1, double high = 1)
        {
            double cy = Math.Cos(turn), sy = Math.Sin(turn), cx = Math.Cos(nod), sx = Math.Sin(nod), cz = Math.Cos(tilt), sz = Math.Sin(tilt);
            Placement z = new Placement { X = new Vec3(cz * wide, sz * high, 0), Y = new Vec3(-sz * wide, cz * high, 0), Z = new Vec3(0, 0, wide) };
            Placement x = new Placement { X = new Vec3(1, 0, 0), Y = new Vec3(0, cx, -sx), Z = new Vec3(0, sx, cx) };
            Placement y = new Placement { X = new Vec3(cy, 0, sy), Y = new Vec3(0, 1, 0), Z = new Vec3(-sy, 0, cy) };
            Placement all = y.After(x.After(z));
            Vec3 at = all.Of(pivot);
            all.Move = pivot + move - at;
            return all;
        }
    }
}
