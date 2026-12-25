using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Kadraj.App;
using Kadraj.Models;
using Kadraj.Speech;

namespace Kadraj.Editor
{
    /// <summary>
    /// The text of a recording in its editor: has it written down in the background, takes care of its file, and knows which
    /// of its words the video has right now. Thread of the interface.
    /// </summary>
    sealed class Transcription : IDisposable
    {
        /// <summary>Seconds. Shorter parts that nobody has listened to are not worth a word.</summary>
        const double Shortest = 1;

        readonly EditorModel model;
        readonly string path;
        Job<SpeechResult> job;
        bool isUnsaved, isDisposed, isRest;
        WiroKey used;
        string problem;

        Project seen;
        SpokenText seenText;
        bool[] kept;
        string[] texts;
        List<Passage> missing;

        /// <summary>Another text, or news about the one that is being made.</summary>
        public event Action Changed;

        public Transcription(EditorModel model)
        {
            this.model = model;
            path = Path.Combine(model.Folder, Project.TranscriptFileName);
        }

        // ------------------------------------------------------------------ The text

        /// <summary>Null: nobody had it written down yet.</summary>
        public SpokenText Spoken { get { return model.Events.Spoken; } }

        /// <summary>It was written down, but its file could not be opened. Another text would take its place: nobody shall pay for that.</summary>
        public bool IsBusy { get { return model.Events.IsTextBusy; } }

        /// <summary>Whoever had the file may have finished.</summary>
        public void Reload()
        {
            if (!IsBusy) return;
            model.Events.LoadText(model.Project, model.Folder);
            if (Spoken != null)
            {
                News = "";
                model.ShowText();
            }
            Tell();
        }

        /// <summary>For each item of the text whether it is in the video. Another array whenever it is something else.</summary>
        public bool[] Kept
        {
            get
            {
                Look();
                return kept;
            }
        }

        /// <summary>What is shown for each word, with the corrections. Another array whenever it is something else.</summary>
        public string[] Texts
        {
            get
            {
                Look();
                return texts;
            }
        }

        /// <summary>Parts of the video that nobody has listened to: they had been cut out when the text was made.</summary>
        public List<Passage> Missing
        {
            get
            {
                Look();
                return missing;
            }
        }

        void Look()
        {
            Project p = model.Project;
            SpokenText text = Spoken;
            if (seen == p && seenText == text) return;
            bool isOther = seenText != text || seen == null;
            if (isOther || !Json.Same(seen.Clips, p.Clips))
            {
                kept = text == null ? new bool[0] : text.Kept(p.Clips);
                missing = text == null ? new List<Passage>() : Passage.Without(Passage.Of(p.Clips), text.Transcript.Covered).FindAll(delegate(Passage m) { return m.Length >= Shortest; });
            }
            if (isOther || !Json.Same(seen.Corrections, p.Corrections)) texts = text == null ? new string[0] : text.Texts(p.Corrections);
            seen = p;
            seenText = text;
        }

        // ------------------------------------------------------------------ Writing it down

        public bool IsRunning { get { return job != null; } }
        /// <summary>See Recognizer: what is being done, and how much of that is done (0 ... 1).</summary>
        public int Stage { get { return job == null ? 0 : job.Stage; } }
        public double Progress { get { return job == null ? 0 : job.Progress; } }

        /// <summary>For the user: why the last attempt has led to nothing; null if there is nothing to say. Another key may fare better.</summary>
        public string Problem { get { return used == WiroAccount.Key ? problem : null; } }
        /// <summary>What they can do about it</summary>
        public WiroProblem Cause { get; private set; }
        /// <summary>What the last attempt has cost, US dollars; 0 = there was none since the editor was opened.</summary>
        public double Cost { get; private set; }
        /// <summary>What the last text was like, for the user.</summary>
        public string News { get; private set; }

        /// <summary>This computer does it by itself, or did the last time.</summary>
        public bool IsHere { get; private set; }
        /// <summary>For that it had to fetch something first.</summary>
        public bool Fetches { get; private set; }

        /// <summary>Begins: on this computer if it knows the language, otherwise at Wiro with the key that is connected.</summary>
        /// <param name="language">"tr" ..., or "auto"</param>
        /// <param name="parts">What to listen to</param>
        public void Start(string language, string terms, List<Passage> parts)
        {
            Project p = model.Project;
            WiroKey key = WiroAccount.Key;
            SpeechModel own = SpeechModel.For(language);
            if (IsRunning || isDisposed || model.IsDeleted || own == null && key == null || !p.HasMicAudio || IsBusy) return;
            isRest = Spoken != null && parts == Missing;
            SpeechOrder order = new SpeechOrder { File = Path.Combine(model.Folder, p.Camera.File), Duration = p.Duration, Parts = parts, Language = language, Terms = terms, Model = own, Key = own == null ? key : null, IsRest = isRest };
            IsHere = own != null;
            Fetches = own != null && !own.IsHere;
            problem = null;
            used = key;
            WiroAccount.Begins();
            job = new Job<SpeechResult>("Speech", (cancel, progress) => Recognizer.Run(order, cancel, progress), Finish, result => TakeLate(result, order));
            job.Changed += Tell;
            Tell();
        }

        void Finish(SpeechResult result, Exception e)
        {
            job = null;
            if (result != null) e = result.Trouble;
            WiroException refusal = e as WiroException;
            Cause = refusal == null ? WiroProblem.Other : refusal.Problem;
            Cost = result != null ? result.Cost : refusal != null ? refusal.Cost : 0;
            if (e != null)
            {
                if (refusal == null && !(e is UserException)) CrashLog.Write(e);
                problem = refusal != null ? refusal.Message : UserException.Describe(e, Text.Get("Konuşma yazıya dökülemedi."));
            }
            if (result == null)
            {
                problem += WiroAccount.Spent(Cost);
                if (!IsHere) WiroAccount.WasUsed();
            }
            else
            {
                if (!IsHere) WiroAccount.HasSent(used, result.MayDelete);
                if (result.Transcript.Words.Length > 0 || isRest) Keep(result);
                else problem = (problem ?? Text.Get(model.Project.Screen.IsFilm ? "Bu videoda konuşma duyulmadı." : "Bu kayıtta konuşma duyulmadı. Doğru mikrofonla kaydettiğinden emin ol.")) + WiroAccount.Spent(Cost) + WiroAccount.Leftovers(result.LeftFiles, result.MayDelete);
            }
            Tell();
        }

        /// <summary>
        /// It was too late to cancel it: nobody shall pay twice for the same text. But it does not take the place of one that is
        /// there. Whoever has changed their mind keeps that, and no undo could bring it back.
        /// </summary>
        void TakeLate(SpeechResult result, SpeechOrder order)
        {
            // What this computer has done costs nothing, so nobody has to be given what they did not want any more.
            if (order.Model != null) return;
            WiroAccount.HasSent(order.Key, result.MayDelete);
            if (isDisposed || model.IsDeleted || !order.IsRest && (Spoken != null || result.Transcript.Words.Length == 0))
            {
                WiroAccount.HasGivenUp(result.Cost, result.LeftFiles, result.MayDelete);
                return;
            }
            Keep(result);
            Tell();
        }

        void Keep(SpeechResult result)
        {
            News = (result.Trouble != null ? (Text.Get("Kaydın sonu yazıya dökülemedi.") + " " + result.Trouble.Message).Trim()
                : result.Transcript.Words.Length > 0 ? Text.Get("Konuşma yazıya döküldü.") : Text.Get("Eksik bölümlerde konuşma duyulmadı."))
                + WiroAccount.Spent(result.Cost) + WiroAccount.Leftovers(result.LeftFiles, result.MayDelete);
            Take(result.Transcript);
        }

        void Take(Transcript made)
        {
            // A correction that is being written still belongs to the old text, and goes over to the new one like the others.
            model.WillReplaceText();
            if (Spoken != null) made.Complete(Spoken.Transcript);
            model.Events.Spoken = new SpokenText(made, model.Project.Duration);
            isUnsaved = true;
            model.TakeText();
        }

        /// <summary>Wiro is told to stop too, as soon as it can be reached.</summary>
        public void Cancel()
        {
            if (job == null) return;
            job.Cancel();
            job = null;
            Tell();
        }

        /// <summary>Null, or why the text could not be written into the folder of the recording.</summary>
        public Exception Save()
        {
            if (!isUnsaved) return null;
            try
            {
                Spoken.Transcript.Save(path);
                isUnsaved = false;
                return null;
            }
            catch (IOException e)
            {
                return e;
            }
            catch (UnauthorizedAccessException e)
            {
                return e;
            }
        }

        void Tell()
        {
            if (Changed != null) Changed();
        }

        // ------------------------------------------------------------------ For pictures of the page (tests)

        /// <summary>Another text, or none. It belongs to no file, and nothing is written into the folder of the recording.</summary>
        /// <param name="news">What is said about it</param>
        internal void Pretend(SpokenText text, string news = "")
        {
            News = news;
            model.Events.Spoken = text;
            model.ShowText();
            Tell();
        }

        /// <summary>A job that only says how far it is, until it is cancelled. Wiro hears nothing of it.</summary>
        internal void Pretend(int stage, double progress)
        {
            job = new Job<SpeechResult>("Speech", delegate(CancellationToken cancel, Action<int, double> tell)
            {
                tell(stage, progress);
                cancel.WaitHandle.WaitOne();
                return null;
            }, Finish);
            job.Changed += Tell;
            Tell();
        }

        /// <summary>Why nothing has come of it; null: nobody has tried.</summary>
        internal void Pretend(string trouble, WiroProblem cause)
        {
            used = WiroAccount.Key;
            problem = trouble;
            Cause = cause;
            Tell();
        }

        /// <summary>Returns once the files of the recording are closed. If Wiro is at work they are only open in the beginning.</summary>
        public void Dispose()
        {
            isDisposed = true;
            if (job == null) return;
            Job ending = job;
            job.Cancel();
            job = null;
            if (IsHere || ending.Stage == Recognizer.Preparing) ending.Wait(3000);
        }
    }
}
