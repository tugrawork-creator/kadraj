using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using Kadraj.Rendering;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Security.Cryptography;

namespace Kadraj.Shield
{
    /// <summary>A word on a screen, and where it stands: pixels of the picture that was read.</summary>
    struct ReadWord
    {
        public string Text;
        public Area Place;
    }

    /// <summary>What stands beside each other on a screen.</summary>
    sealed class ReadLine
    {
        public readonly ReadWord[] Words;

        public ReadLine(ReadWord[] words)
        {
            Words = words;
        }

        public override string ToString()
        {
            StringBuilder b = new StringBuilder();
            foreach (ReadWord w in Words) b.Append(b.Length > 0 ? " " : "").Append(w.Text);
            return b.ToString();
        }
    }

    /// <summary>
    /// Reads what stands on a screen, with the text recognition that Windows brings along: on this computer, without the
    /// internet. For one thread.
    /// </summary>
    sealed class ScreenReader
    {
        readonly OcrEngine engine;

        ScreenReader(OcrEngine engine)
        {
            this.engine = engine;
        }

        /// <summary>Null: this Windows has no language that it can read.</summary>
        public static ScreenReader Create()
        {
            OcrEngine engine = OcrEngine.TryCreateFromUserProfileLanguages();
            if (engine == null && OcrEngine.AvailableRecognizerLanguages.Count > 0) engine = OcrEngine.TryCreateFromLanguage(OcrEngine.AvailableRecognizerLanguages[0]);
            return engine == null ? null : new ScreenReader(engine);
        }

        /// <summary>The longest side of a picture that it takes.</summary>
        public static int Largest { get { return (int)Math.Min(1 << 14, OcrEngine.MaxImageDimension); } }

        /// <param name="brightness">One byte for each pixel</param>
        public List<ReadLine> Read(byte[] brightness, int width, int height)
        {
            List<ReadLine> lines = new List<ReadLine>();
            using (SoftwareBitmap picture = SoftwareBitmap.CreateCopyFromBuffer(CryptographicBuffer.CreateFromByteArray(brightness), BitmapPixelFormat.Gray8, width, height))
            {
                IAsyncOperation<OcrResult> reading = engine.RecognizeAsync(picture);
                while (reading.Status == AsyncStatus.Started) Thread.Sleep(1);
                foreach (OcrLine line in reading.GetResults().Lines)
                {
                    ReadWord[] words = new ReadWord[line.Words.Count];
                    for (int i = 0; i < words.Length; i++)
                    {
                        Rect r = line.Words[i].BoundingRect;
                        words[i] = new ReadWord { Text = line.Words[i].Text, Place = new Area(r.X, r.Y, r.X + r.Width, r.Y + r.Height) };
                    }
                    if (words.Length > 0) lines.Add(new ReadLine(words));
                }
            }
            return lines;
        }
    }
}
