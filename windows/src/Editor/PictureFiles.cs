using System;
using System.IO;
using System.Linq;
using System.Windows;
using Kadraj.App;
using Kadraj.Design;
using Microsoft.Win32;

namespace Kadraj.Editor
{
    /// <summary>Pictures that the user hands over: chosen in a window of Windows, or dropped onto something.</summary>
    static class PictureFiles
    {
        /// <summary>For the automatic tests, which must not open windows of Windows: what the user chooses there.</summary>
        public static string[] Robot;

        /// <summary>Where the last ones came from. The next ones are mostly there, too.</summary>
        static string last;

        /// <summary>Null: the user has changed their mind.</summary>
        /// <param name="folder">Where to begin; null: where the last ones came from</param>
        public static string[] Choose(DependencyObject near, string title, bool several, string folder = null)
        {
            if (KadrajWindow.IsTest) return Robot;
            OpenFileDialog d = new OpenFileDialog
            {
                Title = title, Multiselect = several, InitialDirectory = folder ?? last ?? Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
                Filter = Text.Get("Görseller") + "|*.png;*.jpg;*.jpeg;*.jfif;*.heic;*.heif;*.webp;*.bmp;*.tif;*.tiff|" + Text.Get("Tüm dosyalar") + "|*.*"
            };
            if (d.ShowDialog(Window.GetWindow(near)) != true) return null;
            last = Path.GetDirectoryName(d.FileName);
            return d.FileNames;
        }

        /// <summary>Files can be dropped there.</summary>
        /// <param name="mark">Whether something is held over it</param>
        public static void Accept(UIElement place, Action<string[]> take, Action<bool> mark)
        {
            place.AllowDrop = true;
            DragEventHandler over = delegate(object sender, DragEventArgs e)
            {
                bool has = e.Data.GetDataPresent(DataFormats.FileDrop);
                mark(has);
                e.Effects = has ? DragDropEffects.Copy : DragDropEffects.None;
                e.Handled = true;
            };
            place.DragEnter += over;
            place.DragOver += over;
            place.DragLeave += delegate { mark(false); };
            place.Drop += delegate(object sender, DragEventArgs e)
            {
                mark(false);
                e.Handled = true;
                string[] files = FilesIn(e.Data);
                if (files.Length > 0) take(files);
            };
        }

        /// <summary>The files in what is dragged; folders don't count.</summary>
        public static string[] FilesIn(IDataObject data)
        {
            string[] paths = data.GetDataPresent(DataFormats.FileDrop) ? data.GetData(DataFormats.FileDrop) as string[] : null;
            return paths == null ? new string[0] : paths.Where(File.Exists).ToArray();
        }
    }
}
