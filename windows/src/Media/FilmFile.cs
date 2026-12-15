using System;
using System.IO;
using System.Runtime.InteropServices;
using Kadraj.App;
using Kadraj.Interop;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Media
{
    /// <summary>
    /// A video that was not recorded with Kadraj: what kind of file it is, and whether everything in it can be used here.
    /// </summary>
    sealed class FilmFile
    {
        /// <summary>For our own copy. Goes by what is in the file, not by its name.</summary>
        public string Extension;
        /// <summary>As it is shown: upright and with square pixels</summary>
        public int Width, Height;
        /// <summary>Seconds</summary>
        public double Duration;
        /// <summary>Pictures per second on average; 0 = unknown</summary>
        public double Rate;
        /// <summary>The first of its sound tracks can be read.</summary>
        public bool HasSound;
        public int SoundTracks;
        /// <summary>It must be completed first, see Mp4Fragments. Until then its length is not known.</summary>
        public bool IsInPieces;

        /// <summary>Reads only. MTA threads. Throws UserException if it cannot be used.</summary>
        public static FilmFile Look(Gpu gpu, string path)
        {
            FilmFile film = new FilmFile();
            film.Extension = ExtensionOf(path);
            bool isMp4 = film.Extension != Matroska;
            Mp4Info info = isMp4 ? Mp4Info.Read(path) : new Mp4Info();
            film.IsInPieces = info.IsFragmented;
            if (info.IsPhoto) throw new UserException(AnotherKind);
            // A film in pieces can be used as far as it goes.
            if (isMp4 && (!info.HasIndex || info.IsCut && !film.IsInPieces)) throw new UserException(Text.Get("Video dosyası eksik. Kopyalanması ya da indirilmesi yarım kalmış olabilir."));
            if (isMp4 && info.Codec == "") throw new UserException(Text.Get("Bu dosyada görüntü yok."));
            if (isMp4 && info.HasOtherSpeed)
                throw new UserException(Text.Get("Bu videonun bir bölümünün hızı değiştirilmiş; Kadraj böyle videoları açamıyor. Videoyu başka bir programda dışa aktarıp yeniden dene."));
            // Real films have a few parts. The same number as in FilmImport.swift on a Mac.
            if (isMp4 && (info.VideoParts.Count > MostParts || info.AudioParts.Count > MostParts)) throw new UserException(Broken);
            try
            {
                // The file may open and still be broken: being able to decode a picture is the real test.
                using (VideoReader reader = new VideoReader(gpu, path))
                {
                    if (reader.At(film.IsInPieces ? 0 : Math.Min(1, reader.Duration / 2)) == null) throw new UserException(Unreadable(info));
                    // What browsers record does not say how long it is.
                    if (!(reader.Duration > 0) && !film.IsInPieces) throw new UserException(Text.Get("Bu videonun ne kadar sürdüğü dosyasında yazmıyor. Videoyu başka bir programda MP4'e çevirip yeniden dene."));
                    film.Duration = reader.Duration;
                    film.Rate = reader.Rate;
                    // It is the side along the rows of the file that gets longer or shorter.
                    film.Width = reader.IsLying ? reader.Width : Math.Max(2, (int)Math.Round(reader.Width * reader.PixelAspect));
                    film.Height = reader.IsLying ? Math.Max(2, (int)Math.Round(reader.Height / reader.PixelAspect)) : reader.Height;
                }
            }
            catch (COMException e)
            {
                throw new UserException(Explain(e, info));
            }
            catch (InvalidOperationException)
            {
                throw new UserException(Unreadable(info));
            }
            if (film.Duration > Project.LongestDuration) throw new UserException(Broken);
            // Of sound that it does not know Windows says nothing at all, but then the file does.
            int tracks;
            film.HasSound = CanHear(path, film.Duration, out tracks);
            film.SoundTracks = Math.Max(tracks, info.SoundTracks);
            return film;
        }

        static bool CanHear(string path, double duration, out int tracks)
        {
            tracks = 0;
            try
            {
                using (AudioReader sound = AudioReader.Open(path, out tracks))
                {
                    if (sound == null) return false;
                    float[] some = new float[AudioReader.Rate / 5];
                    sound.Read((long)(duration / 2 * AudioReader.Rate), some, 0, some.Length / 2);
                    return true;
                }
            }
            catch (COMException)
            {
                return false;
            }
        }

        const string Mp4 = ".mp4", QuickTime = ".mov", Matroska = ".mkv";

        static string AnotherKind { get { return Text.Get("Kadraj MP4, MOV ve MKV dosyalarını açabiliyor; bu dosya onlardan biri değil."); } }

        const int MostParts = 10000;

        public static string Broken { get { return Text.Get("Videonun görüntüsü okunamıyor. Dosya bozuk olabilir."); } }

        /// <summary>By the first bytes: files are often renamed.</summary>
        static string ExtensionOf(string path)
        {
            byte[] head = new byte[12];
            int length = 0;
            using (FileStream s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                for (int count; length < head.Length && (count = s.Read(head, length, head.Length - length)) > 0;) length += count;
            if (length == head.Length)
            {
                if (head[0] == 0x1A && head[1] == 0x45 && head[2] == 0xDF && head[3] == 0xA3) return Matroska;
                string box = Letters(head, 4);
                if (box == "ftyp") return Letters(head, 8) == "qt  " ? QuickTime : Mp4;
                // Old cameras begin without a word about the kind.
                if (box == "moov" || box == "mdat" || box == "wide" || box == "free" || box == "skip") return QuickTime;
            }
            throw new UserException(AnotherKind);
        }

        static string Letters(byte[] bytes, int at)
        {
            return System.Text.Encoding.ASCII.GetString(bytes, at, 4);
        }

        static string UnusualH264 { get { return Text.Get("Windows bu H.264 videosunu açamıyor: 10 bit ya da 4:4:4 kaydedilmiş olabilir. Videoyu başka bir programda olağan H.264'e çevirip yeniden dene."); } }

        /// <summary>
        /// Why no picture comes out of a film that Windows has opened. With H.264 that it does not know (above the High
        /// profile, also what is recorded without loss) it notices that only now.
        /// </summary>
        static string Unreadable(Mp4Info info)
        {
            return info.Codec.StartsWith("avc", StringComparison.Ordinal) && info.Profile > 100 ? UnusualH264 : Broken;
        }

        static string Explain(COMException e, Mp4Info info)
        {
            if (e.ErrorCode == MF.InvalidStreamNumber) return Text.Get("Bu dosyada görüntü yok.");
            switch (info.Codec)
            {
                case "hvc1":
                case "hev1":
                case "dvh1":
                case "dvhe": return NeedsStore("HEVC", "HEVC Video Extensions");
                case "av01": return NeedsStore("AV1", "AV1 Video Extension");
                case "vp08":
                case "vp09": return NeedsStore("VP9", "VP9 Video Extensions");
                case "avc1":
                case "avc3": return UnusualH264;
            }
            if (e.ErrorCode != MF.TopologyCodecNotFound && e.ErrorCode != MF.InvalidMediaType) return Broken;
            return Text.Get("Windows bu videonun biçimini açamıyor. Videoyu başka bir programda H.264'e çevirip yeniden dene.");
        }

        static string NeedsStore(string codec, string extension)
        {
            return Text.Format("Windows %@ videolarını kendi başına açamıyor. Microsoft Store'dan “%@” uygulamasını kurup yeniden dene.", codec, extension);
        }
    }
}
