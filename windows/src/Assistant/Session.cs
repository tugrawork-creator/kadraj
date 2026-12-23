using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using Kadraj.App;
using Kadraj.Claude;
using Kadraj.Models;

namespace Kadraj.Assistant
{
    /// <summary>What has come of a wish</summary>
    sealed class Finding
    {
        /// <summary>The edit it began with, and what became of it; the latter is null if nothing was changed.</summary>
        public Project Before, Edited;
        public readonly List<ClipIdea> Clips = new List<ClipIdea>();
        /// <summary>What the model says about it</summary>
        public string Words = "";
        /// <summary>It did not come to an end by itself.</summary>
        public bool IsCutShort;
    }

    /// <summary>
    /// One recording, one model, and everything they have said to each other. So the next wish may be "a little shorter".
    /// Any thread but that of the interface, one wish at a time.
    /// </summary>
    sealed class Session : IDisposable
    {
        /// <summary>So many times a model may use its tools for one wish.</summary>
        const int MostSteps = 30;
        /// <summary>So much may go for one wish (US dollars), and so long may it take (minutes). Whoever needs more goes round in circles.</summary>
        public const double MostCost = 1;
        const double Longest = 20;

        readonly Workbench bench;
        readonly Talk talk;
        public readonly Way Way;
        /// <summary>The edit that the model knows, without what is no business of its</summary>
        Project known;
        volatile bool isSpent;

        public Session(Way way, Talk talk, string folder, RecordingEvents events)
        {
            Way = way;
            this.talk = talk;
            bench = new Workbench(folder, events);
        }

        public Mind Mind { get { return talk.Mind; } }
        /// <summary>US dollars so far; 0 if nothing extra is to be paid</summary>
        public double Cost { get { return talk.Cost; } }
        /// <summary>Nothing more can be said here: the next wish begins a new one.</summary>
        public bool IsOver { get { return isSpent || talk.IsBroken; } }

        public void Dispose()
        {
            isSpent = true;
            bench.Dispose();
        }

        /// <summary>Whether two edits are the same for whoever looks at the video. The name and how it is exported do not count.</summary>
        public static bool IsSame(Project a, Project b)
        {
            Project c = Json.Copy(a);
            c.Name = b.Name;
            c.Export = b.Export;
            return Json.Same(c, b);
        }

        /// <summary>Everything that a model can change, so that nothing else goes with it.</summary>
        public static void Take(Project from, Project to)
        {
            Project copy = Json.Copy(from);
            to.Clips = copy.Clips;
            to.Zooms = copy.Zooms;
            to.Masks = copy.Masks;
            to.Layouts = copy.Layouts;
            to.Crop = copy.Crop;
            to.Face = copy.Face;
            to.Character = copy.Character;
            to.Style = copy.Style;
            to.CameraStyle = copy.CameraStyle;
            to.CursorStyle = copy.CursorStyle;
            to.KeyStyle = copy.KeyStyle;
            to.Subtitles = copy.Subtitles;
            to.ZoomSettings = copy.ZoomSettings;
            to.Audio = copy.Audio;
        }

        /// <summary>
        /// Does what the user wishes for. Throws what is said to them when it was not possible; then nothing has changed.
        /// </summary>
        /// <param name="wish">In words that the model understands</param>
        /// <param name="tell">What it is doing, and how much of that is done (0 ... 1; NaN = nobody knows)</param>
        /// <param name="writes">What it is writing to the user</param>
        public Finding Fulfil(string wish, Project now, Action<Doing, double> tell, Action<string> writes, CancellationToken cancel)
        {
            bench.Begin(now);
            string news = "";
            if (known == null) news = "The recording:\n<recording>\n" + bench.Read(done => tell(Doing.Listening, done), cancel) + "</recording>\n\n";
            else if (!IsSame(known, now)) news = "The user has changed the edit since. It is now:\n" + bench.Edit() + "\n";
            talk.Say(news + "The user wishes: " + wish + "\n\nWrite to them in " + (Text.IsTurkish ? "Turkish, like to a friend (\"sen\")" : "the language of their wish, English if there is none") + ".");

            Finding finding = new Finding { Before = now };
            double paid = talk.Cost;
            Stopwatch clock = Stopwatch.StartNew();
            for (int step = 1; ; step++)
            {
                tell(Doing.Thinking, double.NaN);
                Reply reply = talk.Ask(writes, cancel);
                if (reply.Words.Length > 0) finding.Words = reply.Words;
                if (reply.End == ReplyEnd.Refused)
                    throw new UserException(Text.Format("%@ bunu yapmak istemedi. İsteğini başka sözlerle yazmayı dene.", talk.Mind.Name));
                if (reply.End == ReplyEnd.Cut)
                    throw new UserException(Text.Format("%@ yanıtını yarıda kesti. Daha küçük bir istekle yeniden dene.", talk.Mind.Name));
                if (reply.End == ReplyEnd.Done) break;

                double share = Math.Max((talk.Cost - paid) / MostCost, Math.Max(step / (double)MostSteps, clock.Elapsed.TotalMinutes / Longest));
                List<Outcome> outcomes = new List<Outcome>();
                foreach (Call call in reply.Calls)
                {
                    cancel.ThrowIfCancellationRequested();
                    Doing doing = Workbench.Of(call.Name);
                    tell(doing, double.NaN);
                    outcomes.Add(bench.Do(call, done => tell(doing, done), cancel));
                }
                if (share >= 1)
                {
                    // What is there already is shown: it has been paid for.
                    isSpent = finding.IsCutShort = true;
                    break;
                }
                if (share >= 0.75) outcomes[outcomes.Count - 1].Words += "\n\nThere is room for only a few more steps: finish now, and write to the user.";
                talk.Give(outcomes);
            }
            if (bench.HasChanged && !IsSame(bench.Draft, now)) finding.Edited = Json.Copy(bench.Draft);
            finding.Clips.AddRange(bench.Clips);
            known = Json.Copy(bench.Draft);
            return finding;
        }
    }
}
