using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Kadraj.Characters
{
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

        /// <param name="around">Everything that keeps light away from it and always moves with it; the body itself is part of that.</param>
        /// <param name="beside">What moves by itself. Where that lies on it, it must not be black: it may be seen a moment later. Null = nothing</param>
        /// <param name="cell">Size of the grid's cells: twice the smallest radius at most</param>
        public static SolidMesh Of(Solid body, Solid around, Solid beside, Vec3 from, Vec3 to, double cell, int part)
        {
            int nx = Count(to.X - from.X, cell), ny = Count(to.Y - from.Y, cell), nz = Count(to.Z - from.Z, cell);
            float[] values = new float[nx * ny * nz];
            Parallel.For(0, nz, k =>
            {
                int at = k * nx * ny;
                for (int j = 0; j < ny; j++)
                    for (int i = 0; i < nx; i++) values[at++] = (float)body(new Vec3(from.X + i * cell, from.Y + j * cell, from.Z + k * cell));
            });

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
            Parallel.For(0, places.Count, n =>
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
                points[at + 3] = (float)(Openness(around, p, normal) * (beside == null ? 1 : 0.45 + 0.55 * Openness(beside, p, normal)));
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

        static int Count(double length, double cell)
        {
            return Math.Max(3, (int)Math.Ceiling(length / cell) + 1);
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

        /// <summary>How much of the sky a point sees.</summary>
        static double Openness(Solid around, Vec3 p, Vec3 normal)
        {
            Vec3 side = Vec3.Cross(Math.Abs(normal.Y) < 0.9 ? new Vec3(0, 1, 0) : new Vec3(1, 0, 0), normal).Unit, up = Vec3.Cross(normal, side);
            double sum = 0;
            foreach (Vec3 ray in Rays)
            {
                Vec3 to = side * ray.X + up * ray.Y + normal * ray.Z;
                double free = 1, sure = 0;
                for (double t = 0.04; t < 0.9 && free > 0; t *= 1.8)
                {
                    if (t < sure) continue;
                    double d = around(p + to * t);
                    free = Math.Min(free, Math.Max(0, 0.02 + d / (t * 0.45)));
                    // So far from everything, nothing can come near enough for a while.
                    sure = (d + t) / 1.45;
                }
                sum += free;
            }
            return sum / Rays.Length;
        }
    }
}
