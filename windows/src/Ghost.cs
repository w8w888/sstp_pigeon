// Passing messages to the ghost program on this PC (SSP, or anything else that listens for SSTP on port 9801).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Pigeon
{
    /// <summary>Which poses a shell folder can show.</summary>
    static class Poses
    {
        static readonly RegexOptions Plain = RegexOptions.CultureInvariant, NoCase = RegexOptions.CultureInvariant | RegexOptions.IgnoreCase;
        static readonly string[] Pictures = { "png", "apng", "gif", "webp", "bmp", "jpg", "jpeg" };
        static readonly HashSet<int> usual = new HashSet<int>(Enumerable.Range(0, 9).Concat(new[] { 10, 11 }));
        /// <summary>What nearly every ghost has.</summary>
        public static readonly HashSet<int>[] Standard = { usual, usual };
        static readonly Regex PoseTag = new Regex(@"\\(?:s\[(-?[0-9]+)\]|s([0-9])|([hu])|.)", Plain | RegexOptions.Singleline);

        /// <summary>The poses in a surfaces.txt heading: '0,surface5-8,!6' -> 0, 5, 7, 8.</summary>
        static HashSet<int> Numbers(string text)
        {
            var yes = new HashSet<int>();
            var no = new HashSet<int>();
            foreach (var part in text.Split(','))
            {
                var m = Regex.Match(part, @"^\s*(!?)\s*(?:surface)?([0-9]{1,9})(?:-([0-9]{1,9}))?\s*\z", Plain);
                if (!m.Success) continue;
                int a = int.Parse(m.Groups[2].Value), z = m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : a;
                if (a > z) { var t = a; a = z; z = t; }
                (m.Groups[1].Value != "" ? no : yes).UnionWith(Enumerable.Range(a, Math.Min(z - a, 9999) + 1));
            }
            yes.ExceptWith(no);
            return yes;
        }

        /// <summary>
        /// The poses a shell folder can show, for the main character and the partner, or null if unknown.
        /// A pose is a picture named surfaceN, or a surfaces.txt entry made of other pictures or animations.
        /// Aliases can give a pose another number, for one character.
        /// </summary>
        public static HashSet<int>[] In(string folder)
        {
            var texts = new List<byte[]>();
            string[] names;
            try
            {
                names = Directory.GetFileSystemEntries(folder).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).ToArray();
                if (names.Where(n => n.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)).Sum(n => new FileInfo(Path.Combine(folder, n)).Length) > 5000000) return null;
                foreach (var n in names) if (Regex.IsMatch(n, @"^(?:surfaces.*\.txt|alias\.txt)\z", NoCase)) texts.Add(File.ReadAllBytes(Path.Combine(folder, n)));
            }
            catch (Exception e) { if (e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is NotSupportedException) return null; throw; }
            var pictures = new HashSet<int>(names.Select(n => Regex.Match(n, @"^surface([0-9]{1,9})\.(?:" + string.Join("|", Pictures) + @")\z", NoCase)).Where(m => m.Success).Select(m => int.Parse(m.Groups[1].Value)));
            var parts = new Dictionary<int, bool>();
            var moving = new HashSet<int>();
            var defined = new HashSet<int>(pictures);
            var aliases = new[] { new Dictionary<int, HashSet<int>>(), new Dictionary<int, HashSet<int>>() };
            foreach (var raw in texts)
            {
                string text;
                try { text = new UTF8Encoding(false, true).GetString(raw).TrimStart('\ufeff'); }
                catch (DecoderFallbackException) { text = Text.Sjis.GetString(raw); }
                HashSet<int> block = null;
                Dictionary<int, HashSet<int>> alias = null;
                foreach (var full in Regex.Split(text, "\r\n|\n|\r"))
                {
                    var line = Regex.Replace(full, @"\s+//.*\z", "").Trim();
                    var head = Regex.Replace(line, @"\s*\{\}?\z", "");
                    var m = Regex.Match(head, @"^(sakura|kero|char[01])\.surface\.alias\z", Plain);
                    if (m.Success) { alias = aliases[m.Groups[1].Value == "kero" || m.Groups[1].Value == "char1" ? 1 : 0]; block = null; }
                    else if (Regex.IsMatch(head, @"^surface(?:\.append)?\s*[0-9]", Plain))
                    {
                        alias = null;
                        block = Numbers(Regex.Replace(head, @"^surface(?:\.append)?", ""));
                        if (head.StartsWith("surface.append", StringComparison.Ordinal)) block.IntersectWith(defined);      // it only adds to poses that already exist
                        defined.UnionWith(block);
                    }
                    else if (line == "}") { block = null; alias = null; }
                    else if (alias != null)
                    {
                        m = Regex.Match(line, @"^([0-9]{1,9})\s*,\s*\[([0-9\s,]+)\]\z", Plain);
                        if (m.Success) alias[int.Parse(m.Groups[1].Value)] = new HashSet<int>(Regex.Matches(m.Groups[2].Value, "[0-9]{1,9}").Cast<Match>().Select(x => int.Parse(x.Value)));
                    }
                    else if (block != null && block.Count > 0)
                    {
                        m = Regex.Match(line, @"^element[0-9]+,[^,]*,([^,]+)", Plain);
                        if (m.Success)
                        {
                            bool there = Exists(folder, m.Groups[1].Value.Trim());
                            foreach (var n in block) { bool was; parts[n] = (!parts.TryGetValue(n, out was) || was) && there; }
                        }
                        else if (Regex.IsMatch(line, @"^(?:animation)?[0-9]+\.?(?:pattern|interval)", Plain)) moving.UnionWith(block);
                    }
                }
            }
            var found = new HashSet<int>(pictures.Union(moving).Where(n => !parts.ContainsKey(n) || parts[n]).Union(parts.Where(p => p.Value).Select(p => p.Key)));
            if (found.Count == 0) return null;
            return aliases.Select(also => new HashSet<int>(found.Union(also.Keys).Where(n => also.ContainsKey(n) ? also[n].IsSubsetOf(found) : true))).ToArray();
        }
        static bool Exists(string folder, string picture)
        {
            try
            {
                var path = Path.Combine(folder, picture.Replace('/', '\\'));
                return Path.HasExtension(path) ? File.Exists(path) : Pictures.Any(x => File.Exists(path + "." + x));
            }
            catch (ArgumentException) { return false; }
        }

        /// <summary>The script without pose changes the ghost can't make. Its words are untouched.</summary>
        public static string Only(string script, HashSet<int>[] poses)
        {
            int who = 0;
            return PoseTag.Replace(script, m =>
            {
                if (m.Groups[3].Success) who = m.Groups[3].Value == "u" ? 1 : 0;
                var n = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
                if (n == "" || n[0] == '-') return m.Value;
                int pose;
                return int.TryParse(n, out pose) && poses[who].Contains(pose) ? m.Value : Script.Apart(script, m.Index + m.Length);
            });
        }
    }

    /// <summary>Passes messages to the ghost in order, trying again while it's busy, unless the user's settings say not to.</summary>
    class Stage
    {
        class Item { public string Script, Channel, Ghost; public bool Asked; }
        readonly string host = "127.0.0.1";
        readonly int port;
        readonly Settings settings;
        readonly Action<string> say;
        readonly Queue<Item> waiting = new Queue<Item>();
        int unfinished;
        bool down;
        public int Wait = 5000, Tries = 60;

        public Stage(Settings s, int port, Action<string> say) { settings = s; this.port = port; this.say = say; }
        public void Start() { new Thread(Run) { IsBackground = true, Name = "stage" }.Start(); }

        /// <summary>asked: the user pressed Play, so it's performed whatever the settings say.</summary>
        public void Add(string script, string channel, string ghost, bool asked)
        {
            lock (waiting)
            {
                if (waiting.Count < 100)
                {
                    waiting.Enqueue(new Item { Script = script, Channel = channel, Ghost = ghost, Asked = asked });
                    unfinished++;
                    Monitor.PulseAll(waiting);
                    return;
                }
            }
            say("The ghost is too far behind; this message is only shown here.");
        }
        public int Clear()
        {
            lock (waiting) { int n = waiting.Count; waiting.Clear(); unfinished -= n; Monitor.PulseAll(waiting); return n; }
        }
        /// <summary>Waits until everything has been dealt with. For the tests.</summary>
        public void Join() { lock (waiting) while (unfinished > 0) Monitor.Wait(waiting); }

        void Run()
        {
            while (true)
            {
                Item item;
                lock (waiting) { while (waiting.Count == 0) Monitor.Wait(waiting); item = waiting.Dequeue(); }
                try { Perform(item); }
                catch (Exception e) { say("Couldn't pass a message to the ghost: " + e.GetType().Name); }       // one bad message mustn't stop the rest
                lock (waiting) { unfinished--; Monitor.PulseAll(waiting); }
            }
        }

        void Perform(Item i)
        {
            if (i.Asked) down = false;          // the user asked for this one, so say why if it fails
            else
            {
                var play = settings.Now.Play;
                if (play == "none") return;
                if (play == "own")
                {
                    if (i.Ghost == "") return;  // written for no ghost in particular
                    var name = OnScreen();
                    if (name != null && Dialogue.Folded(name) != Dialogue.Folded(i.Ghost)) return;
                }
            }
            Deliver(Request(Fitted(i.Script, i.Ghost), i.Channel, i.Ghost));
        }

        /// <summary>Leaves out poses this ghost doesn't have, so it isn't sent blank or to an error box.</summary>
        string Fitted(string script, string ghost)
        {
            if (!Regex.IsMatch(script, @"\\s[\[0-9]")) return script;
            var folder = Ask("GetProperty[currentghost.shelllist.current.path]");
            HashSet<int>[] poses = null;
            try { if (folder != null && Path.IsPathRooted(folder)) poses = Poses.In(folder); } catch (ArgumentException) { }
            if (poses == null)
            {
                var name = ghost != "" ? OnScreen() : null;
                if (name != null && Dialogue.Folded(name) == Dialogue.Folded(ghost)) return script;     // written for this ghost, so trust it
                poses = Poses.Standard;
            }
            return Poses.Only(script, poses);
        }

        public static byte[] Request(string script, string channel, string ghost)
        {
            // UTF-8, because some Shift_JIS text is also valid UTF-8 with a backslash in a new place. If a ghost program
            // read it that way, a tag that was never checked could appear.
            var lines = new List<string> { "SEND SSTP/1.4", "Sender: SSTP Bottle / " + Text.Clean(channel) + (ghost != "" ? " / " + Text.Clean(ghost) : ""),
                "Option: nobreak", "Script: " + script };       // nobreak: let the ghost finish the previous message first
            if (ghost != "") lines.Add("X-Bottle-IfGhost: " + Text.Clean(ghost));
            lines.Add("Charset: UTF-8");
            return new UTF8Encoding(false).GetBytes(string.Join("\r\n", lines) + "\r\n\r\n");
        }

        void Deliver(byte[] request)
        {
            for (int i = 0; i < Tries; i++)
            {
                int code = -1;
                try
                {
                    using (var s = Net.Connect(host, port, 5000))
                    {
                        Net.SendAll(s, request, 30000);
                        var m = Regex.Match(Encoding.ASCII.GetString(Net.Receive(s, 4096, 30000)), @"^SSTP/[0-9]\.[0-9] ([0-9]{3})");
                        code = m.Success ? int.Parse(m.Groups[1].Value) : 0;
                    }
                }
                catch (TimeoutException)            // it's open, but stuck
                {
                    if (!down) say("The ghost isn't responding. If its program is showing an error box, close it. Messages will only be shown here until then.");
                    down = true;
                    return;
                }
                catch (SocketException) { }
                if (code == -1 || code == 503)      // 503: the program is open, but no ghost is
                {
                    if (!down) say((code == 503 ? "The ghost program is open, but no ghost is on screen." : "No ghost program is running.") + " Messages will only be shown here until one is.");
                    down = true;
                    return;
                }
                down = false;
                if (code != 409)                    // 409 Conflict: the ghost is still talking
                {
                    if (code < 200 || code >= 300) say("The ghost program didn't accept a message: code " + code + ".");
                    return;
                }
                Thread.Sleep(Wait);
            }
            say("The ghost stayed busy, so one message was only shown here.");
        }

        /// <summary>The first line of the ghost program's answer, or null.</summary>
        string Ask(string command)
        {
            var data = new List<byte>();
            try
            {
                using (var s = Net.Connect(host, port, 3000))
                {
                    Net.SendAll(s, Encoding.UTF8.GetBytes("EXECUTE SSTP/1.3\r\nSender: Pigeon\r\nCommand: " + command + "\r\nCharset: UTF-8\r\n\r\n"), 5000);
                    while (data.Count < 4096)
                    {
                        byte[] more;
                        try { more = Net.Receive(s, 4096, 5000); } catch (TimeoutException) { break; }
                        if (more.Length == 0) break;
                        data.AddRange(more);
                        var soFar = Encoding.ASCII.GetString(data.ToArray());
                        int gap = soFar.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                        if (gap >= 0 && soFar.IndexOf("\r\n", gap + 4, StringComparison.Ordinal) > gap + 4) break;
                    }
                }
            }
            catch (SocketException) { return null; }
            catch (TimeoutException) { return null; }
            var bytes = data.ToArray();
            var charset = Regex.Match(Encoding.ASCII.GetString(bytes), "^Charset: *(shift_jis|windows-31j|cp932)", RegexOptions.IgnoreCase | RegexOptions.Multiline);
            var answer = (charset.Success ? Text.Sjis : Encoding.UTF8).GetString(bytes);
            int split = answer.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            if (split < 0 || !Regex.IsMatch(answer, @"^SSTP/[0-9]\.[0-9] 200")) return null;
            var first = Text.Clean(answer.Substring(split).Trim().Split('\r')[0]).Trim();
            return first != "" ? first : null;
        }
        /// <summary>The main character's name, or null if it can't be found out.</summary>
        string OnScreen()
        {
            var name = (Ask("GetName") ?? "").Split(',')[0].Trim();
            return name != "" ? name : null;
        }
    }
}
