using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Kadraj.App;
using Kadraj.Assistant;
using Kadraj.Claude;
using Kadraj.Editor;
using Kadraj.Library;
using Kadraj.Models;
using Kadraj.Recorder;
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

        /// <summary>Null: there is no moment, or no further one.</summary>
        public Project Clip;
        /// <summary>If there is no clip: there were moments, but each of them is a clip already.</summary>
        public bool HasAll;
        /// <summary>Kadraj is still looking for what is private in the recording: what it finds from now on is not covered in the clip.</summary>
        public bool IsEarly;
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
            /// <summary>What is covered in the open video: the user goes on editing meanwhile. Any thread.</summary>
            readonly Func<List<Mask>> covers;

            /// <param name="design">Null: the subtitles look like those that are in the video</param>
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
                covers = () => editor.Project.Masks;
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
                bool isUpright = Arrangement.IsWide(recording);
                Highlight best = null;
                Project clip = null;
                string name = null;
                for (int i = 0; best == null && i < moments.Count; i++)
                {
                    Highlight h = moments[i];
                    if (made.Exists(at => at >= h.From && at <= h.Until)) continue;
                    clip = HighlightClips.Of(recording, new[] { h }, isUpright ? ClipShape.Upright : ClipShape.Same);
                    name = HighlightClips.NameOf(recording, i + 1, isUpright);
                    if (!earlier.Exists(p => IsSame(p, clip, name, isUpright))) best = h;
                }
                if (best == null) return new ReadyClip { HasAll = moments.Count > 0 };

                clip.Id = id;
                clip.CreatedAt = Timestamp.Now;
                clip.Name = Versions.FreeName(names, name);
                ReadyClip ready = new ReadyClip { Clip = clip };
                Transcript text = Text(clip, ready, cancel, tell);
                clip.Subtitles.Visible = false;
                if (ready.Without == null)
                {
                    if (design != null) design.ApplyTo(clip.Subtitles);
                    SubtitlePage.SetVisible(clip, true);
                }

                tell(Making, 0);
                cancel.ThrowIfCancellationRequested();
                // Whoever has covered something meanwhile does not want to find it in the clip.
                Session.KeepCovered(clip, covers(), recording.Masks);
                Versions.Make(root, place, folder, clip, null);
                if (text != null) text.Save(Path.Combine(place, Project.TranscriptFileName));
                Versions.DrawThumbnail(clip, RecordingEvents.Of(clip, place), place, best.Best);
                if (cancel.IsCancellationRequested)
                {
                    RecordingFolder.RemoveFolder(place);
                    throw new OperationCanceledException();
                }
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
                    ready.Without = Unknown;
                    return null;
                }
                bool isSpoken = (made ?? known).Words.Any(w => parts.Exists(p => w.Middle >= p.Start && w.Middle < p.End));
                // Where nobody has listened, somebody may speak all the same.
                if (!isSpoken) ready.Without = made == null && missing.Count > 0 ? Unknown : App.Text.Get("Bu anda konuşma yok, o yüzden altyazı koymadım.");
                return made;
            }

            static string Unknown
            {
                get
                {
                    return App.Text.Get(SpeechModel.Languages.Length == 0 ? "Bu Windows'ta konuşma tanıma parçası yok, o yüzden altyazı koymadım."
                        : "Bu bilgisayar bu dildeki konuşmayı yazıya dökemiyor, o yüzden altyazı koymadım. Kayıtta Türkçe ya da İngilizce konuşuluyorsa dili Yazı sekmesinde seç.");
                }
            }
        }

        /// <summary>
        /// HighlightClips.MiddleOf knows no clip that has nearly all of a short recording: it may be a copy. What is made here is
        /// turned as well, or has the name of a moment.
        /// </summary>
        /// <param name="earlier">Of the same film</param>
        /// <param name="name">What the clip would be called</param>
        internal static bool IsSame(Project earlier, Project clip, string name, bool isUpright)
        {
            return Math.Abs(earlier.Clips.Min(c => c.SourceStart) - clip.Clips.Min(c => c.SourceStart)) < 1 && Math.Abs(earlier.Clips.Max(c => c.SourceEnd) - clip.Clips.Max(c => c.SourceEnd)) < 1
                && (isUpright ? earlier.Style.Aspect == clip.Style.Aspect : earlier.Name.StartsWith(name, StringComparison.Ordinal));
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
