using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Kadraj.Models
{
    /// <summary>One word (or a few that belong together) that people say without meaning anything, and where they said it.</summary>
    sealed class Filler
    {
        /// <summary>The shortest way in which it was said</summary>
        public string Name;
        /// <summary>The same for "ıı" and "ıııı"</summary>
        internal string Kind;
        /// <summary>A sound that is no word: nobody misses it. The others may have a meaning where they stand.</summary>
        public bool IsSound;
        /// <summary>The numbers of the first words</summary>
        public readonly List<int> Places = new List<int>();
        /// <summary>How many words it has</summary>
        public int Length = 1;
    }

    /// <summary>
    /// Finds "uh" and "you know" in a text. The same lists and rules as on the Mac (Fillers.swift). In languages that are not
    /// listed only "hmm" is found: what sounds like nothing in one language is a word in another ("er" in German).
    /// </summary>
    static class Fillers
    {
        sealed class Rules
        {
            public readonly Regex Sounds;
            public readonly string[] Words;
            /// <summary>The words count only where commas set them apart.</summary>
            public readonly bool Apart;

            public Rules(string sounds, string words, bool apart = false)
            {
                Sounds = new Regex("^(?:" + sounds + "|h+m+|m{2,})$", RegexOptions.CultureInvariant);
                Words = words.Split(',');
                Apart = apart;
            }
        }

        static readonly Dictionary<string, Rules> all = new Dictionary<string, Rules>
        {
            { "tr", new Rules("ı+[hm]*|e{2,}[hm]*|e+m{2,}|h+ı+m+|ö{2,}", "şey,yani,işte,hani,falan,filan") },
            { "en", new Rules("u+h+m*|u+m+|e+r+m+", "like,you know,i mean,so,well,right,actually,basically,literally", true) },
            { "de", new Rules("ä{2,}h*m*|ä+[hm]+|ö+h+m*|e+h+m+", "halt,quasi,sozusagen,irgendwie") },
            { "fr", new Rules("e+u+h+|h+e+u+|h+u+m+", "du coup,genre,en fait,voilà,bah,ben") },
            { "es", new Rules("e{2,}[hm]*|e+h+m*|e+m+", "este,o sea,pues,bueno,digamos") },
            { "it", new Rules("e{2,}h*m*|e+h+m+|u+h+m*", "cioè,tipo,praticamente,diciamo,insomma") },
            { "pt", new Rules("e+h+m+|ã+h*|h+ã+|h+u+m+", "tipo,né,então,assim") },
            { "nl", new Rules("e+h+m*|u+h+m*", "zeg maar,eigenlijk,gewoon") },
            { "pl", new Rules("y{2,}m*|y+m+|e{2,}|e+h+m+", "jakby,wiesz,w sensie") },
            { "ru", new Rules("э{2,}м*|э+м+|м{2,}|х+м+", "ну,типа,короче,вот,как бы") },
            { "sv", new Rules("e+h+m*|ö+h+m*", "liksom,typ,asså") },
            { "da", new Rules("ø+h+m*|e+h+m*", "ligesom,altså") },
            { "nb", new Rules("ø+h+m*|e+h+m*", "liksom,altså") },
            { "fi", new Rules("ö{2,}h*|ö+h+", "niinku,tota,tuota") },
        };
        static readonly Rules others = new Rules("h+m+", "");

        /// <summary>Somebody who says "bir şey" or "o şey" means something.</summary>
        static readonly string[] beforeThing = { "bir", "her", "hiçbir", "birçok", "çok", "bu", "şu", "o", "aynı", "başka", "tek", "öyle", "böyle", "şöyle", "ne", "hangi", "bazı", "iki" };

        static Rules RulesFor(string language)
        {
            Rules r;
            return all.TryGetValue(language == "no" ? "nb" : language, out r) ? r : others;
        }

        /// <summary>The sounds first, each kind by how often it was said.</summary>
        /// <param name="words">As they are shown</param>
        /// <param name="counts">Which of them may be found, e.g. those that are in the video</param>
        public static List<Filler> Find(string[] words, string language, bool[] counts)
        {
            Rules rules = RulesFor(language);
            string[] plain = Array.ConvertAll(words, delegate(string w) { return Letters.Plain(w, language); });
            List<Filler> found = new List<Filler>();
            for (int i = 0; i < words.Length; i++)
            {
                if (!counts[i]) continue;
                // "uh huh" and "mm hmm" are answers.
                bool isAnswer = i + 1 < words.Length && (plain[i + 1] == "huh" || plain[i] == "mm" && plain[i + 1] == "hmm") || i > 0 && plain[i - 1] == "mm" && plain[i] == "hmm";
                if (rules.Sounds.IsMatch(plain[i]) && !isAnswer && !IsWord(words, plain, i)) Add(found, KindOf(plain[i]), plain[i], true, 1, i);
            }
            foreach (string name in rules.Words)
            {
                string[] parts = name.Split(' ');
                for (int i = 0; i + parts.Length <= words.Length; i++)
                {
                    bool fits = name.Length > 0;
                    for (int k = 0; k < parts.Length && fits; k++) fits = counts[i + k] && plain[i + k] == parts[k];
                    if (fits && rules.Apart) fits = IsMarked(words[i + parts.Length - 1]) && (i == 0 || IsMarked(words[i - 1]));
                    if (fits && name == "şey" && i > 0 && !IsMarked(words[i - 1])) fits = Array.IndexOf(beforeThing, plain[i - 1]) < 0;
                    if (fits) Add(found, name, name, false, parts.Length, i);
                }
            }
            return found.OrderBy(f => f.IsSound ? 0 : 1).ThenByDescending(f => f.Places.Count).ToList();
        }

        /// <summary>"I agree", "World War II" and "5 mm" mean something, whatever it sounds like.</summary>
        static bool IsWord(string[] words, string[] plain, int i)
        {
            bool isLarge = true;
            foreach (char c in Letters.Core(words[i])) isLarge &= Letters.IsCapital(c);
            char before = i > 0 && plain[i - 1].Length > 0 ? plain[i - 1][plain[i - 1].Length - 1] : ' ';
            return isLarge || (plain[i] == "mm" || plain[i] == "мм") && before >= '0' && before <= '9';
        }

        static void Add(List<Filler> found, string kind, string name, bool isSound, int length, int place)
        {
            Filler f = found.Find(delegate(Filler x) { return x.Kind == kind && x.IsSound == isSound; });
            if (f == null) found.Add(f = new Filler { Kind = kind, Name = name, IsSound = isSound, Length = length });
            if (name.Length < f.Name.Length) f.Name = name;
            f.Places.Add(place);
        }

        static string KindOf(string sound)
        {
            string kind = "";
            foreach (char c in sound) if (kind.Length == 0 || kind[kind.Length - 1] != c) kind += c;
            return kind;
        }

        /// <summary>It ends with a comma or something else that is no letter.</summary>
        static bool IsMarked(string word)
        {
            return word.Length > 0 && ",;:.…?!–—-".IndexOf(word[word.Length - 1]) >= 0;
        }
    }
}
