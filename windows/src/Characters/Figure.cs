using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Kadraj.App;
using Kadraj.Models;

namespace Kadraj.Characters
{
    enum Bone { Body, Head, LeftEar, RightEar, LeftArm, RightArm }

    /// <summary>What something is made of; the numbers are those of Characters.hlsl.</summary>
    enum Stuff { Skin, Ear, Nose, Cloth, Cord, Shell, Cushion, Light, Paw, Teeth, Iris, Inside, Tongue, Pale, Dark, Print }

    /// <summary>One colour set of a figure.</summary>
    sealed class Colouring
    {
        /// <summary>What it is called, for those who cannot see it; and for Claude, always in English</summary>
        public string Name, Word;
        public Rgba Skin, Pale, Dark, Nose, Iris, Cloth, Cord, Shell, Lamp, Edge;
        /// <summary>The card behind it, from top to bottom</summary>
        public Rgba Top, Bottom;
    }

    /// <summary>A character: its bodies, where its face is, and its colours.</summary>
    abstract class Figure
    {
        public sealed class Part
        {
            public Solid Body;
            public Bone Bone;
            public Stuff Stuff;
            public Vec3 From, To;
            public double Cell;
        }

        public readonly List<Part> Parts = new List<Part>();
        /// <summary>The name of its shader in Characters.hlsl</summary>
        public string Shader;
        /// <summary>What the head, the ears and the arms turn around; the right ones are mirrored.</summary>
        public Vec3 Neck = new Vec3(0, -0.40, -0.05), EarRoot = new Vec3(0.33, 0.34, 0), Elbow = new Vec3(0.52, -1.36, 0.10);
        public float[] EyePlace, EyeShape, MouthPlace, EarFrom, EarTo;
        public Colouring[] Looks;
        /// <summary>How high the head is, with everything on it</summary>
        public double Height = 0.70;

        protected void Add(Stuff stuff, Bone bone, double cell, Solid body, double x0, double y0, double z0, double x1, double y1, double z1)
        {
            Parts.Add(new Part { Stuff = stuff, Bone = bone, Cell = cell, Body = body, From = new Vec3(x0, y0, z0), To = new Vec3(x1, y1, z1) });
        }

        readonly List<SolidMesh> hairs = new List<SolidMesh>();

        /// <summary>A long hair on both sides of the head: from its root over a point that it bends to, up to its end.</summary>
        protected void AddHair(Stuff stuff, double thick, Vec3 from, Vec3 over, Vec3 to)
        {
            foreach (double side in new[] { 1.0, -1.0 })
                hairs.Add(SolidMesh.Hair(new Vec3(from.X * side, from.Y, from.Z), new Vec3(over.X * side, over.Y, over.Z), new Vec3(to.X * side, to.Y, to.Z), thick, (int)Bone.Head + 8 * (int)stuff));
        }

        /// <summary>The same for the other side.</summary>
        protected static Solid Mirrored(Solid body)
        {
            return p => body(new Vec3(-p.X, p.Y, p.Z));
        }

        protected void AddBoth(Stuff stuff, Bone left, Bone right, double cell, Solid body, double x0, double y0, double z0, double x1, double y1, double z1)
        {
            Add(stuff, right, cell, body, x0, y0, z0, x1, y1, z1);
            Add(stuff, left, cell, Mirrored(body), -x1, y0, z0, -x0, y1, z1);
        }

        readonly object building = new object();
        float[] points;
        int[] corners;

        /// <summary>All of it as triangles. The first time it takes a moment, so nobody should wait for it on the interface's thread.</summary>
        public void Triangles(out float[] points, out int[] corners)
        {
            lock (building)
            {
                if (this.points == null) Build(out this.points, out this.corners);
                points = this.points;
                corners = this.corners;
            }
        }

        void Build(out float[] points, out int[] corners)
        {
            SolidMesh[] meshes = new SolidMesh[Parts.Count + hairs.Count];
            hairs.CopyTo(meshes, Parts.Count);
            Parallel.For(0, Parts.Count, i =>
            {
                Part p = Parts[i];
                // Far away parts keep no light away from this one.
                const double reach = 0.6;
                List<Part> around = new List<Part>(), beside = new List<Part>();
                foreach (Part o in Parts)
                    if (o.From.X < p.To.X + reach && o.To.X > p.From.X - reach && o.From.Y < p.To.Y + reach && o.To.Y > p.From.Y - reach
                        && o.From.Z < p.To.Z + reach && o.To.Z > p.From.Z - reach) (o.Bone == p.Bone ? around : beside).Add(o);
                meshes[i] = SolidMesh.Of(p.Body, Nearest(around), beside.Count == 0 ? null : Nearest(beside), p.From, p.To, p.Cell, (int)p.Bone + 8 * (int)p.Stuff);
            });
            points = new float[meshes.Sum(m => m.Points.Length)];
            corners = new int[meshes.Sum(m => m.Corners.Length)];
            int at = 0, corner = 0;
            foreach (SolidMesh m in meshes)
            {
                m.Points.CopyTo(points, at);
                for (int i = 0; i < m.Corners.Length; i++) corners[corner + i] = m.Corners[i] + at / SolidMesh.Stride;
                at += m.Points.Length;
                corner += m.Corners.Length;
            }
        }

        static Solid Nearest(List<Part> several)
        {
            Part[] all = several.ToArray();
            return p =>
            {
                double d = double.MaxValue;
                foreach (Part o in all)
                {
                    // No nearer than the box that it is in
                    double x = Math.Max(Math.Max(o.From.X - p.X, p.X - o.To.X), 0), y = Math.Max(Math.Max(o.From.Y - p.Y, p.Y - o.To.Y), 0), z = Math.Max(Math.Max(o.From.Z - p.Z, p.Z - o.To.Z), 0);
                    if (d <= 0 ? x + y + z > 0 : x * x + y * y + z * z >= d * d) continue;
                    d = Math.Min(d, o.Body(p));
                }
                return d;
            };
        }

        // ------------------------------------------------------------------ What all of them wear

        /// <summary>A hooded sweater, headphones with a microphone, and arms that lie on the lower edge of the picture.</summary>
        protected void Dress(double headWide)
        {
            Solid torso = Solids.Egg(0, -1.42, -0.06, 0.60, 0.72, 0.42);
            Solid shoulders = Solids.Both(Solids.Stick(new Vec3(0.08, -0.80, -0.06), new Vec3(0.40, -1.00, -0.05), 0.22, 0.21));
            // The hood lies around the neck: high and thick behind it, and its two ends meet on the chest.
            Solid collar = p =>
            {
                double angle = Math.Atan2(p.X, p.Z + 0.06), front = 0.5 + 0.5 * Math.Cos(angle), out_ = Math.Sqrt(Sq(p.X) + Sq(p.Z + 0.06));
                double high = -0.50 - 0.27 * Math.Pow(front, 2.2), wide = 0.345 + 0.045 * front, thick = 0.155 - 0.055 * front;
                return (Math.Sqrt(Sq(out_ - wide) + Sq((p.Y - high) * 0.86)) - thick) * 0.80;
            };
            Solid back = Solids.Egg(0, -0.60, -0.34, 0.40, 0.30, 0.20);
            Solid opening = Solids.Egg(0, -0.50, 0.10, 0.27, 0.36, 0.33);
            Solid cloth = Solids.Join(0.12, Solids.Cut(0.06, Solids.Join(0.22, torso, shoulders), opening), Solids.Join(0.16, collar, back));
            Add(Stuff.Cloth, Bone.Body, 0.021, cloth, -0.80, -1.75, -0.66, 0.80, -0.24, 0.56);
            Add(Stuff.Cord, Bone.Body, 0.014, Solids.Both(Solids.Join(0.02, Solids.Stick(new Vec3(0.090, -0.80, 0.415), new Vec3(0.150, -1.03, 0.385), 0.015, 0.015),
                Solids.Stick(new Vec3(0.150, -1.03, 0.385), new Vec3(0.157, -1.10, 0.380), 0.023, 0.023))), -0.21, -1.14, 0.32, 0.21, -0.76, 0.46);

            Add(Stuff.Paw, Bone.Body, 0.030, Solids.Stick(new Vec3(0, -0.36, -0.06), new Vec3(0, -0.98, -0.04), 0.235, 0.275), -0.32, -0.92, -0.38, 0.32, -0.14, 0.28);

            // Arms
            Solid sleeve = Solids.Join(0.08, Solids.Stick(new Vec3(0.50, -1.10, -0.02), new Vec3(0.57, -1.34, 0.18), 0.19, 0.165),
                Solids.Stick(new Vec3(0.57, -1.34, 0.18), new Vec3(0.41, -1.215, 0.50), 0.160, 0.130));
            AddBoth(Stuff.Cloth, Bone.LeftArm, Bone.RightArm, 0.030, sleeve, 0.22, -1.60, -0.28, 0.80, -0.86, 0.70);
            Solid paw = Solids.Join(0.045, Solids.Egg(0.380, -1.200, 0.60, 0.138, 0.120, 0.15),
                Solids.Egg(0.298, -1.245, 0.705, 0.054, 0.066, 0.056), Solids.Egg(0.378, -1.255, 0.728, 0.057, 0.070, 0.058), Solids.Egg(0.458, -1.245, 0.708, 0.054, 0.066, 0.056));
            AddBoth(Stuff.Paw, Bone.LeftArm, Bone.RightArm, 0.020, paw, 0.20, -1.38, 0.42, 0.56, -1.04, 0.84);

            // Headphones: the band, the cups turned a little to the front, their light, the cushions
            double w = headWide;
            Solid band = Solids.Common(0.02, Solids.Ring(0, 0.0, -0.05, w + 0.035, 0.575, 0.034, 1.9), p => -(p.Y - 0.02));
            Add(Stuff.Shell, Bone.Head, 0.022, band, -w - 0.12, -0.03, -0.18, w + 0.12, 0.66, 0.08);
            Vec3 ear = new Vec3(w + 0.03, -0.02, -0.03);
            Solid cup = Solids.Turn(Solids.Disc(ear.X + 0.055, ear.Y, ear.Z, 0.185, 0.060, 0.045), ear, 0, -0.42, 0.05);
            Solid lamp = Solids.Turn(p => Math.Sqrt(Sq(Math.Sqrt(Sq(p.Y - ear.Y) + Sq(p.Z - ear.Z)) - 0.128) + Sq(p.X - ear.X - 0.116)) - 0.015, ear, 0, -0.42, 0.05);
            Solid cushion = Solids.Turn(Solids.Disc(ear.X - 0.035, ear.Y, ear.Z, 0.165, 0.052, 0.045), ear, 0, -0.42, 0.05);
            foreach (bool isLeft in new[] { false, true })
            {
                double a = isLeft ? -w - 0.34 : w - 0.18, b = isLeft ? -w + 0.18 : w + 0.34;
                Add(Stuff.Shell, Bone.Head, 0.022, isLeft ? Mirrored(cup) : cup, a, -0.26, -0.28, b, 0.24, 0.24);
                Add(Stuff.Light, Bone.Head, 0.013, isLeft ? Mirrored(lamp) : lamp, a, -0.20, -0.22, b, 0.18, 0.22);
                Add(Stuff.Cushion, Bone.Head, 0.022, isLeft ? Mirrored(cushion) : cushion, a, -0.26, -0.28, b, 0.24, 0.24);
            }
            // The microphone, on the left of the picture
            Vec3 m0 = new Vec3(-w - 0.09, -0.10, 0.07), m1 = new Vec3(-w + 0.02, -0.36, 0.33), m2 = new Vec3(-0.27, -0.40, 0.50);
            Add(Stuff.Shell, Bone.Head, 0.014, Solids.Join(0.05, Solids.Stick(m0, m1, 0.020, 0.017), Solids.Stick(m1, m2, 0.017, 0.015)), -w - 0.14, -0.46, 0.0, -0.22, -0.04, 0.56);
            Add(Stuff.Cushion, Bone.Head, 0.018, Solids.Egg(-0.245, -0.40, 0.515, 0.062, 0.048, 0.048), -0.33, -0.47, 0.44, -0.16, -0.33, 0.59);
        }

        protected static double Sq(double x)
        {
            return x * x;
        }
    }

    sealed class CatFigure : Figure
    {
        public CatFigure()
        {
            Shader = "Cat";
            Solid skull = Solids.Egg(0, 0.03, 0, 0.555, 0.455, 0.46), cheeks = Solids.Both(Solids.Ball(0.265, -0.150, 0.095, 0.285));
            Solid muzzle = Solids.Both(Solids.Egg(0.072, -0.195, 0.405, 0.105, 0.085, 0.085));
            Solid head = Solids.Join(0.10, Solids.Join(0.30, skull, cheeks), muzzle);
            Add(Stuff.Skin, Bone.Head, 0.026, head, -0.66, -0.52, -0.56, 0.66, 0.56, 0.60);
            Add(Stuff.Nose, Bone.Head, 0.012, Solids.Join(0.03, Solids.Both(Solids.Ball(0.020, -0.108, 0.492, 0.019)), Solids.Ball(0, -0.128, 0.490, 0.017)),
                -0.07, -0.18, 0.44, 0.07, -0.06, 0.55);
            Vec3 root = new Vec3(0.330, 0.300, -0.02), tip = new Vec3(0.440, 0.655, -0.05);
            Vec3 hollowRoot = new Vec3(0.320, 0.265, 0.110), hollowTip = new Vec3(0.428, 0.590, 0.050);
            EarFrom = new[] { (float)hollowRoot.X, (float)hollowRoot.Y, (float)hollowRoot.Z, 0.115f };
            EarTo = new[] { (float)hollowTip.X, (float)hollowTip.Y, (float)hollowTip.Z, 0.020f };
            Solid ear = Solids.Deep(Solids.Stick(new Vec3(root.X, root.Y, 0), new Vec3(tip.X, tip.Y, 0), 0.185, 0.030), 0, 0.62);
            Solid placed = p => ear(new Vec3(p.X, p.Y, p.Z + 0.03));
            AddBoth(Stuff.Ear, Bone.LeftEar, Bone.RightEar, 0.015, Solids.Cut(0.035, placed, Solids.Stick(hollowRoot, hollowTip, 0.115, 0.020)), 0.10, 0.10, -0.20, 0.62, 0.72, 0.20);
            AddHair(Stuff.Pale, 0.0062, new Vec3(0.125, -0.165, 0.470), new Vec3(0.330, -0.125, 0.500), new Vec3(0.560, -0.150, 0.370));
            AddHair(Stuff.Pale, 0.0062, new Vec3(0.140, -0.195, 0.465), new Vec3(0.345, -0.200, 0.495), new Vec3(0.570, -0.265, 0.360));
            AddHair(Stuff.Pale, 0.0058, new Vec3(0.130, -0.225, 0.455), new Vec3(0.310, -0.270, 0.480), new Vec3(0.510, -0.375, 0.350));
            EyePlace = new[] { 0.222f, 0.055f, 0.098f, 0.122f };
            EyeShape = new[] { 0.10f, 0.50f, 0.62f, 0f };
            MouthPlace = new[] { -0.222f, 0.105f, 0.030f, 0.150f };
            Dress(0.575);
            Looks = new[]
            {
                new Colouring
                {
                    Name = Text.Get("Gri"), Word = "grey", Skin = Rgba.Hex(0x8A93A6), Pale = Rgba.Hex(0xF4EFE8), Dark = Rgba.Hex(0x4B5263), Nose = Rgba.Hex(0xF08C93), Iris = Rgba.Hex(0x6CCB84), Cloth = Rgba.Hex(0x4A3CCB), Cord = Rgba.Hex(0xF2F0FF),
                    Shell = Rgba.Hex(0x1C1E2A), Lamp = Rgba.Hex(0x6FE3FF), Edge = Rgba.Hex(0xFFC2A0), Top = Rgba.Hex(0xFFC09A), Bottom = Rgba.Hex(0xF2607D),
                },
                new Colouring
                {
                    Name = Text.Get("Sarman"), Word = "ginger", Skin = Rgba.Hex(0xF2A65A), Pale = Rgba.Hex(0xFFF3E2), Dark = Rgba.Hex(0xC9702B), Nose = Rgba.Hex(0xF0787E), Iris = Rgba.Hex(0x5FC9C2), Cloth = Rgba.Hex(0x23303F), Cord = Rgba.Hex(0xFFF3E2),
                    Shell = Rgba.Hex(0xF5F1EA), Lamp = Rgba.Hex(0xFFB24D), Edge = Rgba.Hex(0xFFC98A), Top = Rgba.Hex(0x3FC7B8), Bottom = Rgba.Hex(0x0F6E78),
                },
                new Colouring
                {
                    Name = Text.Get("Siyah"), Word = "black", Skin = Rgba.Hex(0x33353F), Pale = Rgba.Hex(0x4A4D5A), Dark = Rgba.Hex(0x1B1C22), Nose = Rgba.Hex(0xD9808C), Iris = Rgba.Hex(0xFFC83D), Cloth = Rgba.Hex(0xE8464E), Cord = Rgba.Hex(0xFFE9E9),
                    Shell = Rgba.Hex(0xF1F2F6), Lamp = Rgba.Hex(0xFF5A63), Edge = Rgba.Hex(0xA9C4FF), Top = Rgba.Hex(0x7FA6FF), Bottom = Rgba.Hex(0x2B3FA8),
                },
            };
        }
    }
}
