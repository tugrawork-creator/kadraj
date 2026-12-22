using System;

namespace Kadraj.Characters
{
    /// <summary>A place or a direction in the space of a character: x to the right of the viewer, y up, z towards the viewer.</summary>
    struct Vec3
    {
        public double X, Y, Z;

        public Vec3(double x, double y, double z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public static Vec3 operator +(Vec3 a, Vec3 b) { return new Vec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z); }
        public static Vec3 operator -(Vec3 a, Vec3 b) { return new Vec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z); }
        public static Vec3 operator *(Vec3 a, double k) { return new Vec3(a.X * k, a.Y * k, a.Z * k); }

        public double Length { get { return Math.Sqrt(X * X + Y * Y + Z * Z); } }

        public Vec3 Unit
        {
            get
            {
                double l = Length;
                return l > 1e-12 ? this * (1 / l) : new Vec3(0, 1, 0);
            }
        }

        public static double Dot(Vec3 a, Vec3 b)
        {
            return a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        }

        public static Vec3 Cross(Vec3 a, Vec3 b)
        {
            return new Vec3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
        }
    }

    /// <summary>How far a point is from the surface of a body; negative inside.</summary>
    delegate double Solid(Vec3 p);

    /// <summary>What the characters are made of. A body is a formula, so everything can melt into everything else.</summary>
    static class Solids
    {
        public static Solid Ball(double x, double y, double z, double radius)
        {
            return p => Math.Sqrt((p.X - x) * (p.X - x) + (p.Y - y) * (p.Y - y) + (p.Z - z) * (p.Z - z)) - radius;
        }

        /// <summary>A ball that is stretched along the axes. The distance is exact only near its surface.</summary>
        public static Solid Egg(double x, double y, double z, double rx, double ry, double rz)
        {
            return p =>
            {
                double a = (p.X - x) / rx, b = (p.Y - y) / ry, c = (p.Z - z) / rz, k = Math.Sqrt(a * a + b * b + c * c);
                double d = a / rx, e = b / ry, f = c / rz, g = Math.Sqrt(d * d + e * e + f * f);
                return g < 1e-9 ? -Math.Min(rx, Math.Min(ry, rz)) : k * (k - 1) / g;
            };
        }

        /// <summary>Between an egg and a box: flat in the middle of its sides, and nowhere an edge.</summary>
        public static Solid Pebble(double x, double y, double z, double rx, double ry, double rz)
        {
            return p =>
            {
                double a = (p.X - x) / rx, b = (p.Y - y) / ry, c = (p.Z - z) / rz, aa = a * a, bb = b * b, cc = c * c, sum = aa * aa + bb * bb + cc * cc;
                double d = aa * a / rx, e = bb * b / ry, f = cc * c / rz, g = Math.Sqrt(d * d + e * e + f * f), k = Math.Sqrt(Math.Sqrt(sum));
                return g < 1e-12 ? -Math.Min(rx, Math.Min(ry, rz)) : (k - 1) * sum / (k * g);
            };
        }

        /// <summary>From one end to the other, round, with another thickness at each end.</summary>
        public static Solid Stick(Vec3 from, Vec3 to, double thick, double thin)
        {
            Vec3 along = to - from;
            double all = Vec3.Dot(along, along);
            return p =>
            {
                Vec3 q = p - from;
                double t = Math.Max(0, Math.Min(1, Vec3.Dot(q, along) / all));
                return (q - along * t).Length - (thick + (thin - thick) * t);
            };
        }

        /// <param name="round">Radius of its edges; they are within the given half sizes.</param>
        public static Solid Box(double x, double y, double z, double hx, double hy, double hz, double round)
        {
            return p =>
            {
                double a = Math.Abs(p.X - x) - hx + round, b = Math.Abs(p.Y - y) - hy + round, c = Math.Abs(p.Z - z) - hz + round;
                double e = Math.Max(a, 0), f = Math.Max(b, 0), g = Math.Max(c, 0);
                return Math.Sqrt(e * e + f * f + g * g) + Math.Min(Math.Max(a, Math.Max(b, c)), 0) - round;
            };
        }

        /// <summary>A disc or a tin that lies on its side: its axis is x.</summary>
        public static Solid Disc(double x, double y, double z, double radius, double half, double round)
        {
            return p =>
            {
                double a = Math.Sqrt((p.Y - y) * (p.Y - y) + (p.Z - z) * (p.Z - z)) - radius + round, b = Math.Abs(p.X - x) - half + round;
                double e = Math.Max(a, 0), f = Math.Max(b, 0);
                return Math.Sqrt(e * e + f * f) + Math.Min(Math.Max(a, b), 0) - round;
            };
        }

        /// <summary>A ring that faces the viewer; rx and ry are its radii, wide and high.</summary>
        /// <param name="flat">How much deeper than thick it is</param>
        public static Solid Ring(double x, double y, double z, double rx, double ry, double thick, double flat = 1)
        {
            return p =>
            {
                double a = (p.X - x) / rx, b = (p.Y - y) / ry, k = Math.Sqrt(a * a + b * b), g = Math.Sqrt(a * a / (rx * rx) + b * b / (ry * ry));
                double across = g < 1e-9 ? -Math.Min(rx, ry) : k * (k - 1) / g, deep = (p.Z - z) / flat;
                return Math.Sqrt(across * across + deep * deep) - thick;
            };
        }

        /// <summary>The same on both sides of x = 0.</summary>
        public static Solid Both(Solid right)
        {
            return p => right(new Vec3(Math.Abs(p.X), p.Y, p.Z));
        }

        /// <summary>One out of several, melted together where they meet.</summary>
        /// <param name="soft">How far the seams reach</param>
        public static Solid Join(double soft, params Solid[] all)
        {
            return p =>
            {
                double d = all[0](p);
                for (int i = 1; i < all.Length; i++) d = Least(d, all[i](p), soft);
                return d;
            };
        }

        /// <summary>What remains of a body when another one is taken out of it.</summary>
        public static Solid Cut(double soft, Solid body, Solid away)
        {
            return p => -Least(-body(p), away(p), soft);
        }

        public static Solid Common(double soft, Solid a, Solid b)
        {
            return p => -Least(-a(p), -b(p), soft);
        }

        /// <summary>Turned around a point (radians): first around z, then x, then y.</summary>
        public static Solid Turn(Solid body, Vec3 around, double x, double y, double z)
        {
            // The point is turned the other way.
            double cx = Math.Cos(-x), sx = Math.Sin(-x), cy = Math.Cos(-y), sy = Math.Sin(-y), cz = Math.Cos(-z), sz = Math.Sin(-z);
            return p =>
            {
                Vec3 q = p - around;
                q = new Vec3(cy * q.X + sy * q.Z, q.Y, -sy * q.X + cy * q.Z);
                q = new Vec3(q.X, cx * q.Y - sx * q.Z, sx * q.Y + cx * q.Z);
                q = new Vec3(cz * q.X - sz * q.Y, sz * q.X + cz * q.Y, q.Z);
                return body(q + around);
            };
        }

        /// <summary>Flatter or deeper along z. The distance gets too large by the same factor at most, so it is made smaller.</summary>
        public static Solid Deep(Solid body, double z, double factor)
        {
            double k = Math.Min(1, factor);
            return p => body(new Vec3(p.X, p.Y, z + (p.Z - z) / factor)) * k;
        }

        static double Least(double a, double b, double soft)
        {
            if (soft <= 0) return Math.Min(a, b);
            double h = Math.Max(soft - Math.Abs(a - b), 0) / soft;
            return Math.Min(a, b) - h * h * h * soft / 6;
        }
    }
}
