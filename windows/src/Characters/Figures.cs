using System;
using Kadraj.App;
using Kadraj.Models;

namespace Kadraj.Characters
{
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
            Dress(0.575, 0.575, Paw());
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

    sealed class FoxFigure : Figure
    {
        public FoxFigure()
        {
            Shader = "Fox";
            Height = 0.79;
            Solid skull = Solids.Egg(0, 0.03, -0.02, 0.530, 0.430, 0.450);
            Solid cheeks = Solids.Both(Solids.Join(0.13, Solids.Stick(new Vec3(0.23, -0.10, 0.05), new Vec3(0.585, -0.235, -0.02), 0.245, 0.018), Solids.Stick(new Vec3(0.18, -0.17, 0.06), new Vec3(0.455, -0.365, 0.02), 0.215, 0.018)));
            Solid snout = Solids.Stick(new Vec3(0, -0.135, 0.24), new Vec3(0, -0.175, 0.53), 0.205, 0.100), chin = Solids.Egg(0, -0.270, 0.200, 0.200, 0.140, 0.240);
            Add(Stuff.Skin, Bone.Head, 0.025, Solids.Join(0.20, Solids.Join(0.24, skull, cheeks), snout, chin), -0.66, -0.52, -0.56, 0.66, 0.54, 0.70);
            Add(Stuff.Nose, Bone.Head, 0.012, Solids.Egg(0, -0.112, 0.606, 0.056, 0.038, 0.036), -0.09, -0.18, 0.54, 0.09, -0.05, 0.67);
            Vec3 root = new Vec3(0.315, 0.290, -0.02), tip = new Vec3(0.445, 0.745, -0.06), hollowRoot = new Vec3(0.310, 0.270, 0.125), hollowTip = new Vec3(0.434, 0.670, 0.050);
            EarFrom = new[] { (float)hollowRoot.X, (float)hollowRoot.Y, (float)hollowRoot.Z, 0.128f };
            EarTo = new[] { (float)hollowTip.X, (float)hollowTip.Y, (float)hollowTip.Z, 0.018f };
            Solid ear = Solids.Deep(Solids.Stick(new Vec3(root.X, root.Y, 0), new Vec3(tip.X, tip.Y, 0), 0.198, 0.026), 0, 0.62);
            Solid placed = p => ear(new Vec3(p.X, p.Y, p.Z + 0.03));
            AddBoth(Stuff.Ear, Bone.LeftEar, Bone.RightEar, 0.015, Solids.Cut(0.035, placed, Solids.Stick(hollowRoot, hollowTip, 0.128, 0.018)), 0.08, 0.08, -0.20, 0.62, 0.80, 0.20);
            EyePlace = new[] { 0.215f, 0.060f, 0.086f, 0.108f };
            EyeShape = new[] { 0.32f, 0.44f, 0.62f, 0f };
            MouthPlace = new[] { -0.205f, 0.088f, 0.026f, 0.150f };
            Dress(0.575, 0.575, Paw());
            Looks = new[]
            {
                new Colouring
                {
                    Name = Text.Get("Kızıl"), Word = "red", Skin = Rgba.Hex(0xE8743A), Pale = Rgba.Hex(0xFFF1E0), Dark = Rgba.Hex(0x3B2630), Nose = Rgba.Hex(0x1F1A22), Iris = Rgba.Hex(0xF0A93A), Cloth = Rgba.Hex(0x1F6B5C), Cord = Rgba.Hex(0xE9FFF4),
                    Shell = Rgba.Hex(0xF3EFE8), Lamp = Rgba.Hex(0x6BFFC8), Edge = Rgba.Hex(0xFFD9A0), Top = Rgba.Hex(0xFFE08A), Bottom = Rgba.Hex(0xF2A03D),
                },
                new Colouring
                {
                    Name = Text.Get("Kutup"), Word = "arctic", Skin = Rgba.Hex(0xBFD0EA), Pale = Rgba.Hex(0xFFFFFF), Dark = Rgba.Hex(0x7288AD), Nose = Rgba.Hex(0x222838), Iris = Rgba.Hex(0x4FB4F0), Cloth = Rgba.Hex(0xE4572E), Cord = Rgba.Hex(0xFFF0E8),
                    Shell = Rgba.Hex(0x232A3B), Lamp = Rgba.Hex(0xFF9C6B), Edge = Rgba.Hex(0xBFE0FF), Top = Rgba.Hex(0x8FD3FF), Bottom = Rgba.Hex(0x3B6FD4),
                },
                new Colouring
                {
                    Name = Text.Get("Gümüş"), Word = "silver", Skin = Rgba.Hex(0x474C5C), Pale = Rgba.Hex(0xC9CEDA), Dark = Rgba.Hex(0x20222B), Nose = Rgba.Hex(0x15161B), Iris = Rgba.Hex(0xFF8A4C), Cloth = Rgba.Hex(0xF2B632), Cord = Rgba.Hex(0x3B2A08),
                    Shell = Rgba.Hex(0x1B1C22), Lamp = Rgba.Hex(0xFFD45C), Edge = Rgba.Hex(0xE6C8FF), Top = Rgba.Hex(0xC79BFF), Bottom = Rgba.Hex(0x5B35B5),
                },
            };
        }
    }

    sealed class RobotFigure : Figure
    {
        public RobotFigure()
        {
            Shader = "Robot";
            Height = 0.71;
            Add(Stuff.Skin, Bone.Head, 0.028, Solids.Pebble(0, 0.01, 0, 0.560, 0.440, 0.440), -0.64, -0.52, -0.52, 0.64, 0.54, 0.52);
            // Two feelers, with a light at the end of each
            Solid stem = Solids.Join(0.03, Solids.Egg(0.295, 0.395, -0.03, 0.075, 0.045, 0.075), Solids.Stick(new Vec3(0.300, 0.40, -0.03), new Vec3(0.365, 0.62, -0.04), 0.022, 0.017));
            AddBoth(Stuff.Shell, Bone.LeftEar, Bone.RightEar, 0.013, stem, 0.19, 0.32, -0.13, 0.42, 0.66, 0.07);
            AddBoth(Stuff.Light, Bone.LeftEar, Bone.RightEar, 0.014, Solids.Ball(0.372, 0.645, -0.04, 0.047), 0.30, 0.57, -0.11, 0.45, 0.72, 0.03);
            EyePlace = new[] { 0.170f, 0.050f, 0.050f, 0.094f };
            MouthPlace = new[] { -0.150f, 0.047f, 0.030f, 0.105f };
            Solid hand = Solids.Join(0.012, Solids.Pebble(0.380, -1.195, 0.585, 0.135, 0.108, 0.135),
                Solids.Stick(new Vec3(0.290, -1.200, 0.690), new Vec3(0.283, -1.268, 0.715), 0.041, 0.041), Solids.Stick(new Vec3(0.380, -1.200, 0.705), new Vec3(0.380, -1.278, 0.735), 0.041, 0.041),
                Solids.Stick(new Vec3(0.470, -1.200, 0.690), new Vec3(0.477, -1.268, 0.715), 0.041, 0.041));
            Dress(0.575, 0.575, hand);
            Looks = new[]
            {
                new Colouring
                {
                    Name = Text.Get("Beyaz"), Word = "white", Skin = Rgba.Hex(0xEDEFF5), Pale = Rgba.Hex(0xEDEFF5), Dark = Rgba.Hex(0x3A3F52), Nose = Rgba.Hex(0xFF6B9A), Iris = Rgba.Hex(0x4FE3FF), Cloth = Rgba.Hex(0x2B2E3E), Cord = Rgba.Hex(0xE8F6FF),
                    Shell = Rgba.Hex(0xFF7A3D), Lamp = Rgba.Hex(0x4FE3FF), Edge = Rgba.Hex(0xBFD8FF), Top = Rgba.Hex(0x9B8CFF), Bottom = Rgba.Hex(0x4B2FC9),
                },
                new Colouring
                {
                    Name = Text.Get("Grafit"), Word = "graphite", Skin = Rgba.Hex(0x3B3F4D), Pale = Rgba.Hex(0x3B3F4D), Dark = Rgba.Hex(0x1A1B21), Nose = Rgba.Hex(0xFF5A4C), Iris = Rgba.Hex(0xFFA62B), Cloth = Rgba.Hex(0xC93A3A), Cord = Rgba.Hex(0xFFE9D6),
                    Shell = Rgba.Hex(0xFFB02E), Lamp = Rgba.Hex(0xFF7A2B), Edge = Rgba.Hex(0xFFC48A), Top = Rgba.Hex(0xFFC46B), Bottom = Rgba.Hex(0xE0592A),
                },
                new Colouring
                {
                    Name = Text.Get("Nane"), Word = "mint", Skin = Rgba.Hex(0x8FE3C8), Pale = Rgba.Hex(0x8FE3C8), Dark = Rgba.Hex(0x1F4A45), Nose = Rgba.Hex(0xFF7FB0), Iris = Rgba.Hex(0xB6FF6B), Cloth = Rgba.Hex(0xF4F1EA), Cord = Rgba.Hex(0x2A8F7A),
                    Shell = Rgba.Hex(0x24504B), Lamp = Rgba.Hex(0xB6FF6B), Edge = Rgba.Hex(0xE6FFF2), Top = Rgba.Hex(0xFF9FC2), Bottom = Rgba.Hex(0xE04E86),
                },
            };
        }
    }

    sealed class FrogFigure : Figure
    {
        public FrogFigure()
        {
            Shader = "Frog";
            Height = 0.62;
            Solid skull = Solids.Egg(0, -0.04, -0.01, 0.575, 0.375, 0.455), jaw = Solids.Join(0.20, Solids.Both(Solids.Ball(0.250, -0.185, 0.095, 0.265)), Solids.Egg(0, -0.215, 0.130, 0.300, 0.235, 0.270));
            Solid eyes = Solids.Both(Solids.Ball(0.275, 0.265, 0.090, 0.188));
            Add(Stuff.Skin, Bone.Head, 0.026, Solids.Join(0.11, Solids.Join(0.28, skull, jaw), eyes), -0.66, -0.52, -0.56, 0.66, 0.54, 0.60);
            Solid hand = Solids.Join(0.05, Solids.Egg(0.380, -1.195, 0.60, 0.120, 0.100, 0.14),
                Solids.Stick(new Vec3(0.345, -1.205, 0.66), new Vec3(0.268, -1.250, 0.715), 0.036, 0.034), Solids.Stick(new Vec3(0.380, -1.205, 0.66), new Vec3(0.380, -1.265, 0.735), 0.036, 0.034),
                Solids.Stick(new Vec3(0.415, -1.205, 0.66), new Vec3(0.490, -1.250, 0.715), 0.036, 0.034), Solids.Ball(0.262, -1.255, 0.720, 0.050), Solids.Ball(0.380, -1.274, 0.742, 0.052), Solids.Ball(0.497, -1.255, 0.720, 0.050));
            EyePlace = new[] { 0.275f, 0.285f, 0.122f, 0.122f };
            EyeShape = new[] { 0f, 0.60f, 0.34f, 0f };
            MouthPlace = new[] { -0.125f, 0.285f, 0f, 0.185f };
            Dress(0.585, 0.560, hand);
            Looks = new[]
            {
                new Colouring
                {
                    Name = Text.Get("Yeşil"), Word = "green", Skin = Rgba.Hex(0x63B84A), Pale = Rgba.Hex(0xE6F2B0), Dark = Rgba.Hex(0x2F7A3A), Nose = Rgba.Hex(0xFF9A8A), Iris = Rgba.Hex(0xFFC83D), Cloth = Rgba.Hex(0xF2C12E), Cord = Rgba.Hex(0x4A3300),
                    Shell = Rgba.Hex(0x26282F), Lamp = Rgba.Hex(0xFFE36B), Edge = Rgba.Hex(0xE9FFB0), Top = Rgba.Hex(0x8FE0FF), Bottom = Rgba.Hex(0x2E8FE0),
                },
                new Colouring
                {
                    Name = Text.Get("Mavi"), Word = "blue", Skin = Rgba.Hex(0x2F7FE0), Pale = Rgba.Hex(0xCFEBFF), Dark = Rgba.Hex(0x14306B), Nose = Rgba.Hex(0xFF9AB0), Iris = Rgba.Hex(0xFF6B3D), Cloth = Rgba.Hex(0x1C2030), Cord = Rgba.Hex(0xFFD9C2),
                    Shell = Rgba.Hex(0xFF7A3D), Lamp = Rgba.Hex(0xFFA15C), Edge = Rgba.Hex(0xA8E4FF), Top = Rgba.Hex(0xFFD27A), Bottom = Rgba.Hex(0xFF8A3D),
                },
                new Colouring
                {
                    Name = Text.Get("Pembe"), Word = "pink", Skin = Rgba.Hex(0xF48FB4), Pale = Rgba.Hex(0xFFE6EC), Dark = Rgba.Hex(0xC4517F), Nose = Rgba.Hex(0xFF6F91), Iris = Rgba.Hex(0x59C9A5), Cloth = Rgba.Hex(0x3FA796), Cord = Rgba.Hex(0xEFFFFA),
                    Shell = Rgba.Hex(0xF7F2F4), Lamp = Rgba.Hex(0x7CF2D0), Edge = Rgba.Hex(0xFFE0EC), Top = Rgba.Hex(0xA8F0D8), Bottom = Rgba.Hex(0x4DB6A6),
                },
            };
        }
    }

    sealed class GhostFigure : Figure
    {
        public GhostFigure()
        {
            Shader = "Ghost";
            Height = 0.76;
            EarRoot = new Vec3(0, 0.42, 0);
            Solid hand = Solids.Join(0.10, Solids.Egg(0.380, -1.195, 0.60, 0.118, 0.105, 0.15), Solids.Egg(0.380, -1.235, 0.69, 0.092, 0.088, 0.085));
            EyePlace = new[] { 0.180f, 0.030f, 0.072f, 0.112f };
            EyeShape = new[] { 0f, 0.86f, 0.90f, 0f };
            MouthPlace = new[] { -0.165f, 0.060f, 0f, 0.150f };
            Dress(0.555, 0.590, hand, false);
            // The head comes last: it lets a little of what is behind it through.
            Solid skull = Solids.Egg(0, 0.05, 0, 0.525, 0.500, 0.465), low = Solids.Egg(0, -0.28, 0.02, 0.500, 0.280, 0.420);
            Solid curl = Solids.Join(0.06, Solids.Stick(new Vec3(-0.02, 0.44, 0), new Vec3(0.05, 0.62, 0), 0.125, 0.070), Solids.Stick(new Vec3(0.05, 0.62, 0), new Vec3(0.175, 0.685, 0.01), 0.068, 0.018));
            Add(Stuff.Skin, Bone.Head, 0.026, Solids.Join(0.10, Solids.Join(0.20, skull, low), curl), -0.62, -0.58, -0.56, 0.62, 0.76, 0.58);
            Looks = new[]
            {
                new Colouring
                {
                    Name = Text.Get("Beyaz"), Word = "white", Skin = Rgba.Hex(0xF4F5FF), Pale = Rgba.Hex(0xB9B6F0), Dark = Rgba.Hex(0x1E1836), Nose = Rgba.Hex(0xFF9FBC), Iris = Rgba.Hex(0x4A3FA0), Cloth = Rgba.Hex(0xFF6F91), Cord = Rgba.Hex(0xFFF2F6),
                    Shell = Rgba.Hex(0x2A2540), Lamp = Rgba.Hex(0xB59CFF), Edge = Rgba.Hex(0xD6CCFF), Top = Rgba.Hex(0x6A5BD6), Bottom = Rgba.Hex(0x251B5E),
                },
                new Colouring
                {
                    Name = Text.Get("Yeşil"), Word = "green", Skin = Rgba.Hex(0xBFFFD9), Pale = Rgba.Hex(0x5FD8A8), Dark = Rgba.Hex(0x0E2A26), Nose = Rgba.Hex(0xFFB48A), Iris = Rgba.Hex(0x1E7A63), Cloth = Rgba.Hex(0x3A2F6B), Cord = Rgba.Hex(0xD8FFE9),
                    Shell = Rgba.Hex(0xF4F1FF), Lamp = Rgba.Hex(0x7CFFB8), Edge = Rgba.Hex(0xC8FFE6), Top = Rgba.Hex(0x2D8F7F), Bottom = Rgba.Hex(0x0B2F3A),
                },
                new Colouring
                {
                    Name = Text.Get("Mor"), Word = "purple", Skin = Rgba.Hex(0xB79BFF), Pale = Rgba.Hex(0x6E4FD8), Dark = Rgba.Hex(0x1A0F3A), Nose = Rgba.Hex(0xFF8FD0), Iris = Rgba.Hex(0x5A2FB0), Cloth = Rgba.Hex(0xF5C542), Cord = Rgba.Hex(0x4A2F00),
                    Shell = Rgba.Hex(0x1F1633), Lamp = Rgba.Hex(0xFFD45C), Edge = Rgba.Hex(0xFFC8F2), Top = Rgba.Hex(0xFF9A6B), Bottom = Rgba.Hex(0xD6407A),
                },
            };
        }
    }

    sealed class SkullFigure : Figure
    {
        public SkullFigure()
        {
            Shader = "Skull";
            Height = 0.62;
            JawTurn = 0.34;
            Solid cranium = Solids.Egg(0, 0.110, -0.03, 0.520, 0.440, 0.470), face = Solids.Egg(0, -0.080, 0.130, 0.360, 0.260, 0.300);
            Solid cheeks = Solids.Both(Solids.Stick(new Vec3(0.215, -0.125, 0.335), new Vec3(0.440, -0.085, 0.120), 0.078, 0.060)), upper = Solids.Egg(0, -0.222, 0.215, 0.225, 0.115, 0.226);
            Solid sockets = Solids.Both(Solids.Egg(0.190, 0.010, 0.480, 0.138, 0.128, 0.190)), nose = Solids.Both(Solids.Stick(new Vec3(0.014, -0.095, 0.470), new Vec3(0.036, -0.150, 0.470), 0.020, 0.030));
            Add(Stuff.Skin, Bone.Head, 0.022, Solids.Cut(0.030, Solids.Cut(0.045, Solids.Join(0.10, Solids.Join(0.16, cranium, face), cheeks, upper), sockets), nose), -0.62, -0.42, -0.58, 0.62, 0.62, 0.56);
            Add(Stuff.Inside, Bone.Head, 0.030, Solids.Egg(0, -0.270, 0.080, 0.190, 0.120, 0.250), -0.26, -0.44, -0.24, 0.26, -0.10, 0.40);
            Solid bow = Solids.Cut(0.03, Solids.Egg(0, -0.390, 0.110, 0.265, 0.120, 0.310), Solids.Egg(0, -0.300, 0.020, 0.195, 0.150, 0.300));
            Solid branch = Solids.Both(Solids.Stick(new Vec3(0.215, -0.390, 0.060), new Vec3(0.330, -0.170, -0.060), 0.072, 0.050));
            Add(Stuff.Skin, Bone.Jaw, 0.020, Solids.Join(0.08, Solids.Common(0.03, bow, p => p.Y + 0.345), branch), -0.44, -0.56, -0.26, 0.44, -0.08, 0.48);
            Add(Stuff.Teeth, Bone.Head, 0.012, Teeth(-0.300, 0.404, 6, 0.056), -0.20, -0.36, 0.24, 0.20, -0.24, 0.48);
            Add(Stuff.Teeth, Bone.Jaw, 0.012, Teeth(-0.365, 0.396, 6, 0.050), -0.20, -0.42, 0.24, 0.20, -0.30, 0.48);
            EyePlace = new[] { 0.190f, 0.010f, 0.140f, 0.130f };
            MouthPlace = new[] { -0.330f, 0.170f, 0f, 0f };
            Dress(0.560, 0.575, Paw());
            Looks = new[]
            {
                new Colouring
                {
                    Name = Text.Get("Kemik"), Word = "bone", Skin = Rgba.Hex(0xEFE6D2), Pale = Rgba.Hex(0xFFFDF6), Dark = Rgba.Hex(0x1C1626), Nose = Rgba.Hex(0x1C1626), Iris = Rgba.Hex(0x7CFF6B), Cloth = Rgba.Hex(0x24222E), Cord = Rgba.Hex(0xEFE6D2),
                    Shell = Rgba.Hex(0x7A3FF2), Lamp = Rgba.Hex(0x7CFF6B), Edge = Rgba.Hex(0xD8C2FF), Top = Rgba.Hex(0xB07CFF), Bottom = Rgba.Hex(0x4A1FA8),
                },
                new Colouring
                {
                    Name = Text.Get("Gece"), Word = "night", Skin = Rgba.Hex(0x34323F), Pale = Rgba.Hex(0xD8D3E6), Dark = Rgba.Hex(0x0E0C14), Nose = Rgba.Hex(0x0E0C14), Iris = Rgba.Hex(0xFF5A2B), Cloth = Rgba.Hex(0xE8E4DC), Cord = Rgba.Hex(0x2A2833),
                    Shell = Rgba.Hex(0xE8462E), Lamp = Rgba.Hex(0xFF7A3D), Edge = Rgba.Hex(0xFFB08A), Top = Rgba.Hex(0xFF8A5C), Bottom = Rgba.Hex(0xA81E3A),
                },
                new Colouring
                {
                    Name = Text.Get("Altın"), Word = "gold", Skin = Rgba.Hex(0xE9B44C), Pale = Rgba.Hex(0xFFF3D0), Dark = Rgba.Hex(0x2A1A0E), Nose = Rgba.Hex(0x2A1A0E), Iris = Rgba.Hex(0x5CE1FF), Cloth = Rgba.Hex(0x5A1F3A), Cord = Rgba.Hex(0xFFE6B0),
                    Shell = Rgba.Hex(0x1D1A22), Lamp = Rgba.Hex(0x5CE1FF), Edge = Rgba.Hex(0xFFF0B8), Top = Rgba.Hex(0x4FC3D9), Bottom = Rgba.Hex(0x0F5C7A),
                },
            };
        }

        /// <summary>A row of them, on a bow</summary>
        static Solid Teeth(double y, double z, int count, double apart)
        {
            Solid[] all = new Solid[count];
            for (int i = 0; i < count; i++)
            {
                double x = (i - (count - 1) / 2.0) * apart;
                all[i] = Solids.Box(x, y, z - 2.2 * x * x, apart * 0.47, 0.034, 0.030, 0.016);
            }
            return Solids.Join(0, all);
        }
    }
}
