using System;
using System.Collections.Generic;
using System.IO;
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
        bool isUnsaved, isDisposed;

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

        /// <summary>For the user: why the last attempt has led to nothing; null if there is nothing to say.</summary>
        public string Problem { get; private set; }
        /// <summary>What they can do about it</summary>
        public WiroProblem Cause { get; private set; }
        /// <summary>What the last text has cost, US dollars; 0 = none was made since the editor was opened.</summary>
        public double Cost { get; private set; }

        /// <summary>Begins, with the key that is connected.</summary>
        /// <param name="language">"tr" ..., or "auto"</param>
        /// <param name="parts">What to listen to</param>
        public void Start(string language, string terms, List<Passage> parts)
        {
            Project p = model.Project;
            WiroKey key = WiroAccount.Key;
            if (IsRunning || isDisposed || model.IsDeleted || key == null || !p.HasMicAudio) return;
            SpeechOrder order = new SpeechOrder { File = Path.Combine(model.Folder, p.Camera.File), Duration = p.Duration, Parts = parts, Language = language, Terms = terms, Key = key };
            Problem = null;
            job = new Job<SpeechResult>("Speech", (cancel, progress) => Recognizer.Run(order, cancel, progress), Finish);
            job.Changed += Tell;
            Tell();
        }

        void Finish(SpeechResult result, Exception problem)
        {
            job = null;
            WiroException refusal = problem as WiroException;
            Cause = refusal == null ? WiroProblem.Other : refusal.Problem;
            if (problem != null)
            {
                if (refusal == null && !(problem is UserException)) CrashLog.Write(problem);
                Problem = refusal != null ? refusal.Message : UserException.Describe(problem, Text.Get("Konuşma yazıya dökülemedi."));
            }
            else
            {
                Cost = result.Cost;
                WiroAccount.HasSent(result.LeftFiles);
                if (result.Transcript.Words.Length > 0) Take(result.Transcript);
                else Problem = Text.Get("Bu kayıtta konuşma duyulmadı. Kayıttaki mikrofonun doğru mikrofon olduğundan emin ol.");
            }
            Tell();
        }

        void Take(Transcript made)
        {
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

        /// <summary>Returns once the files of the recording are closed. They are only open in the beginning.</summary>
        public void Dispose()
        {
            isDisposed = true;
            if (job == null) return;
            Job ending = job;
            job.Cancel();
            job = null;
            if (ending.Stage == Recognizer.Preparing) ending.Wait(3000);
        }
    }
}
