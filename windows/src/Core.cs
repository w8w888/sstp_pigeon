// The working part: staying connected, receiving, sending, voting. The window draws what this reports through INews.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace Hato
{
    /// <summary>off, connecting, on, waiting (to try again), needs_id or error.</summary>
    class Status
    {
        public string Name = "off", Text = "";
        public DateTime RetryAt;
    }

    /// <summary>What the working part tells the window. Called from other threads.</summary>
    interface INews
    {
        void State(Status s);
        void People(int total);
        void Channels(List<Channel> list);
        void Options(Options o);
        void Page(List<Message> items, bool more, long? before, int seq);
        void Entry(Message m, bool isNew);          // isNew: it just arrived from Bottle
        void Change(Message m);
        void Ghosts(List<string> names);
        void Checked(Checked c);
        void Rows(List<Line> rows, List<string> lost);
        void Posted(bool ok, string text, bool unsure);
        void Id(string id);                         // only when asked; "" if there isn't one
        void ReplaceId(string path);                // that file holds a different ID from ours, so ask first
        void Toast(string text, bool bad);
    }

    /// <summary>One stay-connected session with Bottle.</summary>
    class Link
    {
        public static int Tick = 400;
        public static double IdleLimit = 3 * 60;            // seconds; the server sends at least a blank line about once a minute
        public static double[] RetryWaits = { 60, 120, 240, 480, 900, 900, 900, 900 };
        public static double Jitter = 15, ConfirmWait = 15;
        const double StableAfter = 10 * 60;                 // a connection this long resets the retry count
        const int MaxName = 200;

        readonly Core core;
        public readonly string Id;
        readonly object gate = new object();
        List<string> wanted = new List<string>(), confirmed = new List<string>(), todo;     // chosen; those the server says we're in; a new choice
        List<Channel> channels = new List<Channel>();
        bool online, triedNumbered;
        DateTime? joinDeadline;
        readonly Queue<string> seen = new Queue<string>();  // message IDs, so nothing repeats after a reconnect
        DateTime lastTry;
        volatile bool stop, woke;
        readonly ManualResetEvent nudge = new ManualResetEvent(false);
        public volatile bool GaveUp;
        public Thread Thread;

        public Link(Core c, string id) { core = c; Id = id; }
        public void Start() { Thread = new Thread(Run) { IsBackground = true, Name = "link" }; Thread.Start(); }
        public bool Alive { get { return Thread != null && Thread.IsAlive; } }
        public bool Stopping { get { return stop; } }
        public void Close() { stop = true; nudge.Set(); }
        public void Woke() { woke = true; nudge.Set(); }
        public void Retry()
        {
            if (DateTime.UtcNow - lastTry > TimeSpan.FromSeconds(15)) nudge.Set();      // don't hammer the server
            else core.Toast("Give it a few seconds between tries.");
        }
        /// <summary>Joins exactly these, leaving out any Bottle doesn't have.</summary>
        public void Choose(IEnumerable<string> names) { lock (gate) if (online) todo = names.Where(n => channels.Any(c => c.Name == n)).ToList(); }

        public bool CanPost(string name)
        {
            lock (gate) return online && confirmed.Contains(name) && channels.Any(c => c.Name == name && !c.NoPost);
        }
        public void Report()
        {
            lock (gate)                 // held while telling, so an older list can't arrive after a newer one
            {
                var chosen = core.Settings.Now.Channels;            // not "wanted", which lags behind while Bottle is answering
                core.News.Channels(channels.Select(c =>
                {
                    var x = c.Copy();
                    x.Joined = confirmed.Contains(c.Name); x.Wanted = chosen.Contains(c.Name); x.Open = CanPost(c.Name); x.Live = online;
                    return x;
                }).ToList());
            }
        }

        void Join(bool numbered = false)
        {
            triedNumbered = numbered;
            lock (gate) confirmed = confirmed.Where(wanted.Contains).ToList();      // we're still in the ones we're keeping
            core.Cgi.Join(Id, wanted, numbered);
            joinDeadline = DateTime.UtcNow.AddSeconds(ConfirmWait);
        }
        void Rejoin() { try { Join(); } catch (BottleError) { Join(true); } }
        bool AllConfirmed { get { lock (gate) return wanted.All(confirmed.Contains); } }

        /// <summary>If the server hasn't confirmed our channels, tries the older format once.</summary>
        void CheckJoin()
        {
            if (joinDeadline == null || DateTime.UtcNow < joinDeadline) return;
            joinDeadline = null;
            if (AllConfirmed) return;
            if (!triedNumbered) Join(true);
            else core.Toast("Bottle hasn't confirmed your channels. Messages may not arrive.");
        }

        bool IsRepeat(Pairs p)
        {
            var mid = p.First("MID");
            if (mid == "") return false;
            if (seen.Contains(mid)) return true;
            seen.Enqueue(mid);
            if (seen.Count > 500) seen.Dequeue();
            return false;
        }
        static string Short(Pairs p, string key) { return Text.Cut(Text.Clean(p.First(key)), MaxName); }

        void Handle(List<string> block)
        {
            var p = new Pairs(block.Skip(1));
            var num = Text.Number(p.First("Num").Trim());
            var name = p.First("Channel");
            var script = Text.Cut(p.First("Script"), Script.MaxLength + 1);         // still too long to be performed
            switch (block[0].Trim().ToLowerInvariant())
            {
                case "broadcastmessage":
                    if (script != "" && !IsRepeat(p)) core.Arrived("message", script, Short(p, "Channel"), Short(p, "IfGhost"), Short(p, "MID"), "");
                    break;
                case "forcebroadcastmessage":
                    var dialog = Text.Cut(Text.Clean(p.First("DialogMessage")), Script.MaxLength);
                    if ((script != "" || dialog != "") && !IsRepeat(p)) core.Arrived("notice", script, "", "", Short(p, "MID"), dialog);
                    break;
                case "channellist":
                    lock (gate)
                    {
                        confirmed = new List<string>();
                        foreach (var e in p.All("Entry"))           // entries look like "name (number of people)"
                        {
                            int? people;
                            var n = Text.HeadCount(e, out people);
                            confirmed.Add(n);
                            if (people != null) foreach (var c in channels) if (c.Name == n) c.Users = people.ToString();
                        }
                        if (wanted.Count > 0 && AllConfirmed) joinDeadline = null;
                    }
                    Report();
                    break;
                case "allusers":
                    if (num != null) core.News.People(num.Value);
                    break;
                case "channelusers":
                    if (num == null) break;
                    lock (gate) foreach (var c in channels) if (c.Name == name) c.Users = num.ToString();
                    Report();
                    break;
                case "broadcastinformation":
                case "forcebroadcastinformation":
                    var type = p.First("Type").ToLowerInvariant();
                    if (num != null && (type == "vote" || type == "agree")) core.Counted(Short(p, "MID"), type == "vote" ? "votes" : "agrees", num.Value);
                    break;
                case "closechannel":
                    lock (gate)
                    {
                        wanted = wanted.Where(c => c != name).ToList();
                        confirmed = confirmed.Where(c => c != name).ToList();
                        channels = channels.Where(c => c.Name != name).ToList();
                    }
                    core.Event("Bottle closed the channel " + Text.Clean(name) + ".");
                    Report();
                    break;
            }
        }
        /// <summary>One bad message mustn't end the connection.</summary>
        void Take(List<string> block)
        {
            try { if (Reading != null) Reading(block); Handle(block); }
            catch (BottleError) { throw; }
            catch (Disconnected) { throw; }
            catch (Exception e) { core.Event("Something from Bottle couldn't be read (" + e.GetType().Name + ")."); }
        }
        public Action<List<string>> Reading { get; set; }       // for the tests

        void Session()
        {
            lastTry = DateTime.UtcNow;
            woke = false;
            using (var stream = core.Connect(Id))
                try
                {
                    var list = core.Cgi.Channels(Id);
                    lock (gate)
                    {
                        channels = list;
                        wanted = core.Settings.Now.Channels.Where(n => list.Any(c => c.Name == n)).ToList();
                        confirmed = new List<string>();
                        todo = null;
                        joinDeadline = null;
                        online = true;
                    }
                    core.SetState(new Status { Name = "on" });
                    Report();
                    if (wanted.Count > 0) Rejoin();
                    while (!stop)
                    {
                        var block = stream.Reader.Next(Tick);
                        if (block != null) Take(block);
                        else if ((DateTime.UtcNow - stream.Reader.Heard).TotalSeconds > IdleLimit)
                            throw new Disconnected("nothing received for " + Math.Max(1, Math.Round(IdleLimit / 60)) + " minutes");
                        if (woke)               // the PC was asleep, so this connection is probably dead
                        {
                            woke = false;
                            throw new Disconnected("the PC was asleep") { Asleep = true };
                        }
                        List<string> names;
                        lock (gate) { names = todo; todo = null; if (names != null) wanted = names; }
                        if (names != null)
                        {
                            Rejoin();
                            if (names.Count == 0) { lock (gate) confirmed = new List<string>(); joinDeadline = null; }
                            Report();
                        }
                        CheckJoin();
                    }
                }
                finally
                {
                    lock (gate) { online = false; confirmed = new List<string>(); }
                    Report();
                }
        }

        void Run()
        {
            int failures = 0;
            var random = new Random();
            try
            {
                while (!stop)
                {
                    var started = DateTime.UtcNow;
                    core.SetState(new Status { Name = "connecting" });
                    try { Session(); }
                    catch (Disconnected e)
                    {
                        if (stop) break;
                        var why = Text.Clean(e.Message).TrimEnd('.');
                        if ((DateTime.UtcNow - started).TotalSeconds > StableAfter) failures = 0;
                        if (failures >= RetryWaits.Length)
                        {
                            GaveUp = true;
                            throw new BottleError("Bottle still can't be reached, so Hato stopped trying.");
                        }
                        var wait = e.Asleep ? 5 : RetryWaits[failures] + random.NextDouble() * Jitter;
                        failures++;
                        core.Event("Disconnected: " + why + ".");
                        nudge.Reset();
                        if (stop) break;
                        core.SetState(new Status { Name = "waiting", Text = why, RetryAt = DateTime.UtcNow.AddSeconds(wait) });
                        nudge.WaitOne(TimeSpan.FromSeconds(wait));
                    }
                }
                core.Release();
                core.SetState(new Status { Name = "off" });
            }
            catch (Exception e)
            {
                core.Release();
                var why = e is BottleError ? e.Message : "Something went wrong (" + e.GetType().Name + "). Please reconnect.";
                try { core.Event(why); } catch (IOException) { }
                core.SetState(new Status { Name = "error", Text = why });
            }
        }
    }

    /// <summary>
    /// Everything the window can ask for. Each command returns at once and is carried out in order on another
    /// thread; the answer comes back through INews. Nothing here listens on the network.
    /// </summary>
    class Core
    {
        public const string Agent = "Hato for Windows ver " + Edition.Version + " (unofficial; Windows)";
        static readonly TimeSpan SameAgain = TimeSpan.FromMinutes(5);       // an identical message is refused for this long
        class Sent { public string Channel, Text; public long Id; public DateTime At; }

        public readonly INews News;
        public readonly Settings Settings;
        public readonly Log Log;
        public readonly Cgi Cgi;
        public readonly Stage Stage;
        public Func<string, Stream> Connect;
        public readonly IdStore Store;
        public Link Link { get; private set; }
        public Func<DateTime> Clock = () => DateTime.UtcNow;
        volatile Status now = new Status();
        public Status Now { get { return now; } }
        FileStream held;
        readonly object heldGate = new object(), logGate = new object();
        readonly Dictionary<string, DateTime> recent = new Dictionary<string, DateTime>();      // channel and script -> when it was sent
        readonly List<Sent> waiting = new List<Sent>();     // sent messages that haven't come back from the server yet
        readonly Worker commands, jobs;                     // jobs: sending and voting, one at a time

        public Core(string folder, INews news, Cgi cgi = null, Func<string, Stream> connect = null, int ghostPort = 9801)
        {
            News = news;
            IdStore.MakePrivate(folder);
            Store = new IdStore(folder);
            Settings = new Settings(folder);
            Log = new Log(folder, Settings.Now.Persist);
            Cgi = cgi ?? new Cgi(Agent);
            Connect = connect ?? (id => Stream.Open(id));
            Stage = new Stage(Settings, ghostPort, t => Toast(t));
            commands = new Worker("commands", Failed);
            jobs = new Worker("jobs", Failed);
        }
        public void Start() { Stage.Start(); commands.Start(); jobs.Start(); }

        /// <summary>Does things one at a time, in order, on its own thread.</summary>
        class Worker
        {
            readonly Queue<Action> todo = new Queue<Action>();
            readonly string name;
            readonly Action<Exception> failed;
            int unfinished;
            public Worker(string name, Action<Exception> failed) { this.name = name; this.failed = failed; }
            public void Start() { new Thread(Run) { IsBackground = true, Name = name }.Start(); }
            public void Add(Action a) { lock (todo) { todo.Enqueue(a); unfinished++; Monitor.PulseAll(todo); } }
            void Run()
            {
                while (true)
                {
                    Action a;
                    lock (todo) { while (todo.Count == 0) Monitor.Wait(todo); a = todo.Dequeue(); }
                    try { a(); } catch (Exception e) { failed(e); }
                    lock (todo) { unfinished--; Monitor.PulseAll(todo); }
                }
            }
            /// <summary>Waits until everything asked for is done. False if that takes too long.</summary>
            public bool Finish(TimeSpan most)
            {
                var end = DateTime.UtcNow + most;
                lock (todo)
                    while (unfinished > 0)
                    {
                        var left = end - DateTime.UtcNow;
                        if (left <= TimeSpan.Zero) return false;
                        Monitor.Wait(todo, left);
                    }
                return true;
            }
        }
        void Failed(Exception e)
        {
            Toast(e is BottleError || e is Disconnected ? e.Message : "That didn't work (" + (e is IOException || e is UnauthorizedAccessException ? e.Message : e.GetType().Name) + ").", true);
        }

        // ---- telling the window

        public void Toast(string text, bool bad = false) { News.Toast(Text.Clean(text), bad); }
        public void SetState(Status s) { now = s; News.State(s); }
        public void Event(string text) { News.Entry(Log.Add(new Message { Kind = "event", Text = Text.Clean(text) }), false); }

        // ---- what arrives

        bool Watched(string text, string ghost)
        {
            var hay = Dialogue.Folded(text + "\n" + ghost);
            return Settings.Now.Watch.Any(w => hay.Contains(Dialogue.Folded(w)));
        }

        public void Arrived(string kind, string script, string channel, string ghost, string mid, string dialog)
        {
            var text = Script.Readable(script);
            if (text == "") text = dialog;
            var ready = script != "" ? Script.Prepare(script) : new Prepared();
            lock (logGate)
            {
                waiting.RemoveAll(w => Clock() - w.At > TimeSpan.FromMinutes(10));
                var mine = kind == "message" ? waiting.FirstOrDefault(w => w.Channel == channel && w.Text == text) : null;
                if (mine != null)                   // one of ours, coming back round
                {
                    waiting.Remove(mine);
                    if (mid != "" && Log.ByMid(mid) == null) News.Change(Log.Change(mine.Id, "mid", mid, "note", ""));
                }
                else
                {
                    var row = Log.Add(new Message
                    {
                        Kind = kind, Mid = mid, Channel = channel, Ghost = ghost, Script = script, Text = text, Watch = kind == "message" && Watched(text, ghost),
                        Note = ready.Problem != null ? "Not passed to the ghost: " + Text.Clean(ready.Problem) : script != "" ? dialog : ""
                    });
                    if (row == null) return;        // already in the log, from before a reconnect
                    News.Entry(row, true);
                }
            }
            if (ready.Script != null) Stage.Add(ready.Script, channel != "" ? channel : "Notice", ghost, false);
        }

        public void Counted(string mid, string column, int num)
        {
            var row = mid != "" ? Log.ByMid(mid) : null;
            if (row != null && (column == "votes" ? row.Votes : row.Agrees) != num) News.Change(Log.Change(row.Id, column, num));
        }

        // ---- commands from the window

        public void Hello()
        {
            commands.Add(() =>
            {
                News.Options(Settings.Now);
                SearchNow("", "all", "", null, 0);
                News.Ghosts(Log.Ghosts());
                string id;
                try { id = Store.Load(); } catch (BottleError e) { SetState(new Status { Name = "error", Text = e.Message }); return; }
                if (id == null) SetState(new Status { Name = "needs_id" });
                else if (Settings.Now.AutoConnect) ConnectNow();
                else SetState(new Status());
            });
        }

        /// <summary>Bottle allows one connection per ID, so only one copy may run.</summary>
        void Hold()
        {
            lock (heldGate)
            {
                if (held != null) return;
                try { held = new FileStream(Path.Combine(Store.Folder, "lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
                catch (IOException) { throw new BottleError("Another copy of Hato is already connected. If you just closed it, wait a moment and try again."); }
            }
        }
        public void Release() { lock (heldGate) { if (held != null) held.Close(); held = null; } }

        public void GetId()
        {
            commands.Add(() =>
            {
                if (Store.Load() != null) { ConnectNow(); return; }
                if (IdStore.InMaintenance(Clock())) throw new BottleError("Bottle is in its monthly maintenance (4-5 a.m. Japan time on the 4th). Please try again later.");
                Hold();
                SetState(new Status { Name = "connecting" });
                try { Store.Create(Cgi.NewId); }
                catch (Exception e)
                {
                    Release();
                    SetState(new Status { Name = "needs_id", Text = e is BottleError || e is Disconnected ? Text.Clean(e.Message) : "Your ID couldn't be saved (" + e.Message + ")." });
                    return;
                }
                ConnectNow();
            });
        }

        /// <summary>Only when asked. It works like a password, so it goes to the window and nowhere else.</summary>
        public void ShowId() { commands.Add(() => News.Id(Store.Load() ?? "")); }

        public void ExportId(string path)
        {
            commands.Add(() =>
            {
                var id = Store.Load();
                if (id == null) throw new BottleError("There's no ID on this PC yet.");
                if (string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)), Path.GetFullPath(Store.Folder), StringComparison.OrdinalIgnoreCase))
                    throw new BottleError("That's the folder Hato keeps its own files in. Please save the ID somewhere else.");
                try { IdFile.Write(path, id); }
                catch (Exception e)
                {
                    if (!(e is IOException || e is UnauthorizedAccessException)) throw;
                    throw new BottleError("Your ID couldn't be saved there (" + e.Message.Trim().TrimEnd('.') + ").");
                }
                Toast("Your ID was exported. Keep the file private.");
            });
        }

        /// <summary>Never replaces a different ID without asking, and never connects: the other computer may still be.</summary>
        public void ImportId(string path, bool replace = false)
        {
            commands.Add(() =>
            {
                string id = IdFile.Read(path), old;
                try { old = Store.Load(); }
                catch (BottleError) { old = ""; }           // damaged, so an imported one can take its place
                if (id == old) { Toast("This PC already has that ID."); return; }
                if (old != null && !replace) { News.ReplaceId(path); return; }
                if (Link != null && Link.Alive)
                {
                    Link.Close();
                    if (!Link.Thread.Join(35000)) throw new BottleError("Still disconnecting. Try again in a moment.");
                }
                Hold();
                string kept;
                try { kept = Store.Replace(id); }
                catch (Exception e)
                {
                    if (!(e is IOException || e is UnauthorizedAccessException)) throw;
                    throw new BottleError("The ID couldn't be saved (" + e.Message.Trim().TrimEnd('.') + "). Nothing was changed.");
                }
                finally { Release(); }
                Link = null;                                // so waking up doesn't reconnect with the old one
                SetState(new Status());
                Toast("Your ID was imported. Click Connect to use it." + (kept != null ? " Your previous ID was kept as " + kept + "." : ""));
            });
        }

        public void ConnectToBottle() { commands.Add(ConnectNow); }
        void ConnectNow()
        {
            if (Link != null && Link.Alive)
            {
                if (!Link.Stopping) { if (Now.Name == "waiting") Link.Retry(); return; }
                if (!Link.Thread.Join(35000)) { Toast("Still disconnecting. Try again in a moment.", true); return; }
            }
            string id;
            try
            {
                id = Store.Load();
                if (id == null) { SetState(new Status { Name = "needs_id" }); return; }
                Hold();
            }
            catch (BottleError e) { SetState(new Status { Name = "error", Text = e.Message }); return; }
            Link = new Link(this, id);
            Link.Start();
        }
        public void Disconnect() { commands.Add(() => { if (Link != null) Link.Close(); }); }
        public void Woke()
        {
            commands.Add(() =>
            {
                if (Link == null) return;
                Link.Woke();
                if (Link.GaveUp && Link.Thread.Join(3000)) ConnectNow();
            });
        }
        /// <summary>Joins or leaves one channel. Only the change is passed on, so quick clicks can't undo each other.</summary>
        public void Join(string name, bool on)
        {
            commands.Add(() =>
            {
                News.Options(Settings.Change(o => { o.Channels = o.Channels.Where(c => c != name).ToList(); if (on) o.Channels.Add(name); }));
                if (Link == null) return;
                Link.Choose(Settings.Now.Channels);
                Link.Report();
            });
        }

        public void Set(Action<Options> change)
        {
            commands.Add(() =>
            {
                var next = Settings.Now.Copy();
                change(next);
                bool was = Settings.Now.Persist, keep = next.Persist;
                if (was != keep)
                    try { lock (logGate) Log.Keep(keep); }
                    catch (Exception e)
                    {
                        if (!(e is IOException || e is UnauthorizedAccessException)) throw;
                        keep = was;
                        Toast("Persistent logs couldn't be changed (" + e.Message + ").", true);
                    }
                News.Options(Settings.Change(o => { change(o); o.Persist = keep; }));
            });
        }
        public void SaveDraft(Draft d) { commands.Add(() => Settings.Change(o => o.Draft = d)); }

        public void Search(string text, string view, string channel, long? before, int seq) { commands.Add(() => SearchNow(text, view, channel, before, seq)); }
        void SearchNow(string text, string view, string channel, long? before, int seq)
        {
            lock (logGate)
            {
                bool more;
                var items = Log.Page(out more, text, view, channel, before);
                News.Page(items, more, before, seq);
            }
        }

        static string Written(Draft d) { return d.Scripting ? d.Script : Dialogue.ToScript(d.Rows); }
        public void Check(Draft d, int seq) { commands.Add(() => { var c = Dialogue.Check(Written(d)); c.Seq = seq; News.Checked(c); }); }
        public void ToRows(string script) { commands.Add(() => News.Rows(Dialogue.ToRows(script), Script.NotInRows(script))); }

        /// <summary>Has the ghost on this PC perform the draft. Nothing is sent.</summary>
        public void Try(Draft d)
        {
            commands.Add(() =>
            {
                var c = Dialogue.Check(Written(d));
                if (c.Problems.Count > 0) throw new BottleError(c.Problems[0]);
                var ready = Script.Prepare(c.Script);
                if (ready.Script == null) throw new BottleError("Can't play it: " + Text.Clean(ready.Problem));
                // Like the official client, \t is dropped so the preview can be interrupted.
                Stage.Add(ready.Script.StartsWith(@"\t", StringComparison.Ordinal) ? ready.Script.Substring(2) : ready.Script, "Preview", d.Ghost, true);
            });
        }
        public void Play(long id)
        {
            commands.Add(() =>
            {
                var row = Log.Get(id);
                var ready = row != null && row.Script != "" ? Script.Prepare(row.Script) : new Prepared { Problem = "there is no script" };
                if (ready.Problem != null) throw new BottleError("Can't play it: " + Text.Clean(ready.Problem));
                Stage.Add(ready.Script, row.Channel != "" ? row.Channel : "Notice", row.Ghost, true);
            });
        }
        public void SkipQueue()
        {
            commands.Add(() => { int n = Stage.Clear(); Toast(n > 0 ? "Skipped " + n + " waiting message" + (n == 1 ? "" : "s") + "." : "No messages are waiting."); });
        }

        public void Post(string channel, string script, string ghost) { jobs.Add(() => PostNow(channel, script, ghost)); }
        /// <summary>Sends one message to everyone in a channel. Never retried automatically.</summary>
        void PostNow(string channel, string draft, string ghost)
        {
            bool answered = false;
            Action<bool, string, bool> done = (ok, text, unsure) => { answered = true; News.Posted(ok, Text.Clean(text), unsure); };
            try
            {
                var c = Dialogue.Check(draft);
                ghost = Dialogue.ForWindows(Text.Clean(ghost)).Trim();
                if (c.Problems.Count > 0) { done(false, c.Problems[0], false); return; }
                if (!Text.Fits(ghost)) { done(false, "Bottle can't carry that ghost name.", false); return; }
                var link = Link;
                if (link == null || !link.CanPost(channel)) { done(false, "You can only send to a channel you've joined that accepts messages.", false); return; }
                var key = channel + "\n" + c.Script;
                var at = Clock();
                DateTime last;
                if (recent.TryGetValue(key, out last) && at - last < SameAgain) { done(false, "You sent exactly this a moment ago, so it wasn't sent again.", false); return; }
                Sent mine;
                Message row;
                lock (logGate)                      // it can come back before Bottle has even answered
                {
                    var text = Script.Readable(c.Script);
                    row = Log.Add(new Message { Kind = "sent", Channel = channel, Ghost = ghost, Script = c.Script, Text = text, Note = "Sending…" });
                    mine = new Sent { Channel = channel, Text = text, Id = row.Id, At = at };
                    if (waiting.Count > 20) waiting.RemoveAt(0);
                    waiting.Add(mine);
                }
                recent[key] = at;
                var extra = new List<string[]> { new[] { "Channel", channel } };
                if (ghost != "") extra.Add(new[] { "Ghost", ghost });
                extra.Add(new[] { "Talk", c.Script });
                Pairs p;
                try { p = Cgi.Call("sendBroadcast", link.Id, extra.ToArray()); }
                catch (Exception e)
                {
                    if (!(e is BottleError || e is Disconnected)) throw;
                    if (e is BottleError && ((BottleError)e).Refused || e is Disconnected && ((Disconnected)e).NeverSent)
                    {
                        recent.Remove(key);
                        lock (logGate) waiting.Remove(mine);
                        News.Entry(Log.Change(row.Id, "note", "Not sent. " + Text.Clean(e.Message)), false);
                        done(false, "Not sent. " + e.Message, false);
                        return;
                    }
                    const string note = "No clear answer from Bottle, so this may or may not have been sent.";
                    bool back;
                    lock (logGate)
                    {
                        var current = Log.Get(row.Id);
                        if (current == null) { done(false, note, true); return; }       // the log was deleted meanwhile
                        back = current.Mid != null;
                        News.Entry(Log.Change(row.Id, "note", back ? "" : note), false);
                    }
                    done(back, back ? "Sent." : note + " Wait to see if it appears before trying again.", !back);
                    return;
                }
                var people = Text.Number(p.First("Num").Trim());
                var entry = Log.Change(row.Id, "note", "", "people", people);
                if (entry != null) News.Entry(entry, false);
                done(true, people != null ? "Sent to " + people + (people == 1 ? " person." : " people.") : "Sent.", false);
            }
            finally { if (!answered) News.Posted(false, "Something went wrong, so this may or may not have been sent. Check Sent by You before trying again.", true); }
        }

        public void Vote(long id, bool agree) { jobs.Add(() => VoteNow(id, agree)); }
        void VoteNow(long id, bool agree)
        {
            var row = Log.Get(id);
            if (row == null || row.Mid == null || (agree ? row.Agreed : row.Voted)) return;
            var me = Store.Load();
            if (me == null) return;
            Pairs p;
            try { p = Cgi.Call("voteMessage", me, new[] { "MID", row.Mid }, new[] { "VoteType", agree ? "Agree" : "Vote" }); }
            catch (Exception e)
            {
                if (!(e is BottleError || e is Disconnected)) throw;
                Toast("Your " + (agree ? "agreement" : "vote") + " wasn't counted. " + e.Message, true);
                return;
            }
            var n = Text.Number(p.First("Votes").Trim()) ?? (agree ? row.Agrees : row.Votes) + 1;
            var entry = Log.Change(id, agree ? "agreed" : "voted", 1, agree ? "agrees" : "votes", n);
            if (entry != null) News.Change(entry);
        }

        public void Export(string path) { commands.Add(() => { int n = Log.Export(path); Toast("Exported " + n + " message" + (n == 1 ? "" : "s") + "."); }); }
        public void ClearLog()
        {
            commands.Add(() =>
            {
                lock (logGate) { Log.Clear(); waiting.Clear(); }
                SearchNow("", "all", "", null, 0);
            });
        }

        /// <summary>For quitting: lets a message that's being sent finish, then disconnects.</summary>
        public void Stop()
        {
            commands.Finish(TimeSpan.FromSeconds(5));
            jobs.Finish(TimeSpan.FromSeconds(35));
            if (Link != null) { Link.Close(); Link.Thread.Join(3000); }
            Log.Close();
        }
        /// <summary>For the tests: waits until every command and job so far is done.</summary>
        public void Settle() { commands.Finish(TimeSpan.FromSeconds(10)); jobs.Finish(TimeSpan.FromSeconds(10)); }
    }
}
