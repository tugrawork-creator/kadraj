using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;

namespace Kadraj.Models
{
    /// <summary>A value without which the surrounding object means nothing (its reading then fails).</summary>
    [AttributeUsage(AttributeTargets.Field)]
    sealed class RequiredAttribute : Attribute { }

    /// <summary>Not written to files.</summary>
    [AttributeUsage(AttributeTargets.Field)]
    sealed class TransientAttribute : Attribute { }

    /// <summary>For values whose JSON does not look like their fields.</summary>
    interface IJsonValue
    {
        object ToJson();
        /// <summary>False: not readable, the default stays.</summary>
        bool FromJson(object json);
    }

    /// <summary>An object of a project file. Settings of a newer (or of the Mac) version survive in Extra.</summary>
    abstract class Model
    {
        [Transient] public Dictionary<string, object> Extra;

        /// <summary>It was just read from a file: the last chance to put right what does not fit together.</summary>
        public virtual void WasRead() { }
    }

    /// <summary>
    /// JSON for the project files, which Kadraj for Mac reads and writes too. Objects are mapped field by field:
    /// the key is the field name with a small first letter, enum cases likewise.
    ///
    /// Reading is tolerant, because project files outlive the version that wrote them: another Kadraj may know fewer
    /// or more settings, and files get damaged. What means nothing here costs at most that one value.
    /// </summary>
    static class Json
    {
        // ------------------------------------------------------------------ Text -> tree

        /// <summary>Dictionary, List, string, double, bool or null. Throws FormatException.</summary>
        public static object Parse(string text)
        {
            Reader r = new Reader(text);
            object value = r.Value(0);
            r.Space();
            if (r.Position < text.Length) throw r.Error();
            return value;
        }

        sealed class Reader
        {
            readonly string s;
            public int Position;

            public Reader(string text)
            {
                s = text;
                if (s.Length > 0 && s[0] == '﻿') Position = 1;
            }

            public FormatException Error()
            {
                return new FormatException("JSON, " + Position);
            }

            public void Space()
            {
                while (Position < s.Length && (s[Position] == ' ' || s[Position] == '\n' || s[Position] == '\r' || s[Position] == '\t')) Position++;
            }

            char Next()
            {
                if (Position >= s.Length) throw Error();
                return s[Position++];
            }

            public object Value(int depth)
            {
                if (depth > 64) throw Error();
                Space();
                char c = Next();
                switch (c)
                {
                    case '{': return Object(depth);
                    case '[': return Array(depth);
                    case '"': return Text();
                    case 't': Expect("rue"); return true;
                    case 'f': Expect("alse"); return false;
                    case 'n': Expect("ull"); return null;
                    default: Position--; return Number();
                }
            }

            void Expect(string rest)
            {
                foreach (char c in rest) if (Next() != c) throw Error();
            }

            object Object(int depth)
            {
                Dictionary<string, object> d = new Dictionary<string, object>();
                Space();
                if (Position < s.Length && s[Position] == '}') { Position++; return d; }
                while (true)
                {
                    Space();
                    if (Next() != '"') throw Error();
                    string key = Text();
                    Space();
                    if (Next() != ':') throw Error();
                    d[key] = Value(depth + 1);
                    Space();
                    char c = Next();
                    if (c == '}') return d;
                    if (c != ',') throw Error();
                }
            }

            object Array(int depth)
            {
                List<object> list = new List<object>();
                Space();
                if (Position < s.Length && s[Position] == ']') { Position++; return list; }
                while (true)
                {
                    list.Add(Value(depth + 1));
                    Space();
                    char c = Next();
                    if (c == ']') return list;
                    if (c != ',') throw Error();
                }
            }

            string Text()
            {
                int start = Position;
                while (true)
                {
                    char c = Next();
                    if (c == '"') return s.Substring(start, Position - 1 - start);
                    if (c == '\\') break;
                }
                StringBuilder b = new StringBuilder(s, start, Position - 1 - start, 64);
                Position--;
                while (true)
                {
                    char c = Next();
                    if (c == '"') return b.ToString();
                    if (c != '\\') { b.Append(c); continue; }
                    c = Next();
                    switch (c)
                    {
                        case 'n': b.Append('\n'); break;
                        case 't': b.Append('\t'); break;
                        case 'r': b.Append('\r'); break;
                        case 'b': b.Append('\b'); break;
                        case 'f': b.Append('\f'); break;
                        case 'u':
                            int code;
                            if (Position + 4 > s.Length || !int.TryParse(s.Substring(Position, 4), NumberStyles.HexNumber,
                                CultureInfo.InvariantCulture, out code)) throw Error();
                            Position += 4;
                            b.Append((char)code);
                            break;
                        default: b.Append(c); break;
                    }
                }
            }

            object Number()
            {
                int start = Position;
                while (Position < s.Length && "+-0123456789.eE".IndexOf(s[Position]) >= 0) Position++;
                double value;
                if (Position == start || !double.TryParse(s.Substring(start, Position - start), NumberStyles.Float,
                    CultureInfo.InvariantCulture, out value)) throw Error();
                return value;
            }
        }

        // ------------------------------------------------------------------ Tree -> text

        /// <summary>With sorted keys, like the Mac version writes it. Null values are left out of objects.</summary>
        public static string Write(object value, bool indented = true)
        {
            StringBuilder b = new StringBuilder();
            Write(b, value, indented ? 0 : -1);
            return b.ToString();
        }

        static void Line(StringBuilder b, int depth)
        {
            if (depth >= 0) b.Append('\n').Append(' ', depth * 2);
        }

        static void Write(StringBuilder b, object value, int depth)
        {
            int inner = depth < 0 ? -1 : depth + 1;
            Dictionary<string, object> d = value as Dictionary<string, object>;
            List<object> list = value as List<object>;
            if (value == null) b.Append("null");
            else if (value is string) Quote(b, (string)value);
            else if (value is bool) b.Append((bool)value ? "true" : "false");
            else if (d != null)
            {
                List<string> keys = new List<string>();
                foreach (KeyValuePair<string, object> p in d) if (p.Value != null) keys.Add(p.Key);
                keys.Sort(StringComparer.Ordinal);
                b.Append('{');
                for (int i = 0; i < keys.Count; i++)
                {
                    if (i > 0) b.Append(',');
                    Line(b, inner);
                    Quote(b, keys[i]);
                    b.Append(depth < 0 ? ":" : " : ");
                    Write(b, d[keys[i]], inner);
                }
                if (keys.Count > 0) Line(b, depth);
                b.Append('}');
            }
            else if (list != null)
            {
                b.Append('[');
                for (int i = 0; i < list.Count; i++)
                {
                    if (i > 0) b.Append(',');
                    Line(b, inner);
                    Write(b, list[i], inner);
                }
                if (list.Count > 0) Line(b, depth);
                b.Append(']');
            }
            else
            {
                double n = Convert.ToDouble(value, CultureInfo.InvariantCulture);
                if (double.IsNaN(n) || double.IsInfinity(n)) n = 0;
                b.Append(n.ToString("R", CultureInfo.InvariantCulture));
            }
        }

        static void Quote(StringBuilder b, string s)
        {
            b.Append('"');
            foreach (char c in s)
            {
                if (c == '"' || c == '\\') b.Append('\\').Append(c);
                else if (c == '\n') b.Append("\\n");
                else if (c == '\r') b.Append("\\r");
                else if (c == '\t') b.Append("\\t");
                else if (c < ' ') b.Append("\\u").Append(((int)c).ToString("x4"));
                else b.Append(c);
            }
            b.Append('"');
        }

        // ------------------------------------------------------------------ Objects <-> tree

        static readonly Dictionary<Type, FieldInfo[]> fieldCache = new Dictionary<Type, FieldInfo[]>();

        static FieldInfo[] Fields(Type type)
        {
            lock (fieldCache)
            {
                FieldInfo[] fields;
                if (!fieldCache.TryGetValue(type, out fields))
                {
                    List<FieldInfo> list = new List<FieldInfo>();
                    foreach (FieldInfo f in type.GetFields(BindingFlags.Public | BindingFlags.Instance))
                        if (!f.IsDefined(typeof(TransientAttribute), true)) list.Add(f);
                    fieldCache[type] = fields = list.ToArray();
                }
                return fields;
            }
        }

        /// <summary>GradientIndex -> gradientIndex</summary>
        public static string Key(string name)
        {
            return char.ToLowerInvariant(name[0]) + name.Substring(1);
        }

        public static object From(object o)
        {
            if (o == null) return null;
            Type type = o.GetType();
            if (type.IsEnum) return Key(o.ToString());
            if (type == typeof(Guid)) return o.ToString().ToUpperInvariant();
            if (type.IsPrimitive || type == typeof(string)) return o;
            IJsonValue custom = o as IJsonValue;
            if (custom != null) return custom.ToJson();
            IList items = o as IList;
            if (items != null)
            {
                List<object> list = new List<object>(items.Count);
                foreach (object item in items) list.Add(From(item));
                return list;
            }
            Dictionary<string, object> d = new Dictionary<string, object>();
            foreach (FieldInfo f in Fields(type)) d[Key(f.Name)] = From(f.GetValue(o));
            Model model = o as Model;
            if (model != null && model.Extra != null)
                foreach (KeyValuePair<string, object> p in model.Extra) if (!d.ContainsKey(p.Key)) d[p.Key] = p.Value;
            return d;
        }

        /// <summary>Null when the object cannot be read (a required value is missing).</summary>
        public static T To<T>(object json) where T : class
        {
            object value;
            return Read(typeof(T), json, out value) ? (T)value : null;
        }

        /// <summary>Numbers must also be sane: the editor turns them into whole pixels and percents.</summary>
        static bool Number(object json, out double value)
        {
            value = json is double ? (double)json : double.NaN;
            return value >= -1000000 && value <= 1000000;
        }

        static bool Read(Type type, object json, out object value)
        {
            value = null;
            double n;
            type = Nullable.GetUnderlyingType(type) ?? type;
            if (type == typeof(double))
            {
                if (!Number(json, out n)) return false;
                value = n;
                return true;
            }
            if (type == typeof(int))
            {
                if (!Number(json, out n) || n != Math.Floor(n)) return false;
                value = (int)n;
                return true;
            }
            if (type == typeof(bool) || type == typeof(string))
            {
                value = json;
                return json != null && json.GetType() == type;
            }
            if (type == typeof(Guid))
            {
                Guid id;
                if (!(json is string) || !Guid.TryParse((string)json, out id)) return false;
                value = id;
                return true;
            }
            if (type.IsEnum)
            {
                foreach (object option in Enum.GetValues(type))
                    if (Key(option.ToString()) == json as string) { value = option; return true; }
                return false;
            }
            if (typeof(IList).IsAssignableFrom(type)) return ReadList(type, json as List<object>, out value);
            return ReadObject(type, json, out value);
        }

        /// <summary>The readable elements.</summary>
        static bool ReadList(Type type, List<object> items, out object value)
        {
            value = null;
            if (items == null) return false;
            IList list = (IList)Activator.CreateInstance(type);
            Type element = type.GetGenericArguments()[0];
            foreach (object item in items)
            {
                object converted;
                if (Read(element, item, out converted)) list.Add(converted);
            }
            value = list;
            return true;
        }

        static bool ReadObject(Type type, object json, out object value)
        {
            object o = value = Activator.CreateInstance(type);
            IJsonValue custom = o as IJsonValue;
            if (custom != null) return custom.FromJson(json);
            Dictionary<string, object> d = json as Dictionary<string, object>;
            if (d == null) return false;
            HashSet<string> known = new HashSet<string>();
            foreach (FieldInfo f in Fields(type))
            {
                string key = Key(f.Name);
                known.Add(key);
                object item, converted;
                if (d.TryGetValue(key, out item) && Read(f.FieldType, item, out converted)) f.SetValue(o, converted);
                else if (f.IsDefined(typeof(RequiredAttribute), true)) return false;
            }
            Model model = o as Model;
            if (model == null) return true;
            foreach (KeyValuePair<string, object> p in d)
            {
                if (known.Contains(p.Key)) continue;
                if (model.Extra == null) model.Extra = new Dictionary<string, object>();
                model.Extra[p.Key] = p.Value;
            }
            model.WasRead();
            return true;
        }

        // ------------------------------------------------------------------ Copies and comparison

        /// <summary>A deep copy, to be edited freely.</summary>
        public static T Copy<T>(T o)
        {
            return (T)CopyObject(o);
        }

        static object CopyObject(object o)
        {
            if (o == null) return null;
            Type type = o.GetType();
            if (type.IsValueType || type == typeof(string)) return o;
            IList items = o as IList;
            if (items != null)
            {
                IList list = (IList)Activator.CreateInstance(type);
                foreach (object item in items) list.Add(CopyObject(item));
                return list;
            }
            object copy = Activator.CreateInstance(type);
            foreach (FieldInfo f in Fields(type)) f.SetValue(copy, CopyObject(f.GetValue(o)));
            Model model = o as Model;
            if (model != null) ((Model)copy).Extra = model.Extra;   // never changed, so it can be shared
            return copy;
        }

        public static bool Same(object a, object b)
        {
            if (ReferenceEquals(a, b)) return true;
            if (a == null || b == null || a.GetType() != b.GetType()) return false;
            Type type = a.GetType();
            if (type.IsValueType || type == typeof(string)) return a.Equals(b);
            IList x = a as IList, y = b as IList;
            if (x != null)
            {
                if (x.Count != y.Count) return false;
                for (int i = 0; i < x.Count; i++) if (!Same(x[i], y[i])) return false;
                return true;
            }
            foreach (FieldInfo f in Fields(type)) if (!Same(f.GetValue(a), f.GetValue(b))) return false;
            return true;
        }
    }
}
