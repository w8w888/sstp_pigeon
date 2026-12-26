// Writing messages: lines of dialogue to a script and back, and the checks before sending.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Pigeon
{
    /// <summary>One stretch of speech: who says it (0 main character, 1 partner), with which face, and the words.</summary>
    class Line
    {
        public int Who, Face;
        public string Text = "";
        public Line(int who = 0) { Who = who; Face = who == 0 ? 0 : 10; }
        public Line(int who, int face, string text) { Who = who; Face = Clamp(face); Text = text; }
        public static int Clamp(int face) { return Math.Max(-1, Math.Min(99999, face)); }
    }

    /// <summary>What a check of the draft found. Any problem means it can't be sent.</summary>
    class Checked
    {
        public string Script = "";
        public List<string> Problems = new List<string>(), Warnings = new List<string>();
        public int Bytes, Seq;
        public List<Line> Rows = new List<Line>();
    }

    static class Dialogue
    {
        const int MaxBytes = 5000;          // our own cap; a few archived messages reach 8000, but 99% are under 750
        const int LongBytes = 750;
        public const int MaxRows = 100;     // more speech bubbles than this are shown as one long one
        static readonly RegexOptions Plain = RegexOptions.CultureInvariant;

        // Characters that other keyboards and web pages use, which Windows Shift_JIS spells differently.
        static readonly Dictionary<char, char> same = new Dictionary<char, char> {
            { '\u301c', '\uff5e' }, { '\u2212', '\uff0d' }, { '\u2014', '\u2015' }, { '\u2016', '\u2225' }, { '\u00a5', '\uffe5' }, { '\u00a2', '\uffe0' },
            { '\u00a3', '\uffe1' }, { '\u00ac', '\uffe2' }, { '\u2022', '\u30fb' }, { '\u2013', '-' }, { '\u00a0', ' ' }, { '\u201f', '\u201d' } };
        public static string ForWindows(string s)
        {
            return new string(Text.Normal(s, NormalizationForm.FormC).Select(c => same.ContainsKey(c) ? same[c] : c).ToArray());
        }

        /// <summary>Text for comparing, where width and capitals don't matter.</summary>
        public static string Folded(string s) { return Text.Normal(s, NormalizationForm.FormKC).ToUpperInvariant().ToLowerInvariant(); }

        static readonly Regex LineBreak = new Regex("\r\n|[\n\r\x0b\x0c\x1c-\x1e\x85\u2028\u2029]", Plain);

        /// <summary>Lines of dialogue -> a script, laid out the way Bottle users write them.</summary>
        public static string ToScript(IEnumerable<Line> rows)
        {
            var o = new StringBuilder();
            int speaker = 0;
            var faces = new[] { 0, 10 };
            var spoken = new[] { false, false };
            bool said = false;
            foreach (var row in rows)
            {
                var text = row.Text.Trim();
                if (text == "") continue;
                int who = row.Who == 0 ? 0 : 1, face = Line.Clamp(row.Face);
                if (said) o.Append(@"\w9\w9");
                if (who != speaker) o.Append(who == 1 ? @"\u" : @"\h");
                if (spoken[who]) o.Append(@"\n\n");
                if (face != faces[who]) o.Append(@"\s[" + face + "]");
                // A bracket straight after a tag would be read as part of it, so a tiny pause goes between.
                o.Append(string.Join(@"\n", LineBreak.Split(Script.AsText(text)).Select(t => (t.StartsWith("[", StringComparison.Ordinal) ? @"\w1" : "") + t)));
                speaker = who; faces[who] = face; spoken[who] = true; said = true;
            }
            return said ? @"\t\u\s[10]\h\s[0]" + o + @"\e" : "";
        }

        static readonly Regex Token = new Regex(@"\\URL(?:\[(?:\\.|[^\]\\]){0,2000}\])+|\\s\[(-?[0-9]+)\]|\\s([0-9])|\\n\[half\]|\\w[0-9]|\\([a-zA-Z])|\\_[a-z]"
            + @"|\\(.)|([^\\]+)", Plain | RegexOptions.Singleline);

        /// <summary>A script -> who says what, with which face. Used to show messages and to edit them.</summary>
        public static List<Line> ToRows(string script)
        {
            var rows = new List<Line>();
            var words = new List<StringBuilder>();
            int who = 0;
            var faces = new[] { 0, 10 };
            bool fresh = true;
            Action<string> add = text =>
            {
                if (fresh || rows.Count == 0) { rows.Add(new Line(who, faces[who], "")); words.Add(new StringBuilder()); fresh = false; }
                words[words.Count - 1].Append(text);
            };
            for (var m = Token.Match(script); m.Success; m = m.NextMatch())
            {
                var tag = m.Value;
                var letter = m.Groups[3].Value;
                if (m.Groups[5].Success) add(Regex.Replace(tag, "[\r\n]", ""));
                else if (tag.StartsWith(@"\URL", StringComparison.Ordinal)) continue;
                else if (m.Groups[1].Success || m.Groups[2].Success)
                {
                    faces[who] = Line.Clamp(int.Parse(Text.Cut(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value, 9)));
                    if (!fresh && rows.Count > 0 && words[words.Count - 1].ToString().Trim() != "") fresh = true;
                    else if (rows.Count > 0 && !fresh) rows[rows.Count - 1].Face = faces[who];
                }
                else if (tag.StartsWith(@"\n", StringComparison.Ordinal)) { if (rows.Count > 0 && !fresh) words[words.Count - 1].Append("\n"); }
                else if (letter == "h" || letter == "u") { who = letter == "h" ? 0 : 1; fresh = true; }
                else if (letter == "c") fresh = true;
                else if (letter == "e") break;
                else if (m.Groups[4].Success) add(m.Groups[4].Value);
            }
            for (int i = 0; i < rows.Count; i++)
                rows[i].Text = Text.Clean(Regex.Replace(words[i].ToString(), "\n{3,}", "\n\n").Trim().Replace("\n", "\ue000")).Replace("\ue000", "\n");
            return rows.Where(r => r.Text != "").ToList();
        }

        /// <summary>ToRows, but with the end of a very long exchange run together, so drawing it stays quick.</summary>
        public static List<Line> Shown(string script)
        {
            var rows = ToRows(script);
            if (rows.Count <= MaxRows) return rows;
            var last = rows[MaxRows - 1];
            last.Text = string.Join("\n", rows.Skip(MaxRows - 1).Select(r => r.Text));
            return rows.Take(MaxRows).ToList();
        }

        /// <summary>Checks a script before it's sent. Bottle requires clients to block tags it doesn't allow.</summary>
        public static Checked Check(string script)
        {
            var done = new Checked();
            var problems = done.Problems;
            script = ForWindows(Regex.Replace(script, "[\r\n]", "")).Trim();
            if (script == "") { problems.Add("There's nothing to send yet."); return done; }
            if (Text.Unsafe.IsMatch(script)) problems.Add("It contains invisible control characters.");
            int pos = 0, urls = 0;
            bool together = false;
            var o = new StringBuilder();            // the script, with a backslash added before ordinary percent signs
            while (pos < script.Length)
            {
                var ch = script[pos];
                if (ch == '\\')
                {
                    var m = Script.Tag.Match(script, pos);
                    if (!m.Success)
                    {
                        problems.Add(@"Bottle doesn't allow this tag: " + Text.Clean(Text.Cut(script.Substring(pos), 12)) + @"  (write \\ for a backslash)");
                        break;
                    }
                    var tag = m.Value;
                    if (m.Groups["url"].Success)
                    {
                        urls++;
                        var args = Script.Args.Matches(tag).Cast<Match>().Select(x => x.Groups[1].Value).ToList();
                        var links = args.Count == 1 ? args : args.Where((x, i) => i % 2 == 1).ToList();
                        if (args.Count == 2 || args.Count > 15 || args.Count > 2 && args.Count % 2 == 0)
                            problems.Add(@"The \URL tag needs one address, or a cancel label and then pairs of address and label (up to 7).");
                        else if (!links.All(u => Regex.IsMatch(u, @"^http://[^\s\]\\]+\z")))
                            problems.Add(@"The \URL tag only takes addresses starting with http://. Put an https:// address in the text instead.");
                    }
                    else if (tag == @"\_s") together = !together;
                    else if (together && (tag == @"\h" || tag == @"\u")) done.Warnings.Add(@"It changes speaker while both are speaking together (\_s).");
                    o.Append(tag);
                    pos += m.Length;
                }
                else if (ch == '%')
                {
                    var m = Script.Meta.Match(script, pos);
                    o.Append(m.Success ? m.Value : @"\%");
                    pos += m.Success ? m.Length : 1;
                }
                else { o.Append(ch); pos++; }
            }
            script = o + script.Substring(pos);
            if (urls > 1) problems.Add(@"Only one \URL tag is allowed.");
            var bad = Text.Characters(script).Distinct().Where(c => !Text.Fits(c)).ToList();
            if (bad.Count > 0) problems.Add("Bottle can't carry these characters: " + string.Join(" ", bad.Take(10)) + "  (emoji and some accents don't work)");
            if (problems.Count == 0 && urls == 0 && ToRows(script).Count == 0) problems.Add("There's nothing to say yet.");
            script = Script.WithEnd(script);
            done.Bytes = Text.Sjis.GetByteCount(script);
            if (done.Bytes > MaxBytes) problems.Add("It's too long: " + done.Bytes + " bytes. The limit here is " + MaxBytes + ".");
            else if (done.Bytes > LongBytes) done.Warnings.Add("It's long. Most messages are much shorter.");
            if (!script.StartsWith(@"\t", StringComparison.Ordinal)) done.Warnings.Add(@"Bottle suggests starting with \t, so other events don't interrupt it.");
            done.Script = script;
            done.Warnings = done.Warnings.Distinct().ToList();
            done.Rows = ToRows(script);
            return done;
        }
    }
}
