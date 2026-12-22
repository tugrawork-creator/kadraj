using System;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Export;
using Kadraj.Interop;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Shots
{
    /// <summary>
    /// The screenshots of the user: ordinary pictures in an ordinary folder. Kadraj keeps no list of them, so that they can be
    /// moved, renamed and deleted in the Explorer as well.
    /// </summary>
    static class ShotStore
    {
        const int LongestProgram = 60;
        /// <summary>Twice an 8K display. While one is edited there are several copies of it in memory.</summary>
        const int MostPixels = 64 << 20;

        public static string Folder
        {
            get
            {
                string folder = Environment.GetEnvironmentVariable("KADRAJ_SHOTS");
                if (!string.IsNullOrEmpty(folder)) return Path.GetFullPath(folder);
                if (KadrajWindow.IsTest) throw new InvalidOperationException("A test must not touch the pictures of the user: KADRAJ_SHOTS is missing.");
                string pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
                if (pictures.Length == 0) pictures = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Pictures");
                return Path.Combine(pictures, "Kadraj");
            }
        }

        /// <summary>By what is on it and when that was, so that they stand in their order: "Minecraft 2026-12-22 21.14.05"</summary>
        /// <param name="program">May be empty</param>
        public static string NameFor(string program, DateTime time)
        {
            program = program.Trim();
            if (program.Length > LongestProgram) program = program.Substring(0, char.IsHighSurrogate(program[LongestProgram - 1]) ? LongestProgram - 1 : LongestProgram);
            return (program.Length > 0 ? ExportPanel.FileName(program) : Text.Get("Ekran Görüntüsü")) + time.ToString(" yyyy-MM-dd HH.mm.ss", CultureInfo.InvariantCulture);
        }

        /// <summary>Never replaces another picture. Returns the path; throws UserException.</summary>
        public static string Save(byte[] png, string name)
        {
            string folder = Folder, temporary = null;
            try
            {
                Directory.CreateDirectory(folder);
                temporary = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp");
                File.WriteAllBytes(temporary, png);
                for (int i = 1; ; i++)
                {
                    string path = Path.Combine(folder, name + (i > 1 ? " (" + i + ")" : "") + ".png");
                    if (File.Exists(path) || Directory.Exists(path)) continue;
                    try
                    {
                        Files.Move(temporary, path, 300, false);
                        temporary = null;
                        return path;
                    }
                    catch (IOException)
                    {
                        // Two at the same moment: the next number. Anything else is a real problem.
                        if (!File.Exists(path) || i >= 100) throw;
                    }
                }
            }
            catch (IOException e)
            {
                throw new UserException(Text.Get("Ekran görüntüsü kaydedilemedi.") + " " + e.Message);
            }
            catch (UnauthorizedAccessException e)
            {
                throw new UserException(Text.Get("Ekran görüntüsü kaydedilemedi.") + " " + e.Message);
            }
            finally
            {
                if (temporary != null) Discard(temporary);
            }
        }

        /// <summary>From its file, to be edited. What is transparent in a picture of somebody else lies on white. Any thread; throws UserException.</summary>
        public static unsafe Shot Open(string path)
        {
            if (SizeOf(path) > MostPixels) throw new UserException(Text.Get("Bu görüntü düzenlemek için çok büyük."));
            BitmapSource b = Pictures.Open(path, int.MaxValue);
            if (b == null) throw new UserException(Text.Get("Dosya açılamıyor; silinmiş ya da bozulmuş olabilir."));
            Shot shot = new Shot { Width = b.PixelWidth, Height = b.PixelHeight, Bounds = new RectI(0, 0, b.PixelWidth, b.PixelHeight), Pixels = new byte[b.PixelWidth * b.PixelHeight * 4] };
            b.CopyPixels(shot.Pixels, shot.Width * 4, 0);
            fixed (byte* first = shot.Pixels)
                for (byte* p = first, end = first + shot.Pixels.Length; p < end; p += 4)
                {
                    int white = 255 - p[3];
                    if (white == 0) continue;
                    p[0] = (byte)Math.Min(255, p[0] + white);
                    p[1] = (byte)Math.Min(255, p[1] + white);
                    p[2] = (byte)Math.Min(255, p[2] + white);
                    p[3] = 255;
                }
            return shot;
        }

        /// <summary>In pixels, by what the file says before anything is unpacked; 0 if it says nothing</summary>
        static long SizeOf(string path)
        {
            try
            {
                using (FileStream s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    BitmapFrame f = BitmapFrame.Create(s, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
                    return (long)f.PixelWidth * f.PixelHeight;
                }
            }
            catch (Exception)
            {
                return 0;       // Pictures.Open will find the same.
            }
        }

        // ------------------------------------------------------------------ What was made of one

        /// <summary>A file that Kadraj has written, as it was then</summary>
        public sealed class Written
        {
            public readonly string Path;
            readonly long length;
            readonly DateTime time;

            public Written(string path)
            {
                Path = path;
                FileInfo f = new FileInfo(path);
                length = f.Exists ? f.Length : -1;
                time = f.LastWriteTimeUtc;
            }

            /// <summary>Nobody has changed, moved or deleted it since.</summary>
            public bool IsStillThere
            {
                get
                {
                    FileInfo f = new FileInfo(Path);
                    return f.Exists && f.Length == length && f.LastWriteTimeUtc == time;
                }
            }
        }

        /// <summary>
        /// Beside the screenshots, and never in the place of one. Saved again from the same window it replaces the last one, unless
        /// somebody has done something with that meanwhile. Throws UserException.
        /// </summary>
        /// <param name="name">Of the screenshot</param>
        /// <param name="last">What this window has saved before, or null</param>
        public static Written SaveEdited(byte[] png, string name, Written last)
        {
            if (last != null && last.IsStillThere && Replace(png, last.Path)) return new Written(last.Path);
            return new Written(Save(png, EditedName(name)));
        }

        /// <summary>"Minecraft 2026-12-22 21.14.05 (düzenlendi)", also if that was edited before</summary>
        static string EditedName(string name)
        {
            return Regex.Replace(name, @" \((d\u00FCzenlendi|edited)\)( \(\d+\))?$", "") + " (" + Text.Get("düzenlendi") + ")";
        }

        /// <summary>False if that is not possible, for example because another program has it open: then it gets a new name.</summary>
        static bool Replace(byte[] png, string path)
        {
            string temporary = Path.Combine(Path.GetDirectoryName(path), Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.WriteAllBytes(temporary, png);
                Files.Move(temporary, path);
                return true;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            Discard(temporary);
            return false;
        }

        /// <summary>Half a picture, for example when the disk is full.</summary>
        static void Discard(string temporary)
        {
            try
            {
                File.Delete(temporary);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        // ------------------------------------------------------------------ Forms of a picture

        /// <summary>As a file. Any thread.</summary>
        public static byte[] Png(Shot shot)
        {
            PngBitmapEncoder encoder = new PngBitmapEncoder { Interlace = PngInterlaceOption.Off };
            encoder.Frames.Add(BitmapFrame.Create(Pictures.FromPixels(shot.Pixels, shot.Width, shot.Height)));
            using (MemoryStream s = new MemoryStream())
            {
                encoder.Save(s);
                return s.ToArray();
            }
        }

        /// <summary>
        /// As the clipboard has always known it (CF_DIB). Without transparency, because not all programs agree on what that
        /// fourth byte means there.
        /// </summary>
        public static unsafe byte[] Bitmap(Shot shot)
        {
            const int header = 40;
            int width = shot.Width, height = shot.Height, row = (width * 3 + 3) & ~3;
            byte[] bitmap = new byte[header + row * height];
            BitConverter.GetBytes(header).CopyTo(bitmap, 0);
            BitConverter.GetBytes(width).CopyTo(bitmap, 4);
            BitConverter.GetBytes(height).CopyTo(bitmap, 8);
            bitmap[12] = 1;
            bitmap[14] = 24;
            BitConverter.GetBytes(row * height).CopyTo(bitmap, 20);
            fixed (byte* from = shot.Pixels, to = bitmap)
                for (int y = 0; y < height; y++)
                {
                    // The last row comes first.
                    byte* f = from + (long)(height - 1 - y) * width * 4, t = to + header + (long)y * row;
                    for (int x = 0; x < width; x++, f += 4, t += 3)
                    {
                        t[0] = f[0];
                        t[1] = f[1];
                        t[2] = f[2];
                    }
                }
            return bitmap;
        }

        /// <summary>A small one for the eye. Any thread.</summary>
        /// <param name="width">At most so many pixels</param>
        public static BitmapSource Small(Shot shot, int width, int height)
        {
            BitmapSource whole = Pictures.FromPixels(shot.Pixels, shot.Width, shot.Height);
            double k = Math.Min(1, Math.Min(width / (double)shot.Width, height / (double)shot.Height));
            if (k >= 1) return whole;
            // Copied, so that the large one is not kept in memory for it.
            CachedBitmap small = new CachedBitmap(new TransformedBitmap(whole, new ScaleTransform(k, k)), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            small.Freeze();
            return small;
        }
    }
}
