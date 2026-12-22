using System;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using Kadraj.Rendering;

namespace Kadraj.Design
{
    /// <summary>Small additions to the controls of WPF that Styles.xaml uses. Public because the XAML reader wants it so.</summary>
    public static class Look
    {
        public static readonly DependencyProperty RadiusProperty = Property<CornerRadius>("Radius");
        /// <summary>The mouse is over a button that Windows keeps for itself (maximize, with its menu of layouts).</summary>
        public static readonly DependencyProperty IsHotProperty = Property<bool>("IsHot");
        public static readonly DependencyProperty IsDangerousProperty = Property<bool>("IsDangerous");
        /// <summary>What an empty text field says.</summary>
        public static readonly DependencyProperty PlaceholderProperty = Property<string>("Placeholder");

        static DependencyProperty Property<T>(string name)
        {
            return DependencyProperty.RegisterAttached(name, typeof(T), typeof(Look), new FrameworkPropertyMetadata(default(T)));
        }

        public static CornerRadius GetRadius(DependencyObject o) { return (CornerRadius)o.GetValue(RadiusProperty); }
        public static void SetRadius(DependencyObject o, CornerRadius value) { o.SetValue(RadiusProperty, value); }
        public static bool GetIsHot(DependencyObject o) { return (bool)o.GetValue(IsHotProperty); }
        public static void SetIsHot(DependencyObject o, bool value) { o.SetValue(IsHotProperty, value); }
        public static bool GetIsDangerous(DependencyObject o) { return (bool)o.GetValue(IsDangerousProperty); }
        public static void SetIsDangerous(DependencyObject o, bool value) { o.SetValue(IsDangerousProperty, value); }
        public static string GetPlaceholder(DependencyObject o) { return (string)o.GetValue(PlaceholderProperty); }
        public static void SetPlaceholder(DependencyObject o, string value) { o.SetValue(PlaceholderProperty, value); }
    }

    /// <summary>
    /// The colours and fonts of Kadraj. The rule every window follows is that of the Mac version: the content (video,
    /// thumbnails) lies on a dark stage with a soft glow of colour; the controls float above it on panels of smoked glass.
    /// </summary>
    static class Theme
    {
        public static ResourceDictionary Styles { get; private set; }

        public static readonly FontFamily Font = new FontFamily("Segoe UI Variable Text, Segoe UI");
        /// <summary>For large text.</summary>
        public static readonly FontFamily Display = new FontFamily("Segoe UI Variable Display, Segoe UI");
        public static readonly FontFamily Icons = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");

        /// <summary>The stage everything fades into.</summary>
        public static readonly Color Stage = Color.FromRgb(9, 9, 14);
        /// <summary>Where no project gives the colours: library and recorder.</summary>
        public static readonly Color[] Brand = { Hex(0x5B3DF5), Hex(0xC2399B), Hex(0x1F6FEB), Hex(0xFF6F61) };

        public static readonly Brush Text = Brush(0xFFF4F5FA), Text2 = Brush(0xA8F4F5FA), Text3 = Brush(0x70F4F5FA);
        public static readonly Brush Accent = Brush(0xFF2F86FF), Record = Brush(0xFFFF454F), Warning = Brush(0xFFFFD257), Orange = Brush(0xFFFFA94D);
        public static readonly Brush Fill = Brush(0x14FFFFFF), FillOver = Brush(0x24FFFFFF), Line = Brush(0x26FFFFFF);
        public static readonly Brush Glass = Brush(0x17FFFFFF);
        /// <summary>The lit rim of a glass panel.</summary>
        public static readonly Brush Rim = Gradient(0x3DFFFFFF, 0x14FFFFFF, 0x24FFFFFF);

        public const double PanelRadius = 18, CardRadius = 14, Gap = 10;

        /// <summary>Reads the styles of the controls. On the thread of the interface.</summary>
        public static void Install(Application app)
        {
            Styles = (ResourceDictionary)XamlReader.Load(Resources.Open("Styles.xaml"));
            app.Resources.MergedDictionaries.Add(Styles);
        }

        public static Style Style(string name)
        {
            return (Style)Styles[name];
        }

        public static Color Hex(uint rgb)
        {
            return Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        }

        public static SolidColorBrush Brush(uint argb)
        {
            return Brush(Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb));
        }

        public static SolidColorBrush Brush(Color color)
        {
            SolidColorBrush b = new SolidColorBrush(color);
            b.Freeze();
            return b;
        }

        /// <summary>From the upper left to the lower right corner.</summary>
        public static Brush Gradient(params uint[] argb)
        {
            LinearGradientBrush b = new LinearGradientBrush();
            b.StartPoint = new Point(0, 0);
            b.EndPoint = new Point(1, 1);
            for (int i = 0; i < argb.Length; i++)
                b.GradientStops.Add(new GradientStop(Brush(argb[i]).Color, i / (double)Math.Max(1, argb.Length - 1)));
            b.Freeze();
            return b;
        }
    }

    /// <summary>The signs of Segoe Fluent Icons and of its predecessor on Windows 10, Segoe MDL2 Assets.</summary>
    static class Glyph
    {
        public const string Record = "\uE7C8", Search = "\uE721", More = "\uE712", Add = "\uE710", Close = "\uE711", Check = "\uE73E",
            Delete = "\uE74D", Edit = "\uE70F", Folder = "\uE8B7", Open = "\uE8E5", Play = "\uF5B0", Pause = "\uF8AE", Stop = "\uE978",
            Microphone = "\uE720", MicrophoneOff = "\uF781", Video = "\uE714", VideoOff = "\uE714", Camera = "\uE8B8", Speaker = "\uE767",
            Muted = "\uE74F", Refresh = "\uE72C", Download = "\uE896", Warning = "\uE7BA", Info = "\uE946", Display = "\uE7F4", Window = "\uE737",
            Film = "\uE8B2", Timer = "\uE916", Cut = "\uE8C6", Undo = "\uE7A7", Redo = "\uE7A6", Zoom = "\uE71E", ZoomIn = "\uE8A3",
            ZoomOut = "\uE71F", FullScreen = "\uE740", Previous = "\uE892", Next = "\uE893", Color = "\uE790", Picture = "\uE8B9", Mouse = "\uE962",
            Lock = "\uE72E", Speed = "\uEC4A", Keyboard = "\uE765", Crop = "\uE7A8", Copy = "\uE8C8", Save = "\uE74E", Share = "\uE72D",
            Settings = "\uE713", ChevronDown = "\uE70D", ChevronUp = "\uE70E", ChevronLeft = "\uE76B", ChevronRight = "\uE76C", Minimize = "\uE921",
            Maximize = "\uE922", Restore = "\uE923", CloseWindow = "\uE8BB", Library = "\uE8F1", Wand = "\uF4A5",
            Lightning = "\uE945", Question = "\uE897", Sliders = "\uE9E9", Back = "\uE72B", Pin = "\uE718", Globe = "\uE774", Exit = "\uE7E8",
            Layout = "\uE90D", Letters = "\uE8D2", Game = "\uE7FC", Flag = "\uE7C1", History = "\uE81C", Live = "\uE93E", Swap = "\uE8AB";

        /// <summary>Scissors and a frame; not in the oldest Windows 10.</summary>
        public static readonly string Shot = Exists("\uF406") ? "\uF406" : Crop;

        /// <summary>An eye that is crossed out. Not every Windows 10 has it; there the eye is open.</summary>
        public static readonly string Hide = Exists("\uED1A") ? "\uED1A" : "\uE7B3";

        /// <summary>Whether the icons of this Windows have the sign.</summary>
        public static bool Exists(string sign)
        {
            GlyphTypeface face;
            return new Typeface(Theme.Icons, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal).TryGetGlyphTypeface(out face) && face.CharacterToGlyphMap.ContainsKey(sign[0]);
        }
    }
}
