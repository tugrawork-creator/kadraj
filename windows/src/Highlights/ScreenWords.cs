using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Security.Cryptography;

namespace Kadraj.Highlights
{
    /// <summary>
    /// Counts the words that newly appear on a screen. While somebody rides through a wood nothing does; in a fight every hit,
    /// every fall and every victory is written somewhere. Which words they are does not matter, and none is kept: Windows reads
    /// them on this computer, whatever is being played. For one thread.
    /// </summary>
    sealed class ScreenWords
    {
        /// <summary>A word that was there in one of the last pictures is not new: it flickers, or was not read once.</summary>
        const int Remembered = 12;
        /// <summary>Shorter ones are mostly parts of a drawing.</summary>
        const int Shortest = 3;

        readonly OcrEngine engine;
        readonly Queue<string[]> before = new Queue<string[]>();

        ScreenWords(OcrEngine engine)
        {
            this.engine = engine;
        }

        /// <summary>Null: this Windows has no language that it can read.</summary>
        public static ScreenWords Create()
        {
            OcrEngine engine = OcrEngine.TryCreateFromUserProfileLanguages();
            if (engine == null && OcrEngine.AvailableRecognizerLanguages.Count > 0) engine = OcrEngine.TryCreateFromLanguage(OcrEngine.AvailableRecognizerLanguages[0]);
            return engine == null ? null : new ScreenWords(engine);
        }

        /// <summary>How many words of the next picture are new.</summary>
        /// <param name="brightness">One byte for each pixel</param>
        /// <param name="all">How many there are</param>
        public int Next(byte[] brightness, int width, int height, out int all)
        {
            string[] now;
            using (SoftwareBitmap picture = SoftwareBitmap.CreateCopyFromBuffer(CryptographicBuffer.CreateFromByteArray(brightness), BitmapPixelFormat.Gray8, width, height))
            {
                IAsyncOperation<OcrResult> reading = engine.RecognizeAsync(picture);
                while (reading.Status == AsyncStatus.Started) Thread.Sleep(2);
                now = reading.GetResults().Lines.SelectMany(l => l.Words).Select(w => Plain(w.Text)).Where(w => w.Length >= Shortest && !w.All(char.IsDigit)).Distinct().ToArray();
            }
            all = now.Length;
            int count = now.Count(w => !before.Any(old => old.Any(o => IsSame(o, w))));
            // The first picture has nothing to be compared with.
            if (before.Count == 0) count = 0;
            before.Enqueue(now);
            if (before.Count > Remembered) before.Dequeue();
            return count;
        }

        /// <summary>After a gap everything would be new.</summary>
        public void Forget()
        {
            before.Clear();
        }

        /// <summary>Letters and digits only, small</summary>
        static string Plain(string word)
        {
            StringBuilder b = new StringBuilder(word.Length);
            foreach (char c in word) if (char.IsLetterOrDigit(c)) b.Append(char.ToLowerInvariant(c));
            return b.ToString();
        }

        /// <summary>One letter may have been read differently.</summary>
        static bool IsSame(string a, string b)
        {
            if (a == b) return true;
            int shorter = Math.Min(a.Length, b.Length), apart = Math.Abs(a.Length - b.Length);
            if (apart > 1 || shorter < 4) return false;
            for (int i = 0; i < shorter && apart <= 1; i++) if (a[i] != b[i]) apart++;
            return apart <= 1;
        }
    }
}
