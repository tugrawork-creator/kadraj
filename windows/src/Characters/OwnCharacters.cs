using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kadraj.App;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Characters
{
    /// <summary>
    /// The characters that the user has brought along, in a folder beside the settings: their pictures, and a list that says who has
    /// which of them, and how each one was seen last.
    ///
    /// A picture is named after what is in it and never changes. So the same name means the same picture everywhere, and a recording
    /// can have copies of its own: it stays as it is, whatever happens to the list. The list is changed on the thread of the
    /// interface; everything else works on any thread.
    /// </summary>
    static class OwnCharacters
    {
        /// <summary>What a picture may be when it is brought along: bytes, and pixels.</summary>
        const long Heaviest = 100L << 20, MostPixels = 80000000;
        /// <summary>A list with more bytes is not one of ours.</summary>
        const long Longest = 1L << 20;
        /// <summary>
        /// Pictures that nobody in the list has stay for so long (hours): a recording that is going on may be about to take them
        /// along, and an editor may go a step back.
        /// </summary>
        const double Patience = 24;

        sealed class Shelf : Model
        {
            public List<CharacterStyle> Characters = new List<CharacterStyle>();
        }

        static readonly object busy = new object();
        /// <summary>The list as it was read last, and which file that was</summary>
        static Shelf shelf = new Shelf();
        static string shelfStamp;
        /// <summary>It is there and cannot be understood.</summary>
        static bool isDamaged;

        public static string Folder { get { return Path.Combine(Path.GetDirectoryName(Path.GetFullPath(Settings.FileName)), "characters"); } }

        // ------------------------------------------------------------------ The list

        /// <summary>Somebody has come, changed or gone. On the thread of the interface.</summary>
        public static event Action Changed;

        /// <summary>All of them as they were seen last, in the order in which they came. They belong to whoever asks.</summary>
        public static List<CharacterStyle> All()
        {
            lock (busy)
            {
                try
                {
                    Load();
                }
                catch (IOException) { }                 // somebody else has it right now: what was known before does
                catch (UnauthorizedAccessException) { }
                return shelf.Characters.ConvertAll(c => Json.Copy(c));
            }
        }

        /// <summary>Null: it is not there any more.</summary>
        public static CharacterStyle Find(Guid id)
        {
            return All().Find(c => c.Own.Id == id);
        }

        /// <summary>
        /// Somebody new, or what has become of one that is there. Throws what the file system has to say if that cannot be saved;
        /// then nothing has changed.
        /// </summary>
        public static void Put(CharacterStyle who)
        {
            Change(all =>
            {
                int i = all.FindIndex(c => c.Own.Id == who.Own.Id);
                if (i < 0) all.Add(Json.Copy(who));
                else all[i] = Json.Copy(who);
            });
        }

        /// <summary>Somebody whom only a recording has. Throws like Put.</summary>
        /// <param name="folder">That of the recording</param>
        public static void Adopt(CharacterStyle who, string folder)
        {
            Directory.CreateDirectory(Folder);
            Give(who, Folder, folder);
            Put(who);
        }

        /// <summary>What has become of somebody in the list, for undo.</summary>
        public sealed class Turn
        {
            public CharacterStyle Before, After;
        }

        /// <summary>
        /// The user has changed something about somebody whom a recording may show as they were long ago. The same is changed here,
        /// and nothing else: the rest may be another one since. Throws like Put.
        /// </summary>
        /// <param name="folder">That of the recording, which may still have a picture that is not here any more; null: there is none.</param>
        /// <param name="isFree">It could stand there without a ground, although it has one.</param>
        /// <returns>Null: nothing has changed here, or they are not in the list.</returns>
        public static Turn Follow(CharacterStyle before, CharacterStyle after, string folder, bool isFree = false)
        {
            return Follow(before, after, folder, true, isFree);
        }

        /// <summary>Undo, or the same once more: only what is still as it was left then. If it cannot be saved, the list stays as it is.</summary>
        public static void Return(Turn turn, bool isBack, string folder)
        {
            try
            {
                Follow(isBack ? turn.After : turn.Before, isBack ? turn.Before : turn.After, folder, false, false);
            }
            catch (IOException e)
            {
                CrashLog.Write(e);
            }
            catch (UnauthorizedAccessException e)
            {
                CrashLog.Write(e);
            }
        }

        static Turn Follow(CharacterStyle before, CharacterStyle after, string folder, bool isNew, bool isFree)
        {
            CharacterStyle there = Find(after.Own.Id);
            if (there == null) return null;
            CharacterStyle next = Json.Copy(there);
            TakeOver(next, before, after, folder, isNew);
            // A photo needs a ground, and here there may be another picture than in the recording. Which one can do without is only
            // known of those that do: nobody waits here until it has been read.
            string first = next.Own[OwnFace.Quiet];
            bool isKnown = !there.HasCard && there.Own.Files.Contains(first) || (isFree || !after.HasCard) && after.Own.Files.Contains(first);
            if (!isKnown) next.HasCard = true;
            if (Json.Same(there, next)) return null;
            Give(next, Folder, folder);
            Put(next);
            return new Turn { Before = there, After = next };
        }

        /// <summary>Two pictures that change places do so in pairs: with the mouth closed and open, and the same with closed eyes.</summary>
        static readonly OwnFace[][] pairs = { new[] { OwnFace.Quiet, OwnFace.Speaking }, new[] { OwnFace.Blinking, OwnFace.SpeakingBlinking }, new[] { OwnFace.Shouting } };

        /// <summary>Changes about somebody what is different between the two others.</summary>
        /// <param name="isNew">
        /// The user has just chosen it, and that counts whatever was there. Only a picture that goes, or changes its place, must
        /// be the same one here: another one is newer than this recording. False: back to what was there once, as far as there still
        /// is such a picture.
        /// </param>
        static void TakeOver(CharacterStyle who, CharacterStyle before, CharacterStyle after, string folder, bool isNew)
        {
            OwnPictures own = who.Own, was = before.Own, now = after.Own;
            if ((before.Look != after.Look || before.HasCard != after.HasCard) && (isNew || who.Look == before.Look && who.HasCard == before.HasCard))
            {
                who.Look = after.Look;
                who.HasCard = after.HasCard;
            }
            if (was.Name != now.Name && (isNew || own.Name == was.Name)) own.Name = now.Name;
            if (was.IsFlipped != now.IsFlipped) own.IsFlipped = now.IsFlipped;
            foreach (OwnFace[] pair in pairs)
            {
                List<OwnFace> others = pair.Where(f => was[f] != now[f]).ToList();
                bool isSame = others.TrueForAll(f => own[f] == was[f] && (isNew || own.Files.Contains(now[f]) || IsLeft(now[f], folder)));
                foreach (OwnFace face in others)
                {
                    bool isMoved = others.Exists(f => was[f] == now[face]);
                    if (isSame || isNew && now[face].Length > 0 && !isMoved) own[face] = now[face];
                }
            }
        }

        /// <summary>There is such a picture. That there shall be none is always possible.</summary>
        static bool IsLeft(string name, string folder)
        {
            return name.Length == 0 || PlacesOf(name, folder).Any(File.Exists);
        }

        /// <summary>Recordings with this one keep it.</summary>
        public static void Remove(Guid id)
        {
            Change(all => all.RemoveAll(c => c.Own.Id == id));
        }

        static void Change(Action<List<CharacterStyle>> change)
        {
            lock (busy)
            {
                string file = Path.Combine(Folder, FileName);
                Shelf next = Json.Copy(Load());
                List<string> before = NamesIn(next);
                change(next.Characters);
                List<string> now = NamesIn(next);
                Directory.CreateDirectory(Folder);
                // Somebody may want to repair what we could not read. As long as this copy is there, all the pictures are, too.
                string unread = file + ".bak";
                if (isDamaged) File.Copy(file, unread, true);
                Files.WriteSafely(file, Json.Write(Json.From(next)));
                // Two lists that are written right after each other can have the same time, and the same length.
                shelfStamp = null;
                foreach (string name in before.Except(now)) Keep(Path.Combine(Folder, name));
                if (!File.Exists(unread)) Tidy(Folder, now, Patience);
            }
            if (Changed != null) Changed();
        }

        const string FileName = "characters.json";

        static List<string> NamesIn(Shelf shelf)
        {
            return shelf.Characters.SelectMany(c => c.Own.Files).Where(OwnPictures.IsName).Distinct().ToList();
        }

        /// <summary>As it is on the disk now: Claude's tools are a program of their own.</summary>
        static Shelf Load()
        {
            FileInfo file = new FileInfo(Path.Combine(Folder, FileName));
            string stamp = file.FullName + (file.Exists ? "|" + file.LastWriteTimeUtc.Ticks + "|" + file.Length : "");
            if (stamp == shelfStamp) return shelf;
            isDamaged = false;
            Shelf read = new Shelf();
            try
            {
                isDamaged = file.Exists && file.Length > Longest;
                if (file.Exists && !isDamaged) read = Json.To<Shelf>(Json.Parse(File.ReadAllText(file.FullName))) ?? read;
            }
            catch (FormatException)
            {
                isDamaged = true;
            }
            read.Characters.RemoveAll(c => c.Own == null || c.Own.IsEmpty);
            shelfStamp = stamp;
            return shelf = read;
        }

        // ------------------------------------------------------------------ The pictures

        /// <summary>Where a picture may lie, the best place first; null for one that nobody has.</summary>
        /// <param name="folder">That of a recording; null: none</param>
        public static string[] PlacesOf(string name, string folder)
        {
            if (!OwnPictures.IsName(name)) return null;
            string here = Path.Combine(Folder, name);
            return string.IsNullOrEmpty(folder) ? new[] { here } : new[] { here, Path.Combine(folder, name) };
        }

        /// <summary>All of its pictures are here. Then nobody has to look for them in a recording.</summary>
        public static bool HasAll(OwnPictures own)
        {
            return own.Files.TrueForAll(name => !OwnPictures.IsName(name) || File.Exists(Path.Combine(Folder, name)));
        }

        /// <summary>
        /// A picture from the first of these places that has it. A recording may come from anywhere: what is larger than Kadraj makes
        /// them is not opened, and a link is not followed.
        /// </summary>
        public static BitmapSource Open(string[] places, int largestSide, bool isPremultiplied = true)
        {
            const long most = (long)OwnFigure.Largest * OwnFigure.Largest;
            return places == null ? null : places.Where(p => !Files.IsLink(p)).Select(p => Pictures.Open(p, largestSide, isPremultiplied, most)).FirstOrDefault(b => b != null);
        }

        /// <summary>A picture is there all at once, or nothing is.</summary>
        static void Write(string to, Action<string> write)
        {
            string temporary = Path.Combine(Path.GetDirectoryName(to), Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                write(temporary);
                Files.Move(temporary, to);
            }
            catch
            {
                try
                {
                    File.Delete(temporary);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                throw;
            }
        }

        /// <summary>Makes one out of a picture of the user, who keeps theirs. That takes a moment.</summary>
        /// <returns>Its name</returns>
        public static string Take(string path)
        {
            string file = Path.GetFileName(path);
            FileInfo info = new FileInfo(path);
            if (info.Exists && info.Length > Heaviest) throw new UserException(Text.Format("%@ bunun için çok büyük.", file));
            BitmapSource picture = Pictures.Open(path, OwnFigure.Largest, true, MostPixels);
            if (picture == null) throw new UserException(Text.Format("%@ açılamadı. PNG olarak kaydedip yeniden dene.", file));
            byte[] bytes;
            using (MemoryStream s = new MemoryStream())
            {
                PngBitmapEncoder e = new PngBitmapEncoder();
                e.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(picture, PixelFormats.Bgra32, null, 0)));
                e.Save(s);
                bytes = s.ToArray();
            }
            string name;
            using (SHA256 hash = SHA256.Create()) name = OwnPictures.NameOf(hash.ComputeHash(bytes));
            lock (busy)
            {
                Directory.CreateDirectory(Folder);
                string to = Path.Combine(Folder, name);
                if (IsThere(to, bytes)) Keep(to);
                else
                {
                    Write(to, temporary => File.WriteAllBytes(temporary, bytes));
                    // Whoever was read while it was missing has to be read again.
                    OwnFigure.Forget(name);
                }
            }
            return name;
        }

        static bool IsThere(string path, byte[] bytes)
        {
            FileInfo file = new FileInfo(path);
            if (!file.Exists || file.Length != bytes.Length) return false;
            try
            {
                return File.ReadAllBytes(path).SequenceEqual(bytes);
            }
            catch (IOException) { }                 // somebody else has it right now
            catch (UnauthorizedAccessException) { }
            return true;
        }

        /// <summary>
        /// Gives a recording pictures of its own. If that does not work nothing is lost on this computer: whoever needs one
        /// looks here as well.
        /// </summary>
        /// <param name="from">That of another recording which may have them; null: none</param>
        public static void Give(CharacterStyle who, string folder, string from = null)
        {
            if (who == null || who.Own == null) return;
            foreach (string name in who.Own.Files.Where(OwnPictures.IsName).Distinct())
            {
                string to = Path.Combine(folder, name);
                try
                {
                    if (File.Exists(to)) continue;
                    string there = PlacesOf(name, from).FirstOrDefault(p => File.Exists(p) && !Files.IsLink(p));
                    if (there != null) Write(to, temporary => File.Copy(there, temporary));
                }
                catch (IOException e)
                {
                    CrashLog.Write(e);
                }
                catch (UnauthorizedAccessException e)
                {
                    CrashLog.Write(e);
                }
            }
        }

        /// <summary>From now on it counts as new.</summary>
        static void Keep(string path)
        {
            try
            {
                if (File.Exists(path)) File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        /// <summary>Takes away the pictures that nobody needs any more.</summary>
        /// <param name="folder">Ours, or that of a recording</param>
        /// <param name="hours">Only those that have been there for so long</param>
        public static void Tidy(string folder, IEnumerable<string> needed, double hours = 0)
        {
            HashSet<string> stay = new HashSet<string>(needed, StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (string path in Directory.GetFiles(folder, OwnPictures.Pattern))
                {
                    string name = Path.GetFileName(path);
                    if (!OwnPictures.IsName(name) || stay.Contains(name) || hours > 0 && (DateTime.UtcNow - File.GetLastWriteTimeUtc(path)).TotalHours < hours) continue;
                    File.Delete(path);
                }
            }
            catch (IOException) { }                     // then it stays there
            catch (UnauthorizedAccessException) { }
        }

        // ------------------------------------------------------------------ Which picture is which

        static readonly string[] mouth = { "mouth", "mouths", "lip", "lips", "agiz", "agzi", "agzin", "dudak" };
        static readonly string[] eyes = { "eye", "eyes", "goz", "gozu", "gozler", "gozleri", "gozun" };
        static readonly string[] open = { "open", "opened", "acik", "aciksa" };
        static readonly string[] closed = { "closed", "close", "shut", "kapali", "kapaliysa" };
        static readonly string[] speaking = { "talk", "talking", "talks", "speak", "speaking", "speaks", "konusma", "konusurken", "konusuyor", "konusan" };
        static readonly string[] quiet = { "quiet", "silent", "idle", "neutral", "normal", "default", "base", "susma", "susarken", "susuyor", "susan", "sessiz" };
        static readonly string[] blinking = { "blink", "blinking", "blinks", "wink", "kirpma", "kirparken", "kirpiyor", "kirpan" };
        static readonly string[] shouting = { "shout", "shouting", "scream", "screaming", "yell", "yelling", "loud", "bagirma", "bagirirken", "bagirinca", "bagiriyor", "bagiran" };
        static readonly string[] nothing = { "img", "image", "picture", "photo", "screenshot", "resim", "gorsel", "foto", "untitled", "adsiz", "copy", "kopya", "png", "pngtuber", "and", "with", "ve", "ile" };

        /// <summary>The words in the name of a file, small and without Turkish letters: "Aksu_MouthOpen 2.png" is aksu, mouth, open, 2.</summary>
        static List<string> WordsOf(string path, bool isPlain = true)
        {
            List<string> words = new List<string>();
            StringBuilder word = new StringBuilder();
            char before = ' ';
            foreach (char c in Path.GetFileNameWithoutExtension(path) + " ")
            {
                bool isNew = !char.IsLetterOrDigit(c) || char.IsUpper(c) && char.IsLower(before) || char.IsDigit(c) != char.IsDigit(before);
                if (isNew && word.Length > 0)
                {
                    words.Add(word.ToString());
                    word.Clear();
                }
                if (char.IsLetterOrDigit(c)) word.Append(isPlain ? Plain(c) : c);
                before = c;
            }
            return words;
        }

        static char Plain(char c)
        {
            const string turkish = "ıİşŞğĞçÇöÖüÜâÂîÎûÛ", plain = "iissggccoouuaaiiuu";
            int i = turkish.IndexOf(c);
            return i < 0 ? char.ToLowerInvariant(c) : plain[i];
        }

        /// <summary>What the name of a file says about its picture; null: nothing.</summary>
        static OwnFace? FaceOf(string path)
        {
            List<string> words = WordsOf(path);
            if (words.Any(shouting.Contains)) return OwnFace.Shouting;
            // "mouth open eyes closed" and "open mouth closed eyes": the first state belongs to the first part.
            List<bool> parts = words.Where(w => mouth.Contains(w) || eyes.Contains(w)).Select(w => mouth.Contains(w)).ToList();
            List<bool> states = words.Where(w => open.Contains(w) || closed.Contains(w)).Select(w => open.Contains(w)).ToList();
            bool? speaks = null, blinks = null;
            if (parts.Count == 0 && states.Count == 1) speaks = states[0];
            for (int i = 0; i < parts.Count && states.Count > 0; i++)
            {
                bool isOpen = states[Math.Min(i, states.Count - 1)];
                if (parts[i]) speaks = isOpen;
                else blinks = !isOpen;
            }
            if (words.Any(speaking.Contains)) speaks = true;
            else if (words.Any(quiet.Contains)) speaks = speaks ?? false;
            if (words.Any(blinking.Contains)) blinks = true;
            if (speaks == null && blinks == null) return null;
            return speaks == true ? (blinks == true ? OwnFace.SpeakingBlinking : OwnFace.Speaking) : blinks == true ? OwnFace.Blinking : OwnFace.Quiet;
        }

        /// <summary>
        /// Which of these files is which picture, as far as their names tell. The others follow in the order of their names. What is
        /// too much is left out.
        /// </summary>
        /// <returns>For each OwnFace a file or null; the first one is there if any is.</returns>
        public static string[] Sort(IEnumerable<string> paths)
        {
            string[] sorted = new string[OwnPictures.Faces];
            List<string> others = new List<string>();
            foreach (string path in paths.OrderBy(p => Path.GetFileNameWithoutExtension(p).Length).ThenBy(p => p, StringComparer.OrdinalIgnoreCase))
            {
                OwnFace? face = FaceOf(path);
                if (face.HasValue && sorted[(int)face.Value] == null) sorted[(int)face.Value] = path;
                else others.Add(path);
            }
            foreach (string path in others)
            {
                int free = Array.IndexOf(sorted, null);
                if (free >= 0) sorted[free] = path;
            }
            if (sorted[0] == null)
            {
                int any = Array.FindIndex(sorted, p => p != null);
                if (any >= 0)
                {
                    sorted[0] = sorted[any];
                    sorted[any] = null;
                }
            }
            return sorted;
        }

        /// <summary>What a character is called whose pictures have these names: what all of them begin with.</summary>
        public static string NameOf(IEnumerable<string> paths)
        {
            List<List<string>> all = paths.Where(p => p != null).Select(p => WordsOf(p, false)).ToList();
            List<string> name = new List<string>();
            for (int i = 0; all.Count > 0 && name.Count < 3 && i < all.Min(w => w.Count); i++)
            {
                string word = all[0][i], plain = new string(word.Select(Plain).ToArray());
                if (all.Any(w => !string.Equals(w[i], word, StringComparison.OrdinalIgnoreCase))) break;
                if (plain.All(char.IsDigit) || new[] { mouth, eyes, open, closed, speaking, quiet, blinking, shouting, nothing }.Any(l => l.Contains(plain))) continue;
                name.Add(word);
            }
            string text = string.Join(" ", name);
            if (text.Length < 2) return Text.Get("Karakterim");
            return OwnPictures.Short(char.ToUpper(text[0], Text.Culture) + text.Substring(1));
        }

        /// <summary>Somebody new, out of some files, for Put. That takes a moment.</summary>
        public static CharacterStyle Make(IList<string> paths)
        {
            string[] sorted = Sort(paths);
            OwnPictures own = new OwnPictures { Id = Guid.NewGuid(), Name = NameOf(sorted) };
            string[] names = new string[sorted.Length];
            for (int i = 0; i < names.Length; i++) names[i] = sorted[i] == null ? "" : Take(sorted[i]);
            own.Files = names.ToList();
            // Whoever was cut out stands there by themselves.
            CharacterStyle who = new CharacterStyle { Own = own, HasCard = false };
            Look(who, null);
            return who;
        }

        /// <summary>The same one with another picture for this. That takes a moment.</summary>
        /// <param name="folder">That of the recording, where the others may lie</param>
        public static CharacterStyle With(CharacterStyle who, OwnFace face, string path, string folder)
        {
            CharacterStyle next = Json.Copy(who);
            next.Own[face] = Take(path);
            Look(next, folder);
            return next;
        }

        static void Look(CharacterStyle who, string folder)
        {
            OwnFigure figure = OwnFigure.Of(who.Own, folder);
            figure.GetReady();
            if (figure.IsEmpty) throw new UserException(Text.Get("Bu resimlerde hiçbir şey görünmüyor."));
            // A picture with a background needs an edge.
            who.HasCard |= figure.IsPhoto;
        }
    }
}
