using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace FlareAI.Core.Editing
{
    /// <summary>
    /// An XML file edited as text: elements and attribute values are found by position and only those characters are
    /// replaced, so the encoding, byte order mark, XML declaration, line endings and layout stay as they were.
    /// </summary>
    public sealed class XmlSource
    {
        private readonly List<Edit> _edits = new List<Edit>();
        private readonly HashSet<int> _dropped = new HashSet<int>();
        private Encoding _encoding;
        private byte[] _preamble;
        private byte[] _original;
        private bool _plain;

        private sealed class Edit { public int Start, Length; public string Text; }

        private XmlSource() { }

        /// <summary>The file's full path, or the name the caller gave.</summary>
        public string Path { get; private set; }
        /// <summary>The text as read, without the byte order mark. Positions are into this.</summary>
        public string Text { get; private set; }
        public XmlSourceElement Root { get; private set; }
        /// <summary>Every element, in document order.</summary>
        public IList<XmlSourceElement> Elements { get; private set; }
        /// <summary>The line ending the file uses, for text that is added to it.</summary>
        public string NewLine { get; private set; }
        public byte[] Original { get { return _original; } }
        public bool HasEdits { get { return _edits.Count > 0; } }

        public static XmlSource Read(string path) { return Parse(File.ReadAllBytes(path), path); }

        /// <summary>Throws <see cref="XmlException"/> when the bytes aren't well-formed XML that can be written back exactly.</summary>
        public static XmlSource Parse(byte[] bytes, string path)
        {
            var s = new XmlSource { Path = path };
            s.Load(bytes);
            return s;
        }

        /// <summary>A file of plain text, a style sheet, edited the same way. It has no elements.</summary>
        public static XmlSource ParseText(byte[] bytes, string path)
        {
            var s = new XmlSource { Path = path, _plain = true };
            s.Load(bytes);
            return s;
        }

        /// <summary>True for a file read with <see cref="ParseText"/>.</summary>
        public bool IsPlainText { get { return _plain; } }

        /// <summary>True when the bytes look like XML, so a file that then fails to parse is worth reporting.</summary>
        public static bool LooksLikeXml(byte[] bytes)
        {
            var i = 0;
            if (bytes.Length > 2 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) i = 3;
            else if (bytes.Length > 1 && (bytes[0] == 0xFF && bytes[1] == 0xFE || bytes[0] == 0xFE && bytes[1] == 0xFF)) i = 2;
            while (i < bytes.Length && (bytes[i] == 0 || bytes[i] == ' ' || bytes[i] == '\t' || bytes[i] == '\r' || bytes[i] == '\n')) i++;
            return i < bytes.Length && bytes[i] == '<';
        }

        private void Load(byte[] bytes)
        {
            _original = bytes;
            _encoding = Detect(bytes, _plain, out _preamble);
            try { Text = _encoding.GetString(bytes, _preamble.Length, bytes.Length - _preamble.Length); }
            catch (DecoderFallbackException) { throw new XmlException("The file's text doesn't match its encoding."); }
            if (!Encode(Text).SequenceEqual(bytes)) throw new XmlException("The file can't be written back exactly.");
            if (!_plain) Verify(Text);
            var newline = Text.IndexOf('\n');
            NewLine = newline < 0 || newline > 0 && Text[newline - 1] == '\r' ? "\r\n" : "\n";
            Elements = new List<XmlSourceElement>();
            Root = null;
            if (!_plain) Scan();
            _edits.Clear();
            _dropped.Clear();
        }

        private static Encoding Detect(byte[] b, bool plain, out byte[] preamble)
        {
            Func<string, Encoding> strict = name => Encoding.GetEncoding(name, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
            preamble = new byte[0];
            if (b.Length > 2 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) { preamble = new byte[] { 0xEF, 0xBB, 0xBF }; return strict("utf-8"); }
            if (b.Length > 1 && b[0] == 0xFF && b[1] == 0xFE) { preamble = new byte[] { 0xFF, 0xFE }; return strict("utf-16"); }
            if (b.Length > 1 && b[0] == 0xFE && b[1] == 0xFF) { preamble = new byte[] { 0xFE, 0xFF }; return strict("utf-16BE"); }
            if (b.Length > 1 && b[0] == '<' && b[1] == 0) return strict("utf-16");
            if (b.Length > 1 && b[0] == 0 && b[1] == '<') return strict("utf-16BE");
            var head = Encoding.ASCII.GetString(b, 0, Math.Min(b.Length, 200));
            var declared = Regex.Match(head, plain ? "^@charset \"([A-Za-z0-9._-]+)\"" : "^<\\?xml[^>]*?encoding\\s*=\\s*[\"']([A-Za-z0-9._-]+)[\"']");
            if (!declared.Success) return strict("utf-8");
            try { return strict(declared.Groups[1].Value); }
            catch (ArgumentException) { throw new XmlException("The file names an encoding Windows doesn't have."); }
        }

        private byte[] Encode(string text)
        {
            var body = _encoding.GetBytes(text);
            var all = new byte[_preamble.Length + body.Length];
            _preamble.CopyTo(all, 0);
            body.CopyTo(all, _preamble.Length);
            return all;
        }

        private static void Verify(string text)
        {
            using (var sr = new StringReader(text))
            using (var r = XmlReader.Create(sr, SafeXml.Settings()))
                while (r.Read()) { }
        }

        /// <summary>Replaces <paramref name="length"/> characters of <see cref="Text"/>. Two replacements must not overlap.</summary>
        public void Replace(int start, int length, string text)
        {
            if (start < 0 || length < 0 || start + length > Text.Length) throw new ArgumentOutOfRangeException("start");
            // The edits are in order and don't overlap, so only the two beside the new one can.
            var at = IndexAfter(start, length > 0);
            var before = at > 0 ? _edits[at - 1] : null;
            var after = at < _edits.Count ? _edits[at] : null;
            if (before != null && start < before.Start + before.Length && before.Start < start + length
                || after != null && start < after.Start + after.Length && after.Start < start + length)
                throw new InvalidOperationException("Two changes to the same text.");
            _edits.Insert(at, new Edit { Start = start, Length = length, Text = text });
        }

        // Edits are kept by position, at one position insertions first in the order they were asked for.
        private int IndexAfter(int start, bool replaces)
        {
            int low = 0, high = _edits.Count;
            while (low < high)
            {
                var middle = (low + high) / 2;
                var e = _edits[middle];
                if (e.Start < start || e.Start == start && (replaces || e.Length == 0)) low = middle + 1;
                else high = middle;
            }
            return low;
        }

        /// <summary>
        /// Takes text out, along with any replacement already asked for inside it. Removals that overlap become one.
        /// </summary>
        public void Remove(int start, int length)
        {
            var end = start + length;
            foreach (var e in _edits.Where(e => e.Text.Length == 0 && e.Start < end && start < e.Start + e.Length))
            {
                start = Math.Min(start, e.Start);
                end = Math.Max(end, e.Start + e.Length);
            }
            length = end - start;
            var i = IndexAfter(start - 1, true);
            while (i < _edits.Count && _edits[i].Start <= end)
            {
                var e = _edits[i];
                if (e.Start >= start && e.Start + e.Length <= end && (e.Length > 0 || e.Start > start && e.Start < end)) _edits.RemoveAt(i);
                else i++;
            }
            Replace(start, length, "");
        }

        /// <summary>Where the links <see cref="TopicLinks.Drop"/> has taken out start.</summary>
        internal HashSet<int> Dropped { get { return _dropped; } }

        /// <summary>True when the text is already being taken out.</summary>
        internal bool IsRemoved(int start, int length)
        {
            return _edits.Any(e => e.Text.Length == 0 && e.Start <= start && start + length <= e.Start + e.Length);
        }

        /// <summary>The file with the replacements made. Without any, the bytes that were read.</summary>
        public byte[] ToBytes()
        {
            if (_edits.Count == 0) return _original;
            var sb = new StringBuilder();
            var at = 0;
            foreach (var e in _edits)
            {
                sb.Append(Text, at, e.Start - at).Append(e.Text);
                at = e.Start + e.Length;
            }
            sb.Append(Text, at, Text.Length - at);
            var result = sb.ToString();
            if (!_plain) Verify(result);
            try { return Encode(result); }
            catch (EncoderFallbackException) { throw new ChangeNotMadeException("This file's encoding can't hold the new text: " + System.IO.Path.GetFileName(Path)); }
        }

        /// <summary>Takes the replaced text as the file's text, as if it had been written and read again.</summary>
        public void Accept()
        {
            if (_edits.Count > 0) Load(ToBytes());
        }

        /// <summary>An attribute value ready to go between <paramref name="quote"/> characters.</summary>
        public static string EscapeAttribute(string value, char quote)
        {
            var s = value.Replace("&", "&amp;").Replace("<", "&lt;");
            return quote == '"' ? s.Replace("\"", "&quot;") : s.Replace("'", "&apos;");
        }

        // The text is already known to be well-formed, so this only has to find where things are.
        private void Scan()
        {
            var t = Text;
            var open = new Stack<XmlSourceElement>();
            var i = 0;
            while ((i = t.IndexOf('<', i)) >= 0)
            {
                if (At(t, i, "<!--")) i = t.IndexOf("-->", i + 4, StringComparison.Ordinal) + 3;
                else if (At(t, i, "<![CDATA[")) i = t.IndexOf("]]>", i + 9, StringComparison.Ordinal) + 3;
                else if (At(t, i, "<?")) i = t.IndexOf("?>", i + 2, StringComparison.Ordinal) + 2;
                else if (At(t, i, "<!")) i = DoctypeEnd(t, i);
                else if (At(t, i, "</"))
                {
                    var e = open.Pop();
                    e.InnerEnd = i;
                    i = t.IndexOf('>', i) + 1;
                    e.End = i;
                }
                else i = StartTag(t, i, open);
            }
        }

        private static bool At(string t, int i, string s) { return string.CompareOrdinal(t, i, s, 0, s.Length) == 0; }

        private static int DoctypeEnd(string t, int i)
        {
            var depth = 0;
            var quote = '\0';
            for (i += 2; i < t.Length; i++)
            {
                var c = t[i];
                if (quote != '\0') { if (c == quote) quote = '\0'; }
                else if (c == '"' || c == '\'') quote = c;
                else if (c == '[') depth++;
                else if (c == ']') depth--;
                else if (c == '>' && depth <= 0) return i + 1;
            }
            return t.Length;
        }

        private int StartTag(string t, int i, Stack<XmlSourceElement> open)
        {
            var e = new XmlSourceElement { Start = i };
            var j = i + 1;
            while (!char.IsWhiteSpace(t[j]) && t[j] != '/' && t[j] != '>') j++;
            e.Name = t.Substring(i + 1, j - i - 1);
            e.NameEnd = j;
            while (true)
            {
                while (char.IsWhiteSpace(t[j])) j++;
                if (t[j] == '/' || t[j] == '>') break;
                var nameStart = j;
                while (t[j] != '=' && !char.IsWhiteSpace(t[j])) j++;
                var name = t.Substring(nameStart, j - nameStart);
                while (t[j] != '"' && t[j] != '\'') j++;
                var end = t.IndexOf(t[j], j + 1);
                e.Attributes.Add(new XmlSourceAttribute(name, t.Substring(j + 1, end - j - 1), j + 1, t[j]));
                j = end + 1;
            }
            e.Parent = open.Count > 0 ? open.Peek() : null;
            if (e.Parent != null) e.Parent.Children.Add(e); else Root = e;
            Elements.Add(e);
            if (t[j] == '/') { e.End = j + 2; e.InnerEnd = -1; return j + 2; }
            e.InnerStart = j + 1;
            open.Push(e);
            return j + 1;
        }
    }

    /// <summary>An element's place in <see cref="XmlSource.Text"/>.</summary>
    public sealed class XmlSourceElement
    {
        internal XmlSourceElement()
        {
            Attributes = new List<XmlSourceAttribute>();
            Children = new List<XmlSourceElement>();
        }

        /// <summary>The name as written, prefix included.</summary>
        public string Name { get; internal set; }
        /// <summary>The position of its "&lt;".</summary>
        public int Start { get; internal set; }
        /// <summary>The position after its last "&gt;".</summary>
        public int End { get; internal set; }
        internal int NameEnd { get; set; }
        /// <summary>The position after the start tag; 0 when the element closes itself.</summary>
        public int InnerStart { get; internal set; }
        /// <summary>The position of the end tag; -1 when the element closes itself.</summary>
        public int InnerEnd { get; internal set; }
        public bool IsEmpty { get { return InnerEnd < 0; } }
        public XmlSourceElement Parent { get; internal set; }
        public IList<XmlSourceElement> Children { get; private set; }
        public IList<XmlSourceAttribute> Attributes { get; private set; }

        public XmlSourceAttribute Attribute(string name) { return Attributes.FirstOrDefault(a => a.Name == name); }
        /// <summary>The attribute's value with entities read, or null.</summary>
        public string Value(string name) { var a = Attribute(name); return a == null ? null : a.Value; }
    }

    public sealed class XmlSourceAttribute
    {
        private readonly int[] _map;   // where each character of Value starts in the raw text

        /// <param name="entities">False for plain text, where "&amp;amp;" means itself.</param>
        internal XmlSourceAttribute(string name, string raw, int start, char quote, bool entities = true)
        {
            Name = name; ValueStart = start; ValueLength = raw.Length; Quote = quote;
            var sb = new StringBuilder(raw.Length);
            var map = new List<int>(raw.Length + 1);
            for (var i = 0; i < raw.Length;)
            {
                var next = i + 1;
                var text = raw[i].ToString();
                var semi = entities && raw[i] == '&' ? raw.IndexOf(';', i) : -1;
                if (semi > 0)
                {
                    var read = Entity(raw.Substring(i + 1, semi - i - 1));
                    if (read != null) { text = read; next = semi + 1; }
                }
                foreach (var c in text) { sb.Append(c); map.Add(i); }
                i = next;
            }
            map.Add(raw.Length);
            Value = sb.ToString();
            _map = map.ToArray();
        }

        private static string Entity(string name)
        {
            switch (name)
            {
                case "amp": return "&";
                case "lt": return "<";
                case "gt": return ">";
                case "quot": return "\"";
                case "apos": return "'";
            }
            if (name.Length < 2 || name[0] != '#') return null;
            var code = name[1] == 'x' ? Convert.ToInt32(name.Substring(2), 16) : int.Parse(name.Substring(1), System.Globalization.CultureInfo.InvariantCulture);
            return char.ConvertFromUtf32(code);
        }

        public string Name { get; private set; }
        public string Value { get; private set; }
        public char Quote { get; private set; }
        /// <summary>The position of the raw value in the file's text, and its length.</summary>
        public int ValueStart { get; private set; }
        public int ValueLength { get; private set; }

        /// <summary>The position in the file's text of the character at <paramref name="index"/> of <see cref="Value"/>.</summary>
        public int Position(int index) { return ValueStart + _map[index]; }
    }
}
