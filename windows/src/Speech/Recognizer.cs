using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Kadraj.App;
using Kadraj.Models;

namespace Kadraj.Speech
{
    /// <summary>What has to be written down.</summary>
    sealed class SpeechOrder
    {
        /// <summary>The film of the camera: the microphone is in it.</summary>
        public string File;
        public double Duration;
        /// <summary>What may be heard. In order, not overlapping.</summary>
        public List<Passage> Parts;
        public SpeechModel Model;
        /// <summary>Only what a text does not have yet is asked for: that nobody speaks there is an answer too.</summary>
        public bool IsRest;
    }

    /// <summary>
    /// Writes down what is said in a recording. This computer does it by itself, and nothing of the recording leaves it. The
    /// sound tells where the words really begin and end.
    /// </summary>
    static class Recognizer
    {
        public const int Fetching = 0, Preparing = 1, Recognizing = 2;

        /// <summary>How loud speech should be, and how much louder it is made at most (dB). The ear does not hear what is very quiet.</summary>
        const double Loudness = -14, MostGain = 46;
        /// <summary>What it listens to at once (seconds), and the silence around that (steps)</summary>
        const double LongestPiece = 20, ShortestPiece = 6;
        const int Beside = 80;
        /// <summary>Whoever is silent for so long begins another sentence (seconds).</summary>
        const double Rest = 1.2;
        /// <summary>Longer sentences (words) are divided: nobody finds anything in them.</summary>
        const int LongestSentence = 40;

        /// <summary>For tests: this hears what is on a tape, and there is no other process.</summary>
        internal static Func<Tape, float[], CancellationToken, List<EarWord>> Instead;

        /// <summary>For an MTA thread. Throws UserException with a message for the user.</summary>
        public static Transcript Run(SpeechOrder order, CancellationToken cancel, Action<int, double> progress)
        {
            Transcript result = new Transcript { Language = order.Model.Language, Engine = "kadraj" };
            order.Model.Fetch(cancel, delegate(double done) { progress(Fetching, done); });
            List<SpokenWord> heard = new List<SpokenWord>();
            WordTimes times;
            using (SpeechSound sound = new SpeechSound(order.File, order.Duration, order.Parts))
            {
                float[] power = sound.Listen(cancel, delegate(double done) { progress(Preparing, done); });
                times = new WordTimes(power, order.Duration);
                bool isSilent = IsSilent(times, power);
                if (isSilent && !order.IsRest) throw new UserException(Text.Get("Bu kayıtta hiç ses duyulmuyor."));
                Tape all = new Tape(isSilent ? new List<Passage>() : times.Spoken(order.Parts), sound.Steps);
                if (all.Length > 0)
                {
                    float[] gains = SpeechSound.Even(power, times.IsSilent ? Loudest(power) : times.Speech, Loudness, MostGain);
                    double done = 0;
                    progress(Recognizing, 0);
                    using (Listener listener = Instead == null ? new Listener(order.Model.Folder, cancel) : null)
                        foreach (Tape t in all.Split(power, (int)(LongestPiece / SpeechSound.Step), (int)(ShortestPiece / SpeechSound.Step)))
                        {
                            cancel.ThrowIfCancellationRequested();
                            foreach (EarWord w in Hear(listener, t, sound.Samples(t, gains, Beside), order.Model, done == 0, cancel))
                            {
                                double start = Math.Max(0, w.Start - Beside * SpeechSound.Step);
                                Keep(new SpokenWord { Text = Transcript.Clean(w.Text), Start = start, End = Math.Max(start, w.End - Beside * SpeechSound.Step) }, t, heard);
                            }
                            done += t.Length;
                            progress(Recognizing, done / all.Length);
                        }
                }
            }
            for (int i = 1; i < heard.Count; i++) heard[i].Sentence = heard[i - 1].Sentence + (IsEnd(heard[i - 1], heard[i]) ? 1 : 0);
            Fill(result, times.Arrange(heard), order.Parts);
            return result;
        }

        /// <summary>
        /// What WordTimes takes for speech is what is louder than nearly everything else. If hardly anything is said in a long
        /// recording that is the hiss of the microphone, so what was said counts, too.
        /// </summary>
        internal static bool IsSilent(WordTimes times, float[] power)
        {
            return times.IsSilent && Loudest(power) < -75;
        }

        /// <summary>The loudest fifth of a second (dB)</summary>
        static double Loudest(float[] power)
        {
            const int window = 20;
            double sum = 0, most = 0;
            for (int i = 0; i < power.Length; i++)
            {
                sum += power[i];
                if (i >= window) sum -= power[i - window];
                most = Math.Max(most, sum);
            }
            return 10 * Math.Log10(most / window + 1e-10);
        }

        static List<EarWord> Hear(Listener listener, Tape tape, float[] samples, SpeechModel model, bool isFirst, CancellationToken cancel)
        {
            try
            {
                return listener != null ? listener.Listen(samples) : Instead(tape, samples, cancel);
            }
            catch (IOException)
            {
                cancel.ThrowIfCancellationRequested();
                if (!isFirst) throw new UserException(Text.Get("Konuşma tanıma yarıda kaldı. Yeniden dene; bellek azsa önce büyük programları kapat."));
                // It did not even begin: perhaps its files are damaged.
                if (model.IsWhole) throw new UserException(Text.Get("Konuşma tanıma başlayamadı. Bellek azsa önce büyük programları kapat, sonra yeniden dene. Yine olmazsa bu bilgisayarın Windows'u onu çalıştıramıyor demektir."));
                model.Forget();
                throw new UserException(Text.Get("Konuşma dosyası bozulmuş. Yeniden denersen baştan iner."));
            }
        }

        /// <summary>
        /// Kadraj 2 wrote the sound of the microphone into the temporary folder before it was sent. If it was interrupted then,
        /// that is still there. Another one may be at work with it just now, so what is new stays.
        /// </summary>
        public static void CleanUp()
        {
            try
            {
                foreach (string f in Directory.GetFiles(Path.GetTempPath(), "Kadraj-" + new string('?', 32) + ".m4a"))
                    if (File.GetLastWriteTimeUtc(f) < DateTime.UtcNow.AddDays(-1)) File.Delete(f);
            }
            catch (IOException) { }                     // Windows clears that folder from time to time
            catch (UnauthorizedAccessException) { }
        }

        /// <summary>A full stop, unless a small letter follows ("3. sırada"), or a long silence.</summary>
        static bool IsEnd(SpokenWord word, SpokenWord next)
        {
            string text = word.Text.TrimEnd('"', '”', '’', '\'', ')');
            return next.Start - word.End >= Rest || text.Length > 0 && ".?!…".IndexOf(text[text.Length - 1]) >= 0 && !char.IsLower(next.Text[0]);
        }

        // ------------------------------------------------------------------ The transcript

        /// <summary>A word of one tape, at its place in the recording.</summary>
        static void Keep(SpokenWord word, Tape tape, List<SpokenWord> heard)
        {
            if (word.Text.Length == 0) return;
            tape.ToSource(word);
            // Nobody says a word before the one that comes ahead of it.
            if (heard.Count > 0) word.Start = Math.Max(word.Start, heard[heard.Count - 1].Start);
            word.End = Math.Max(word.End, word.Start);
            heard.Add(word);
        }

        static void Fill(Transcript transcript, List<SpokenWord> words, List<Passage> parts)
        {
            foreach (Passage p in parts) transcript.Covered.Add(new Passage { Start = Math.Round(p.Start, 3), End = Math.Round(p.End, 3) });
            int part = 0;
            foreach (SpokenWord w in words)
            {
                // What was cut out belongs to no word: it must not come back together with one.
                while (part + 1 < parts.Count && parts[part].End <= w.Middle) part++;
                w.From = Math.Max(w.From.Value, Math.Min(w.Start, Math.Round(parts[part].Start, 3)));
                w.To = Math.Min(w.To.Value, Math.Max(w.End, Math.Round(parts[part].End, 3)));
            }
            for (int i = 0; i < words.Count; )
            {
                int end = i + 1;
                while (end < words.Count && words[end].Sentence == words[i].Sentence) end++;
                Divide(words.GetRange(i, end - i), transcript.Sentences);
                i = end;
            }
            transcript.WasRead();
        }

        /// <summary>Long sentences are divided at their longest pauses, near the middle if there is none.</summary>
        static void Divide(List<SpokenWord> words, List<SpokenSentence> sentences)
        {
            if (words.Count <= LongestSentence)
            {
                sentences.Add(new SpokenSentence { Words = words });
                return;
            }
            int best = 0;
            double highest = double.NegativeInfinity, middle = words.Count / 2.0;
            for (int i = 5; i <= words.Count - 5; i++)
            {
                double value = words[i].Start - words[i - 1].End + 0.3 * (1 - Math.Abs(i - middle) / middle);
                if (value <= highest) continue;
                highest = value;
                best = i;
            }
            Divide(words.GetRange(0, best), sentences);
            Divide(words.GetRange(best, words.Count - best), sentences);
        }
    }
}
