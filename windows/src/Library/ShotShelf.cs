using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Models;
using Kadraj.Rendering;
using Kadraj.Shots;

namespace Kadraj.Library
{
    /// <summary>A screenshot, as it lies in the folder.</summary>
    sealed class ShotFile
    {
        public string Path;
        /// <summary>What is on it: the program, or whatever name the user has given to the file.</summary>
        public string Title;
        public Timestamp Time;
        /// <summary>In pixels; 0 if only the file itself could tell and that is not on this computer.</summary>
        public int Width, Height;

        internal DateTime Written;
        internal long Bytes;
    }

    /// <summary>What lies in the folder of the screenshots. Any thread.</summary>
    static class ShotShelf
    {
        /// <summary>"Minecraft 2026-12-22 21.14.05 (2)"</summary>
        static readonly Regex Stamp = new Regex(@"^(?<title>.*?)\s*(?<time>\d{4}-\d\d-\d\d \d\d\.\d\d\.\d\d)(?: \(\d+\))?$", RegexOptions.CultureInvariant | RegexOptions.Singleline);
        /// <summary>Those of the last time: only what is new or has changed is opened.</summary>
        static Dictionary<string, ShotFile> known = new Dictionary<string, ShotFile>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Whole pictures are large while they are opened: not all of a page at once.</summary>
        static readonly SemaphoreSlim opening = new SemaphoreSlim(2);

        /// <summary>The newest first.</summary>
        public static List<ShotFile> All()
        {
            List<ShotFile> all = new List<ShotFile>();
            Dictionary<string, ShotFile> before = known, now = new Dictionary<string, ShotFile>(StringComparer.OrdinalIgnoreCase);
            try
            {
                DirectoryInfo folder = new DirectoryInfo(ShotStore.Folder);
                if (folder.Exists)
                    foreach (FileInfo f in folder.EnumerateFiles("*.png"))
                    {
                        // Windows also finds "*.png~".
                        if (!f.Extension.Equals(".png", StringComparison.OrdinalIgnoreCase)) continue;
                        ShotFile s;
                        if (!before.TryGetValue(f.FullName, out s) || s.Written != f.LastWriteTimeUtc || s.Bytes != f.Length) s = Describe(f);
                        now[f.FullName] = s;
                        all.Add(s);
                    }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            known = now;
            all.Sort(delegate(ShotFile a, ShotFile b)
            {
                int order = b.Time.Seconds.CompareTo(a.Time.Seconds);
                return order != 0 ? order : string.CompareOrdinal(b.Path, a.Path);
            });
            return all;
        }

        static ShotFile Describe(FileInfo f)
        {
            ShotFile s = new ShotFile { Path = f.FullName, Written = f.LastWriteTimeUtc, Bytes = f.Length, Time = Timestamp.From(f.LastWriteTimeUtc) };
            string name = System.IO.Path.GetFileNameWithoutExtension(f.Name);
            Match m = Stamp.Match(name);
            DateTime time;
            // Whatever copies files about changes their times, but not their names.
            if (m.Success && DateTime.TryParseExact(m.Groups["time"].Value, "yyyy-MM-dd HH.mm.ss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal | DateTimeStyles.AdjustToUniversal, out time)) s.Time = Timestamp.From(time);
            else m = Match.Empty;
            s.Title = m.Success && m.Groups["title"].Length > 0 ? m.Groups["title"].Value : name;
            if (!IsElsewhere(f)) ReadSize(s);
            return s;
        }

        /// <summary>Of pictures in a OneDrive only the name may be here. Whoever opens such a file has Windows fetch it.</summary>
        static bool IsElsewhere(FileInfo f)
        {
            const int offline = 0x1000, onOpen = 0x40000, onAccess = 0x400000;
            return ((int)f.Attributes & (offline | onOpen | onAccess)) != 0;
        }

        /// <summary>It stands at the beginning of the file.</summary>
        static void ReadSize(ShotFile s)
        {
            byte[] head = new byte[24];
            try
            {
                using (FileStream f = new FileStream(s.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 24))
                    if (f.Read(head, 0, head.Length) != head.Length) return;
            }
            catch (IOException) { return; }
            catch (UnauthorizedAccessException) { return; }
            if (head[0] != 0x89 || head[1] != 'P' || head[2] != 'N' || head[3] != 'G') return;
            int width = head[16] << 24 | head[17] << 16 | head[18] << 8 | head[19], height = head[20] << 24 | head[21] << 16 | head[22] << 8 | head[23];
            if (width <= 0 || height <= 0) return;
            s.Width = width;
            s.Height = height;
        }

        /// <summary>For the page; null if it cannot be opened.</summary>
        /// <param name="side">Pixels, at most</param>
        public static BitmapSource Small(string path, int side)
        {
            opening.Wait();
            try
            {
                BitmapSource whole = Pictures.Open(path, side);
                if (whole == null) return null;
                // Copied, so that the large one is not kept in memory for it.
                CachedBitmap small = new CachedBitmap(whole, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                small.Freeze();
                return small;
            }
            finally
            {
                opening.Release();
            }
        }

        /// <summary>What the clipboard gets of a picture, in both of its forms; null if it cannot be opened.</summary>
        public static byte[][] ForClipboard(string path)
        {
            try
            {
                BitmapSource b = Pictures.Open(path, int.MaxValue);
                if (b == null) return null;
                Shot shot = new Shot { Width = b.PixelWidth, Height = b.PixelHeight, Pixels = new byte[b.PixelWidth * 4 * b.PixelHeight] };
                b.CopyPixels(shot.Pixels, b.PixelWidth * 4, 0);
                return new[] { File.ReadAllBytes(path), ShotStore.Bitmap(shot) };
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (OverflowException) { }
            catch (OutOfMemoryException) { }
            return null;
        }

        /// <param name="isForGood">There is no recycle bin for it, and the user wants it gone all the same.</param>
        /// <returns>False if it is still there.</returns>
        public static bool Delete(string path, bool isForGood)
        {
            try
            {
                if (File.Exists(path))
                {
                    if (isForGood) File.Delete(path);
                    else if (!Interop.RecycleBin.Move(path)) return false;
                }
                ShotPast.Forget(path);
                return true;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return false;
        }
    }
}
