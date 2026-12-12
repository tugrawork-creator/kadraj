using System;
using System.Collections.Generic;
using Kadraj.App;
using Kadraj.Models;

namespace Kadraj.Rendering
{
    enum GradientCategory { Mesh, Pastel, Dark, Classic }

    /// <summary>One soft blob of colour. Fractions of the canvas, origin top-left; it stretches with the canvas.</summary>
    struct GradientGlow
    {
        public double X, Y, Radius;
        public Rgba Color;
    }

    sealed class GradientPreset
    {
        public int Index;
        public string Name;
        public GradientCategory Category;
        /// <summary>2 or 3; under the blobs if there are any.</summary>
        public Rgba[] Colors;
        /// <summary>Degrees, 0 = left to right, 90 = bottom to top</summary>
        public double Angle;
        public readonly List<GradientGlow> Glows = new List<GradientGlow>();

        public GradientPreset Glow(double x, double y, double radius, uint color, double alpha)
        {
            GradientGlow g = new GradientGlow();
            g.X = x;
            g.Y = y;
            g.Radius = radius;
            g.Color = Rgba.Hex(color, alpha);
            Glows.Add(g);
            return this;
        }
    }

    /// <summary>
    /// The built-in backgrounds, the same as in Sources/Kadraj/Rendering/Backgrounds.swift. Projects store the index:
    /// only ever append, and on both systems.
    /// </summary>
    static class Backgrounds
    {
        public static readonly List<GradientPreset> All = new List<GradientPreset>();

        public static GradientPreset At(int index)
        {
            return All[((index % All.Count) + All.Count) % All.Count];
        }

        public static string Title(GradientCategory category)
        {
            switch (category)
            {
                case GradientCategory.Mesh: return "Mesh";
                case GradientCategory.Pastel: return "Pastel";
                case GradientCategory.Dark: return Text.Get("Koyu");
                default: return Text.Get("Klasik");
            }
        }

        /// <summary>The colours that light the surroundings of a video: upper left, upper right, lower right, lower left.</summary>
        public static Rgba[] Ambience(BackgroundStyle style)
        {
            if (style.Kind == BackgroundKind.Solid)
                return new[] { style.Solid, Mix(style.Solid, Rgba.Hex(0xFFFFFF), 0.25), style.Solid, Mix(style.Solid, Rgba.Hex(0x000000), 0.35) };
            if (style.Kind != BackgroundKind.Gradient) return new[] { Rgba.Hex(0x5B3DF5), Rgba.Hex(0xC2399B), Rgba.Hex(0x1F6FEB), Rgba.Hex(0xFF6F61) };
            GradientPreset p = At(style.GradientIndex);
            Rgba middle = p.Colors[p.Colors.Length / 2];
            if (p.Glows.Count == 0) return new[] { p.Colors[p.Colors.Length - 1], middle, p.Colors[0], middle };
            Rgba[] corners = new Rgba[4];
            for (int i = 0; i < 4; i++)
            {
                double x = i == 1 || i == 2 ? 1 : 0, y = i >= 2 ? 1 : 0, nearest = double.MaxValue;
                foreach (GradientGlow g in p.Glows)
                {
                    double distance = (g.X - x) * (g.X - x) + (g.Y - y) * (g.Y - y);
                    if (distance >= nearest) continue;
                    nearest = distance;
                    corners[i] = Mix(middle, g.Color, g.Color.A);
                }
            }
            return corners;
        }

        static Rgba Mix(Rgba a, Rgba b, double t)
        {
            return new Rgba(a.R + (b.R - a.R) * t, a.G + (b.G - a.G) * t, a.B + (b.B - a.B) * t);
        }

        static GradientPreset Add(string name, GradientCategory category, double angle, params uint[] colors)
        {
            GradientPreset p = new GradientPreset();
            p.Index = All.Count;
            p.Name = Text.Get(name);
            p.Category = category;
            p.Angle = angle;
            p.Colors = Array.ConvertAll(colors, delegate(uint c) { return Rgba.Hex(c); });
            All.Add(p);
            return p;
        }

        static Backgrounds()
        {
            Add("Alacakaranlık", GradientCategory.Classic, 62, 0x2E1A47, 0xA23B72, 0xF28C6A);
            Add("Okyanus", GradientCategory.Classic, 118, 0x0B2E6B, 0x1C7FC4, 0x5FD6E0);
            Add("Nane", GradientCategory.Classic, 40, 0x0E5F55, 0x35B89B, 0xBDF2D5);
            Add("Şeftali", GradientCategory.Classic, 145, 0xFFD9B0, 0xFF9A8B, 0xF06D8F);
            Add("Menekşe", GradientCategory.Classic, 75, 0x2B1268, 0x6A2FD0, 0xB28CFF);
            Add("Grafit", GradientCategory.Classic, 100, 0x16181D, 0x2E333D, 0x4C5363);
            Add("Gün Doğumu", GradientCategory.Classic, 80, 0xF25C6E, 0xFB9F6B, 0xFFDC8E);
            Add("Gece Yarısı", GradientCategory.Classic, 125, 0x070B1F, 0x16245A, 0x34509C);
            Add("Orman", GradientCategory.Classic, 55, 0x0F2E22, 0x2C6A4C, 0x8CBF7B);
            Add("Lav", GradientCategory.Classic, 70, 0x2A0707, 0xA0221B, 0xFF8436);
            Add("Buzul", GradientCategory.Classic, 135, 0xE6F0FF, 0xA9C8FF, 0x7590F5);
            Add("Lavanta", GradientCategory.Classic, 25, 0xB7A4FA, 0xF2C6F2);
            Add("Mercan", GradientCategory.Classic, 160, 0xFF7A6B, 0xFFBD86);
            Add("Kum", GradientCategory.Classic, 95, 0xEAD9BC, 0xC49D78);
            Add("Kuzey Işıkları", GradientCategory.Classic, 65, 0x081A33, 0x187C7B, 0x7CE5A6);
            Add("Mürdüm", GradientCategory.Classic, 130, 0x260B36, 0x6A2A86, 0xD06AA3);
            Add("Neon Rüya", GradientCategory.Mesh, 45, 0x2A1B8F, 0x5B2BD6)
                .Glow(0.08, 0.12, 0.66, 0x38C8F5, 1)
                .Glow(0.94, 0.10, 0.60, 0xFF3D9A, 1)
                .Glow(0.90, 0.94, 0.62, 0x8A2BE2, 1)
                .Glow(0.10, 0.92, 0.56, 0x3F5BFF, 1)
                .Glow(0.55, 0.50, 0.34, 0xB14DFF, 0.7);
            Add("Gün Batımı Sisi", GradientCategory.Mesh, 90, 0xFF7A3D, 0xFF3D6E)
                .Glow(0.12, 0.12, 0.64, 0xFFC24B, 1)
                .Glow(0.92, 0.16, 0.60, 0xFF5E8A, 1)
                .Glow(0.88, 0.94, 0.68, 0x7B2FF7, 1)
                .Glow(0.12, 0.92, 0.56, 0xFF8A3D, 1);
            Add("Tropik", GradientCategory.Mesh, 30, 0x00B2A9, 0x1DD3B0)
                .Glow(0.08, 0.10, 0.62, 0xFFE066, 1)
                .Glow(0.92, 0.12, 0.62, 0x00C2FF, 1)
                .Glow(0.92, 0.92, 0.62, 0x2979FF, 1)
                .Glow(0.10, 0.92, 0.56, 0x3DDC97, 1);
            Add("Şeker", GradientCategory.Mesh, 20, 0xFF8FD2, 0xB59CFF)
                .Glow(0.10, 0.16, 0.62, 0xFF7EB6, 1)
                .Glow(0.92, 0.10, 0.58, 0x9D8CFF, 1)
                .Glow(0.88, 0.92, 0.62, 0x5EC8FF, 1)
                .Glow(0.12, 0.92, 0.56, 0xFFB36B, 1);
            Add("Elektrik", GradientCategory.Mesh, 60, 0x0A2BFF, 0x3D00D9)
                .Glow(0.12, 0.12, 0.62, 0x00D4FF, 1)
                .Glow(0.92, 0.16, 0.56, 0x7A3BFF, 1)
                .Glow(0.88, 0.92, 0.62, 0xFF2E93, 1)
                .Glow(0.08, 0.88, 0.52, 0x1F3BFF, 1);
            Add("Mango", GradientCategory.Mesh, 75, 0xFFB300, 0xFF6A00)
                .Glow(0.08, 0.10, 0.62, 0xFFE14D, 1)
                .Glow(0.92, 0.12, 0.60, 0xFF8A1F, 1)
                .Glow(0.92, 0.92, 0.62, 0xFF3D54, 1)
                .Glow(0.12, 0.92, 0.52, 0xFFC93C, 1);
            Add("Lagün", GradientCategory.Mesh, 110, 0x0061FF, 0x00A6FF)
                .Glow(0.08, 0.16, 0.62, 0x60EFFF, 1)
                .Glow(0.92, 0.10, 0.52, 0x3B5BFF, 1)
                .Glow(0.92, 0.92, 0.62, 0x7A5CFF, 1)
                .Glow(0.10, 0.92, 0.52, 0x00D6C3, 1);
            Add("Orkide", GradientCategory.Mesh, 50, 0x8E2DE2, 0xC33FE0)
                .Glow(0.08, 0.12, 0.62, 0xFF6FD8, 1)
                .Glow(0.92, 0.12, 0.60, 0x6A5BFF, 1)
                .Glow(0.88, 0.92, 0.62, 0x3813C2, 1)
                .Glow(0.10, 0.92, 0.52, 0xFF9A8B, 1);
            Add("Yeşim", GradientCategory.Mesh, 35, 0x0BAB64, 0x3BB78F)
                .Glow(0.08, 0.10, 0.62, 0xB8F28A, 1)
                .Glow(0.92, 0.10, 0.56, 0x17C3B2, 1)
                .Glow(0.92, 0.92, 0.62, 0x0B6E8F, 1)
                .Glow(0.10, 0.92, 0.52, 0x2ECC71, 1);
            Add("Gökkuşağı Camı", GradientCategory.Mesh, 15, 0xA18CD1, 0xFBC2EB)
                .Glow(0.06, 0.08, 0.50, 0x84FAB0, 1)
                .Glow(0.50, 0.04, 0.46, 0x8FD3F4, 1)
                .Glow(0.94, 0.12, 0.50, 0xFFA8E0, 1)
                .Glow(0.94, 0.90, 0.56, 0xA6C1EE, 1)
                .Glow(0.50, 0.96, 0.50, 0xFFE29F, 1)
                .Glow(0.06, 0.92, 0.50, 0xFF9FB4, 1);
            Add("Pamuk Şeker", GradientCategory.Pastel, 30, 0xFDE7F3, 0xE6E9FF)
                .Glow(0.08, 0.12, 0.62, 0xFFC6E0, 1)
                .Glow(0.92, 0.10, 0.62, 0xC9D6FF, 1)
                .Glow(0.92, 0.92, 0.62, 0xD7C6FF, 1)
                .Glow(0.10, 0.92, 0.56, 0xFFE3C9, 1);
            Add("Sabah Sisi", GradientCategory.Pastel, 60, 0xEAF4FF, 0xF7F1FF)
                .Glow(0.12, 0.16, 0.62, 0xBFE3FF, 1)
                .Glow(0.92, 0.16, 0.56, 0xE3D4FF, 1)
                .Glow(0.84, 0.92, 0.62, 0xFFD9E8, 1)
                .Glow(0.08, 0.92, 0.52, 0xD2F5E8, 1);
            Add("Şerbet", GradientCategory.Pastel, 45, 0xFFF1D6, 0xFFE0E0)
                .Glow(0.08, 0.10, 0.62, 0xFFD6A5, 1)
                .Glow(0.92, 0.12, 0.56, 0xFFADC6, 1)
                .Glow(0.92, 0.92, 0.62, 0xFFC9A8, 1)
                .Glow(0.10, 0.92, 0.52, 0xFFF3B0, 1);
            Add("Nane Krema", GradientCategory.Pastel, 70, 0xE6FBF2, 0xEAF7FF)
                .Glow(0.08, 0.12, 0.62, 0xB8F1D6, 1)
                .Glow(0.92, 0.10, 0.56, 0xBEE5FF, 1)
                .Glow(0.92, 0.92, 0.62, 0xD9F0C8, 1)
                .Glow(0.10, 0.92, 0.52, 0xC8F4F0, 1);
            Add("Lila Bulut", GradientCategory.Pastel, 25, 0xEFE7FF, 0xE3ECFF)
                .Glow(0.08, 0.10, 0.62, 0xD3C2FF, 1)
                .Glow(0.92, 0.12, 0.62, 0xBFD4FF, 1)
                .Glow(0.88, 0.92, 0.62, 0xF2C6F5, 1)
                .Glow(0.10, 0.92, 0.52, 0xC9E4FF, 1);
            Add("Kayısı", GradientCategory.Pastel, 80, 0xFFE9DC, 0xFFF4E0)
                .Glow(0.08, 0.16, 0.62, 0xFFCDB2, 1)
                .Glow(0.92, 0.10, 0.56, 0xFFD8E4, 1)
                .Glow(0.92, 0.92, 0.62, 0xFFE5A8, 1)
                .Glow(0.10, 0.92, 0.52, 0xFFB4A2, 1);
            Add("Sedef", GradientCategory.Pastel, 40, 0xF4F0FF, 0xF0FAFF)
                .Glow(0.06, 0.08, 0.50, 0xC4F1FF, 1)
                .Glow(0.55, 0.04, 0.46, 0xE9D0FF, 1)
                .Glow(0.96, 0.16, 0.50, 0xFFD6EC, 1)
                .Glow(0.92, 0.92, 0.56, 0xD0FFE9, 1)
                .Glow(0.45, 0.96, 0.50, 0xFFF1C9, 1)
                .Glow(0.04, 0.86, 0.50, 0xD7DAFF, 1);
            Add("Kar", GradientCategory.Pastel, 100, 0xF5F6F8, 0xE9ECF2)
                .Glow(0.12, 0.12, 0.62, 0xFFFFFF, 1)
                .Glow(0.92, 0.16, 0.62, 0xDDE3EE, 1)
                .Glow(0.88, 0.92, 0.62, 0xEEF0F5, 1)
                .Glow(0.08, 0.92, 0.56, 0xD8DEEA, 1);
            Add("Gece Neonu", GradientCategory.Dark, 45, 0x07070F, 0x0D0B1F)
                .Glow(0.08, 0.16, 0.58, 0x5B2BFF, 0.85)
                .Glow(0.94, 0.12, 0.52, 0xFF2E93, 0.70)
                .Glow(0.88, 0.96, 0.58, 0x0FB5FF, 0.60)
                .Glow(0.08, 0.96, 0.46, 0x2A1B8F, 0.90);
            Add("Kor", GradientCategory.Dark, 80, 0x0C0605, 0x1A0A06)
                .Glow(0.14, 0.92, 0.62, 0xFF5A1F, 0.85)
                .Glow(0.86, 0.96, 0.52, 0xFFB02E, 0.60)
                .Glow(0.92, 0.08, 0.52, 0x7A1010, 0.70)
                .Glow(0.08, 0.08, 0.46, 0x2B0B0B, 0.90);
            Add("Derin Deniz", GradientCategory.Dark, 110, 0x020A14, 0x04121F)
                .Glow(0.08, 0.12, 0.58, 0x0A4D8C, 0.90)
                .Glow(0.92, 0.16, 0.52, 0x0FB5A6, 0.55)
                .Glow(0.88, 0.96, 0.62, 0x1433A6, 0.80)
                .Glow(0.08, 0.92, 0.46, 0x062B4F, 0.90);
            Add("Zümrüt Gece", GradientCategory.Dark, 60, 0x030D0A, 0x06140F)
                .Glow(0.12, 0.16, 0.58, 0x0E7A53, 0.85)
                .Glow(0.92, 0.08, 0.52, 0x1AA37A, 0.50)
                .Glow(0.92, 0.92, 0.62, 0x0B3D5C, 0.80)
                .Glow(0.08, 0.92, 0.52, 0x7CCB5A, 0.35);
            Add("Kozmos", GradientCategory.Dark, 30, 0x06040F, 0x0B0720)
                .Glow(0.16, 0.16, 0.52, 0x6B2BD9, 0.80)
                .Glow(0.88, 0.22, 0.52, 0x2B4BFF, 0.70)
                .Glow(0.78, 0.92, 0.58, 0xC23BD6, 0.60)
                .Glow(0.08, 0.92, 0.52, 0x101A6B, 0.90);
            Add("Grafit Işık", GradientCategory.Dark, 100, 0x0B0C0F, 0x14161B)
                .Glow(0.12, 0.08, 0.62, 0x3A3F4B, 0.90)
                .Glow(0.92, 0.16, 0.52, 0x252932, 1.00)
                .Glow(0.88, 0.96, 0.62, 0x4A5060, 0.60)
                .Glow(0.08, 0.92, 0.52, 0x1A1D24, 1.00);
            Add("Şarap", GradientCategory.Dark, 55, 0x0D0308, 0x1A0610)
                .Glow(0.08, 0.16, 0.58, 0x8C1D4F, 0.85)
                .Glow(0.92, 0.12, 0.52, 0x4A1B8C, 0.70)
                .Glow(0.92, 0.92, 0.62, 0xC2334D, 0.60)
                .Glow(0.08, 0.92, 0.52, 0x2B0A2E, 0.90);
            Add("Kutup Gecesi", GradientCategory.Dark, 70, 0x02060F, 0x050B1A)
                .Glow(0.18, 0.12, 0.58, 0x1DE9B6, 0.45)
                .Glow(0.82, 0.08, 0.52, 0x3D5AFE, 0.70)
                .Glow(0.92, 0.92, 0.62, 0x7C4DFF, 0.55)
                .Glow(0.08, 0.92, 0.52, 0x00B8D4, 0.40);
        }
    }
}
