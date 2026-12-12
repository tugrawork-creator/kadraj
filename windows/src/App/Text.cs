using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using Kadraj.Rendering;

namespace Kadraj.App
{
    /// <summary>
    /// The texts of the interface. As on the Mac, the source code is Turkish and the Turkish texts are the keys of the
    /// English table. Both apps share Resources/en.lproj; texts that only exist on Windows are in windows/res/en.strings.
    ///
    /// Turkish if Windows is, English otherwise.
    /// </summary>
    static class Text
    {
        public static readonly bool IsTurkish;
        /// <summary>For numbers and dates.</summary>
        public static readonly CultureInfo Culture;

        static readonly Dictionary<string, string> table = new Dictionary<string, string>();
        static readonly Dictionary<string, Plural> plurals = new Dictionary<string, Plural>();

        /// <summary>A text whose words depend on numbers: "%1$#@a@ %2$#@b@" with the forms of a and b.</summary>
        sealed class Plural
        {
            public string Format = "";
            public readonly Dictionary<string, string> One = new Dictionary<string, string>(), Other = new Dictionary<string, string>();
        }

        static Text()
        {
            string language = Environment.GetEnvironmentVariable("KADRAJ_LANGUAGE");
            if (string.IsNullOrEmpty(language)) language = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
            IsTurkish = language.StartsWith("tr", StringComparison.OrdinalIgnoreCase);
            if (IsTurkish)
            {
                Culture = CultureInfo.GetCultureInfo("tr-TR");
                return;
            }
            // Numbers and clock as everywhere on this computer, but the names of the months in the language of the rest
            Culture = (CultureInfo)CultureInfo.CurrentCulture.Clone();
            DateTimeFormatInfo english = (DateTimeFormatInfo)CultureInfo.GetCultureInfo("en-US").DateTimeFormat.Clone();
            english.ShortTimePattern = Culture.DateTimeFormat.ShortTimePattern;
            Culture.DateTimeFormat = english;
            Read(Resources.Text("en.strings"));
            Read(Resources.Text("en.windows.strings"));
            ReadPlurals(Resources.Text("en.stringsdict"));
        }

        public static string Get(string turkish)
        {
            string text;
            return table.TryGetValue(turkish, out text) ? text : turkish;
        }

        /// <summary>Puts the values in place of %@, %lld and %d, in their order.</summary>
        public static string Format(string turkish, params object[] values)
        {
            Plural plural;
            if (!plurals.TryGetValue(turkish, out plural)) return Fill(Get(turkish), values);
            int next = 0;
            return Regex.Replace(plural.Format, @"%(\d\$)?#@(\w+)@", delegate(Match m)
            {
                object value = values[Math.Min(next++, values.Length - 1)];
                string name = m.Groups[2].Value;
                Dictionary<string, string> forms = Convert.ToInt64(value) == 1 && plural.One.ContainsKey(name) ? plural.One : plural.Other;
                return Fill(forms[name], value);
            });
        }

        static string Fill(string format, params object[] values)
        {
            int next = 0;
            return Regex.Replace(format, @"%(?:(\d)\$)?(@|lld|d)|%%", delegate(Match m)
            {
                if (m.Value == "%%") return "%";
                int index = m.Groups[1].Success ? int.Parse(m.Groups[1].Value) - 1 : next++;
                return index < values.Length ? Convert.ToString(values[index], Culture) : "";
            });
        }

        /// <summary>%50 in Turkish, 50% in English</summary>
        public static string Percent(double value)
        {
            string number = Maths.Round(value * 100).ToString("0", Culture);
            return IsTurkish ? "%" + number : number + "%";
        }

        static void Read(string strings)
        {
            foreach (Match m in Regex.Matches(strings, "^\\s*\"((?:[^\"\\\\]|\\\\.)*)\"\\s*=\\s*\"((?:[^\"\\\\]|\\\\.)*)\"\\s*;", RegexOptions.Multiline))
            {
                string key = Unescape(m.Groups[1].Value);
                string[] forms = Unescape(m.Groups[2].Value).Split('|');
                if (forms.Length == 1) table[key] = forms[0];
                else
                {
                    // "one|other", only in the table of Windows
                    Plural p = plurals[key] = new Plural { Format = "%#@n@" };
                    p.One["n"] = forms[0];
                    p.Other["n"] = forms[1];
                }
            }
        }

        static string Unescape(string s)
        {
            return s.IndexOf('\\') < 0 ? s : Regex.Replace(s, @"\\(.)", delegate(Match m) { return m.Groups[1].Value == "n" ? "\n" : m.Groups[1].Value; });
        }

        static void ReadPlurals(string plist)
        {
            XmlReaderSettings settings = new XmlReaderSettings();
            settings.DtdProcessing = DtdProcessing.Ignore;
            settings.XmlResolver = null;
            XmlDocument document = new XmlDocument();
            document.Load(XmlReader.Create(new StringReader(plist), settings));
            foreach (KeyValuePair<string, XmlElement> entry in Entries((XmlElement)document.SelectSingleNode("/plist/dict")))
            {
                Plural p = plurals[entry.Key] = new Plural();
                foreach (KeyValuePair<string, XmlElement> item in Entries(entry.Value))
                {
                    if (item.Value.Name == "string")
                    {
                        p.Format = item.Value.InnerText;
                        continue;
                    }
                    foreach (KeyValuePair<string, XmlElement> form in Entries(item.Value))
                    {
                        if (form.Key == "one") p.One[item.Key] = form.Value.InnerText;
                        if (form.Key == "other") p.Other[item.Key] = form.Value.InnerText;
                    }
                }
            }
        }

        static IEnumerable<KeyValuePair<string, XmlElement>> Entries(XmlElement dict)
        {
            string key = null;
            foreach (XmlNode node in dict.ChildNodes)
            {
                XmlElement e = node as XmlElement;
                if (e == null) continue;
                if (e.Name == "key") key = e.InnerText;
                else yield return new KeyValuePair<string, XmlElement>(key, e);
            }
        }
    }
}
