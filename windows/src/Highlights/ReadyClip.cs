using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Kadraj.App;
using Kadraj.Claude;
using Kadraj.Editor;
using Kadraj.Library;
using Kadraj.Models;
using Kadraj.Rendering;
using Kadraj.Speech;

namespace Kadraj.Highlights
{
    /// <summary>
    /// A clip that nobody has to do anything for: the best moment of a recording, upright, with subtitles. All of it happens on
    /// this computer. The recording stays as it is.
    /// </summary>
    sealed class ReadyClip
    {
        /// <summary>What is being done</summary>
        public const int Looking = 0, Fetching = 1, Listening = 2, Making = 3;
        /// <summary>A recording in which nothing stands out is a clip itself if it is not longer than this. / A shorter moment is none (seconds).</summary>
        const double Whole = 60, Least = 2;

        /// <summary>Null: there is no further moment.</summary>
        public Project Clip;
        /// <summary>Why it has no subtitles, for the user; null = it has</summary>
        public string Without;

        /// <summary>What has to be known before the work begins. Thread of the interface.</summary>
        public sealed class Order
        {
            readonly Project recording;
            readonly string folder, root, place;
            readonly Guid id = Guid.NewGuid();
            readonly List<string> names;
            readonly SpokenText spoken;
            readonly SubtitleDesign design;
            readonly SpeechModel model;
            /// <summary>Clips that were made of it before</summary>
            readonly List<Project> earlier;

            public Order(EditorModel editor, SubtitleDesign design)
            {
                ProjectStore store = ProjectStore.Shared;
                recording = Json.Copy(editor.Project);
                folder = editor.Folder;
                root = store.Root;
                place = store.FolderOf(id);
                names = store.Projects.ConvertAll(p => p.Name);
                spoken = editor.Speech.Spoken;
                this.design = design;
                model = SpeechModel.For(LanguageOf(editor));
                earlier = store.Projects.FindAll(p => HighlightClips.IsOfSameFilm(p, recording)).ConvertAll(p => Json.Copy(p));
            }

            /// <summary>For an MTA thread. Throws UserException with a message for the user.</summary>
            public ReadyClip Make(CancellationToken cancel, Action<int, double> tell)
            {
                tell(Looking, 0);
                HighlightReport report = HighlightNotes.Load(folder, recording)
                    ?? HighlightFinder.Report(RecordingPulse.Of(recording, RecordingEvents.Of(recording, folder), folder, done => tell(Looking, done), cancel));
                List<Highlight> moments = report.Moments.FindAll(h => HighlightClips.Left(recording, h) >= Least);
                double length = recording.Clips.Sum(c => c.OutputDuration);
                if (moments.Count == 0 && length >= Least && length <= Whole) moments.Add(new Highlight { Until = recording.Duration, Best = recording.Duration / 2 });
                List<double> made = earlier.ConvertAll(p => HighlightClips.MiddleOf(p, recording, moments)).FindAll(at => at.HasValue).ConvertAll(at => at.Value);
                Highlight best = moments.Find(h => !made.Exists(at => at >= h.From && at <= h.Until));
                if (best == null) return new ReadyClip();

                bool isUpright = Arrangement.IsWide(recording);
                Project clip = HighlightClips.Of(recording, new[] { best }, isUpright ? ClipShape.Upright : ClipShape.Same);
                clip.Id = id;
                clip.CreatedAt = Timestamp.Now;
                clip.Name = Versions.FreeName(names, HighlightClips.NameOf(recording, moments.IndexOf(best) + 1, isUpright));
                ReadyClip ready = new ReadyClip { Clip = clip };
                Transcript text = Text(clip, ready, cancel, tell);
                clip.Subtitles.Visible = false;
                if (ready.Without == null)
                {
                    design.ApplyTo(clip.Subtitles);
                    SubtitlePage.SetVisible(clip, true);
                }

                tell(Making, 0);
                cancel.ThrowIfCancellationRequested();
                Versions.Make(root, place, folder, clip, null);
                if (text != null) text.Save(Path.Combine(place, Project.TranscriptFileName));
                Versions.DrawThumbnail(clip, RecordingEvents.Of(clip, place), place, best.Best);
                return ready;
            }

            /// <summary>What is said in the clip. Null: nothing new, because there is no speech or it was written down before.</summary>
            Transcript Text(Project clip, ReadyClip ready, CancellationToken cancel, Action<int, double> tell)
            {
                if (!clip.HasMicAudio)
                {
                    ready.Without = App.Text.Get("Bu kayıtta mikrofon sesi yok, o yüzden altyazı koymadım.");
                    return null;
                }
                List<Passage> parts = Passage.Of(clip.Clips);
                Transcript known = spoken != null ? spoken.Transcript : null, made = null;
                List<Passage> missing = known == null ? parts : Passage.Without(parts, known.Covered).FindAll(p => p.Length >= 1);
                if (missing.Count > 0 && model != null && (known == null || known.Language == model.Language || known.Language.Length == 0))
                    try
                    {
                        made = Recognizer.Run(new SpeechOrder { File = Path.Combine(folder, clip.Camera.File), Duration = clip.Duration, Parts = missing, Model = model, IsRest = true }, cancel,
                            (stage, done) => tell(stage == Recognizer.Fetching ? Fetching : Listening, stage == Recognizer.Preparing ? 0 : done));
                        if (known != null) made.Complete(known);
                    }
                    catch (UserException e)
                    {
                        // A clip without subtitles is better than none.
                        ready.Without = App.Text.Get("Altyazı koyamadım.") + " " + e.Message;
                        return null;
                    }
                else if (missing.Count > 0 && known == null)
                {
                    ready.Without = App.Text.Get("Bu bilgisayar bu dildeki konuşmayı yazıya dökemiyor, o yüzden altyazı koymadım.");
                    return null;
                }
                bool isSpoken = (made ?? known).Words.Any(w => parts.Exists(p => w.Middle >= p.Start && w.Middle < p.End));
                if (!isSpoken) ready.Without = App.Text.Get("Bu anda konuşma yok, o yüzden altyazı koymadım.");
                return made;
            }
        }

        /// <summary>That of the text, or the one that was chosen for others, or that of the user.</summary>
        public static string LanguageOf(EditorModel editor)
        {
            if (editor.Speech.Spoken != null && editor.Speech.Spoken.Transcript.Language.Length > 0) return editor.Speech.Spoken.Transcript.Language;
            string chosen = Settings.Shared.SpeechLanguage;
            return chosen.Length > 0 && chosen != "auto" ? chosen : Text.IsTurkish ? "tr" : Text.Culture.TwoLetterISOLanguageName;
        }
    }
}
