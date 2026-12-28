using System;
using System.Text;

namespace Kadraj.Models
{
    /// <summary>
    /// What a character is, by rules of our own: Windows and macOS do not agree about every character, and a Turkish "I" is
    /// another letter than an English one. Both versions of Kadraj have to find the same words in a text and divide it into
    /// the same subtitles. The same as Letters.swift.
    /// </summary>
    static class Letters
    {
        /// <summary>Marks of other scripts than ours, in the area where everything else counts as a letter.</summary>
        const string marks = ";·՝։،؛؟۔।॥";

        /// <summary>A letter or a digit: what a word is made of. Everything else only stands around words.</summary>
        public static bool IsLetter(char c)
        {
            if (c < 0x80) return c >= '0' && c <= '9' || c >= 'A' && c <= 'Z' || c >= 'a' && c <= 'z';
            if (c < 0x370) return c >= 0xC0 && c <= 0x24F && c != 0xD7 && c != 0xF7;
            return !(c >= 0x2000 && c <= 0x206F || c >= 0x3000 && c <= 0x303F || c >= 0xFF00 && c <= 0xFF0F || c >= 0xFF1A && c <= 0xFF20
                || c >= 0xFF3B && c <= 0xFF40 || c >= 0xFF5B && c <= 0xFF65) && marks.IndexOf(c) < 0;
        }

        /// <summary>Latin, Greek and Cyrillic; other scripts have no capital letters.</summary>
        public static bool IsCapital(char c)
        {
            return Small(c) != c && c != 'â' && c != 'î' && c != 'û';
        }

        /// <summary>The small letter. A circumflex is left out: hardly anybody writes "kâğıt" with it.</summary>
        static char Small(char c)
        {
            if (c < 0xC0) return c >= 'A' && c <= 'Z' ? (char)(c + 32) : c;
            switch (c)
            {
                case 'Â': case 'â': return 'a';
                case 'Î': case 'î': return 'i';
                case 'Û': case 'û': return 'u';
                case 'İ': return 'i';
                case 'Ÿ': return 'ÿ';
                case 'Ά': return 'ά';
                case 'Ό': return 'ό';
                case 'Ύ': return 'ύ';
                case 'Ώ': return 'ώ';
            }
            if (c <= 0xDE) return c == 0xD7 ? c : (char)(c + 32);
            if (c < 0x100 || c > 0x42F) return c;
            if (c <= 0x137 || c >= 0x14A && c <= 0x177) return c % 2 == 0 ? (char)(c + 1) : c;
            if (c >= 0x139 && c <= 0x148 || c >= 0x179 && c <= 0x17E) return c % 2 == 1 ? (char)(c + 1) : c;
            if (c >= 0x388 && c <= 0x38A) return (char)(c + 37);
            if (c >= 0x391 && c <= 0x3AB) return (char)(c + 32);
            return c >= 0x410 ? (char)(c + 32) : c >= 0x400 ? (char)(c + 80) : c;
        }

        /// <summary>The capital letter; the character itself if it has none, like ß.</summary>
        static char Large(char c, bool isTurkish)
        {
            if (c < 0xE0) return c == 'i' && isTurkish ? 'İ' : c >= 'a' && c <= 'z' ? (char)(c - 32) : c;
            switch (c)
            {
                case 'ı': return 'I';
                case 'ÿ': return 'Ÿ';
                case 'ά': return 'Ά';
                case 'ό': return 'Ό';
                case 'ύ': return 'Ύ';
                case 'ώ': return 'Ώ';
            }
            if (c < 0x100) return c == 0xF7 ? c : (char)(c - 32);
            if (c > 0x45F) return c;
            if (c <= 0x137 || c >= 0x14A && c <= 0x177) return c % 2 == 1 ? (char)(c - 1) : c;
            if (c >= 0x139 && c <= 0x148 || c >= 0x179 && c <= 0x17E) return c % 2 == 0 ? (char)(c - 1) : c;
            if (c >= 0x3AD && c <= 0x3AF) return (char)(c - 37);
            if (c >= 0x3B1 && c <= 0x3CB) return c == 'ς' ? c : (char)(c - 32);
            return c >= 0x450 ? (char)(c - 80) : c >= 0x430 ? (char)(c - 32) : c;
        }

        /// <summary>The word as it is written at the beginning of a sentence. Names like "iPhone" stay as they are.</summary>
        public static string Capitalized(string word, string language)
        {
            foreach (char c in word) if (IsCapital(c)) return word;
            for (int i = 0; i < word.Length; i++)
                if (IsLetter(word[i])) return word.Substring(0, i) + Large(word[i], language == "tr" || language == "az") + word.Substring(i + 1);
            return word;
        }

        /// <summary>All in capital letters, as many as before: "ışık" is "IŞIK" and "iyi" is "İYİ" in Turkish, "IYI" elsewhere.</summary>
        public static string Capitals(string text, string language)
        {
            char[] all = text.ToCharArray();
            for (int i = 0; i < all.Length; i++)
            {
                char c = Large(all[i], language == "tr" || language == "az");
                // Letters that only stand at the end of a word, or in languages whose sentences Large never begins
                if (c == 'ς') c = 'Σ';
                else if (c == all[i] && (c >= 0x180 && c <= 0x24F || c >= 0x1E00 && c <= 0x1EFF)) c = char.ToUpperInvariant(c);
                all[i] = c;
            }
            return new string(all);
        }

        /// <summary>The text without what stands around it: quotation marks, commas ...</summary>
        public static string Core(string text)
        {
            int start = 0, end = text.Length;
            while (start < end && !IsLetter(text[start])) start++;
            while (end > start && !IsLetter(text[end - 1])) end--;
            return text.Substring(start, end - start);
        }

        /// <summary>For comparing words: only the core, in small letters. What has no letters at all stays as it is.</summary>
        public static string Plain(string word, string language)
        {
            string core = Core(word);
            if (core.Length == 0) return word;
            bool isTurkish = language == "tr" || language == "az";
            StringBuilder b = new StringBuilder(core.Length);
            foreach (char c in core) b.Append(c == 'I' && isTurkish ? 'ı' : c == '’' ? '\'' : Small(c));
            return b.ToString();
        }

        public static bool StartsWithCapital(string text)
        {
            foreach (char c in text) if (IsLetter(c)) return IsCapital(c);
            return false;
        }

        // ------------------------------------------------------------------ Writing without spaces

        /// <summary>Whether the language is written from the right to the left.</summary>
        public static bool IsFromRight(string language)
        {
            return language == "ar" || language == "he" || language == "ur" || language == "fa";
        }

        /// <summary>Chinese, Japanese and Korean characters need twice the room of ours.</summary>
        static bool IsWide(char c)
        {
            return c >= 0x1100 && c <= 0x115F || c >= 0x2E80 && c <= 0xA4CF || c >= 0xAC00 && c <= 0xD7A3
                || c >= 0xF900 && c <= 0xFAFF || c >= 0xFE30 && c <= 0xFE6F || c >= 0xFF00 && c <= 0xFF60 || c >= 0xFFE0 && c <= 0xFFE6;
        }

        /// <summary>How much room a text needs, in characters.</summary>
        public static int Width(string text)
        {
            int width = text.Length;
            foreach (char c in text) if (IsWide(c)) width++;
            return width;
        }

        /// <summary>Chinese, Japanese, Thai and Lao have no spaces between words.</summary>
        static bool IsDense(char c)
        {
            return c >= 0x0E00 && c <= 0x0EFF || c >= 0x3000 && c <= 0x30FF || c >= 0x3400 && c <= 0x9FFF || c >= 0xF900 && c <= 0xFAFF || c >= 0xFF00 && c <= 0xFFEF;
        }

        public static bool HasSpaceBetween(string left, string right)
        {
            return !(IsDense(left[left.Length - 1]) && IsDense(right[0]));
        }
    }
}
