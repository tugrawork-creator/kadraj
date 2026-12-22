using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kadraj.Design;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Editor
{
    /// <summary>
    /// One picture out of the recording for everything in the panel that shows what a choice does: on the own video one
    /// sees at once what one would get. There is none until the timeline has made its first ones. For a screenshot it is
    /// the screenshot.
    /// </summary>
    sealed class Glimpse
    {
        /// <summary>So few points that nothing can be recognised: drawn large they are a blur, or the cells of a mosaic.</summary>
        const int Few = 14;

        /// <summary>In pixels</summary>
        readonly double width, height;
        BitmapSource picture, coarse;
        Area crop;

        /// <summary>There is another picture, or another part of it was cut away.</summary>
        public event Action Changed;

        public Glimpse(EditorModel model, Thumbnails thumbnails)
        {
            width = model.Project.Screen.PixelWidth;
            height = model.Project.Screen.PixelHeight;
            crop = Scene.CropOf(model.Project);
            model.Changed += delegate { Show(Scene.CropOf(model.Project)); };
            // The middle: recordings often begin and end with an empty desktop.
            Action look = delegate { Take(thumbnails.At(model.Project.Duration / 2)); };
            thumbnails.Added += look;
            look();
        }

        /// <param name="picture">Small, and frozen</param>
        /// <param name="width">Of what it was made from</param>
        public Glimpse(BitmapSource picture, double width, double height)
        {
            this.width = width;
            this.height = height;
            crop = Area.Unit;
            Take(picture);
        }

        /// <summary>Only this part of it is left. In fractions</summary>
        public void Show(Area part)
        {
            if (part.Left == crop.Left && part.Top == crop.Top && part.Right == crop.Right && part.Bottom == crop.Bottom) return;
            crop = part;
            if (Changed != null) Changed();
        }

        /// <param name="now">Small, and frozen</param>
        public void Take(BitmapSource now)
        {
            if (now == null || now == picture) return;
            picture = now;
            double scale = Few / (double)Math.Max(now.PixelWidth, now.PixelHeight);
            coarse = new TransformedBitmap(now, new ScaleTransform(scale, scale));
            coarse.Freeze();
            Average = AverageOf(coarse);
            if (Changed != null) Changed();
        }

        /// <summary>Width by height of what is left of the recording.</summary>
        public double Ratio
        {
            get { return Maths.Sane(width * crop.Width / Math.Max(1, height * crop.Height), 0.25, 4, 16.0 / 9); }
        }

        /// <summary>What is left of the recording, for a rectangle of its shape. Null: there is no picture.</summary>
        public Brush Picture { get { return Cut(picture); } }
        /// <summary>The same as a blur or a mosaic, depending on how it is made larger.</summary>
        public Brush Coarse { get { return Cut(coarse); } }
        /// <summary>The one colour of everything together.</summary>
        public Color Average { get; private set; }

        Brush Cut(BitmapSource s)
        {
            if (s == null) return null;
            return new ImageBrush(s) { Viewbox = new Rect(crop.Left, crop.Top, crop.Width, crop.Height), Stretch = Stretch.UniformToFill };
        }

        static Color AverageOf(BitmapSource s)
        {
            FormatConvertedBitmap plain = new FormatConvertedBitmap(s, PixelFormats.Bgra32, null, 0);
            int width = plain.PixelWidth, count = width * plain.PixelHeight;
            byte[] points = new byte[count * 4];
            plain.CopyPixels(points, width * 4, 0);
            int[] sum = new int[3];
            for (int i = 0; i < points.Length; i++) if (i % 4 != 3) sum[i % 4] += points[i];
            return count == 0 ? Colors.Gray : Color.FromRgb((byte)(sum[2] / count), (byte)(sum[1] / count), (byte)(sum[0] / count));
        }
    }

    /// <summary>A small picture that draws itself on a plain surface, and anew when there is another picture of the recording.</summary>
    abstract class SmallPicture : Border
    {
        /// <summary>Of its corners</summary>
        public const double Round = 9;

        protected readonly Glimpse Own;

        protected SmallPicture(Glimpse own, double height)
        {
            Own = own;
            Height = height;
            CornerRadius = new CornerRadius(Round);
            Theme.Paint(this, BackgroundProperty, Theme.Fill);
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
            // The glimpse lives as long as the window, some of the pictures do not.
            Loaded += delegate
            {
                own.Changed -= InvalidateVisual;
                own.Changed += InvalidateVisual;
                InvalidateVisual();
            };
            Unloaded += delegate { own.Changed -= InvalidateVisual; };
        }

        protected override void OnRender(DrawingContext d)
        {
            base.OnRender(d);
            Rect all = new Rect(0, 0, ActualWidth, ActualHeight);
            if (all.Width < 8 || all.Height < 8) return;
            d.PushClip(new RectangleGeometry(all, Round, Round));
            Draw(d, all);
            d.Pop();
        }

        protected abstract void Draw(DrawingContext d, Rect all);
    }
}
