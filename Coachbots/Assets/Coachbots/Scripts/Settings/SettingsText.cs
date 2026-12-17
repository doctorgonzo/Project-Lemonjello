using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;

namespace Coachbots.Settings
{
    /// <summary>
    /// A game's settings as text: JSON with // comments and trailing commas allowed, one entry per public field of the
    /// settings class (numbers, true/false, text, enum names, nested groups and lists). Reading is forgiving: an entry
    /// that's missing keeps its default, and an unknown or malformed one is reported and skipped. The same code runs in
    /// Unity, the server and the checks (no engine and no JSON library needed).
    /// </summary>
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public static class SettingsText
    {
        // ============================================================ writing

        /// <summary>
        /// Writes every field of <paramref name="settings"/>, skipping the names in <paramref name="skip"/>. A value
        /// that differs from <paramref name="defaults"/> gets a "// default X" note. <paramref name="header"/> lines
        /// become comments at the top.
        /// </summary>
        public static string Write(object settings, object defaults, IEnumerable<string> header, ICollection<string> skip = null)
        {
            var sb = new StringBuilder();
            if (header != null) foreach (string line in header) sb.Append("// ").Append(line).Append('\n');
            WriteObject(sb, settings, defaults, 0, skip);
            sb.Append('\n');
            return sb.ToString();
        }

        private static void WriteObject(StringBuilder sb, object obj, object def, int indent, ICollection<string> skip)
        {
            // Grouped and alphabetical, as in the Inspector (SettingGroups); each group starts with a comment line.
            List<SettingGroups.Group> groups = SettingGroups.Ordered(obj.GetType(), skip);
            var fields = new List<FieldInfo>();
            var heading = new Dictionary<int, string>();
            foreach (SettingGroups.Group g in groups)
            {
                if (g.Name != null) heading[fields.Count] = g.Name;
                fields.AddRange(g.Fields);
            }
            sb.Append("{\n");
            for (int i = 0; i < fields.Count; i++)
            {
                if (heading.TryGetValue(i, out string groupName))
                {
                    if (i > 0) sb.Append('\n');
                    Indent(sb, indent + 1);
                    sb.Append("// ---- ").Append(groupName).Append(" ----\n");
                }
                FieldInfo f = fields[i];
                object v = f.GetValue(obj);
                object d = def != null ? f.GetValue(def) : null;
                Indent(sb, indent + 1);
                sb.Append('"').Append(f.Name).Append("\": ");
                WriteValue(sb, v, d, indent + 1);
                if (i < fields.Count - 1) sb.Append(',');
                if (IsScalar(f.FieldType) && d != null && !Same(v, d)) sb.Append(" // default ").Append(Scalar(d));
                sb.Append('\n');
            }
            Indent(sb, indent);
            sb.Append('}');
        }

        private static void WriteValue(StringBuilder sb, object v, object d, int indent)
        {
            if (v == null) { sb.Append("null"); return; }
            Type t = v.GetType();
            if (IsScalar(t)) { sb.Append(Scalar(v)); return; }
            if (v is IList list)
            {
                if (list.Count == 0) { sb.Append("[]"); return; }
                sb.Append("[\n");
                for (int i = 0; i < list.Count; i++)
                {
                    Indent(sb, indent + 1);
                    WriteValue(sb, list[i], null, indent + 1);
                    if (i < list.Count - 1) sb.Append(',');
                    sb.Append('\n');
                }
                Indent(sb, indent);
                sb.Append(']');
                return;
            }
            WriteObject(sb, v, d, indent, null);
        }

        private static string Scalar(object v)
        {
            switch (v)
            {
                case bool b: return b ? "true" : "false";
                case string s: return Quote(s);
                case float f: return f.ToString("R", CultureInfo.InvariantCulture);
                case double d: return d.ToString("R", CultureInfo.InvariantCulture);
                case Enum e: return Quote(e.ToString());
                case IFormattable n: return n.ToString(null, CultureInfo.InvariantCulture);
                default: return Quote(v.ToString());
            }
        }

        private static string Quote(string s)
        {
            var sb = new StringBuilder("\"");
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < ' ') sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            return sb.Append('"').ToString();
        }

        private static void Indent(StringBuilder sb, int n) => sb.Append(' ', n * 2);

        private static bool IsScalar(Type t) =>
            t.IsPrimitive || t.IsEnum || t == typeof(string) || t == typeof(decimal);

        private static bool Same(object a, object b) => a == null ? b == null : a.Equals(b);

        /// <summary>The settings fields of a type, in declaration order: public, instance, not skipped.</summary>
        public static List<FieldInfo> Fields(Type t, ICollection<string> skip = null)
        {
            var list = new List<FieldInfo>();
            foreach (FieldInfo f in t.GetFields(BindingFlags.Public | BindingFlags.Instance))
                if (!f.IsInitOnly && !f.IsLiteral && (skip == null || !skip.Contains(f.Name))) list.Add(f);
            list.Sort((a, b) => a.MetadataToken.CompareTo(b.MetadataToken));
            return list;
        }


        // ============================================================ comparing

        /// <summary>"Name: default → value" for every setting that differs (nested groups as Group.Name; lists as a whole).</summary>
        public static List<string> Differences(object settings, object defaults, ICollection<string> skip = null, string path = "")
        {
            var list = new List<string>();
            foreach (FieldInfo f in Fields(settings.GetType(), skip))
            {
                object v = f.GetValue(settings), d = f.GetValue(defaults);
                string name = path + f.Name;
                if (IsScalar(f.FieldType)) { if (!Same(v, d)) list.Add($"{name}: {Scalar(d)} -> {Scalar(v)}"); }
                else if (v is IList lv)
                {
                    var ld = d as IList;
                    bool differ = ld == null || ld.Count != lv.Count;
                    for (int i = 0; !differ && i < lv.Count; i++)
                        differ = lv[i] == null || IsScalar(lv[i].GetType()) ? !Same(lv[i], ld[i]) : lv[i] != null && ld[i] != null && Differences(lv[i], ld[i]).Count > 0;
                    if (differ) list.Add($"{name}: changed list ({lv.Count} entries)");
                }
                else if (v != null && d != null) list.AddRange(Differences(v, d, null, name + "."));
            }
            return list;
        }
        // ============================================================ reading

        /// <summary>A parsed value: an object (ordered entries), a list, a number (kept as written), text, true/false or null.</summary>
        public sealed class Node
        {
            public enum Kind { Object, List, Number, Text, Bool, Null }
            public Kind Type;
            public List<KeyValuePair<string, Node>> Entries;
            public List<Node> Items;
            public string Text;
            public bool Bool;
            public int Line;
        }

        /// <summary>Parses settings text. Returns null and fills <paramref name="error"/> if it isn't readable.</summary>
        public static Node Parse(string text, out string error)
        {
            var p = new Parser(text ?? "");
            try
            {
                p.SkipSpace();
                Node n = p.Value();
                p.SkipSpace();
                if (!p.AtEnd) throw p.Fail("unexpected text after the closing }");
                if (n.Type != Node.Kind.Object) throw p.Fail("the settings must be one { ... } block");
                error = null;
                return n;
            }
            catch (FormatException e) { error = e.Message; return null; }
        }

        /// <summary>
        /// Puts a parsed object's entries into <paramref name="target"/>'s fields (nested groups in place, lists
        /// replaced). Problems are added to <paramref name="problems"/> (if given) and those entries left as they were.
        /// </summary>
        public static void Apply(Node node, object target, List<string> problems = null, ICollection<string> skip = null, string path = "")
        {
            if (node == null || node.Type != Node.Kind.Object) return;
            Type t = target.GetType();
            foreach (KeyValuePair<string, Node> e in node.Entries)
            {
                string name = path + e.Key;
                FieldInfo f = Find(t, e.Key);
                if (f == null || f.IsInitOnly || f.IsLiteral) { problems?.Add($"line {e.Value.Line}: unknown setting \"{name}\" (a typo?), ignored"); continue; }
                if (skip != null && skip.Contains(f.Name)) { problems?.Add($"line {e.Value.Line}: \"{name}\" is chosen per room or per arena, not in settings; ignored"); continue; }
                if (TryConvert(e.Value, f.FieldType, f.GetValue(target), name, problems, out object value)) f.SetValue(target, value);
            }
        }

        private static FieldInfo Find(Type t, string name)
        {
            FieldInfo f = t.GetField(name, BindingFlags.Public | BindingFlags.Instance);
            if (f != null) return f;
            foreach (FieldInfo g in t.GetFields(BindingFlags.Public | BindingFlags.Instance))
                if (string.Equals(g.Name, name, StringComparison.OrdinalIgnoreCase)) return g;
            return null;
        }

        private static bool TryConvert(Node n, Type type, object existing, string name, List<string> problems, out object value)
        {
            value = null;
            string Bad(string want) => $"line {n.Line}: \"{name}\" should be {want}; kept its default";
            try
            {
                if (type == typeof(bool))
                {
                    if (n.Type != Node.Kind.Bool) { problems?.Add(Bad("true or false")); return false; }
                    value = n.Bool; return true;
                }
                if (type == typeof(string))
                {
                    if (n.Type == Node.Kind.Null) { value = null; return true; }
                    if (n.Type != Node.Kind.Text) { problems?.Add(Bad("text in quotes")); return false; }
                    value = n.Text; return true;
                }
                if (type.IsEnum)
                {
                    if (n.Type == Node.Kind.Text)
                    {
                        foreach (string option in Enum.GetNames(type))
                            if (string.Equals(option, n.Text, StringComparison.OrdinalIgnoreCase)) { value = Enum.Parse(type, option); return true; }
                        problems?.Add(Bad("one of " + string.Join(", ", Enum.GetNames(type)))); return false;
                    }
                    if (n.Type == Node.Kind.Number && int.TryParse(n.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int iv)) { value = Enum.ToObject(type, iv); return true; }
                    problems?.Add(Bad("one of " + string.Join(", ", Enum.GetNames(type)))); return false;
                }
                if (type.IsPrimitive || type == typeof(decimal))
                {
                    if (n.Type != Node.Kind.Number) { problems?.Add(Bad("a number")); return false; }
                    if (type == typeof(float) || type == typeof(double) || type == typeof(decimal))
                    {
                        double d = double.Parse(n.Text, NumberStyles.Float, CultureInfo.InvariantCulture);
                        value = Convert.ChangeType(d, type, CultureInfo.InvariantCulture);
                        return true;
                    }
                    if (!long.TryParse(n.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out long l)) { problems?.Add(Bad("a whole number")); return false; }
                    value = Convert.ChangeType(l, type, CultureInfo.InvariantCulture);
                    return true;
                }
                Type item = ListItem(type);
                if (item != null)
                {
                    if (n.Type != Node.Kind.List) { problems?.Add(Bad("a list in [ ]")); return false; }
                    var items = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(item));
                    for (int i = 0; i < n.Items.Count; i++)
                    {
                        object seed = IsScalar(item) ? null : Activator.CreateInstance(item);
                        if (!TryConvert(n.Items[i], item, seed, $"{name}[{i}]", problems, out object v)) return false;
                        items.Add(v);
                    }
                    if (type.IsArray)
                    {
                        Array arr = Array.CreateInstance(item, items.Count);
                        items.CopyTo(arr, 0);
                        value = arr;
                    }
                    else value = items;
                    return true;
                }
                // A nested group: fill the existing one (or a new one) field by field.
                if (n.Type != Node.Kind.Object) { problems?.Add(Bad("a group in { }")); return false; }
                object group = existing ?? Activator.CreateInstance(type);
                Apply(n, group, problems, null, name + ".");
                value = group;
                return true;
            }
            catch (Exception e) when (e is FormatException || e is OverflowException || e is InvalidCastException || e is MissingMethodException)
            {
                problems?.Add(Bad("a valid " + type.Name + " (" + e.Message + ")"));
                return false;
            }
        }

        private static Type ListItem(Type t)
        {
            if (t.IsArray) return t.GetElementType();
            if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(List<>)) return t.GetGenericArguments()[0];
            return null;
        }

        private sealed class Parser
        {
            private readonly string _s;
            private int _i, _line = 1;

            public Parser(string s) { _s = s; }

            public bool AtEnd => _i >= _s.Length;

            public FormatException Fail(string what) => new FormatException($"line {_line}: {what}");

            public void SkipSpace()
            {
                while (_i < _s.Length)
                {
                    char c = _s[_i];
                    if (c == '\n') { _line++; _i++; }
                    else if (char.IsWhiteSpace(c) || c == '﻿') _i++;
                    else if (c == '/' && _i + 1 < _s.Length && _s[_i + 1] == '/') { while (_i < _s.Length && _s[_i] != '\n') _i++; }
                    else if (c == '/' && _i + 1 < _s.Length && _s[_i + 1] == '*')
                    {
                        int end = _s.IndexOf("*/", _i + 2, StringComparison.Ordinal);
                        if (end < 0) throw Fail("a /* comment is never closed");
                        for (int k = _i; k < end; k++) if (_s[k] == '\n') _line++;
                        _i = end + 2;
                    }
                    else break;
                }
            }

            public Node Value()
            {
                if (AtEnd) throw Fail("the text ends too early");
                char c = _s[_i];
                int line = _line;
                if (c == '{') return Object(line);
                if (c == '[') return List(line);
                if (c == '"') return new Node { Type = Node.Kind.Text, Text = Str(), Line = line };
                if (Word("true")) return new Node { Type = Node.Kind.Bool, Bool = true, Line = line };
                if (Word("false")) return new Node { Type = Node.Kind.Bool, Bool = false, Line = line };
                if (Word("null")) return new Node { Type = Node.Kind.Null, Line = line };
                if (c == '-' || c == '+' || c == '.' || char.IsDigit(c)) return Number(line);
                throw Fail($"unexpected '{c}'");
            }

            private bool Word(string w)
            {
                if (string.CompareOrdinal(_s, _i, w, 0, w.Length) != 0) return false;
                int end = _i + w.Length;
                if (end < _s.Length && char.IsLetterOrDigit(_s[end])) return false;
                _i = end;
                return true;
            }

            private Node Object(int line)
            {
                var n = new Node { Type = Node.Kind.Object, Entries = new List<KeyValuePair<string, Node>>(), Line = line };
                _i++;
                while (true)
                {
                    SkipSpace();
                    if (AtEnd) throw Fail("a { is never closed with }");
                    if (_s[_i] == '}') { _i++; return n; }
                    if (_s[_i] != '"') throw Fail("expected a setting name in quotes");
                    string key = Str();
                    SkipSpace();
                    if (AtEnd || _s[_i] != ':') throw Fail($"expected : after \"{key}\"");
                    _i++;
                    SkipSpace();
                    n.Entries.Add(new KeyValuePair<string, Node>(key, Value()));
                    SkipSpace();
                    if (!AtEnd && _s[_i] == ',') { _i++; continue; }
                    if (!AtEnd && _s[_i] == '}') { _i++; return n; }
                    throw Fail($"expected , or }} after \"{key}\"");
                }
            }

            private Node List(int line)
            {
                var n = new Node { Type = Node.Kind.List, Items = new List<Node>(), Line = line };
                _i++;
                while (true)
                {
                    SkipSpace();
                    if (AtEnd) throw Fail("a [ is never closed with ]");
                    if (_s[_i] == ']') { _i++; return n; }
                    n.Items.Add(Value());
                    SkipSpace();
                    if (!AtEnd && _s[_i] == ',') { _i++; continue; }
                    if (!AtEnd && _s[_i] == ']') { _i++; return n; }
                    throw Fail("expected , or ] in a list");
                }
            }

            private string Str()
            {
                var sb = new StringBuilder();
                _i++;
                while (true)
                {
                    if (AtEnd || _s[_i] == '\n') throw Fail("text in quotes is never closed");
                    char c = _s[_i++];
                    if (c == '"') return sb.ToString();
                    if (c != '\\') { sb.Append(c); continue; }
                    if (AtEnd) throw Fail("text ends after \\");
                    char e = _s[_i++];
                    switch (e)
                    {
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (_i + 4 > _s.Length) throw Fail("a \\u escape is cut short");
                            sb.Append((char)int.Parse(_s.Substring(_i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                            _i += 4;
                            break;
                        default: sb.Append(e); break;
                    }
                }
            }

            private Node Number(int line)
            {
                int start = _i;
                while (_i < _s.Length && ("+-.eE_".IndexOf(_s[_i]) >= 0 || char.IsDigit(_s[_i]))) _i++;
                string raw = _s.Substring(start, _i - start).Replace("_", "");
                if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out _)) throw Fail($"\"{raw}\" isn't a number");
                return new Node { Type = Node.Kind.Number, Text = raw.StartsWith("+") ? raw.Substring(1) : raw, Line = line };
            }
        }
    }
}
