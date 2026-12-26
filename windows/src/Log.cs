// What's kept between runs: the log and the settings. Both files have the same format as the Mac version's.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace Pigeon
{
    /// <summary>A little of SQLite, using the copy that's part of Windows.</summary>
    sealed class Db : IDisposable
    {
        const string Dll = "winsqlite3.dll";
        const CallingConvention Call = CallingConvention.StdCall;
        [DllImport(Dll, CallingConvention = Call)] static extern int sqlite3_open_v2(byte[] file, out IntPtr db, int flags, IntPtr vfs);
        [DllImport(Dll, CallingConvention = Call)] static extern int sqlite3_close_v2(IntPtr db);
        [DllImport(Dll, CallingConvention = Call)] static extern int sqlite3_busy_timeout(IntPtr db, int ms);
        [DllImport(Dll, CallingConvention = Call)] static extern IntPtr sqlite3_errmsg16(IntPtr db);
        [DllImport(Dll, CallingConvention = Call, CharSet = CharSet.Unicode)] static extern int sqlite3_prepare16_v2(IntPtr db, string sql, int bytes, out IntPtr st, IntPtr tail);
        [DllImport(Dll, CallingConvention = Call)] static extern int sqlite3_step(IntPtr st);
        [DllImport(Dll, CallingConvention = Call)] static extern int sqlite3_finalize(IntPtr st);
        [DllImport(Dll, CallingConvention = Call)] static extern int sqlite3_bind_null(IntPtr st, int i);
        [DllImport(Dll, CallingConvention = Call)] static extern int sqlite3_bind_int64(IntPtr st, int i, long v);
        [DllImport(Dll, CallingConvention = Call)] static extern int sqlite3_bind_double(IntPtr st, int i, double v);
        [DllImport(Dll, CallingConvention = Call, CharSet = CharSet.Unicode)] static extern int sqlite3_bind_text16(IntPtr st, int i, string v, int bytes, IntPtr free);
        [DllImport(Dll, CallingConvention = Call)] static extern int sqlite3_column_count(IntPtr st);
        [DllImport(Dll, CallingConvention = Call)] static extern int sqlite3_column_type(IntPtr st, int i);
        [DllImport(Dll, CallingConvention = Call)] static extern long sqlite3_column_int64(IntPtr st, int i);
        [DllImport(Dll, CallingConvention = Call)] static extern double sqlite3_column_double(IntPtr st, int i);
        [DllImport(Dll, CallingConvention = Call)] static extern IntPtr sqlite3_column_text16(IntPtr st, int i);
        [DllImport(Dll, CallingConvention = Call)] static extern int sqlite3_column_bytes16(IntPtr st, int i);
        [DllImport(Dll, CallingConvention = Call)] static extern int sqlite3_changes(IntPtr db);
        [DllImport(Dll, CallingConvention = Call)] static extern long sqlite3_last_insert_rowid(IntPtr db);
        [DllImport(Dll, CallingConvention = Call)] static extern IntPtr sqlite3_backup_init(IntPtr to, byte[] toName, IntPtr from, byte[] fromName);
        [DllImport(Dll, CallingConvention = Call)] static extern int sqlite3_backup_step(IntPtr b, int pages);
        [DllImport(Dll, CallingConvention = Call)] static extern int sqlite3_backup_finish(IntPtr b);
        const int Row = 100, Done = 101, ReadWriteCreate = 6, FullMutex = 0x10000;
        static readonly byte[] Main = Encoding.UTF8.GetBytes("main\0");

        IntPtr db;
        public Db(string file)
        {
            if (sqlite3_open_v2(Encoding.UTF8.GetBytes(file + "\0"), out db, ReadWriteCreate | FullMutex, IntPtr.Zero) != 0) { var e = Problem(); Dispose(); throw e; }
            sqlite3_busy_timeout(db, 5000);
        }
        public void Dispose() { if (db != IntPtr.Zero) sqlite3_close_v2(db); db = IntPtr.Zero; }
        IOException Problem() { return new IOException(db == IntPtr.Zero ? "out of memory" : Marshal.PtrToStringUni(sqlite3_errmsg16(db))); }

        /// <summary>Runs one statement and returns its rows. Values only ever go in as parameters.</summary>
        public List<object[]> Run(string sql, params object[] values)
        {
            if (db == IntPtr.Zero) throw new ObjectDisposedException("log");
            IntPtr st;
            if (sqlite3_prepare16_v2(db, sql, -1, out st, IntPtr.Zero) != 0) throw Problem();
            try
            {
                for (int i = 0; i < values.Length; i++)
                {
                    var v = values[i];
                    int r = v == null ? sqlite3_bind_null(st, i + 1)
                        : v is string ? sqlite3_bind_text16(st, i + 1, (string)v, ((string)v).Length * 2, new IntPtr(-1))
                        : v is double ? sqlite3_bind_double(st, i + 1, (double)v)
                        : sqlite3_bind_int64(st, i + 1, Convert.ToInt64(v));
                    if (r != 0) throw Problem();
                }
                var rows = new List<object[]>();
                while (true)
                {
                    int r = sqlite3_step(st);
                    if (r == Done) return rows;
                    if (r != Row) throw Problem();
                    var row = new object[sqlite3_column_count(st)];
                    for (int i = 0; i < row.Length; i++)
                        switch (sqlite3_column_type(st, i))
                        {
                            case 1: row[i] = sqlite3_column_int64(st, i); break;
                            case 2: row[i] = sqlite3_column_double(st, i); break;
                            case 5: break;
                            default: var p = sqlite3_column_text16(st, i); row[i] = Marshal.PtrToStringUni(p, sqlite3_column_bytes16(st, i) / 2); break;
                        }
                    rows.Add(row);
                }
            }
            finally { sqlite3_finalize(st); }
        }
        public int Changes { get { return sqlite3_changes(db); } }
        public long LastId { get { return sqlite3_last_insert_rowid(db); } }

        public void CopyTo(Db other)
        {
            var b = sqlite3_backup_init(other.db, Main, db, Main);
            if (b == IntPtr.Zero) throw other.Problem();
            sqlite3_backup_step(b, -1);
            if (sqlite3_backup_finish(b) != 0) throw other.Problem();
        }
    }

    /// <summary>One entry in the log, with what the window needs to show it.</summary>
    class Message
    {
        public long Id;
        public double At;                               // seconds since 1970
        public string Kind = "message";                 // message, sent, notice or event
        public string Mid, Channel = "", Ghost = "", Script = "", Text = "", Note = "";
        public int? People;
        public int Votes, Agrees;
        public bool Voted, Agreed, Watch;
        public List<Line> Rows = new List<Line>();
        public List<string> Links = new List<string>();

        public static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        public static double Now { get { return (DateTime.UtcNow - Epoch).TotalSeconds; } }
        public DateTime When { get { return Epoch.AddSeconds(At).ToLocalTime(); } }
    }

    /// <summary>
    /// Every message, in a database in this user's private folder.
    /// With keep off, it works on a copy in memory: what was already saved still shows and stays on
    /// disk untouched, and anything new is gone when the app quits.
    /// </summary>
    class Log
    {
        public const int PageSize = 50;          // fewer than the Mac version's 100, because Windows is slower at laying out Japanese text
        const string Fields = "id,at,kind,mid,channel,ghost,script,text,people,votes,agrees,voted,agreed,watch,note";
        readonly string file;
        readonly object gate = new object();
        Db db;
        public bool Kept { get; private set; }
        public Func<bool, Db> Open;                     // the tests replace this

        public Log(string folder, bool keep = true)
        {
            file = Path.Combine(folder, "log.sqlite3");
            Open = OpenDb;
            Kept = keep;
            db = Open(keep);
            if (!keep && File.Exists(file)) using (var saved = Open(true)) saved.CopyTo(db);
        }
        public void Close() { lock (gate) db.Dispose(); }

        Db OpenDb(bool onDisk)
        {
            var d = new Db(onDisk ? file : ":memory:");
            try
            {
                d.Run(@"CREATE TABLE IF NOT EXISTS log (
            id INTEGER PRIMARY KEY, at REAL NOT NULL, kind TEXT NOT NULL,   -- message, sent, notice or event
            mid TEXT, channel TEXT DEFAULT '', ghost TEXT DEFAULT '', script TEXT DEFAULT '', text TEXT DEFAULT '',
            people INTEGER, votes INTEGER DEFAULT 0, agrees INTEGER DEFAULT 0,
            voted INTEGER DEFAULT 0, agreed INTEGER DEFAULT 0, watch INTEGER DEFAULT 0, note TEXT DEFAULT '')");
                d.Run("CREATE UNIQUE INDEX IF NOT EXISTS one_mid ON log(mid) WHERE mid IS NOT NULL");
                return d;
            }
            catch { d.Dispose(); throw; }
        }

        /// <summary>Switches between disk and memory without losing what's showing. Turning it on saves this session too.</summary>
        public void Keep(bool on)
        {
            lock (gate)
            {
                if (on == Kept) return;
                var other = Open(on);
                try
                {
                    if (on)
                    {
                        other.Run("BEGIN");
                        foreach (var r in db.Run("SELECT " + Fields + " FROM log"))
                            other.Run("INSERT OR REPLACE INTO log (" + Fields + ") VALUES (" + Marks(r.Length) + ")", r);
                        other.Run("COMMIT");
                    }
                    else db.CopyTo(other);
                }
                catch { other.Dispose(); throw; }
                db.Dispose();
                db = other;
                Kept = on;
            }
        }
        static string Marks(int n) { return string.Join(",", Enumerable.Repeat("?", n)); }

        static Message Read(object[] r)
        {
            Func<int, string> s = i => r[i] as string ?? "";
            Func<int, int> n = i => r[i] is long ? (int)Math.Max(int.MinValue, Math.Min(int.MaxValue, (long)r[i])) : 0;
            var m = new Message
            {
                Id = (long)r[0], At = Convert.ToDouble(r[1]), Kind = s(2), Mid = r[3] as string, Channel = s(4), Ghost = s(5), Script = s(6), Text = s(7),
                People = r[8] is long ? n(8) : (int?)null, Votes = n(9), Agrees = n(10), Voted = n(11) != 0, Agreed = n(12) != 0, Watch = n(13) != 0, Note = s(14)
            };
            if (m.Script != "") { m.Rows = Dialogue.Shown(m.Script); m.Links = Pigeon.Script.Prepare(m.Script).Links; }
            return m;
        }

        /// <summary>Returns the new entry, or null if this message is already in the log.</summary>
        public Message Add(Message m)
        {
            lock (gate)
            {
                db.Run("INSERT OR IGNORE INTO log (at,kind,mid,channel,ghost,script,text,people,watch,note) VALUES (?,?,?,?,?,?,?,?,?,?)",
                    m.At > 0 ? m.At : Message.Now, m.Kind, string.IsNullOrEmpty(m.Mid) ? null : m.Mid, m.Channel, m.Ghost, m.Script, m.Text, m.People, m.Watch ? 1 : 0, m.Note);
                return db.Changes > 0 ? Get(db.LastId) : null;
            }
        }

        /// <summary>Changes named columns: Change(id, "votes", 3, "note", "").</summary>
        public Message Change(long id, params object[] namesAndValues)
        {
            var names = namesAndValues.Where((x, i) => i % 2 == 0).Cast<string>().ToList();
            if (names.Except(Fields.Split(',')).Any()) throw new ArgumentException("no such column");
            var values = namesAndValues.Where((x, i) => i % 2 == 1).Concat(new object[] { id }).ToArray();
            lock (gate)
            {
                db.Run("UPDATE log SET " + string.Join(",", names.Select(n => n + "=?")) + " WHERE id=?", values);
                return Get(id);
            }
        }
        Message One(string where, object value)
        {
            lock (gate) { var r = db.Run("SELECT " + Fields + " FROM log WHERE " + where, value); return r.Count > 0 ? Read(r[0]) : null; }
        }
        public Message Get(long id) { return One("id=?", id); }
        public Message ByMid(string mid) { return One("mid=?", mid); }

        /// <summary>The newest page that matches, oldest first. A channel narrows it to that channel.</summary>
        public List<Message> Page(out bool more, string text = "", string view = "all", string channel = "", long? before = null)
        {
            var where = new List<string>();
            var args = new List<object>();
            foreach (var word in text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries))
            {
                where.Add("(text LIKE ? ESCAPE '!' OR ghost LIKE ? ESCAPE '!')");
                var w = "%" + Regex.Replace(word, "([!%_])", "!$1") + "%";
                args.Add(w); args.Add(w);
            }
            if (view == "watch") where.Add("watch=1");
            else if (view == "sent") where.Add("kind='sent'");
            if (channel != "") { where.Add("channel=?"); args.Add(channel); }
            if (text != "" || view != "all" || channel != "") where.Add("kind<>'event'");
            if (before != null) { where.Add("id<?"); args.Add(before.Value); }
            args.Add(PageSize + 1);
            List<object[]> rows;
            lock (gate) rows = db.Run("SELECT " + Fields + " FROM log " + (where.Count > 0 ? "WHERE " + string.Join(" AND ", where) : "") + " ORDER BY id DESC LIMIT ?", args.ToArray());
            more = rows.Count > PageSize;
            return rows.Take(PageSize).Reverse().Select(Read).ToList();
        }

        public List<string> Ghosts()
        {
            lock (gate) return db.Run("SELECT ghost FROM log WHERE ghost<>'' GROUP BY ghost ORDER BY COUNT(*) DESC LIMIT 200").Select(r => (string)r[0]).ToList();
        }

        /// <summary>Tab-separated, in the same column order as Bottle's own monthly archives, plus one for yours.</summary>
        public int Export(string path)
        {
            Func<object, string> cell = x =>
            {
                var t = Regex.Replace(Convert.ToString(x, System.Globalization.CultureInfo.InvariantCulture), "[\t\r\n]", " ");
                return Regex.IsMatch(t, "^[=+@-]") ? "'" + t : t;       // a spreadsheet would run it
            };
            List<object[]> rows;
            lock (gate) rows = db.Run("SELECT at,mid,channel,ghost,people,votes,agrees,script,kind FROM log WHERE kind<>'event' ORDER BY id");
            using (var f = new StreamWriter(path, false, new UTF8Encoding(true)))       // the mark at the start is what makes Excel read it as UTF-8
            {
                f.Write("Date\tMID\tChannel\tFor ghost\tPeople\tVotes\tAgrees\tScript\tYours\r\n");
                foreach (var r in rows)
                    f.Write(string.Join("\t", new object[] { Message.Epoch.AddSeconds(Convert.ToDouble(r[0])).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture),
                        r[1], r[2], r[3], r[4], r[5], r[6], r[7], (r[8] as string) == "sent" ? "yes" : "" }.Select(cell)) + "\r\n");
            }
            return rows.Count;
        }

        /// <summary>Deletes what's on disk too, even while the log is only being kept in memory.</summary>
        public void Clear()
        {
            lock (gate)
            {
                if (!Kept && File.Exists(file)) using (var saved = Open(true)) { saved.Run("DELETE FROM log"); saved.Run("VACUUM"); }
                db.Run("DELETE FROM log");
                db.Run("VACUUM");
            }
        }
    }

    /// <summary>What's being written, saved as you go.</summary>
    class Draft
    {
        public bool Scripting;
        public List<Line> Rows = new List<Line>();
        public string Script = "", Ghost = "", Channel = "";
    }

    /// <summary>The user's choices. Never changed in place: Settings swaps in a new copy.</summary>
    class Options
    {
        public List<string> Channels = new List<string>();  // rejoined at the next start
        public bool AutoConnect = true;
        public string Play = "all";                         // which messages the ghost performs: all, own (written for it), none
        public bool Awake = true;                           // keep the PC awake while connected
        public List<string> Watch = new List<string>();     // words that flag a message
        public bool Sound = true, Notify = true;
        public bool Persist = true;                         // keep the log on disk; if not, new messages are forgotten on quitting
        public Draft Draft;
        public Options Copy() { return (Options)MemberwiseClone(); }
    }

    class Settings
    {
        readonly string file;
        readonly object gate = new object();
        public volatile Options Now = new Options();
        public Settings(string folder)
        {
            file = Path.Combine(folder, "settings.json");
            try { Now = Read(File.ReadAllText(file, Encoding.UTF8)); }
            catch (Exception e) { if (!(e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is InvalidOperationException)) throw; }
        }

        public Options Change(Action<Options> change)
        {
            lock (gate)
            {
                var o = Now.Copy();
                change(o);
                o.Channels = Tidy(o.Channels);
                o.Watch = Tidy(o.Watch);
                if (!Plays.Contains(o.Play)) o.Play = "all";
                Now = o;
                var temp = file + ".new";
                File.WriteAllText(temp, Write(o), new UTF8Encoding(false));
                if (File.Exists(file)) File.Replace(temp, file, null); else File.Move(temp, file);
                return o;
            }
        }
        static readonly string[] Plays = { "all", "own", "none" };
        static List<string> Tidy(IEnumerable<string> list) { return list.Select(x => x.Trim()).Where(x => x != "").Distinct().Take(200).ToList(); }

        // Read leniently, a piece at a time: a damaged file must never stop the app.
        static Options Read(string json)
        {
            var o = new Options();
            var d = new JavaScriptSerializer { MaxJsonLength = 10000000 }.DeserializeObject(json) as IDictionary<string, object>;
            if (d == null) return o;
            Func<string, bool, bool> flag = (k, was) => { object v; return d.TryGetValue(k, out v) && v is bool ? (bool)v : was; };
            Func<string, List<string>> list = k => { object v; return d.TryGetValue(k, out v) && v is object[] ? Tidy(((object[])v).Select(x => Convert.ToString(x))) : new List<string>(); };
            o.Channels = list("channels"); o.Watch = list("watch");
            o.AutoConnect = flag("autoconnect", true); o.Awake = flag("awake", true); o.Sound = flag("sound", true); o.Notify = flag("notify", true); o.Persist = flag("persist", true);
            object x1;
            if (d.TryGetValue("play", out x1) && Plays.Contains(x1 as string)) o.Play = (string)x1;
            if (d.TryGetValue("draft", out x1) && x1 is IDictionary<string, object>)
            {
                var r = (IDictionary<string, object>)x1;
                Func<string, string> s = k => { object v; return r.TryGetValue(k, out v) ? v as string ?? "" : ""; };
                o.Draft = new Draft { Scripting = s("mode") == "script", Script = s("script"), Ghost = s("ghost"), Channel = s("channel") };
                object rows;
                if (r.TryGetValue("rows", out rows) && rows is object[])
                    foreach (var row in ((object[])rows).OfType<IDictionary<string, object>>().Take(1000))
                    {
                        object who, face, text;
                        row.TryGetValue("who", out who); row.TryGetValue("face", out face); row.TryGetValue("text", out text);
                        int w = who is int && (int)who != 0 ? 1 : 0;
                        o.Draft.Rows.Add(new Line(w, face is int ? (int)face : w == 0 ? 0 : 10, text as string ?? ""));
                    }
            }
            return o;
        }

        static string Write(Options o)
        {
            object draft = null;
            if (o.Draft != null)
            {
                var d = new Dictionary<string, object> { { "mode", o.Draft.Scripting ? "script" : "rows" }, { "ghost", o.Draft.Ghost }, { "channel", o.Draft.Channel } };
                if (o.Draft.Scripting) d["script"] = o.Draft.Script;
                else d["rows"] = o.Draft.Rows.Select(l => new Dictionary<string, object> { { "who", l.Who }, { "face", l.Face }, { "text", l.Text } }).ToList();
                draft = d;
            }
            return new JavaScriptSerializer { MaxJsonLength = 10000000 }.Serialize(new Dictionary<string, object> {
                { "channels", o.Channels }, { "autoconnect", o.AutoConnect }, { "play", o.Play }, { "awake", o.Awake }, { "watch", o.Watch },
                { "sound", o.Sound }, { "notify", o.Notify }, { "persist", o.Persist }, { "draft", draft } });
        }
    }
}
