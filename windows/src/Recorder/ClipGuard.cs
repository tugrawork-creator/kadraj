using System;
using System.Collections.Generic;
using System.IO;
using Kadraj.App;
using Kadraj.Media;
using Kadraj.Rendering;

namespace Kadraj.Recorder
{
    /// <summary>What a look into a saved clip has shown.</summary>
    enum ClipHealth
    {
        /// <summary>Or nobody could look.</summary>
        Fine,
        /// <summary>It cannot be opened, or half of it is missing.</summary>
        Broken,
        /// <summary>Nothing is seen in it from the beginning to the end.</summary>
        Black,
        /// <summary>It is the same picture from the beginning to the end.</summary>
        Still,
        /// <summary>The computer played nothing while it was recorded, or it was not heard.</summary>
        Silent
    }

    /// <summary>
    /// Opens a clip as soon as it is saved, the way the user will do it hours later. Whoever finds out only then that it is
    /// black or cannot be opened has lost the moment; now it is still in memory, and the next one can be saved.
    /// </summary>
    static class ClipGuard
    {
        /// <summary>The pictures are looked at in this size: what is seen in a game is seen here as well.</summary>
        internal const int Wide = 64, High = 36;
        const int Looks = 4;
        /// <summary>
        /// Of 255. A dark cave has a lamp somewhere, or numbers in a corner. The same picture is never quite the same in a
        /// video either: that is a matter of 2 or 3, a clock in the corner of a game one of more than 5.
        /// </summary>
        const int Dark = 12, Same = 4;
        /// <summary>A shorter clip may well stand still, in seconds.</summary>
        const double Moment = 5;

        /// <param name="length">What was to be saved, in seconds</param>
        /// <param name="hasSound">What the computer plays was recorded.</param>
        public static ClipHealth Look(Gpu gpu, VideoReader film, string path, double length, bool hasSound)
        {
            if (film.Duration < length / 2) return ClipHealth.Broken;
            List<byte[]> pictures = new List<byte[]>();
            using (Resampler small = new Resampler(gpu))
            using (Surface canvas = gpu.CreateCanvas(Wide, High))
                for (int i = 0; i < Looks; i++)
                {
                    // The last one is almost at the end: until there the file has to be whole.
                    VideoPicture picture = film.At(Math.Max(0, film.Duration - 0.1) * i / (Looks - 1));
                    if (picture == null) return ClipHealth.Broken;
                    small.Draw(picture, canvas);
                    pictures.Add(gpu.ReadPixels(canvas));
                }
            ClipHealth seen = OfPictures(pictures, length);
            return seen == ClipHealth.Fine && hasSound && !IsHeard(path) ? ClipHealth.Silent : seen;
        }

        /// <param name="pictures">BGRA</param>
        internal static ClipHealth OfPictures(IList<byte[]> pictures, double length)
        {
            int brightest = 0, change = 0;
            byte[] first = pictures[0];
            foreach (byte[] p in pictures)
                for (int i = 0; i < p.Length; i++)
                {
                    if (i % 4 == 3) continue;
                    brightest = Math.Max(brightest, p[i]);
                    change = Math.Max(change, Math.Abs(p[i] - first[i]));
                }
            if (brightest <= Dark) return ClipHealth.Black;
            return change <= Same && length >= Moment ? ClipHealth.Still : ClipHealth.Fine;
        }

        static bool IsHeard(string path)
        {
            using (AudioReader sound = AudioReader.Open(path))
            {
                if (sound == null) return false;
                float[] samples = new float[AudioReader.Rate * 2];
                long all = (long)(sound.Duration * AudioReader.Rate);
                // As a rule the first second says it.
                for (long at = 0; at < all; at += AudioReader.Rate)
                {
                    sound.Read(at, samples, 0, AudioReader.Rate);
                    foreach (float s in samples) if (Math.Abs(s) > RecordingSession.Heard) return true;
                }
            }
            return false;
        }

        /// <summary>For the sign in the corner of the game.</summary>
        public static string Describe(ClipHealth health)
        {
            switch (health)
            {
                case ClipHealth.Broken: return Text.Get("Klip kaydedildi ama açılamıyor");
                case ClipHealth.Black: return Text.Get("Klip simsiyah: oyunu kenarlıksız pencereye al");
                case ClipHealth.Still: return Text.Get("Klipte görüntü hiç değişmiyor");
                case ClipHealth.Silent: return Text.Get("Klipte oyunun sesi yok");
                default: return Text.Get("Klip kaydedildi");
            }
        }
    }
}
