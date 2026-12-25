using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Kadraj.Rendering;
using Microsoft.Win32;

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
    /// The colours and fonts of Kadraj. Its windows are light or dark as Windows is set for programs. Where pictures are
    /// looked at it is always dark: the viewfinder of the recorder and what floats over a recording are of black glass, and
    /// the editor has neutral greys that do not colour what one sees.
    /// </summary>
    static class Theme
    {
        public static ResourceDictionary Styles { get; private set; }

        /// <summary>
        /// Manrope, the font of kadraj.space, is inside the program (build.cmd). It has the letters of Europe west of Greece;
        /// names of files and windows in other scripts come from the fonts of Windows.
        /// </summary>
        public static readonly FontFamily Font = Embedded("./fonts/#Manrope, Segoe UI Variable Text, Segoe UI");
        /// <summary>For large text.</summary>
        public static readonly FontFamily Display = Font;
        public static readonly FontFamily Icons = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");

        /// <summary>The colours by name. A window has one of these among its resources, and so may a part of it.</summary>
        public static readonly ResourceDictionary Day = new ResourceDictionary(), Night = new ResourceDictionary(), Glass = new ResourceDictionary(), Studio = new ResourceDictionary();
        static readonly Dictionary<Brush, string> names = new Dictionary<Brush, string>();

        /// <summary>What Windows is set to for programs. For the tests KADRAJ_THEME says it: light or dark.</summary>
        public static bool IsLight { get; private set; }
        /// <summary>The user has gone from light to dark, or back.</summary>
        public static event Action Changed;

        // Each of these is the colour for the dark. What Paint gives to an element takes on that of the place it stands in.
        // In this order: by day, at night, on glass, in the editor.

        /// <summary>What everything lies on, what lies on it, and the edge of that.</summary>
        public static readonly Brush Ground = Named("Ground", 0xFFE9E8EE, 0xFF17151B, 0xFF09080B, 0xFF141414), Card = Named("Card", 0xCCFFFFFF, 0x13FFFFFF, 0xFF1F1C23, 0xFF1F1F1F),
            Rim = Named("Rim", 0x1A17151B, 0x1AFFFFFF, 0x1AFFFFFF, 0x14FFFFFF);
        public static readonly Brush Text = Named("Text", 0xFF17151B, 0xFFF6F4F8, 0xFFF6F4F8, 0xFFF3F3F3), Text2 = Named("Text2", 0xFF575262, 0xFFC9C4D1, 0xFFB5AFBE, 0xFFB2B2B2),
            Text3 = Named("Text3", 0xFF6A6576, 0xFF9A94A6, 0xFF9A94A6, 0xFF949494);
        /// <summary>Behind what can be pressed or chosen from; with the mouse over it; and tracks and handles.</summary>
        public static readonly Brush Fill = Named("Fill", 0x1317151B, 0x14FFFFFF, 0xFF1F1C23, 0x14FFFFFF), FillOver = Named("FillOver", 0x2417151B, 0x26FFFFFF, 0xFF35313B, 0x26FFFFFF),
            FillStrong = Named("FillStrong", 0x4017151B, 0x40FFFFFF, 0xFF4A4552, 0x40FFFFFF);
        public static readonly Brush Line = Named("Line", 0x1A17151B, 0x1AFFFFFF, 0x24FFFFFF, 0x17FFFFFF);
        /// <summary>Where something is typed.</summary>
        public static readonly Brush Field = Named("Field", 0xFFFFFFFF, 0xFF26232C, 0xFF1F1C23, 0xFF111111), FieldEdge = Named("FieldEdge", 0xFF827D8C, 0xFF827C8D, 0xFF827C8D, 0xFF6E6E6E);
        /// <summary>What is chosen, and what is written on it.</summary>
        public static readonly Brush Accent = Named("Accent", 0xFF17151B, 0xFFF6F4F8, 0xFFF6F4F8, 0xFFF3F3F3), OnAccent = Named("OnAccent", 0xFFFFFFFF, 0xFF17151B, 0xFF17151B, 0xFF141414);
        /// <summary>A switch that is on, and one that is off with its edge. And whatever says: works.</summary>
        public static readonly Brush On = Named("On", 0xFF118152, 0xFF1F9D66, 0xFF1F9D66, 0xFF1F9D66), Off = Named("Off", 0xFF8B8696, 0xFF5B5666, 0xFF5B5666, 0xFF4E4E4E),
            OffEdge = Named("OffEdge", 0xFF7A7587, 0xFF918B9D, 0xFF918B9D, 0xFF868686), Knob = Named("Knob", 0xFFFFFFFF, 0xFFFFFFFF, 0xFFFFFFFF, 0xFFFFFFFF),
            Good = Named("Good", 0xFF118152, 0xFF3ECF8E, 0xFF3ECF8E, 0xFF3ECF8E), Silent = Named("Silent", 0x2617151B, 0x2BFFFFFF, 0x2BFFFFFF, 0x2BFFFFFF);
        /// <summary>Only what records or streams is red. White letters on it would be too faint: they are of ink.</summary>
        public static readonly Brush Record = Named("Record", 0xFFFF4A35, 0xFFFF4A35, 0xFFFF4A35, 0xFFFF4A35), OnRecord = Named("OnRecord", 0xFF1C0705, 0xFF1C0705, 0xFF1C0705, 0xFF1C0705);
        public static readonly Brush Warning = Named("Warning", 0xFF8A5A00, 0xFFFFC23D, 0xFFFFC23D, 0xFFFFC23D), Orange = Named("Orange", 0xFFA64400, 0xFFFFA94D, 0xFFFFA94D, 0xFFFFA94D),
            Danger = Named("Danger", 0xFFB8230F, 0xFFFF8A7A, 0xFFFF8A7A, 0xFFFF8A7A), DangerFill = Named("DangerFill", 0xFFFBDFDA, 0xFF4E241F, 0xFF4E241F, 0xFF4E241F);
        /// <summary>
        /// The editor: where the video is looked at, and the lanes of the timeline. Zooms, layouts and masks have a colour of
        /// their own everywhere: in their lane, and on the button that adds one. What is written on them is of ink.
        /// </summary>
        public static readonly Brush Well = Brush(0xFF0B0B0B), Lane = Brush(0xFF181818), Zoom = Brush(0xFF8CCBFF), Layout = Brush(0xFFFFD36E), Mask = Brush(0xFF93E2AB), Ink = Brush(0xFF141414);
        /// <summary>Lies over what the mouse is on. And the ring around what has the keyboard.</summary>
        public static readonly Brush Veil = Named("Veil", 0xFF17151B, 0xFFFFFFFF, 0xFFFFFFFF, 0xFFFFFFFF), Focus = Named("Focus", 0xFF4A2FD0, 0xFFB9A6FF, 0xFFB9A6FF, 0xFFB9A6FF);
        /// <summary>Menus and lists that open.</summary>
        public static readonly Brush Menu = Named("Menu", 0xFFFFFFFF, 0xFF2A2730, 0xFF2A2730, 0xFF2B2B2B);

        public const double PanelRadius = 20, CardRadius = 18, Gap = 10;

        static Brush Named(string name, uint byDay, uint atNight, uint onGlass, uint inStudio)
        {
            Brush b = Brush(atNight);
            Day.Add(name, Brush(byDay));
            Night.Add(name, b);
            Glass.Add(name, Brush(onGlass));
            Studio.Add(name, Brush(inStudio));
            names.Add(b, name);
            return b;
        }

        /// <summary>One of the colours above for an element, as it is where the element stands; or any other brush.</summary>
        public static T Paint<T>(T element, DependencyProperty property, Brush color) where T : FrameworkElement
        {
            string name;
            if (color != null && names.TryGetValue(color, out name)) element.SetResourceReference(property, name);
            else element.SetValue(property, color);
            return element;
        }

        public static FontFamily Embedded(string names)
        {
            // Addresses that begin with "pack:" are known only once this class has been used, or an Application exists; and
            // what they lead to is found only once that class has been used, which tools without windows do not do.
            string scheme = System.IO.Packaging.PackUriHelper.UriSchemePack;
            System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(Application).TypeHandle);
            return new FontFamily(new Uri(scheme + "://application:,,,/"), names);
        }

        /// <summary>Reads the styles of the controls. On the thread of the interface.</summary>
        public static void Install(Application app)
        {
            // What explains a control stays as long as the mouse does. For the newest WPF that means 2^31 - 1 milliseconds, and
            // with that its own arithmetic overflows: if any other timer happens to be a little late at that moment, all
            // timers of the program wait for the end of these 24 days.
            ToolTipService.ShowDurationProperty.OverrideMetadata(typeof(FrameworkElement), new FrameworkPropertyMetadata(60 * 60 * 1000));
            Styles = (ResourceDictionary)XamlReader.Load(Resources.Open("Styles.xaml"));
            Styles.Add("Font", Font);
            Day.Add("Shadow", Shadow(0.16));
            foreach (ResourceDictionary dark in new[] { Night, Glass, Studio }) dark.Add("Shadow", Shadow(0.5));
            IsLight = IsWindowsLight();
            // For what belongs to no window of ours: the menu of the icon beside the clock.
            app.Resources.MergedDictionaries.Add(Colors(null));
            app.Resources.MergedDictionaries.Add(Styles);
            // Menus and tips are windows of their own: they take the colours of the one they were opened in.
            EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.OpenedEvent, new RoutedEventHandler(delegate(object sender, RoutedEventArgs e)
            {
                ContextMenu menu = (ContextMenu)sender;
                Borrow(menu, menu.PlacementTarget);
            }));
            EventManager.RegisterClassHandler(typeof(ToolTip), ToolTip.OpenedEvent, new RoutedEventHandler(delegate(object sender, RoutedEventArgs e)
            {
                ToolTip tip = (ToolTip)sender;
                Borrow(tip, tip.PlacementTarget);
            }));
            EventManager.RegisterClassHandler(typeof(ScrollContentPresenter), FrameworkElement.RequestBringIntoViewEvent, new RequestBringIntoViewEventHandler(GiveRoom));
        }

        /// <summary>
        /// Whatever gets the keyboard where something scrolls comes into view with some room around it: its ring is not cut off, and
        /// one sees that it goes on there. Not with the mouse: nothing moves away from under it.
        /// </summary>
        static void GiveRoom(object sender, RequestBringIntoViewEventArgs e)
        {
            const double room = 12;
            FrameworkElement wanted = e.TargetObject as FrameworkElement;
            if (wanted == null || !wanted.IsKeyboardFocused || !e.TargetRect.IsEmpty || !(InputManager.Current.MostRecentInputDevice is KeyboardDevice)) return;
            e.Handled = true;
            wanted.BringIntoView(new Rect(-room, -room, wanted.ActualWidth + 2 * room, wanted.ActualHeight + 2 * room));
        }

        /// <summary>Menus and explanations are in no window. They get the colours of the one that they belong to.</summary>
        internal static void Borrow(FrameworkElement element, UIElement target)
        {
            FrameworkElement owner = target == null ? null : Window.GetWindow(target) ?? BoardOf(target);
            if (owner == null || owner.Resources.MergedDictionaries.Count == 0) return;
            ResourceDictionary colors = owner.Resources.MergedDictionaries[0];
            if (element.Resources.MergedDictionaries.Contains(colors)) return;
            element.Resources.MergedDictionaries.Clear();
            element.Resources.MergedDictionaries.Add(colors);
        }

        /// <summary>What lies in a pop-up is in no window: everything in that one, which has borrowed its colours itself. Null: it is not in one.</summary>
        static FrameworkElement BoardOf(DependencyObject element)
        {
            while (element != null && !(LogicalTreeHelper.GetParent(element) is Popup)) element = VisualTreeHelper.GetParent(element);
            return element as FrameworkElement;
        }

        static Effect Shadow(double opacity)
        {
            DropShadowEffect e = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 6, Direction = 270, Opacity = opacity, Color = System.Windows.Media.Colors.Black };
            e.Freeze();
            return e;
        }

        /// <param name="always">These, whatever Windows is set to; or null</param>
        public static ResourceDictionary Colors(ResourceDictionary always)
        {
            return always ?? (IsLight ? Day : Night);
        }

        /// <summary>Looks what Windows is set to. When a window opens, and when Windows says that something has changed.</summary>
        public static void Follow()
        {
            bool isLight = IsWindowsLight();
            if (isLight == IsLight || Application.Current == null) return;
            IsLight = isLight;
            Application.Current.Resources.MergedDictionaries[0] = Colors(null);
            if (Changed != null) Changed();
        }

        static bool IsWindowsLight()
        {
            string wanted = Environment.GetEnvironmentVariable("KADRAJ_THEME");
            if (KadrajWindow.IsTest || !string.IsNullOrEmpty(wanted)) return wanted == "light";
            // Not there before Windows 10 1607, and until somebody has chosen: light, as Windows is then.
            object value = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", null);
            return !(value is int) || (int)value != 0;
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
        public const string Record = "\uE7C8", Search = "\uE721", More = "\uE712", Add = "\uE710", Minus = "\uE738", Close = "\uE711", Check = "\uE73E",
            Delete = "\uE74D", Edit = "\uE70F", Folder = "\uE8B7", Open = "\uE8E5", Outside = "\uE8A7", Play = "\uF5B0", Pause = "\uF8AE", Stop = "\uE978",
            Microphone = "\uE720", MicrophoneOff = "\uF781", Video = "\uE714", VideoOff = "\uE714", Camera = "\uE8B8", Speaker = "\uE767",
            Muted = "\uE74F", Refresh = "\uE72C", Download = "\uE896", Warning = "\uE7BA", Info = "\uE946", Display = "\uE7F4", Window = "\uE737",
            Film = "\uE8B2", Timer = "\uE916", Cut = "\uE8C6", Undo = "\uE7A7", Redo = "\uE7A6", Zoom = "\uE71E", ZoomIn = "\uE8A3",
            ZoomOut = "\uE71F", FullScreen = "\uE740", Previous = "\uE892", Next = "\uE893", Color = "\uE790", Picture = "\uE8B9", Mouse = "\uE962",
            Lock = "\uE72E", Speed = "\uEC4A", Keyboard = "\uE765", Crop = "\uE7A8", Copy = "\uE8C8", Save = "\uE74E", Share = "\uE72D",
            Settings = "\uE713", ChevronDown = "\uE70D", ChevronUp = "\uE70E", ChevronLeft = "\uE76B", ChevronRight = "\uE76C", Minimize = "\uE921",
            Maximize = "\uE922", Restore = "\uE923", CloseWindow = "\uE8BB", Library = "\uE8F1", Wand = "\uF4A5",
            Lightning = "\uE945", Question = "\uE897", Sliders = "\uE9E9", Back = "\uE72B", Pin = "\uE718", Globe = "\uE774", Exit = "\uE7E8",
            Layout = "\uE90D", Letters = "\uE8D2", Game = "\uE7FC", Flag = "\uE7C1", History = "\uE81C", Live = "\uEC05", Swap = "\uE8AB", Chat = "\uE8BD", Phone = "\uE8EA";

        /// <summary>Scissors and a frame; not in the oldest Windows 10.</summary>
        public static readonly string Shot = Exists("\uF406") ? "\uF406" : Crop;

        /// <summary>An open eye: something that was covered is seen again.</summary>
        public const string Uncover = "\uE7B3";

        /// <summary>An eye that is crossed out. Not every Windows 10 has it; there the eye is open.</summary>
        public static readonly string Hide = Exists("\uED1A") ? "\uED1A" : "\uE7B3";

        public static readonly string Shield = Exists("\uEA18") ? "\uEA18" : Lock;

        /// <summary>Whether the icons of this Windows have the sign.</summary>
        public static bool Exists(string sign)
        {
            GlyphTypeface face;
            return new Typeface(Theme.Icons, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal).TryGetGlyphTypeface(out face) && face.CharacterToGlyphMap.ContainsKey(sign[0]);
        }
    }
}
