using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Kadraj.App;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Claude
{
    /// <summary>
    /// The fields that a tool is called with. Whatever is wrong with them is collected, so that all of it can be said at
    /// once: whoever has made a mistake should not have to come back for each one.
    /// </summary>
    sealed class Arguments
    {
        /// <summary>Times are often a little rounded (seconds).</summary>
        const double Behind = 1;

        readonly Dictionary<string, object> values;
        /// <summary>Where these fields are: "", "camera." or "keep[2]."</summary>
        readonly string place;
        readonly List<string> problems;
        readonly HashSet<string> asked = new HashSet<string>();
        readonly List<Arguments> inner = new List<Arguments>();

        public Arguments(Dictionary<string, object> values) : this(values, "", new List<string>()) { }

        Arguments(Dictionary<string, object> values, string place, List<string> problems)
        {
            this.values = values;
            this.place = place;
            this.problems = problems;
        }

        public void Complain(string name, string problem)
        {
            problems.Add((place + name).TrimEnd('.') + ": " + problem);
        }

        /// <summary>Throws if anything was wrong, also a field that nobody knows.</summary>
        public void Check()
        {
            AddUnknown();
            if (problems.Count == 0) return;
            StringBuilder b = new StringBuilder("This is not right, so nothing was done:");
            for (int i = 0; i < problems.Count && i < 20; i++) b.Append("\n- ").Append(problems[i]);
            if (problems.Count > 20) b.Append("\n- and " + (problems.Count - 20) + " more");
            throw new UserException(b.ToString());
        }

        void AddUnknown()
        {
            foreach (string name in values.Keys) if (!asked.Contains(name)) Complain(name, "there is no such field");
            foreach (Arguments a in inner) a.AddUnknown();
        }

        // ------------------------------------------------------------------ One field

        object Value(string name)
        {
            asked.Add(name);
            object value;
            return values.TryGetValue(name, out value) ? value : null;
        }

        /// <summary>Lists, objects and numbers sometimes come as a text that contains them.</summary>
        T Value<T>(string name, string expected) where T : class
        {
            object value = Value(name);
            if (value == null) return null;
            T wanted = value as T;
            if (wanted == null && value is string)
            {
                try
                {
                    wanted = Json.Parse((string)value) as T;
                }
                catch (FormatException) { }
            }
            if (wanted == null) Complain(name, "has to be " + expected);
            return wanted;
        }

        public bool Has(string name)
        {
            return Value(name) != null;
        }

        public string Text(string name, bool isNeeded = false)
        {
            object value = Value(name);
            string text = value as string;
            if (value != null && text == null) Complain(name, "has to be a text");
            else if (isNeeded && (text == null || text.Trim().Length == 0)) Complain(name, "is missing");
            return text == null || text.Trim().Length == 0 ? null : text.Trim();
        }

        /// <summary>Null if it is missing or not right.</summary>
        public double? Number(string name, double least, double most, bool isNeeded = false)
        {
            object value = Value(name);
            if (value == null)
            {
                if (isNeeded) Complain(name, "is missing");
                return null;
            }
            double number;
            if (value is double) number = (double)value;
            else if (!(value is string) || !double.TryParse((string)value, NumberStyles.Float, CultureInfo.InvariantCulture, out number)) number = double.NaN;
            if (!Maths.IsFinite(number)) Complain(name, "has to be a number");
            else if (number < least - 1e-9 || number > most + 1e-9) Complain(name, "is " + Say(number) + ", but has to be between " + Say(least) + " and " + Say(most));
            else return Maths.Clamp(number, least, most);
            return null;
        }

        /// <summary>A moment of the recording. One a little behind its end is the end.</summary>
        public double? Time(string name, double duration, bool isNeeded = false)
        {
            double? time = Number(name, double.NegativeInfinity, double.PositiveInfinity, isNeeded);
            return time.HasValue && IsTime(name, time.Value, duration) ? Math.Min(time.Value, duration) : (double?)null;
        }

        bool IsTime(string name, double time, double duration)
        {
            if (time >= 0 && time <= duration + Behind) return true;
            Complain(name, Say(time) + " is not in the recording, which goes from 0 to " + Say(duration));
            return false;
        }

        public int? Whole(string name, int least, int most)
        {
            double? number = Number(name, least, most);
            if (!number.HasValue) return null;
            if (number.Value == Math.Floor(number.Value)) return (int)number.Value;
            Complain(name, "has to be a whole number");
            return null;
        }

        public bool? Flag(string name)
        {
            object value = Value(name);
            if (value == null) return null;
            if (value is bool) return (bool)value;
            bool flag;
            if (value is string && bool.TryParse((string)value, out flag)) return flag;
            Complain(name, "has to be true or false");
            return null;
        }

        /// <summary>The number of the option that was chosen; -1 if none was.</summary>
        public int Choice(string name, params string[] options)
        {
            object value = Value(name);
            if (value == null) return -1;
            string text = Convert.ToString(value, CultureInfo.InvariantCulture).Trim().Replace('_', ' ').Replace('-', ' ');
            for (int i = 0; i < options.Length; i++) if (string.Equals(options[i], text, StringComparison.OrdinalIgnoreCase)) return i;
            Complain(name, "is \"" + value + "\", but has to be one of: " + string.Join(", ", options));
            return -1;
        }

        // ------------------------------------------------------------------ Several fields

        /// <summary>Null if it is missing.</summary>
        public Arguments Object(string name)
        {
            Dictionary<string, object> fields = Value<Dictionary<string, object>>(name, "an object with fields");
            return fields == null ? null : Add(fields, name);
        }

        Arguments Add(Dictionary<string, object> fields, string name)
        {
            Arguments a = new Arguments(fields, place + name + ".", problems);
            inner.Add(a);
            return a;
        }

        /// <summary>Null if it is missing.</summary>
        public List<Arguments> Objects(string name)
        {
            List<object> items = Value<List<object>>(name, "a list");
            if (items == null) return null;
            List<Arguments> list = new List<Arguments>();
            for (int i = 0; i < items.Count; i++)
            {
                Dictionary<string, object> fields = items[i] as Dictionary<string, object>;
                if (fields == null) Complain(name + "[" + i + "]", "has to be an object with fields");
                else list.Add(Add(fields, name + "[" + i + "]"));
            }
            return list;
        }

        /// <summary>Moments of the recording. Null if it is missing.</summary>
        public List<double> Times(string name, double duration, int longest)
        {
            object value = Value(name);
            // One alone is as good as a list of one.
            List<object> items = value is double ? new List<object> { value } : Value<List<object>>(name, "a list of numbers");
            if (items == null) return null;
            List<double> times = new List<double>();
            foreach (object item in items)
            {
                if (!(item is double)) Complain(name, "has to be a list of numbers");
                else if (IsTime(name, (double)item, duration)) times.Add(Math.Min((double)item, duration));
            }
            if (items.Count > longest) Complain(name, "has " + items.Count + " entries, but may have " + longest + " at most");
            return times;
        }

        /// <summary>A part of the recording: "from" and "to", seconds. False if it is not right.</summary>
        public bool Part(double duration, double shortest, out double from, out double to)
        {
            double? a = Time("from", duration, true), b = Time("to", duration, true);
            from = a ?? 0;
            to = b ?? duration;
            if (!a.HasValue || !b.HasValue) return false;
            if (to - from >= Math.Min(shortest, duration) - 1e-9) return true;
            Complain("to", to <= from ? "has to be later than from" : "is only " + Say(to - from) + " s behind from, at least " + Say(shortest) + " s are needed");
            return false;
        }

        /// <summary>An area in fractions: "left", "top", "right", "bottom". False if it is not right.</summary>
        public bool Rectangle(double smallest, out Area area)
        {
            double? left = Number("left", 0, 1, true), top = Number("top", 0, 1, true), right = Number("right", 0, 1, true), bottom = Number("bottom", 0, 1, true);
            area = new Area(left ?? 0, top ?? 0, right ?? 1, bottom ?? 1);
            if (!left.HasValue || !top.HasValue || !right.HasValue || !bottom.HasValue) return false;
            if (area.Width >= smallest - 1e-9 && area.Height >= smallest - 1e-9) return true;
            Complain("", "right has to be larger than left and bottom larger than top, by " + Say(smallest) + " at least");
            return false;
        }

        /// <summary>As short as a number can be said: 12.35, 12.4, 12</summary>
        public static string Say(double number, int digits = 2)
        {
            return Math.Round(number, digits, MidpointRounding.AwayFromZero).ToString("0." + new string('#', digits), CultureInfo.InvariantCulture);
        }
    }
}
