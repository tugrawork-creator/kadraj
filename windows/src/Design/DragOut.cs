using System;
using System.Collections.Specialized;
using System.IO;
using System.Windows;
using System.Windows.Input;

namespace Kadraj.Design
{
    /// <summary>A file that one takes by its picture and lets go in another program.</summary>
    static class DragOut
    {
        /// <summary>What comes from Kadraj itself must not be taken for something new.</summary>
        public static bool IsRunning { get; private set; }

        /// <param name="picture">Whoever wants to know of its mouse button as well comes after this.</param>
        /// <param name="path">Asked as soon as it is dragged</param>
        /// <param name="clicked">The button went down and up in the same place; may be null</param>
        /// <param name="ended">It was dropped somewhere or given up; may be null</param>
        public static void From(FrameworkElement picture, Func<string> path, Action clicked = null, Action ended = null)
        {
            Point? pressed = null;
            picture.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e) { pressed = e.GetPosition(picture); };
            picture.MouseLeftButtonUp += delegate
            {
                bool isClick = pressed.HasValue;
                pressed = null;
                if (isClick && clicked != null) clicked();
            };
            picture.MouseLeave += delegate { if (!IsRunning && Mouse.LeftButton != MouseButtonState.Pressed) pressed = null; };
            picture.MouseMove += delegate(object sender, MouseEventArgs e)
            {
                if (pressed == null || e.LeftButton != MouseButtonState.Pressed) return;
                Vector way = e.GetPosition(picture) - pressed.Value;
                if (Math.Abs(way.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(way.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                pressed = null;
                string file = path();
                if (IsRunning || !File.Exists(file)) return;
                DataObject data = new DataObject();
                data.SetFileDropList(new StringCollection { file });
                IsRunning = true;
                try
                {
                    DragDrop.DoDragDrop(picture, data, DragDropEffects.Copy);
                }
                finally
                {
                    IsRunning = false;
                }
                if (ended != null) ended();
            };
        }
    }
}
