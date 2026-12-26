// SSTP Bottle's protocol: checking scripts, passing them to a ghost, the anonymous ID, and talking to the server.
// Follows http://bottle.mikage.to/doc/inside/slpp.html (SLPP 2.0). Ported from the Mac version's src/bottle_receiver.py.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;

namespace Pigeon
{
    /// <summary>Something to tell the user; retrying won't help.</summary>
    class BottleError : Exception
    {
        public bool Refused;            // Bottle clearly said no, so nothing was done
        public BottleError(string why) : base(why) { }
    }

    /// <summary>The connection dropped; reconnecting may help.</summary>
    class Disconnected : Exception
    {
        public bool NeverSent;          // the request can't have reached Bottle
        public bool Asleep;             // it was the PC sleeping, so try again soon
        public Disconnected(string why) : base(why) { }
    }

    /// <summary>'Key: Value' lines. Keys ignore case and can repeat.</summary>
    class Pairs
    {
        readonly Dictionary<string, List<string>> all = new Dictionary<string, List<string>>();
        static readonly Regex Line = new Regex(@"^(.+?):\s+(.+)$", RegexOptions.CultureInvariant);
        public Pairs(IEnumerable<string> lines)
        {
            foreach (var l in lines)
            {
                var m = Line.Match(l);
                if (!m.Success) continue;
                var key = m.Groups[1].Value.ToLowerInvariant();
                if (!all.ContainsKey(key)) all[key] = new List<string>();
                all[key].Add(m.Groups[2].Value);
            }
        }
        public string First(string key, string otherwise = "") { var v = All(key); return v.Count > 0 ? v[0] : otherwise; }
        public List<string> All(string key) { List<string> v; return all.TryGetValue(key.ToLowerInvariant(), out v) ? v : new List<string>(); }
    }

    static class Text
    {
        /// <summary>Windows Shift_JIS, as Bottle uses. Anything it can't hold becomes "?", never a lookalike.</summary>
        public static readonly Encoding Sjis = Encoding.GetEncoding(932, new EncoderReplacementFallback("?"), new DecoderReplacementFallback("\ufffd"));
        static readonly Encoding strict = Encoding.GetEncoding(932, new EncoderExceptionFallback(), new DecoderReplacementFallback("\ufffd"));

        public static readonly Regex Unsafe = new Regex("[\x00-\x1f\x7f-\x9f\u061c\u200e\u200f\u2028-\u202e\u2066-\u2069]", RegexOptions.CultureInvariant);
        /// <summary>Removes control characters, including the ones that reorder text.</summary>
        public static string Clean(string s) { return Unsafe.Replace(s, ""); }

        /// <summary>A plain count, or null. int.Parse alone would also take signs and spaces.</summary>
        public static int? Number(string s) { return Regex.IsMatch(s, @"^[0-9]{1,9}\z") ? int.Parse(s) : (int?)null; }

        /// <summary>'name (number of people)' -> the name, and the number if there is one.</summary>
        public static string HeadCount(string entry, out int? people)
        {
            var m = Regex.Match(entry.TrimEnd(), @"\(([0-9]{1,9})\)\z");
            people = m.Success ? int.Parse(m.Groups[1].Value) : (int?)null;
            return m.Success ? entry.Substring(0, m.Index).TrimEnd() : entry;
        }

        public static bool Fits(string s)
        {
            try { return strict.GetString(strict.GetBytes(s)) == s; } catch (EncoderFallbackException) { return false; }
        }

        /// <summary>Whole characters, keeping surrogate pairs (such as emoji) together.</summary>
        public static IEnumerable<string> Characters(string s)
        {
            for (int i = 0; i < s.Length; i++)
                if (char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) { yield return s.Substring(i, 2); i++; }
                else yield return s.Substring(i, 1);
        }

        /// <summary>Normalize() refuses text with half a character in it, so those are replaced first.</summary>
        public static string Normal(string s, NormalizationForm form)
        {
            var whole = Regex.Replace(s, "[\ud800-\udbff](?![\udc00-\udfff])|(?<![\ud800-\udbff])[\udc00-\udfff]|[\ufffe\uffff]", "\ufffd");
            try { return whole.Normalize(form); } catch (ArgumentException) { return whole; }
        }

        /// <summary>At most this long, without leaving half a character at the end.</summary>
        public static string Cut(string s, int most) { return s.Length <= most ? s : s.Substring(0, most > 0 && char.IsHighSurrogate(s[most - 1]) ? most - 1 : most); }
    }

    /// <summary>Splits the server's stream into blocks separated by blank lines.</summary>
    class BlockReader
    {
        const int MaxCommand = 256 * 1024;
        readonly Socket sock;
        readonly byte[] chunk = new byte[8192];
        MemoryStream line = new MemoryStream();
        readonly Queue<byte[]> ready = new Queue<byte[]>();
        List<string> lines = new List<string>();
        int size;
        public DateTime Heard = DateTime.UtcNow;       // when anything last arrived, even a blank line

        public BlockReader(Socket s) { sock = s; }

        /// <summary>The next block, or null if none is complete within this time.</summary>
        public List<string> Next(int milliseconds)
        {
            var until = Environment.TickCount + milliseconds;
            while (true)
            {
                while (ready.Count > 0)
                {
                    var raw = ready.Dequeue();
                    int n = raw.Length;
                    while (n > 0 && raw[n - 1] == 13) n--;
                    if (n > 0) { size += n; lines.Add(Text.Sjis.GetString(raw, 0, n)); }
                    else if (lines.Count > 0) { var block = lines; lines = new List<string>(); size = 0; return block; }
                }
                if (size + line.Length > MaxCommand) throw new Disconnected("the server sent an oversized message");
                int got;
                try
                {
                    // Poll, because a Windows socket can't be relied on after a receive has timed out.
                    if (!sock.Poll(Math.Max(0, until - Environment.TickCount) * 1000, SelectMode.SelectRead)) return null;
                    got = sock.Receive(chunk);
                }
                catch (SocketException e) { throw new Disconnected(e.Message); }
                catch (ObjectDisposedException) { throw new Disconnected("the connection was closed"); }
                if (got == 0) throw new Disconnected("the server closed the connection");
                Heard = DateTime.UtcNow;
                int from = 0;
                for (int i = 0; i < got; i++)
                    if (chunk[i] == 10)
                    {
                        line.Write(chunk, from, i - from);
                        ready.Enqueue(line.ToArray());
                        line = new MemoryStream();
                        from = i + 1;
                    }
                line.Write(chunk, from, got - from);
            }
        }
    }

    /// <summary>A script checked and converted for the ghost.</summary>
    class Prepared
    {
        public string Script, Problem;                  // one of them is null
        public List<string> Links = new List<string>();
    }

    /// <summary>Script checks and conversion. Mirrors tagpat.txt from SSTP Bottle Client 2.75: a tag is allowed only if listed.</summary>
    static class Script
    {
        public const int MaxLength = 20000;
        // The limits here keep a hostile message from being slow to read. \G: exactly where we're looking, not later on.
        public const string Arg = @"\[((?:\\.|[^\]\\]){0,2000})\]";
        const string ArgPlain = @"\[(?:(?:\\.|[^\]\\]){0,2000})\]";
        const string MetaPattern = @"%(?:selfname2?|keroname|username|screenwidth|screenheight|month|day|hour|minute"
            + @"|second|wronghour|songname|exh|by|bm|bd|et|ms|mz|ml|mc|mh|mt|me|mp|m\?|dms|c|0|1)";
        static readonly RegexOptions Plain = RegexOptions.CultureInvariant;
        public static readonly Regex Tag = new Regex(@"\G\\(?:"
            + @"(?<esc>[\\%\]])"
            + @"|(?<url>URL(?:" + ArgPlain + @")+)"
            + @"|s\[-?[0-9]{1,9}\]|s[0-9]"
            + @"|n\[half\]|n(?!\[)"
            + @"|w[0-9]"
            + @"|_[sq](?!\[)"
            + @"|[huetc](?!\[)"
            + @")", Plain);
        public static readonly Regex Meta = new Regex(@"\G" + MetaPattern, Plain);
        public static readonly Regex Args = new Regex(Arg, Plain);
        static readonly Regex End = new Regex(@"(?<!\\)(?:\\\\)*\\e", Plain);
        static readonly Regex Held = new Regex(@"\\URL|\\_[sq]|\\c|\\.|" + MetaPattern, Plain);

        /// <summary>Text that a ghost should show literally, not run as a tag.</summary>
        public static string AsText(string s) { return s.Replace(@"\", @"\\").Replace("%", @"\%"); }

        public static string WithEnd(string s) { return End.IsMatch(s) ? s : s + @"\e"; }

        /// <summary>Shows a \URL tag's links as plain text, like the official client's "no choices" setting.</summary>
        static string UrlToText(string tag, out List<string> links)
        {
            var args = Args.Matches(tag).Cast<Match>().Select(m => Regex.Replace(m.Groups[1].Value, @"\\(.)", "$1")).ToList();
            var pairs = new List<string[]>();
            if (args.Count == 1) pairs.Add(new[] { args[0], "" });
            else                                        // [cancel][url1][label1][url2][label2]...
                for (int i = 1; i < args.Count && pairs.Count < 7; i += 2)
                    pairs.Add(new[] { args[i], i + 1 < args.Count ? args[i + 1] : "" });
            pairs = pairs.Where(p => Regex.IsMatch(p[0], @"^https?://\S+\z")).ToList();
            links = pairs.Select(p => p[0]).ToList();
            var text = string.Concat(pairs.Select(p => @"\n{" + AsText(p[0]) + "}" + (p[1] != "" ? "(" + AsText(p[1]) + ")" : "")));
            return text != "" ? @"\_q" + text + @"\_q" : "";
        }

        /// <summary>What to leave where a tag was dropped: a tiny pause if a bracket follows, or it would join the tag before.</summary>
        public static string Apart(string script, int end) { return end < script.Length && script[end] == '[' ? @"\w1" : ""; }

        public static Prepared Prepare(string script)
        {
            Func<string, Prepared> no = why => new Prepared { Problem = why };
            if (script.Length > MaxLength) return no("it is too long");
            if (Text.Unsafe.IsMatch(script)) return no("it contains control characters");
            var done = new Prepared();
            var parts = new List<string>();
            int pos = 0, urlAt = -1;
            while (pos < script.Length)
            {
                var ch = script[pos];
                if (ch == '\\')
                {
                    var m = Tag.Match(script, pos);
                    if (!m.Success) return no("it uses a tag Bottle doesn't allow: " + Text.Cut(script.Substring(pos), 12));
                    int end = m.Index + m.Length;
                    if (m.Groups["url"].Success)
                    {
                        var text = UrlToText(m.Groups["url"].Value, out done.Links);
                        if (urlAt >= 0) parts[urlAt] = "";          // only the last \URL counts
                        urlAt = parts.Count;
                        parts.Add(text);
                        parts.Add(Apart(script, end));
                    }
                    else parts.Add(m.Groups["esc"].Value == "]" ? "]" : m.Value);
                    pos = end;
                }
                else if (ch == '%')
                {
                    var m = Meta.Match(script, pos);
                    parts.Add(m.Success ? m.Value : @"\%");
                    pos += m.Success ? m.Length : 1;
                }
                else
                {
                    int next = script.IndexOfAny(new[] { '\\', '%' }, pos);
                    if (next < 0) next = script.Length;
                    parts.Add(script.Substring(pos, next - pos));
                    pos = next;
                }
            }
            done.Script = WithEnd(string.Concat(parts));
            return done;
        }

        static readonly Regex Urls = new Regex(@"\\URL(?:" + ArgPlain + ")+", Plain), Breaks = new Regex(@"\\n(?:\[half\])?|\\[hu]", Plain),
            Marks = new Regex(@"\\(?:s\[-?[0-9]+\]|s[0-9]|w[0-9]|_[sq]|[etc])", Plain), Escaped = new Regex(@"\\(.)", Plain);
        /// <summary>A script as one line of plain text, for searching and notifications.</summary>
        public static string Readable(string script)
        {
            var t = Escaped.Replace(Marks.Replace(Breaks.Replace(Urls.Replace(script, ""), " / "), ""), "$1");
            return string.Join(" / ", Text.Clean(t).Split('/').Select(p => p.Trim()).Where(p => p != ""));
        }

        /// <summary>Tags that lines of dialogue can't hold, so switching to them would lose something.</summary>
        public static List<string> NotInRows(string script)
        {
            return Held.Matches(script).Cast<Match>().Select(m => m.Value)
                .Where(t => t == @"\URL" || t == @"\_s" || t == @"\_q" || t == @"\c" || t[0] == '%').Distinct().ToList();
        }
    }

    static class Net
    {
        /// <summary>Connects within a time limit. Throws TimeoutException or SocketException.</summary>
        public static Socket Connect(string host, int port, int milliseconds)
        {
            IPAddress plain;
            var places = IPAddress.TryParse(host, out plain) ? new[] { plain } : Dns.GetHostAddresses(host);
            Exception last = new SocketException((int)SocketError.HostNotFound);
            foreach (var a in places)
            {
                var s = new Socket(a.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                try
                {
                    var going = s.BeginConnect(new IPEndPoint(a, port), null, null);
                    if (!going.AsyncWaitHandle.WaitOne(milliseconds)) throw new TimeoutException("it took too long to answer");
                    s.EndConnect(going);
                    return s;
                }
                catch (Exception e)
                {
                    s.Close();
                    if (!(e is SocketException || e is TimeoutException)) throw;
                    last = e;
                }
            }
            throw last;
        }

        public static void SendAll(Socket s, byte[] data, int milliseconds)
        {
            s.SendTimeout = milliseconds;
            for (int at = 0; at < data.Length;) at += s.Send(data, at, data.Length - at, SocketFlags.None);
        }

        /// <summary>Whatever arrives next, at most this much; empty if the other side closed. Throws TimeoutException or SocketException.</summary>
        public static byte[] Receive(Socket s, int most, int milliseconds)
        {
            if (!s.Poll(milliseconds * 1000, SelectMode.SelectRead)) throw new TimeoutException("it took too long to answer");
            var b = new byte[most];
            int n = s.Receive(b);
            Array.Resize(ref b, n);
            return b;
        }
    }

    /// <summary>Keeps the private ID in a file. The folder is readable only by this user (and Windows itself).</summary>
    class IdStore
    {
        static readonly Regex Good = new Regex(@"^[A-Za-z0-9.]{20,200}\z", RegexOptions.CultureInvariant);
        public readonly string Folder, File;
        public IdStore(string folder) { Folder = folder; File = Path.Combine(folder, "luid"); }
        public static bool IsGood(string id) { return Good.IsMatch(id); }

        public string Load()
        {
            string id;
            try { id = System.IO.File.ReadAllText(File, Encoding.ASCII).Trim(); }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
            catch (Exception e)
            {
                if (!(e is IOException || e is UnauthorizedAccessException)) throw;
                throw new BottleError("Your saved ID couldn't be read, so I stopped instead of asking for another one. File: " + File);
            }
            if (!IsGood(id)) throw new BottleError("Your saved ID looks damaged, so I stopped instead of asking for another one. File: " + File);
            return id;
        }

        /// <summary>Checks the file can be written before asking, so an ID is never wasted, and never replaces one.</summary>
        public string Create(Func<string> fetch)
        {
            MakePrivate(Folder);
            var temp = Path.Combine(Folder, "luid." + Guid.NewGuid().ToString("N"));
            try
            {
                string id;
                using (var f = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    if (System.IO.File.Exists(File)) throw new IOException("there is already an ID");
                    f.WriteByte(32);            // proves there's room before asking
                    f.Flush(true);
                    f.SetLength(0);
                    f.Position = 0;
                    id = fetch();
                    var b = Encoding.ASCII.GetBytes(id + "\n");
                    f.Write(b, 0, b.Length);
                    f.Flush(true);
                }
                System.IO.File.Move(temp, File);        // fails if there's already one
                return id;
            }
            finally { System.IO.File.Delete(temp); }
        }

        /// <summary>Puts in an ID you already had. The one that was here is kept beside it; returns that file's name.</summary>
        public string Replace(string id)
        {
            MakePrivate(Folder);
            var temp = Path.Combine(Folder, "luid." + Guid.NewGuid().ToString("N"));
            try
            {
                using (var f = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    var b = Encoding.ASCII.GetBytes(id + "\n");
                    f.Write(b, 0, b.Length);
                    f.Flush(true);
                }
                if (!System.IO.File.Exists(File)) { System.IO.File.Move(temp, File); return null; }
                string stamp = "luid-replaced-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture), kept = stamp;
                for (int n = 2; System.IO.File.Exists(Path.Combine(Folder, kept)); n++) kept = stamp + "-" + n;
                System.IO.File.Replace(temp, File, Path.Combine(Folder, kept));
                return kept;
            }
            finally { System.IO.File.Delete(temp); }
        }

        /// <summary>
        /// The app was called Jug at first. Brings its folder along the first time, so your ID, settings and log stay yours.
        /// If that fails, it says so rather than starting afresh, which would tempt you to get a second ID.
        /// </summary>
        public static void TakeOver(string old, string folder)
        {
            if (Directory.Exists(folder) || !Directory.Exists(old)) return;
            try { Directory.Move(old, folder); }
            catch (Exception e)
            {
                if (!(e is IOException || e is UnauthorizedAccessException)) throw;
                throw new IOException("your files couldn't be moved from " + old + ". Close anything that's using that folder, then open Pigeon again. (" + e.Message.Trim() + ")");
            }
        }

        /// <summary>Makes the folder if needed, and lets only this user and Windows itself into it.</summary>
        public static void MakePrivate(string folder)
        {
            Directory.CreateDirectory(folder);
            var rules = new DirectorySecurity();
            rules.SetAccessRuleProtection(true, false);
            foreach (var who in new[] { WindowsIdentity.GetCurrent().User, new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null) })
                rules.AddAccessRule(new FileSystemAccessRule(who, FileSystemRights.FullControl,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            try { Directory.SetAccessControl(folder, rules); }
            catch (SystemException) { }         // some drives have no permissions; the usual place is private anyway
        }

        /// <summary>Around 4-5 a.m. Japan time on the 4th, the server doesn't give out IDs.</summary>
        public static bool InMaintenance(DateTime utc) { var japan = utc.AddHours(9); return japan.Day == 4 && japan.Hour == 4; }
    }

    /// <summary>
    /// An ID file moves your ID to another computer. It holds the ID and nothing else: no log, because messages belong to
    /// the people who wrote them. The Mac version (src/bottle_receiver.py) reads and writes the same thing.
    /// </summary>
    static class IdFile
    {
        public const string Contents = "Pigeon ID, version 1\n\n"
            + "This is a private ID for SSTP Bottle. It works like a password, so don't share it.\n"
            + "On your other computer, choose Import ID in Pigeon and pick this file. Then delete it.\n\nID: {0}\n";

        public static void Write(string path, string id) { File.WriteAllText(path, string.Format(Contents, id), Encoding.ASCII); }

        /// <summary>The ID in a file made by Export ID, or in a plain copy of the file Pigeon keeps it in.</summary>
        public static string Read(string path)
        {
            var raw = new byte[5000];
            int n = 0;
            try { using (var f = File.OpenRead(path)) for (int got; n < raw.Length && (got = f.Read(raw, n, raw.Length - n)) > 0; ) n += got; }
            catch (Exception e)
            {
                if (!(e is IOException || e is UnauthorizedAccessException)) throw;
                throw new BottleError("That file couldn't be read (" + e.Message.Trim().TrimEnd('.') + ").");
            }
            var text = Encoding.UTF8.GetString(raw, 0, n).TrimStart('\ufeff').Trim();
            var found = new List<string> { text };
            if (text.StartsWith("Pigeon ID", StringComparison.Ordinal))
                found = text.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("ID:", StringComparison.Ordinal)).Select(l => l.Substring(3).Trim()).ToList();
            if (found.Count != 1 || !IdStore.IsGood(found[0])) throw new BottleError("That isn't a Pigeon ID file, or it's damaged. Nothing was changed.");
            return found[0];
        }
    }

    /// <summary>One channel, as Bottle lists it and as we stand with it.</summary>
    class Channel
    {
        public string Name = "", Info = "", Users = "?", Ghost = "";
        public bool WarnPost, NoPost, Wanted, Joined, Open, Live = true;        // Live: connected, so the counts are current
        public Channel Copy() { return (Channel)MemberwiseClone(); }
    }

    /// <summary>The commands Bottle takes over HTTP. Nothing here is ever sent twice by itself.</summary>
    class Cgi
    {
        const string Path = "/bottle2.cgi";
        const int MaxReply = 1024 * 1024, Wait = 30000;
        public string Host = "bottle.mikage.to";
        public int Port = 80;
        public readonly string Agent;
        public Cgi(string agent) { Agent = agent; }

        public Pairs Call(string command, string id = null, params string[][] extra)
        {
            var lines = new List<string> { "Command: " + command, "Agent: " + Agent };
            if (id != null) lines.Add("LUID: " + id);
            lines.AddRange(extra.Select(kv => kv[0] + ": " + kv[1]));
            var body = Text.Sjis.GetBytes(string.Join("\r\n", lines) + "\r\n");
            // The body is 'Key: Value' lines, not form data. The type is what the official client's HTTP library sends by default.
            var head = Encoding.ASCII.GetBytes("POST " + Path + " HTTP/1.1\r\nHost: " + Host + (Port == 80 ? "" : ":" + Port) + "\r\nAccept-Encoding: identity\r\nContent-Length: " + body.Length
                + "\r\nUser-Agent: " + Agent + "\r\nContent-Type: application/x-www-form-urlencoded\r\nConnection: close\r\n\r\n");
            Socket s;
            try { s = Net.Connect(Host, Port, Wait); }
            catch (Exception e)
            {
                if (!(e is SocketException || e is TimeoutException)) throw;
                throw new Disconnected("no answer from Bottle (" + e.Message + ")") { NeverSent = true };
            }
            int status;
            byte[] data;
            try
            {
                Net.SendAll(s, head.Concat(body).ToArray(), Wait);
                data = Reply(s, out status);
            }
            catch (Exception e)
            {
                if (!(e is SocketException || e is TimeoutException || e is InvalidDataException)) throw;
                throw new Disconnected("no answer from Bottle (" + e.Message + ")");
            }
            finally { s.Close(); }
            if (status >= 500) throw new Disconnected("Bottle answered with HTTP code " + status);      // a server error may pass
            if (status != 200) throw new BottleError("Bottle answered with HTTP code " + status);
            var pairs = new Pairs(Text.Sjis.GetString(data).Split('\n').Select(l => l.TrimEnd('\r')));
            var result = pairs.First("Result").Trim().ToUpperInvariant();
            if (result != "OK")
            {
                var why = Text.Clean(pairs.First("ExtraMessage"));
                if (why == "") why = "no reason given";
                if (id != null) why = why.Replace(id, "(your ID)");
                throw new BottleError("Bottle refused the request: " + why) { Refused = result == "ERR" };
            }
            return pairs;
        }

        /// <summary>Reads an HTTP answer to its end: by length, in chunks, or until the server closes.</summary>
        static byte[] Reply(Socket s, out int status)
        {
            var all = new List<byte>();
            Func<bool> more = () => { var b = Net.Receive(s, 8192, Wait); all.AddRange(b); return b.Length > 0; };
            Func<int, int> lineEnd = from =>
            {
                while (true)
                {
                    int i = all.IndexOf(10, from);
                    if (i >= 0) return i;
                    if (all.Count - from > 65536) throw new InvalidDataException("the answer made no sense");
                    if (!more()) throw new InvalidDataException("the answer was cut short");
                }
            };
            Func<int, int, string> text = (from, to) => Encoding.ASCII.GetString(all.GetRange(from, to - from).ToArray()).Trim();
            int at = 0, length = -1;
            bool chunked = false;
            while (true)
            {
                int end = lineEnd(at);
                var m = Regex.Match(text(at, end), @"^HTTP/1\.[01] ([0-9]{3})\b");
                if (!m.Success) throw new InvalidDataException("the answer made no sense");
                status = int.Parse(m.Groups[1].Value);
                at = end + 1;
                for (int lines = 0; ; lines++)
                {
                    end = lineEnd(at);
                    var h = text(at, end);
                    at = end + 1;
                    if (h == "") break;
                    if (lines > 200) throw new InvalidDataException("the answer made no sense");
                    m = Regex.Match(h, @"^content-length:\s*([0-9]{1,9})\z", RegexOptions.IgnoreCase);
                    if (m.Success) length = int.Parse(m.Groups[1].Value);
                    if (Regex.IsMatch(h, @"^transfer-encoding:.*\bchunked\z", RegexOptions.IgnoreCase)) chunked = true;
                }
                if (status >= 200) break;               // 1xx means the real answer is still to come
            }
            if (chunked)
            {
                var whole = new List<byte>();
                while (true)
                {
                    int end = lineEnd(at);
                    var m = Regex.Match(text(at, end), "^[0-9a-fA-F]{1,7}");
                    if (!m.Success) throw new InvalidDataException("the answer made no sense");
                    int n = Convert.ToInt32(m.Value, 16);
                    at = end + 1;
                    if (n == 0 || whole.Count + n > MaxReply) return whole.ToArray();
                    while (all.Count < at + n) if (!more()) throw new InvalidDataException("the answer was cut short");
                    whole.AddRange(all.GetRange(at, n));
                    at = lineEnd(at + n) + 1;
                }
            }
            int want = Math.Min(length < 0 ? MaxReply : length, MaxReply);
            while (all.Count - at < want)
                if (!more())
                {
                    if (length >= 0) throw new InvalidDataException("the answer was cut short");
                    break;
                }
            return all.GetRange(at, Math.Min(want, all.Count - at)).ToArray();
        }

        public string NewId()
        {
            var id = Call("getNewId").First("NewID").Trim();
            if (!IdStore.IsGood(id)) throw new BottleError("Bottle's reply didn't contain a usable ID.");
            return id;
        }

        public List<Channel> Channels(string id)
        {
            var p = Call("getChannels", id);
            var list = new List<Channel>();
            int count = Math.Min(Text.Number(p.First("Count").Trim()) ?? 0, 200);
            for (int i = 1; i <= count; i++)
            {
                var ch = "CH" + i + "_";
                if (p.First(ch + "name") != "")
                    list.Add(new Channel
                    {
                        Name = p.First(ch + "name"), Info = Text.Clean(p.First(ch + "info")), Users = Text.Clean(p.First(ch + "count", "?")), Ghost = Text.Clean(p.First(ch + "ghost")),
                        WarnPost = p.First(ch + "warnpost").Trim() == "1", NoPost = p.First(ch + "nopost").Trim() == "1"
                    });
            }
            return list;
        }

        /// <summary>Joins exactly these channels. The spec uses 'Entry'; client 2.75 uses 'Ch1', 'Ch2'.</summary>
        public void Join(string id, IList<string> names, bool numbered)
        {
            var extra = new List<string[]> { new[] { "Num", names.Count.ToString() } };
            for (int i = 0; i < names.Count; i++) extra.Add(new[] { numbered ? "Ch" + (i + 1) : "Entry", names[i] });
            Call("setChannels", id, extra.ToArray());
        }
    }

    /// <summary>The connection messages arrive on.</summary>
    class Stream : IDisposable
    {
        public Socket Sock;
        public BlockReader Reader;
        public void Dispose() { Sock.Close(); }

        public static Stream Open(string id, string host = "bottle.mikage.to", int port = 9871)
        {
            Socket s;
            try { s = Net.Connect(host, port, 30000); }
            catch (Exception e)
            {
                if (!(e is SocketException || e is TimeoutException)) throw;
                throw new Disconnected("couldn't connect to Bottle (" + e.Message + ")");
            }
            try
            {
                s.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
                var body = id + "\r\n";
                Net.SendAll(s, Encoding.ASCII.GetBytes("POST / HTTP/1.0\r\nContent-Length: " + body.Length + "\r\nConnection: close\r\n\r\n" + body), 30000);
                var reader = new BlockReader(s);
                var head = reader.Next(60000);
                if (head == null) throw new Disconnected("Bottle didn't answer");
                if (!Regex.IsMatch(head[0], @"^HTTP/1\.[01] 200\b")) throw new BottleError("Bottle didn't accept the connection: " + Text.Cut(Text.Clean(head[0]), 100));
                return new Stream { Sock = s, Reader = reader };
            }
            catch (Exception e)
            {
                s.Close();
                if (e is SocketException) throw new Disconnected(e.Message);
                throw;
            }
        }
    }
}
