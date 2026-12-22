using System;
using System.Collections.Generic;
using Kadraj.App;

namespace Kadraj.Characters
{
    /// <summary>
    /// How far the points of a grid are from the surface of a body. Measured once, it is much quicker to ask than the formula,
    /// and between the points almost as true.
    /// </summary>
    sealed class SolidGrid
    {
        public readonly Solid Body;
        public readonly Vec3 From, To;
        public readonly double Cell;
        public readonly int Wide, High, Deep;
        public readonly float[] Values;
        readonly double lastX, lastY, lastZ, per;

        /// <param name="cell">Size of the grid's cells: twice the smallest radius at most</param>
        public SolidGrid(Solid body, Vec3 from, Vec3 to, double cell)
        {
            Body = body;
            From = from;
            Cell = cell;
            Wide = Count(to.X - from.X, cell);
            High = Count(to.Y - from.Y, cell);
            Deep = Count(to.Z - from.Z, cell);
            To = from + new Vec3(Wide - 1, High - 1, Deep - 1) * cell;
            per = 1 / cell;
            lastX = Wide - 1.001;
            lastY = High - 1.001;
            lastZ = Deep - 1.001;
            Values = new float[Wide * High * Deep];
            Quietly.For(Deep, 1, k =>
            {
                int at = k * Wide * High;
                for (int j = 0; j < High; j++)
                    for (int i = 0; i < Wide; i++) Values[at++] = (float)body(new Vec3(from.X + i * cell, from.Y + j * cell, from.Z + k * cell));
            });
        }

        static int Count(double length, double cell)
        {
            return Math.Max(3, (int)Math.Ceiling(length / cell) + 1);
        }

        /// <summary>
        /// The distance of a point, or the given one if that is less. It is asked millions of times, so everything is in here
        /// and without Math.Min and Math.Max, which are slow.
        /// </summary>
        public double Nearer(Vec3 p, double d)
        {
            double x = (p.X - From.X) * per, y = (p.Y - From.Y) * per, z = (p.Z - From.Z) * per, beside = 0;
            if (x < 0) { beside += x * x; x = 0; }
            else if (x > lastX) { beside += (x - lastX) * (x - lastX); x = lastX; }
            if (y < 0) { beside += y * y; y = 0; }
            else if (y > lastY) { beside += (y - lastY) * (y - lastY); y = lastY; }
            if (z < 0) { beside += z * z; z = 0; }
            else if (z > lastZ) { beside += (z - lastZ) * (z - lastZ); z = lastZ; }
            // It is no nearer than the box of its grid. Out there that is added to the distance of the nearest point in it.
            if (beside > 0)
            {
                beside *= Cell * Cell;
                if (d <= 0 || beside >= d * d) return d;
                beside = Math.Sqrt(beside);
            }
            float[] v = Values;
            int i = (int)x, j = (int)y, k = (int)z, at = i + Wide * (j + High * k), next = at + Wide;
            x -= i;
            y -= j;
            double a = v[at] + (v[at + 1] - v[at]) * x, b = v[next] + (v[next + 1] - v[next]) * x;
            a += (b - a) * y;
            at += Wide * High;
            next += Wide * High;
            double c = v[at] + (v[at + 1] - v[at]) * x, e = v[next] + (v[next + 1] - v[next]) * x;
            c += (e - c) * y;
            a += (c - a) * (z - k) + beside;
            return a < d ? a : d;
        }

        /// <summary>Whether a point is so near to its box.</summary>
        public bool IsNear(Vec3 p, double d)
        {
            return p.X > From.X - d && p.X < To.X + d && p.Y > From.Y - d && p.Y < To.Y + d && p.Z > From.Z - d && p.Z < To.Z + d;
        }
    }

    /// <summary>Bodies that always move together. They keep light away from each other, and from others.</summary>
    sealed class SolidGroup
    {
        /// <summary>So near the bodies themselves are asked; further away a coarse grid of all of them, which is much quicker.</summary>
        const double Near = 0.11;

        readonly SolidGrid[] bodies;
        readonly SolidGrid all;

        public SolidGroup(SolidGrid[] bodies)
        {
            this.bodies = bodies;
            Vec3 from = bodies[0].From, to = bodies[0].To;
            foreach (SolidGrid b in bodies)
            {
                from = new Vec3(Math.Min(from.X, b.From.X), Math.Min(from.Y, b.From.Y), Math.Min(from.Z, b.From.Z));
                to = new Vec3(Math.Max(to.X, b.To.X), Math.Max(to.Y, b.To.Y), Math.Max(to.Z, b.To.Z));
            }
            all = new SolidGrid(p =>
            {
                double d = double.MaxValue;
                foreach (SolidGrid b in bodies) d = b.Nearer(p, d);
                return d;
            }, from, to, 0.04);
        }

        static readonly Vec3[] Rays = SpreadRays(28);

        static Vec3[] SpreadRays(int count)
        {
            Vec3[] rays = new Vec3[count];
            for (int i = 0; i < count; i++)
            {
                double z = Math.Sqrt(1 - (i + 0.5) / count), r = Math.Sqrt(1 - z * z), angle = i * 2.39996323;
                rays[i] = new Vec3(r * Math.Cos(angle), r * Math.Sin(angle), z);
            }
            return rays;
        }

        /// <summary>How much of the sky a point sees between some groups.</summary>
        public static double Openness(SolidGroup[] groups, Vec3 p, Vec3 normal)
        {
            List<SolidGrid> near = new List<SolidGrid>();
            foreach (SolidGroup g in groups)
                if (g.all.IsNear(p, Near))
                    foreach (SolidGrid b in g.bodies) if (b.IsNear(p, Near)) near.Add(b);
            Vec3 side = Vec3.Cross(Math.Abs(normal.Y) < 0.9 ? new Vec3(0, 1, 0) : new Vec3(1, 0, 0), normal).Unit, up = Vec3.Cross(normal, side);
            double sum = 0;
            foreach (Vec3 ray in Rays)
            {
                Vec3 to = side * ray.X + up * ray.Y + normal * ray.Z;
                double free = 1, sure = 0;
                for (double t = 0.04; t < 0.9 && free > 0; t *= 1.8)
                {
                    if (t < sure) continue;
                    Vec3 at = p + to * t;
                    double d;
                    if (t < 0.1)
                    {
                        // All others are further away than that.
                        d = Near - t;
                        for (int i = 0; i < near.Count; i++) d = near[i].Nearer(at, d);
                    }
                    else
                    {
                        d = double.MaxValue;
                        foreach (SolidGroup g in groups) d = g.all.Nearer(at, d);
                    }
                    double seen = 0.02 + d / (t * 0.45);
                    if (seen < free) free = seen < 0 ? 0 : seen;
                    // So far from everything, nothing can come near enough for a while.
                    sure = (d + t) / 1.45;
                }
                sum += free;
            }
            return sum / Rays.Length;
        }
    }

    /// <summary>
    /// The surface of a body as triangles, so that the graphics card has almost nothing to do: a character has to be cheap
    /// while a game runs. Every point lies exactly on the surface and knows its direction from the formula, so a coarse grid
    /// already looks round.
    /// </summary>
    sealed class SolidMesh
    {
        /// <summary>Numbers per point: place, how open it lies (0 ... 1), direction, part</summary>
        public const int Stride = 8;

        public float[] Points;
        public int[] Corners;

        static readonly int[,] CubeEdges = { { 0, 1 }, { 2, 3 }, { 4, 5 }, { 6, 7 }, { 0, 2 }, { 1, 3 }, { 4, 6 }, { 5, 7 }, { 0, 4 }, { 1, 5 }, { 2, 6 }, { 3, 7 } };

        /// <param name="own">The group that it belongs to</param>
        /// <param name="others">What moves by itself. Where that lies on it, it must not be black: it may be seen a moment later.</param>
        public static SolidMesh Of(SolidGrid grid, SolidGroup own, SolidGroup[] others, int part)
        {
            SolidGroup[] around = { own };
            Solid body = grid.Body;
            Vec3 from = grid.From;
            double cell = grid.Cell;
            float[] values = grid.Values;
            int nx = grid.Wide, ny = grid.High, nz = grid.Deep;

            // One point in every cell that the surface passes through.
            int[] pointOf = new int[values.Length];
            List<Vec3> places = new List<Vec3>();
            for (int k = 0; k < nz - 1; k++)
                for (int j = 0; j < ny - 1; j++)
                    for (int i = 0; i < nx - 1; i++)
                    {
                        int at = i + nx * (j + ny * k), inside = 0;
                        for (int c = 0; c < 8; c++) if (values[Corner(at, c, nx, ny)] < 0) inside++;
                        if (inside == 0 || inside == 8) continue;
                        Vec3 sum = new Vec3();
                        int crossed = 0;
                        for (int e = 0; e < 12; e++)
                        {
                            int a = CubeEdges[e, 0], b = CubeEdges[e, 1];
                            double u = values[Corner(at, a, nx, ny)], v = values[Corner(at, b, nx, ny)];
                            if (u < 0 == v < 0) continue;
                            double t = u / (u - v);
                            sum += new Vec3((a & 1) + ((b & 1) - (a & 1)) * t, (a >> 1 & 1) + ((b >> 1 & 1) - (a >> 1 & 1)) * t, (a >> 2) + ((b >> 2) - (a >> 2)) * t);
                            crossed++;
                        }
                        sum *= 1.0 / crossed;
                        places.Add(new Vec3(from.X + (i + sum.X) * cell, from.Y + (j + sum.Y) * cell, from.Z + (k + sum.Z) * cell));
                        pointOf[at] = places.Count;
                    }

            // Four of them around every edge of the grid that goes through the surface.
            List<int> corners = new List<int>();
            for (int k = 1; k < nz - 1; k++)
                for (int j = 1; j < ny - 1; j++)
                    for (int i = 1; i < nx - 1; i++)
                    {
                        int at = i + nx * (j + ny * k);
                        bool isInside = values[at] < 0;
                        if (isInside != values[at + 1] < 0) Quad(corners, pointOf, at, nx, nx * ny, isInside);
                        if (isInside != values[at + nx] < 0) Quad(corners, pointOf, at, nx * ny, 1, isInside);
                        if (isInside != values[at + nx * ny] < 0) Quad(corners, pointOf, at, 1, nx, isInside);
                    }

            float[] points = new float[places.Count * Stride];
            Quietly.For(places.Count, 32, n =>
            {
                Vec3 p = places[n], normal = Direction(body, p, cell * 0.05);
                for (int round = 0; round < 3; round++)
                {
                    p -= normal * Math.Max(-cell, Math.Min(cell, body(p)));
                    normal = Direction(body, p, cell * 0.05);
                }
                int at = n * Stride;
                points[at] = (float)p.X;
                points[at + 1] = (float)p.Y;
                points[at + 2] = (float)p.Z;
                points[at + 3] = (float)(SolidGroup.Openness(around, p, normal) * (0.45 + 0.55 * SolidGroup.Openness(others, p, normal)));
                points[at + 4] = (float)normal.X;
                points[at + 5] = (float)normal.Y;
                points[at + 6] = (float)normal.Z;
                points[at + 7] = part;
            });
            return new SolidMesh { Points = points, Corners = corners.ToArray() };
        }

        /// <summary>Too thin for a grid: a bow from one end over a point beside it to the other, where it ends in a tip.</summary>
        public static SolidMesh Hair(Vec3 from, Vec3 over, Vec3 to, double thick, int part)
        {
            const int steps = 14, sides = 6;
            float[] points = new float[(steps + 1) * sides * Stride];
            int[] corners = new int[steps * sides * 6];
            int at = 0, corner = 0;
            for (int i = 0; i <= steps; i++)
            {
                double t = (double)i / steps, r = thick * (1 - 0.85 * t * t);
                Vec3 place = from * ((1 - t) * (1 - t)) + over * (2 * t * (1 - t)) + to * (t * t), along = ((over - from) * (1 - t) + (to - over) * t).Unit;
                Vec3 up = Vec3.Cross(along, new Vec3(0, 0, 1)).Unit, side = Vec3.Cross(up, along);
                for (int k = 0; k < sides; k++)
                {
                    double angle = 2 * Math.PI * k / sides;
                    Vec3 normal = up * Math.Cos(angle) + side * Math.Sin(angle), p = place + normal * r;
                    foreach (double v in new[] { p.X, p.Y, p.Z, 1, normal.X, normal.Y, normal.Z, part }) points[at++] = (float)v;
                    if (i == steps) continue;
                    int a = i * sides + k, b = i * sides + (k + 1) % sides;
                    foreach (int c in new[] { a, a + sides, b, b, a + sides, b + sides }) corners[corner++] = c;
                }
            }
            return new SolidMesh { Points = points, Corners = corners };
        }

        static int Corner(int at, int corner, int nx, int ny)
        {
            return at + (corner & 1) + nx * ((corner >> 1 & 1) + ny * (corner >> 2));
        }

        static void Quad(List<int> corners, int[] pointOf, int at, int u, int v, bool isInside)
        {
            int a = pointOf[at - u - v] - 1, b = pointOf[at - v] - 1, c = pointOf[at] - 1, d = pointOf[at - u] - 1;
            if (a < 0 || b < 0 || c < 0 || d < 0) return;
            if (isInside) corners.AddRange(new[] { a, b, c, a, c, d });
            else corners.AddRange(new[] { a, c, b, a, d, c });
        }

        static Vec3 Direction(Solid body, Vec3 p, double e)
        {
            return new Vec3(body(new Vec3(p.X + e, p.Y, p.Z)) - body(new Vec3(p.X - e, p.Y, p.Z)),
                body(new Vec3(p.X, p.Y + e, p.Z)) - body(new Vec3(p.X, p.Y - e, p.Z)),
                body(new Vec3(p.X, p.Y, p.Z + e)) - body(new Vec3(p.X, p.Y, p.Z - e))).Unit;
        }
    }
}
