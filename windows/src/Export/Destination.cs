using System;
using System.IO;
using System.Windows;
using Kadraj.App;
using Microsoft.Win32;

namespace Kadraj.Export
{
    /// <summary>Asks where a file shall go. It starts with the folder of the last one.</summary>
    static class Destination
    {
        /// <param name="name">With its extension</param>
        /// <param name="kind">What such files are called</param>
        /// <returns>Null: the user would rather not</returns>
        public static string Ask(Window owner, string title, string name, string extension, string kind)
        {
            string folder = Settings.Shared.ExportFolder;
            if (!Directory.Exists(folder)) folder = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
            if (!Directory.Exists(folder)) folder = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            SaveFileDialog d = new SaveFileDialog { Title = title, FileName = name, DefaultExt = extension, AddExtension = true, OverwritePrompt = true, Filter = kind + "|*" + extension, InitialDirectory = folder };
            if (d.ShowDialog(owner) != true) return null;
            string path = d.FileName;
            if (!path.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
            {
                // Windows leaves other extensions that it knows. Nobody was asked about replacing the file that this makes.
                string wanted = path;
                path = wanted + extension;
                for (int i = 2; File.Exists(path); i++) path = wanted + " (" + i + ")" + extension;
            }
            Settings.Shared.ExportFolder = Path.GetDirectoryName(path);
            Settings.Shared.Save();
            return path;
        }
    }
}
