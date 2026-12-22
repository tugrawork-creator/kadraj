using System;
using System.Collections.Generic;
using Kadraj.App;
using Kadraj.Models;

namespace Kadraj.Editor
{
    /// <summary>Words and pauses that follow each other in the text: the numbers of SpokenText.Items.</summary>
    struct ItemRange
    {
        public readonly int First, Last;

        public ItemRange(int a, int b)
        {
            First = Math.Min(a, b);
            Last = Math.Max(a, b);
        }

        public bool Has(int item)
        {
            return item >= First && item <= Last;
        }
    }

    /// <summary>Editing the video by what is said in it. Cutting words out is cutting the timeline, nothing else.</summary>
    sealed partial class EditorModel
    {
        ItemRange? marked;

        /// <summary>
        /// What is chosen in the text. It and what is selected in the timeline exclude each other: the Delete key has to mean
        /// one of them.
        /// </summary>
        public ItemRange? Marked
        {
            get { return marked; }
            set
            {
                if (value.HasValue && (Speech.Spoken == null || value.Value.First < 0 || value.Value.Last >= Speech.Spoken.Items.Length)) value = null;
                if (marked.HasValue == value.HasValue && (!value.HasValue || value.Value.First == marked.Value.First && value.Value.Last == marked.Value.Last)) return;
                marked = value;
                if (value.HasValue && selection.HasValue)
                {
                    selection = null;
                    Sync(false);
                }
                Raise(StateChanged);
            }
        }

        bool[] MarkedItems
        {
            get
            {
                bool[] chosen = new bool[Speech.Spoken.Items.Length];
                for (int i = marked.Value.First; i <= marked.Value.Last; i++) chosen[i] = true;
                return chosen;
            }
        }

        /// <summary>The video has nothing of what is marked: it can be put back.</summary>
        public bool IsMarkedCut
        {
            get { return marked.HasValue && Array.IndexOf(Speech.Kept, true, marked.Value.First, marked.Value.Last - marked.Value.First + 1) < 0; }
        }

        /// <summary>How long the video is without the chosen items of the text, seconds; 0 = nothing would be left.</summary>
        public double DurationWithout(bool[] chosen)
        {
            return new TimeMap(Speech.Spoken.Cut(Project.Clips, chosen)).OutputDuration;
        }

        /// <summary>How long it is after the Delete key.</summary>
        public double DurationWithoutMarked
        {
            get { return IsMarkedCut ? new TimeMap(Speech.Spoken.Restore(Project.Clips, MarkedItems)).OutputDuration : DurationWithout(MarkedItems); }
        }

        /// <summary>The Delete key: what is marked goes out of the video, or comes back if it is out already. It stays marked.</summary>
        public void CutMarked()
        {
            if (!marked.HasValue) return;
            if (IsMarkedCut) RestoreMarked();
            else CutItems(MarkedItems, Text.Get("Sözleri Kes"));
        }

        /// <summary>Whatever of it is not in the video comes back.</summary>
        public void RestoreMarked()
        {
            if (marked.HasValue) Update(Text.Get("Sözleri Geri Getir"), delegate(Project p) { p.Clips = Speech.Spoken.Restore(p.Clips, MarkedItems); }, false);
        }

        /// <param name="chosen">For each item of the text whether it shall go</param>
        public void CutItems(bool[] chosen, string name)
        {
            if (Speech.Spoken == null) return;
            if (Speech.Spoken.Cut(Project.Clips, chosen).Count == 0)
            {
                // Nothing would be left.
                Beep();
                return;
            }
            Update(name, delegate(Project p) { p.Clips = Speech.Spoken.Cut(p.Clips, chosen); }, false);
        }

        /// <summary>Another text for words that were heard wrongly, or none. Neither the times nor the cuts change.</summary>
        /// <param name="first">Numbers of words, not of items</param>
        public void CorrectText(int first, int last, string text)
        {
            if (Speech.Spoken != null) Update(Text.Get("Metni Düzelt"), delegate(Project p) { p.Corrections = Speech.Spoken.Correct(p.Corrections, first, last, text); }, false);
        }

        /// <summary>Another text takes the place of this one in a moment: whoever is writing has to come to an end.</summary>
        public event Action Replacing;

        internal void WillReplaceText()
        {
            Raise(Replacing);
        }

        /// <summary>There is a text now, the one that belongs to this project.</summary>
        internal void ShowText()
        {
            // A copy: the preview only looks for the text when the project is another one.
            Project = Json.Copy(Project);
            Sync(false);
            Raise(Changed);
        }

        /// <summary>The recording was written down, perhaps once more. This is not a step that undo could take back.</summary>
        internal void TakeText()
        {
            if (IsDeleted) return;
            marked = null;
            lastName = null;
            // A copy even if nothing is corrected, see ShowText.
            Project next = Json.Copy(Project);
            next.Corrections = Speech.Spoken.Adopt(next.Corrections);
            Commit(next);
            // Whoever goes back does not go back to the words of the old text.
            foreach (List<Step> steps in new[] { past, future })
                foreach (Step s in steps)
                {
                    if (s.Project.Corrections.Count == 0) continue;
                    s.Project = Json.Copy(s.Project);
                    s.Project.Corrections = Speech.Spoken.Adopt(s.Project.Corrections);
                }
            SaveNow();
        }
    }
}
