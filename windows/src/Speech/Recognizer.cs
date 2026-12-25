using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using Kadraj.App;
using Kadraj.Models;
using Kadraj.Rendering;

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
        /// <summary>"tr" ..., or "auto"</summary>
        public string Language;
        /// <summary>Names and words that are hard to guess, separated by commas</summary>
        public string Terms;
        /// <summary>This computer does it by itself; null = Wiro does, with the key</summary>
        public SpeechModel Model;
        public WiroKey Key;
        /// <summary>Only what a text does not have yet is asked for: that nobody speaks there is an answer too.</summary>
        public bool IsRest;
    }

    sealed class SpeechResult
    {
        public Transcript Transcript;
        /// <summary>US dollars</summary>
        public double Cost;
        /// <summary>The sound could not be deleted, so it stays at Wiro for a month.</summary>
        public bool LeftFiles;
        /// <summary>Whether the key may delete it; null = that was not seen this time.</summary>
        public bool? MayDelete;
        /// <summary>Why the end of a long recording is missing; null = it is not. Its message is empty if somebody has stopped it.</summary>
        public WiroException Trouble;
    }

    /// <summary>
    /// Writes down what is said in a recording. This computer does it by itself, and nothing leaves it. For the languages that it
    /// does not know, the sound of the microphone goes to a recognition at wiro.ai if the user has an account there. In both cases
    /// the sound tells where the words really begin and end. The same steps as on the Mac (Recognizer.swift).
    /// </summary>
    static class Recognizer
    {
        public const int Preparing = 0, Sending = 1, Waiting = 2, Recognizing = 3, Fetching = 4;

        const string Model = "nvidia/nemotron-3-5-transcribe-30b-a4b";
        /// <summary>US dollars for a second of sound</summary>
        public const double Price = 0.00004;
        /// <summary>Seconds. Wiro cuts off what is behind an hour.</summary>
        public static double Longest = 3500;        // the tests have no recording like that
        /// <summary>How loud speech should be, and how much louder it is made at most (dB).</summary>
        const double Loudness = -20, MostGain = 24;
        /// <summary>The same for the ear of this computer. It has no limit, but it does not hear what is very quiet.</summary>
        const double LoudnessHere = -14, MostGainHere = 46;
        /// <summary>What it listens to at once (seconds), and the silence around that (steps)</summary>
        const double LongestPiece = 20, ShortestPiece = 6;
        const int Beside = 80;
        /// <summary>Whoever is silent for so long begins another sentence (seconds).</summary>
        const double Rest = 1.2;
        /// <summary>Longer sentences (words) are divided: nobody finds anything in them.</summary>
        const int LongestSentence = 40;

        /// <summary>
        /// Small accounts may have one task at a time. Whoever waits here does not send the whole sound only to be refused.
        /// </summary>
        static readonly SemaphoreSlim Turn = new SemaphoreSlim(1);

        /// <summary>The languages that it knows, as their two letters. Thai is missing: no times for its words.</summary>
        public static readonly string[] Languages =
        {
            "ar", "bg", "bn", "cs", "da", "de", "el", "en", "es", "et", "fi", "fr", "he", "hi", "hr", "hu", "id", "it", "ja", "ko", "lt", "lv",
            "mr", "mt", "nl", "pl", "pt", "ro", "ru", "sk", "sl", "sv", "ta", "te", "tl", "tr", "uk", "vi", "zh",
        };

        /// <summary>About what it will cost (US dollars).</summary>
        public static double CostOf(List<Passage> parts)
        {
            return new Tape(parts, int.MaxValue).Length * SpeechSound.Step * Price;
        }

        /// <summary>For an MTA thread. Throws WiroException and UserException with messages for the user.</summary>
        public static SpeechResult Run(SpeechOrder order, CancellationToken cancel, Action<int, double> progress)
        {
            return order.Model != null ? RunHere(order, cancel, progress) : RunAtWiro(order, cancel, progress);
        }

        // ------------------------------------------------------------------ On this computer

        static SpeechResult RunHere(SpeechOrder order, CancellationToken cancel, Action<int, double> progress)
        {
            SpeechResult result = new SpeechResult { Transcript = new Transcript { Language = order.Model.Language, Engine = "kadraj" } };
            order.Model.Fetch(cancel, delegate(double done) { progress(Fetching, done); });
            List<SpokenWord> heard = new List<SpokenWord>();
            WordTimes times;
            using (SpeechSound sound = new SpeechSound(order.File, order.Duration, order.Parts))
            {
                float[] power = sound.Listen(cancel, delegate(double done) { progress(Preparing, done); });
                times = new WordTimes(power, order.Duration);
                if (times.IsSilent && !order.IsRest) throw new UserException(Text.Get("Bu kayıtta hiç ses duyulmuyor."));
                Tape all = new Tape(times.IsSilent ? new List<Passage>() : times.Spoken(order.Parts), sound.Steps);
                if (all.Length > 0)
                {
                    double gain = Math.Pow(10, Math.Min(LoudnessHere - times.Speech, MostGainHere) / 20), done = 0;
                    progress(Recognizing, 0);
                    using (Listener listener = new Listener(order.Model.Folder, cancel))
                        foreach (Tape t in all.Split(power, (int)(LongestPiece / SpeechSound.Step), (int)(ShortestPiece / SpeechSound.Step)))
                        {
                            cancel.ThrowIfCancellationRequested();
                            foreach (EarWord w in Hear(listener, sound.Samples(t, gain, Beside), order.Model, done == 0, cancel))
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
            Fill(result.Transcript, times.Arrange(heard), order.Parts);
            return result;
        }

        static List<EarWord> Hear(Listener listener, float[] samples, SpeechModel model, bool isFirst, CancellationToken cancel)
        {
            try
            {
                return listener.Listen(samples);
            }
            catch (IOException)
            {
                cancel.ThrowIfCancellationRequested();
                // It did not even begin: perhaps its files are damaged.
                if (isFirst) model.Forget();
                throw new UserException(Text.Get(isFirst ? "Konuşma tanıma başlayamadı. Yeniden denersen konuşma dosyası baştan iner. Yine olmazsa bu bilgisayarın Windows'u onu çalıştıramıyor demektir."
                    : "Konuşma tanıma yarıda kaldı. Yeniden dene; bellek azsa önce büyük programları kapat."));
            }
        }

        /// <summary>A full stop, unless a small letter follows ("3. sırada"), or a long silence.</summary>
        static bool IsEnd(SpokenWord word, SpokenWord next)
        {
            string text = word.Text.TrimEnd('"', '”', '’', '\'', ')');
            return next.Start - word.End >= Rest || text.Length > 0 && ".?!…".IndexOf(text[text.Length - 1]) >= 0 && !char.IsLower(next.Text[0]);
        }

        // ------------------------------------------------------------------ At Wiro

        static SpeechResult RunAtWiro(SpeechOrder order, CancellationToken cancel, Action<int, double> progress)
        {
            SpeechResult result = new SpeechResult { Transcript = new Transcript { Language = order.Language == "auto" ? "" : order.Language, Engine = "wiro" } };
            WordTimes times;
            List<Tape> tapes;
            List<string> files = new List<string>();
            List<SpokenWord> heard = new List<SpokenWord>();
            List<Passage> covered = order.Parts;
            CleanUp();
            try
            {
                // The recording is needed only here: its folder may be moved while Wiro is at work.
                using (SpeechSound sound = new SpeechSound(order.File, order.Duration, order.Parts))
                {
                    float[] power = sound.Listen(cancel, delegate(double done) { progress(Preparing, done / 2); });
                    times = new WordTimes(power, order.Duration);
                    if (times.IsSilent)
                    {
                        if (!order.IsRest) throw new UserException(Text.Get("Bu kayıtta hiç ses duyulmuyor."));
                        Fill(result.Transcript, heard, covered);
                        return result;
                    }
                    double gain = Math.Pow(10, Maths.Clamp(Loudness - times.Speech, 0, MostGain) / 20);
                    tapes = new Tape(order.Parts, sound.Steps).Split(power, (int)(Longest / SpeechSound.Step));
                    foreach (Tape t in tapes)
                    {
                        files.Add(Path.Combine(Path.GetTempPath(), "Kadraj-" + Guid.NewGuid().ToString("N") + ".m4a"));
                        double before = files.Count - 1;
                        sound.Write(files[files.Count - 1], t, gain, cancel, delegate(double done) { progress(Preparing, 0.5 + (before + done) / tapes.Count / 2); });
                    }
                }
                for (int i = 0; i < tapes.Count; i++)
                {
                    int n = i;
                    bool isMine = false;
                    try
                    {
                        if (!Turn.Wait(0))
                        {
                            progress(Waiting, 0);
                            Turn.Wait(cancel);
                        }
                        isMine = true;
                        Collect(Send(order, files[i], result, cancel, delegate(int stage, double done) { progress(stage, (n + done) / tapes.Count); }), tapes[i], heard);
                    }
                    catch (Exception e)
                    {
                        WiroException told = e as WiroException;
                        if (i == 0)
                        {
                            if (told != null) told.Cost = result.Cost;
                            throw;
                        }
                        // What was written down before has been paid for, also if somebody stops the rest. That stays missing and can be asked for alone.
                        bool isStopped = e is OperationCanceledException;
                        if (told == null && !isStopped) CrashLog.Write(e);
                        result.Trouble = told ?? new WiroException(WiroProblem.Other, isStopped ? "" : UserException.Describe(e, Text.Get("Konuşma yazıya dökülemedi.")));
                        List<Passage> done = new List<Passage>();
                        foreach (Tape t in tapes.GetRange(0, i)) done.AddRange(t.Parts);
                        covered = Passage.Without(order.Parts, Passage.Without(order.Parts, done));
                        break;
                    }
                    finally
                    {
                        if (isMine) Turn.Release();
                    }
                }
            }
            finally
            {
                foreach (string f in files) Delete(f);
            }
            Fill(result.Transcript, times.Arrange(heard), covered);
            return result;
        }

        /// <summary>The same with a sound and answers that somebody made up. For comparing both versions of Kadraj.</summary>
        /// <param name="longest">Of a tape, in steps</param>
        public static Transcript Rehearse(float[] power, double duration, List<Passage> parts, int longest, List<string> answers)
        {
            Transcript transcript = new Transcript();
            WordTimes times = new WordTimes(power, duration);
            List<SpokenWord> heard = new List<SpokenWord>();
            List<Tape> tapes = new Tape(parts, power.Length).Split(power, longest);
            for (int i = 0; i < tapes.Count && i < answers.Count; i++) Collect(Read(answers[i]).Segments, tapes[i], heard);
            Fill(transcript, times.Arrange(heard), parts);
            return transcript;
        }

        // ------------------------------------------------------------------ The service

        sealed class Answer : Model
        {
            public string Language = "";
            /// <summary>Empty if nobody has said anything. Without it this is something else.</summary>
            [Required] public List<Sentence> Segments = new List<Sentence>();
        }

        sealed class HeardWord : Model
        {
            public string Text = "";
            public double? Start, End;
        }

        sealed class Sentence : Model
        {
            public string Text = "";
            public double? Start, End;
            public List<HeardWord> Words = new List<HeardWord>();

            /// <summary>Words without times share what is between their neighbours, the longer ones get more of it.</summary>
            public List<SpokenWord> ToWords()
            {
                if (Words.Count == 0) foreach (string w in Text.Split(new char[] { ' ', '\n' }, StringSplitOptions.RemoveEmptyEntries)) Words.Add(new HeardWord { Text = w });
                Words.RemoveAll(delegate(HeardWord w) { return (w.Text = Transcript.Clean(w.Text)).Length == 0; });
                List<SpokenWord> words = new List<SpokenWord>();
                for (int i = 0; i < Words.Count; i++)
                {
                    int next = i;
                    while (next < Words.Count && !Words[next].Start.HasValue) next++;
                    if (next > i)
                    {
                        double from = words.Count > 0 ? words[words.Count - 1].End : Start ?? 0, to = next < Words.Count ? Words[next].Start.Value : End ?? from, all = 0, at = 0;
                        for (int k = i; k < next; k++) all += Words[k].Text.Length;
                        for (int k = i; k < next; k++)
                        {
                            double start = from + Math.Max(0, to - from) * at / all;
                            at += Words[k].Text.Length;
                            words.Add(new SpokenWord { Text = Words[k].Text, Start = start, End = from + Math.Max(0, to - from) * at / all });
                        }
                    }
                    if (next >= Words.Count) break;
                    words.Add(new SpokenWord { Text = Words[next].Text, Start = Words[next].Start.Value, End = Math.Max(Words[next].Start.Value, Words[next].End ?? Words[next].Start.Value) });
                    i = next;
                }
                return words;
            }
        }

        /// <summary>Null: not what was expected</summary>
        static Answer Read(string json)
        {
            try
            {
                return Json.To<Answer>(Json.Parse(json));
            }
            catch (FormatException)
            {
                return null;
            }
        }

        static List<Sentence> Send(SpeechOrder order, string file, SpeechResult result, CancellationToken cancel, Action<int, double> progress)
        {
            // The second one is not cancelled together with this: whoever begins something has to end it.
            WiroClient wiro = new WiroClient(order.Key.Key, order.Key.Secret, cancel), last = new WiroClient(order.Key.Key, order.Key.Secret, CancellationToken.None);
            progress(Sending, 0);
            // "verbatim": also "uh", so that it can be cut out.
            WiroRun run = wiro.Run(Model, new object[]
            {
                "language", order.Language, "wording", "verbatim", "speakerLabels", "false", "contextTerms", Shortened(order.Terms),
            }, "inputAudio", file, delegate(double done) { progress(Sending, done); });
            Delete(file);
            WiroTask task = null;
            Answer answer = null;
            try
            {
                progress(Waiting, 0);
                task = wiro.Wait(run, delegate(WiroTask t) { progress(t.IsWaiting ? Waiting : Recognizing, 0); });
                if (task.HasSucceeded)
                {
                    // It is paid for: whoever does not want to wait any more gets it nevertheless.
                    foreach (WiroTask.File f in task.Files) if (answer == null && f.Name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) answer = Read(Encoding.UTF8.GetString(last.Fetch(f.Address)));
                    if (answer == null) throw WiroClient.Unreadable();
                }
            }
            catch (Exception e)
            {
                WiroException told = e as WiroException;
                // What is ready but cannot be fetched or read stays there: it is paid for, and at wiro.ai it can still be read. But not if nobody wants it any more.
                if (told == null || task == null || cancel.IsCancellationRequested) Job.Finish(delegate { last.Abandon(run); }, 4000);
                cancel.ThrowIfCancellationRequested();
                if (told == null) throw;
                if (task == null) throw new WiroException(told.Problem, told.Message + " " + Text.Get("İş Wiro'da başlamıştı, ücreti alınmış olabilir."));
                result.Cost += task.Cost;
                throw;
            }
            result.Cost += task.Cost;
            WiroProblem? left = last.Delete(run, 5);
            result.LeftFiles |= left.HasValue;
            if (!left.HasValue || left == WiroProblem.Key) result.MayDelete = !left.HasValue;
            if (answer == null) throw new WiroException(WiroProblem.Other, WiroClient.WithReason(Text.Get("Wiro sesi yazıya dökemedi. Bunun için ücret alınmaz."), task.Error));
            if (result.Transcript.Language.Length == 0 && answer.Language.Length >= 2) result.Transcript.Language = answer.Language.Substring(0, 2).ToLowerInvariant();
            return answer.Segments;
        }

        static string Shortened(string terms)
        {
            terms = Transcript.Clean(terms ?? "");
            if (terms.Length <= 1000) return terms;
            int end = terms.LastIndexOf(',', 999);
            return terms.Substring(0, end > 0 ? end : 1000);
        }

        /// <summary>What an earlier Kadraj has left behind because the power failed. Others may be at work right now.</summary>
        static void CleanUp()
        {
            try
            {
                foreach (string f in Directory.GetFiles(Path.GetTempPath(), "Kadraj-" + new string('?', 32) + ".m4a"))
                    if (File.GetLastWriteTimeUtc(f) < DateTime.UtcNow.AddDays(-1)) Delete(f);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        static void Delete(string file)
        {
            try
            {
                File.Delete(file);
            }
            catch (IOException) { }                     // Windows clears that folder from time to time
            catch (UnauthorizedAccessException) { }
        }

        // ------------------------------------------------------------------ The transcript

        /// <summary>The words of one tape, at their places in the recording.</summary>
        static void Collect(List<Sentence> sentences, Tape tape, List<SpokenWord> heard)
        {
            foreach (Sentence s in sentences)
            {
                int number = heard.Count > 0 ? heard[heard.Count - 1].Sentence + 1 : 0;
                foreach (SpokenWord w in s.ToWords())
                {
                    w.Sentence = number;
                    Keep(w, tape, heard);
                }
            }
        }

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
