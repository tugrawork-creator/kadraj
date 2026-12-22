using System;
using Kadraj.App;
using Kadraj.Models;

namespace Kadraj.Editor
{
    /// <summary>The names of the choices in a project.</summary>
    static class Titles
    {
        public static string Of(AspectRatio a)
        {
            switch (a)
            {
                case AspectRatio.Landscape16x9: return "16:9";
                case AspectRatio.Portrait9x16: return "9:16";
                case AspectRatio.Square: return "1:1";
                case AspectRatio.Standard4x3: return "4:3";
                case AspectRatio.Portrait4x5: return "4:5";
                default: return Text.Get("Otomatik");
            }
        }

        public static string Of(BackgroundKind k)
        {
            return Text.Get(k == BackgroundKind.Gradient ? "Gradyan" : k == BackgroundKind.Solid ? "Renk" : k == BackgroundKind.Image ? "Görsel" : k == BackgroundKind.Video ? "Bulanık" : "Yok");
        }

        public static string Of(CameraShape s)
        {
            return Text.Get(s == CameraShape.Circle ? "Daire" : s == CameraShape.RoundedRect ? "Yuvarlak Köşe" : "Kare");
        }

        public static string Of(ScreenCorner c)
        {
            return Text.Get(c == ScreenCorner.TopLeft ? "Sol Üst" : c == ScreenCorner.TopRight ? "Sağ Üst" : c == ScreenCorner.BottomLeft ? "Sol Alt" : "Sağ Alt");
        }

        /// <param name="side">Where the camera lies beside the screen</param>
        public static string Of(LayoutKind k, CameraSide side)
        {
            if (k == LayoutKind.Split) return Text.Get(side == CameraSide.Left || side == CameraSide.Right ? "Yan Yana" : "Alt Alta");
            return Text.Get(k == LayoutKind.Bubble ? "Balon" : k == LayoutKind.Camera ? "Yalnızca Kamera" : "Yalnızca Ekran");
        }

        public static string Of(CameraSide s)
        {
            return Text.Get(s == CameraSide.Left ? "Sol" : s == CameraSide.Right ? "Sağ" : s == CameraSide.Top ? "Üst" : "Alt");
        }

        /// <summary>What was covered without the user, on its bar.</summary>
        public static string Short(MaskOrigin o)
        {
            return Text.Get(o == MaskOrigin.Shield ? "Kalkan" : "Özel bilgiler");
        }

        public static string Of(MaskOrigin o)
        {
            return Text.Get(o == MaskOrigin.Shield ? "Kalkanın Kapattıkları" : "Bulunan Özel Bilgiler");
        }

        public static string Of(MaskKind k)
        {
            return Text.Get(k == MaskKind.Blur ? "Bulanık" : k == MaskKind.Pixelate ? "Mozaik" : "Düz");
        }

        public static string Of(ExportFormat f)
        {
            return f == ExportFormat.Mp4H264 ? "MP4 (H.264)" : f == ExportFormat.Mp4HEVC ? "MP4 (HEVC)" : "GIF";
        }

        public static string Of(ExportQuality q)
        {
            return q == ExportQuality.Hd720 ? "720p" : q == ExportQuality.Fhd1080 ? "1080p" : q == ExportQuality.Qhd1440 ? "1440p" : "4K";
        }

        /// <summary>The name of a track.</summary>
        public static string Of(PartKind k)
        {
            // Alone the word for a layout also stands for how a mask looks, which is another one in English.
            if (k == PartKind.Layout) return Text.Format("Görünüm · %@", "").TrimEnd(' ', '·');
            return Text.Get(k == PartKind.Clip ? "Klip" : k == PartKind.Zoom ? "Zoom" : "Maske");
        }

        /// <summary>In the order of their declaration.</summary>
        public static T[] All<T>()
        {
            return (T[])Enum.GetValues(typeof(T));
        }

        public static string[] Names<T>(Func<T, string> title)
        {
            return Array.ConvertAll(All<T>(), v => title(v));
        }
    }
}
