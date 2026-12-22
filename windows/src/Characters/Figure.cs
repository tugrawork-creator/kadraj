using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading.Tasks;
using Kadraj.App;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Characters
{
    enum Bone { Body, Head, LeftEar, RightEar, LeftArm, RightArm, Jaw }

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
        /// <summary>The names of its shaders in Characters.hlsl</summary>
        public string Shader, VertexShader = "FigureVertex";
        /// <summary>What the head, the ears and the arms turn around; the right ones are mirrored.</summary>
        public Vec3 Neck = new Vec3(0, -0.40, -0.05), EarRoot = new Vec3(0.33, 0.34, 0), Elbow = new Vec3(0.52, -1.36, 0.10), Hinge = new Vec3(0, -0.14, -0.06);
        /// <summary>How far a jaw of its own goes down when the mouth is wide open (radians)</summary>
        public double JawTurn;
        public float[] EyePlace, EyeShape = new float[4], MouthPlace, EarFrom = new float[4], EarTo = new float[4];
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

        public const string ShaderFile = "Characters.hlsl";

        /// <summary>All of it as triangles, once it is ready</summary>
        public float[] Points { get; private set; }
        public int[] Corners { get; private set; }
        /// <summary>So many of the corners belong to bodies. The hairs come after them.</summary>
        public int BodyCorners { get; private set; }

        /// <summary>For tests: called before one is made ready, and may take its time.</summary>
        internal static Action Delay;

        readonly object making = new object();
        volatile bool isReady;
        public bool IsReady { get { return isReady; } }

        /// <summary>
        /// Everything that takes a moment the first time and does not need a graphics card: its triangles and its shaders, side by
        /// side. Nobody should wait for that on the interface's thread, nor while others wait for the graphics card.
        /// </summary>
        public void GetReady()
        {
            if (isReady) return;
            lock (making)
            {
                if (isReady) return;
                Action delay = Delay;
                if (delay != null) delay();
                try
                {
                    // The last two: the card behind it, or what is around it without one
                    Quietly.Together(Build, () => Gpu.Translated(ShaderFile, Shader, "ps_4_0"), () => Gpu.Translated(ShaderFile, VertexShader, "vs_4_0"),
                        () => Gpu.Prepare("Backdrop"), () => Gpu.Prepare("Halo"));
                }
                catch (AggregateException e)
                {
                    // What went wrong, without saying that several things were going on
                    ExceptionDispatchInfo.Capture(e.Flatten().InnerException).Throw();
                }
                isReady = true;
            }
        }

        /// <summary>The same for whoever does not wait: IsReady tells when it is over.</summary>
        public void StartGettingReady()
        {
            if (isReady) return;
            Task.Run(delegate
            {
                try
                {
                    GetReady();
                }
                catch (Exception e)
                {
                    CrashLog.Write(e);
                }
            });
        }

        /// <summary>For Put</summary>
        protected virtual void Build()
        {
            SolidGrid[] grids = new SolidGrid[Parts.Count];
            Quietly.For(Parts.Count, 1, i => grids[i] = new SolidGrid(Parts[i].Body, Parts[i].From, Parts[i].To, Parts[i].Cell));
            Bone[] bones = Parts.Select(p => p.Bone).Distinct().ToArray();
            Dictionary<Bone, SolidGroup> groups = bones.ToDictionary(b => b, b => new SolidGroup(grids.Where((g, i) => Parts[i].Bone == b).ToArray()));
            SolidMesh[] meshes = new SolidMesh[Parts.Count + hairs.Count];
            hairs.CopyTo(meshes, Parts.Count);
            Quietly.For(Parts.Count, 1, i =>
            {
                Part p = Parts[i];
                meshes[i] = SolidMesh.Of(grids[i], groups[p.Bone], bones.Where(b => b != p.Bone).Select(b => groups[b]).ToArray(), (int)p.Bone + 8 * (int)p.Stuff);
            });
            float[] points = new float[meshes.Sum(m => m.Points.Length)];
            int[] corners = new int[meshes.Sum(m => m.Corners.Length)];
            int at = 0, corner = 0;
            foreach (SolidMesh m in meshes)
            {
                m.Points.CopyTo(points, at);
                for (int i = 0; i < m.Corners.Length; i++) corners[corner + i] = m.Corners[i] + at / SolidMesh.Stride;
                at += m.Points.Length;
                corner += m.Corners.Length;
            }
            Put(points, corners, corners.Length - hairs.Sum(m => m.Corners.Length));
        }

        protected void Put(float[] points, int[] corners, int bodyCorners)
        {
            Points = points;
            Corners = corners;
            BodyCorners = bodyCorners;
        }

        // ------------------------------------------------------------------ What all of them wear

        /// <summary>The right hand, without the arm: it lies on the edge of the card, its fingers hang down in front of it.</summary>
        protected static Solid Paw()
        {
            return Solids.Join(0.045, Solids.Egg(0.380, -1.200, 0.60, 0.138, 0.120, 0.15),
                Solids.Egg(0.298, -1.245, 0.705, 0.054, 0.066, 0.056), Solids.Egg(0.378, -1.255, 0.728, 0.057, 0.070, 0.058), Solids.Egg(0.458, -1.245, 0.708, 0.054, 0.066, 0.056));
        }

        /// <summary>A hooded sweater, headphones with a microphone, and arms that lie on the lower edge of the picture.</summary>
        /// <param name="bandHigh">How high the band of the headphones goes over the head</param>
        /// <param name="hasNeck">A head without a neck floats.</param>
        protected void Dress(double headWide, double bandHigh, Solid hand, bool hasNeck = true)
        {
            Solid torso = Solids.Egg(0, -1.42, -0.06, 0.60, 0.72, 0.42);
            Solid shoulders = Solids.Both(Solids.Stick(new Vec3(0.08, -0.80, -0.06), new Vec3(0.40, -1.00, -0.05), 0.22, 0.21));
            // The hood lies around the neck: high and thick behind it, and its two ends meet on the chest.
            Solid collar = p =>
            {
                double out_ = Math.Sqrt(Sq(p.X) + Sq(p.Z + 0.06)), front = out_ < 1e-9 ? 1 : 0.5 + 0.5 * (p.Z + 0.06) / out_;
                double high = -0.50 - 0.27 * Math.Pow(front, 2.2), wide = 0.345 + 0.045 * front, thick = 0.155 - 0.055 * front;
                return (Math.Sqrt(Sq(out_ - wide) + Sq((p.Y - high) * 0.86)) - thick) * 0.80;
            };
            Solid back = Solids.Egg(0, -0.60, -0.34, 0.40, 0.30, 0.20);
            Solid opening = Solids.Egg(0, -0.50, 0.10, 0.27, 0.36, 0.33);
            Solid cloth = Solids.Join(0.12, Solids.Cut(0.06, Solids.Join(0.22, torso, shoulders), opening), Solids.Join(0.16, collar, back));
            Add(Stuff.Cloth, Bone.Body, 0.021, cloth, -0.80, -1.75, -0.66, 0.80, -0.24, 0.56);
            Add(Stuff.Cord, Bone.Body, 0.014, Solids.Both(Solids.Join(0.02, Solids.Stick(new Vec3(0.090, -0.80, 0.415), new Vec3(0.150, -1.03, 0.385), 0.015, 0.015),
                Solids.Stick(new Vec3(0.150, -1.03, 0.385), new Vec3(0.157, -1.10, 0.380), 0.023, 0.023))), -0.21, -1.14, 0.32, 0.21, -0.76, 0.46);

            if (hasNeck) Add(Stuff.Paw, Bone.Body, 0.030, Solids.Stick(new Vec3(0, -0.36, -0.06), new Vec3(0, -0.98, -0.04), 0.235, 0.275), -0.32, -0.92, -0.38, 0.32, -0.14, 0.28);

            // Arms
            Solid sleeve = Solids.Join(0.08, Solids.Stick(new Vec3(0.50, -1.10, -0.02), new Vec3(0.57, -1.34, 0.18), 0.19, 0.165),
                Solids.Stick(new Vec3(0.57, -1.34, 0.18), new Vec3(0.41, -1.215, 0.50), 0.160, 0.130));
            AddBoth(Stuff.Cloth, Bone.LeftArm, Bone.RightArm, 0.030, sleeve, 0.22, -1.60, -0.28, 0.80, -0.86, 0.70);
            AddBoth(Stuff.Paw, Bone.LeftArm, Bone.RightArm, 0.020, hand, 0.20, -1.38, 0.42, 0.56, -1.04, 0.84);

            // Headphones: the band, the cups turned a little to the front, their light, the cushions
            double w = headWide;
            Solid band = Solids.Common(0.02, Solids.Ring(0, 0.0, -0.05, w + 0.035, bandHigh, 0.034, 1.9), p => -(p.Y - 0.02));
            Add(Stuff.Shell, Bone.Head, 0.022, band, -w - 0.12, -0.03, -0.18, w + 0.12, bandHigh + 0.085, 0.08);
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
}
