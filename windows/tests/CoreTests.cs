// Tests for the working part, against a pretend Bottle and a pretend ghost. Nothing leaves this PC.
// Mostly the same checks as the Mac version's tests/test_bottle_core.py and test_bottle_receiver.py.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Pigeon
{
    static class CoreTests
    {
        const string ST = FakeBottle.Station, SC = FakeBottle.School, RO = FakeBottle.News, ID = FakeBottle.Id;

        static void Same(object got, object want, string why = "") { if (!Equals(got, want)) throw new Exception(why + "\n     got  " + got + "\n     want " + want); }
        static void True(bool ok, string why = "wasn't true") { if (!ok) throw new Exception(why); }
        static string Show(IEnumerable<Line> rows) { return string.Join("|", rows.Select(r => r.Who + "," + r.Face + "," + r.Text)); }
        static T Throws<T>(Action a) where T : Exception { try { a(); } catch (T e) { return e; } throw new Exception("no " + typeof(T).Name); }

        /// <summary>A core with its own temporary folder, pretend Bottle and pretend ghost.</summary>
        class Rig : IDisposable
        {
            public readonly string Dir = Path.Combine(Path.GetTempPath(), "pigeon-test-" + Guid.NewGuid().ToString("N"));
            public readonly FakeBottle Bottle = new FakeBottle();
            public readonly FakeGhost Ghost = new FakeGhost();
            public Recorder Win = new Recorder();
            public Core Core;
            public Rig(bool hasId = true) { Directory.CreateDirectory(Dir); if (hasId) File.WriteAllText(Dir + @"\luid", ID); }
            public Core Make(Action<Options> set = null)
            {
                if (set != null) new Settings(Dir).Change(set);
                Core = new Core(Dir, Win, Bottle.Cgi, Bottle.Connect, Ghost.Port);
                Core.Start();
                return Core;
            }
            public Rig Online(params string[] channels) { return Online(null, channels); }
            public Rig Online(Action<Options> set, params string[] channels)
            {
                Make(o => { o.Channels = (channels.Length > 0 ? channels : new[] { ST }).ToList(); if (set != null) set(o); }).Hello();
                Win.Wait("channels", e => e.Channels.Any(c => c.Joined));
                return this;
            }
            public Event Post(string script = @"\t\hやあ\e", string channel = ST, string ghost = "") { int n = Win.Count; Core.Post(channel, script, ghost); return Win.Wait("posted", null, n); }
            public Event Msg(string mid, string text, params string[] more)
            {
                Bottle.Push(new[] { "broadcastMessage", "MID: " + mid, "Channel: " + ST, @"Script: \h" + text + @"\e" }.Concat(more).ToArray());
                return Win.Wait("entry", e => e.Item.Mid == mid);
            }
            public List<Message> Rows(string view = "all") { bool more; return Core.Log.Page(out more, "", view); }
            public List<string> OnDisk() { using (var db = new Db(Dir + @"\log.sqlite3")) return db.Run("SELECT mid FROM log ORDER BY id").Select(r => (string)r[0]).ToList(); }
            public string Shell(string text, params string[] files)
            {
                var folder = Dir + @"\影 shell, 1";
                foreach (var f in files) { Directory.CreateDirectory(Path.GetDirectoryName(folder + "\\" + f)); File.WriteAllText(folder + "\\" + f, ""); }
                Directory.CreateDirectory(folder);
                File.WriteAllBytes(folder + @"\surfaces.txt", Text.Sjis.GetBytes(text));
                return folder;
            }
            public void Dispose()
            {
                if (Core != null) { if (Core.Link != null) Core.Link.Close(); Bottle.HangUp(); Core.Stop(); }
                for (int i = 0; i < 20; i++) try { Directory.Delete(Dir, true); return; } catch (IOException) { Thread.Sleep(100); } catch (UnauthorizedAccessException) { Thread.Sleep(100); }
            }
        }

        // ---------------------------------------------------------------- scripts
        static string Ok(string s) { var c = Dialogue.Check(s); Same(string.Join(" ", c.Problems), "", s); return c.Script; }
        static string Ready(string s) { return Script.Prepare(s).Script; }

        static void Dialogue_becomes_a_normal_script()
        {
            var s = Dialogue.ToScript(new[] { new Line(0, 5, "やあ\n元気？"), new Line(1, 10, "おう"), new Line(0, 5, "100%"), new Line(0, 0, " ") });
            Same(s, @"\t\u\s[10]\h\s[0]\s[5]やあ\n元気？\w9\w9\uおう\w9\w9\h\n\n100\%\e");
            Same(Ok(s), s);
        }
        static void Dialogue_round_trip()
        {
            var s = Ok(Dialogue.ToScript(new[] { new Line(0, 0, "[笑]\n[half]です\r\n100点 100%"), new Line(1, 11, @"C:\new \![open,x]"), new Line(1, 11, "[a"), new Line(0, 2, "%username") }));
            Same(Show(Dialogue.ToRows(s)), "0,0,[笑]\n[half]です\n100点 100%|1,11,C:\\new \\![open,x]\n\n[a|0,2,%username");
            Same(Script.Prepare(s).Problem, null);
        }
        static void Digits_after_a_line_break() { Same(Dialogue.ToRows(@"\hあ\n100\%\w95\e")[0].Text, "あ\n100%5"); }
        static readonly string[] forbidden = { @"\![open,browser,http://x]", @"\![raise,OnX]", @"\q[a,b]", @"\q0[a][b]", @"\_a[x]\_a", @"\j[http://x]", @"\b[1]", @"\i[1]", @"\_v[a.wav]", @"\8[a]", @"\f[size,99]",
            @"\_w[9999]", @"\-", @"\+", @"\*", @"\x", @"\0", @"\1", @"\p[2]", @"\m[1,2,3]", @"\n[100]", @"\s[abc]", @"\__c", @"\_b[a.png,1,1]", @"\URL" };
        static void Every_tag_bottle_forbids_is_blocked()
        {
            foreach (var tag in forbidden)
            {
                True(Dialogue.Check(@"\hあ" + tag + @"\e").Problems.Count > 0, tag);
                Same(Ready(@"\h" + tag + @"\e"), null, tag);
                Same(Ready(@"\\" + tag), null, tag);
            }
        }
        static void Allowed_tags_pass()
        {
            foreach (var s in new[] { @"\t\u\s[10]\h\s[0]こんにちは\w9\n[half]\_sあ\_s\_q\c\n\e", @"\s[-1]\s5\\n \% 100% %username\e" }) Same(Script.Prepare(s).Problem, null, s);
            Same(Ready(@"\h\\![open,x]\e"), @"\h\\![open,x]\e");
            Same(Ready("\\hあ\\"), null);
            Same(Ready(@"%property[system.year]\e"), @"\%property[system.year]\e");
            Same(Ready(@"\hやあ"), @"\hやあ\e");
            Same(Ready(@"\hC:\\e"), @"\hC:\\e\e");
        }
        static void Control_characters_and_length()
        {
            Same(Ready("\\hあ\x1b[2J\\e"), null);
            Same(Ready("\\hあ\u202e\\e"), null);
            Same(Ready(new string('あ', Script.MaxLength + 1)), null);
        }
        static void Line_breaks_cannot_add_commands() { True(!Regex.IsMatch(Ok("\\hあ\r\nLUID: x\r\nCommand: getNewId"), "[\r\n]")); }
        static void Links_in_what_you_send()
        {
            Ok(@"\h見て\URL[http://a.jp/]\e"); Ok(@"\h見て\URL[やめる][http://a.jp/][板]\e");
            foreach (var bad in new[] { @"\URL[https://a.jp/]", @"\URL[javascript:x]", @"\URL[x][http://a.jp/]", @"\URL[http://a/]\URL[http://b/]" }) True(Dialogue.Check(@"\hあ" + bad + @"\e").Problems.Count > 0, bad);
        }
        static void Links_in_what_arrives()
        {
            var p = Script.Prepare(@"\h見て\URL[http://a.jp/%7Ex]\e");
            Same(p.Script, @"\h見て\_q\n{http://a.jp/\%7Ex}\_q\e"); Same(p.Links.Single(), "http://a.jp/%7Ex");
            p = Script.Prepare(@"\URL[やめる][http://a.jp/][板][javascript:x][悪][http://b.jp/][瓶]\e");
            Same(string.Join(" ", p.Links), "http://a.jp/ http://b.jp/"); Same(p.Script, @"\_q\n{http://a.jp/}(板)\n{http://b.jp/}(瓶)\_q\e");
            p = Script.Prepare(@"\URL[http://a.jp/]\URL[http://b.jp/]\e");
            Same(p.Links.Single(), "http://b.jp/"); True(!p.Script.Contains("a.jp"));
            True(Ready(@"\URL[x][http://a.jp/][\\![open,x\]]\e").Contains(@"(\\![open,x])"));
        }
        static void Percent_emoji_length_empty()
        {
            Same(Ok(@"\t\h100%です%username\e"), @"\t\h100\%です%username\e"); Same(Ok(Ok(@"\h5%")), @"\h5\%\e");
            True(Dialogue.Check("\\hあ😀").Problems[0].Contains("😀")); True(Dialogue.Check("\\h" + new string('あ', 2500)).Problems.Count > 0); True(Dialogue.Check("\\h" + new string('あ', 500)).Warnings.Count > 0);
            foreach (var s in new[] { "", @"\t\h\s[0]\e", "  " }) True(Dialogue.Check(s).Problems.Count > 0, s);
            Same(Text.Sjis.GetString(Text.Sjis.GetBytes(Ok("\\h〜−"))), "\\h～－\\e");
            Dialogue.Check("\\h\ud800x"); Dialogue.Folded("\udc00\ufffe");      // half characters mustn't stop anything
        }
        static void What_dialogue_cannot_hold()
        {
            Same(string.Join(" ", Script.NotInRows(@"\hあ\_sい\_s\URL[http://a/]%username\\c\%m\e")), @"\_s \URL %username");
            Same(Script.NotInRows(Dialogue.ToScript(new[] { new Line(1, 10, @"%m \c") })).Count, 0);
        }
        static void Readable_text()
        {
            Same(Script.Readable(@"\t\u\s[10]\h\s[0]やあ。\w9\n元気？\uおう\e"), "やあ。 / 元気？ / おう");
            True(!Script.Readable("\\h\x1b]0;x\x07あ").Contains("\x1b"));
        }

        /// <summary>Every tag a ghost program would run, reading a script the way Utatane does: a bracket right after a tag belongs to it.</summary>
        static IEnumerable<string> AsGhostReads(string s)
        {
            int pos = 0;
            while (pos < s.Length)
            {
                if (s[pos] == '%') yield return Text.Cut(s.Substring(pos), 12);
                if (s[pos] != '\\') { pos++; continue; }
                char next = pos + 1 < s.Length ? s[pos + 1] : '\0';
                int end = pos + 2 + (next == '_' ? 1 : 0);
                if ("sw".IndexOf(next) >= 0 && end < s.Length && s[end] != '[') end++;
                else if (end < s.Length && s[end] == '[' && next != '\\' && next != '%') { int close = s.IndexOf(']', end); end = close < 0 ? s.Length : close + 1; }
                end = Math.Min(end, s.Length);
                yield return s.Substring(pos, end - pos);
                pos = end;
            }
        }
        static readonly Regex allowed = new Regex(@"^\\(?:[\\%huetc]|n(?:\[half\])?|_[sq]|w[0-9]|s(?:[0-9]|\[-?[0-9]{1,9}\]))\z");
        static void Text_cannot_turn_into_a_tag()
        {
            // E2 96 95 5C is harmless in Shift_JIS, but in UTF-8 it ends with a backslash.
            var script = Text.Sjis.GetString(new byte[] { 0xe2, 0x96, 0x95, 0x5c }.Concat(Encoding.ASCII.GetBytes("![open,browser,http://x.example]")).ToArray());
            True(!script.Contains("\\"));
            var wire = Encoding.UTF8.GetString(Stage.Request(Ready(script), "Notice", ""));
            True(wire.Contains("Script: " + script) && !wire.Contains(@"\!["));
            foreach (var s in new[] { @"\n\URL[x][50\]", @"\_s\URL[http://a.b/][0\]", @"\n\URL[http://a.b/][50\]\URL[http://c.d/]" }) True(AsGhostReads(Ready(s)).All(t => allowed.IsMatch(t)), s);
        }
        static void Random_scripts_only_run_allowed_tags()
        {
            var r = new Random(9);
            var parts = new[] { "\\", "\\\\", "%", "[", "]", "\\]", "\\%", "\\h", "\\u", "\\n", "\\n[half]", "\\_s", "\\_q", "\\s[5]", "\\s[99]", "\\s5", "\\w9", "\\c", "\\t", "\\URL[http://a.b/]", "\\URL[x]",
                "\\URL[c][http://a.b/][l]", "\\![open,x]", "!", "50", "half", "_", "s", "a", "あ", "表", "\\e", "%month", "property[x]" };
            var few = new[] { new HashSet<int> { 0 }, new HashSet<int> { 10 } };
            int passed = 0;
            for (int i = 0; i < 20000; i++)
            {
                var script = string.Concat(Enumerable.Range(0, r.Next(2, 8)).Select(_ => parts[r.Next(parts.Length)]));
                var ready = Ready(script);
                if (ready == null) continue;
                foreach (var o in new[] { ready, Poses.Only(ready, few) })
                {
                    passed++;
                    foreach (var t in AsGhostReads(o)) True(allowed.IsMatch(t) || Script.Meta.IsMatch(t), script + "  ->  " + o + "  :  " + t);
                }
            }
            True(passed > 5000);
        }
        static void Slow_patterns()
        {
            var w = Stopwatch.StartNew();
            foreach (var s in new[] { new string(' ', 20000), string.Concat(Enumerable.Repeat("\\URL[", 4000)), string.Concat(Enumerable.Repeat("/ ", 10000)), string.Concat(Enumerable.Repeat("\\URL[a]", 2857)), string.Concat(Enumerable.Repeat("\\w1", 6666)) })
            { Script.Readable(s); Script.Prepare(s); Dialogue.Shown(s); Dialogue.Check(s); }
            int? n;
            Text.HeadCount(new string(' ', 200000) + "x", out n); Text.HeadCount(string.Concat(Enumerable.Repeat("(1", 100000)), out n);
            True(w.ElapsedMilliseconds < 4000, "took " + w.ElapsedMilliseconds + " ms");
        }
        static void Numbers()
        {
            Same(string.Join(",", new[] { "12", "", "-1", "①", "９", "9999999999", "1\n" }.Select(x => Text.Number(x).ToString())), "12,,,,,,");
            int? n;
            Same(Text.HeadCount("学園街 (12) ", out n), "学園街"); Same(n, 12); Same(Text.HeadCount("a(b) (3)", out n), "a(b)"); Same(Text.HeadCount("x (①)", out n), "x (①)"); Same(n, null);
        }

        // ---------------------------------------------------------------- the ID
        static void The_id_is_saved_once()
        {
            using (var r = new Rig(false))
            {
                var store = new IdStore(r.Dir + @"\data");
                Same(store.Load(), null);
                Same(store.Create(r.Bottle.Cgi.NewId), ID); Same(store.Load(), ID); Same(r.Bottle.Requests.Count, 1);
                Same(string.Join(",", Directory.GetFiles(store.Folder).Select(Path.GetFileName)), "luid");
                bool asked = false;
                Throws<IOException>(() => store.Create(() => { asked = true; return new string('z', 80); }));
                True(!asked, "asked for an ID it couldn't save"); Same(store.Load(), ID);
                var rules = Directory.GetAccessControl(store.Folder).GetAccessRules(true, true, typeof(System.Security.Principal.SecurityIdentifier)).Cast<System.Security.AccessControl.FileSystemAccessRule>().Select(x => x.IdentityReference.Value).Distinct().OrderBy(x => x);
                Same(string.Join(",", rules), string.Join(",", new[] { "S-1-5-18", System.Security.Principal.WindowsIdentity.GetCurrent().User.Value }.OrderBy(x => x)), "who can read the folder");
            }
        }
        static void A_damaged_id_stops()
        {
            using (var r = new Rig())
                foreach (var bad in new[] { "", "short", new string('x', 50) + "\nLUID: y" }) { File.WriteAllText(r.Dir + @"\luid", bad); Throws<BottleError>(() => new IdStore(r.Dir).Load()); }
        }
        static void Maintenance_window()
        {
            Func<int, int, bool> at = (d, h) => IdStore.InMaintenance(new DateTime(2027, 1, d, h, 30, 0).AddHours(-9));
            True(at(4, 4) && !at(4, 3) && !at(4, 5) && !at(5, 4));
        }
        static void New_id_only_when_asked()
        {
            using (var r = new Rig(false))
            {
                var c = r.Make();
                c.Hello();
                r.Win.Wait("state", e => e.State.Name == "needs_id"); Same(r.Bottle.Requests.Count, 0);
                c.Clock = () => new DateTime(2027, 1, 3, 19, 30, 0);
                c.GetId(); c.Settle();
                True(r.Win.Wait("toast").Text.Contains("maintenance")); Same(r.Bottle.Requests.Count, 0);
                c.Clock = () => DateTime.UtcNow;
                if (IdStore.InMaintenance(DateTime.UtcNow)) return;
                c.GetId(); c.GetId();
                r.Win.Wait("state", e => e.State.Name == "on"); c.Settle(); Same(r.Bottle.Sent("getNewId").Count, 1);
            }
        }
        static void The_id_is_never_shown_or_logged()
        {
            using (var r = new Rig().Online())
            {
                r.Bottle.Answer = "refuse"; r.Post(); r.Core.Export(r.Dir + @"\out.tsv"); r.Core.Settle();
                True(!r.Win.All.Any(e => (e.Text + (e.Item != null ? e.Item.Note + e.Item.Text : "")).Contains(ID)));
                r.Core.Disconnect(); r.Win.Wait("state", e => e.State.Name == "off");
                foreach (var f in Directory.GetFiles(r.Dir).Where(f => !f.EndsWith("luid")))
                    using (var s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) { var b = new byte[s.Length]; s.Read(b, 0, b.Length); True(!Encoding.ASCII.GetString(b).Contains(ID), f); }
            }
        }

        // ---------------------------------------------------------------- sending
        static void Requests_follow_the_spec()
        {
            using (var r = new Rig().Online())
            {
                Same(r.Bottle.Streams[0][0], "POST / HTTP/1.0\r\nContent-Length: 82\r\nConnection: close"); Same(r.Bottle.Streams[0][1], ID + "\r\n");
                Same(r.Bottle.Requests[0][1], "Command: getChannels\r\nAgent: Test agent\r\nLUID: " + ID + "\r\n");
                Same(r.Bottle.Requests[1][1], "Command: setChannels\r\nAgent: Test agent\r\nLUID: " + ID + "\r\nNum: 1\r\nEntry: " + ST + "\r\n");
                True(r.Bottle.Requests[0][0].StartsWith("POST /bottle2.cgi HTTP/1.1\r\n"));
                var e = r.Post(@"\t\hやあ\e", ST, "なる");
                Same(e.Ok + e.Text, "TrueSent to 42 people.");
                Same(r.Bottle.Sent().Single(), "Command: sendBroadcast\r\nAgent: Test agent\r\nLUID: " + ID + "\r\nChannel: " + ST + "\r\nGhost: なる\r\nTalk: \\t\\hやあ\\e\r\n");
                r.Win.Wait("change", x => x.Item.Mid == "own1");
                var row = r.Rows("sent").Single();
                Same(row.Mid + row.People + row.Note + row.Ghost, "own142なる"); True(!r.Rows().Any(x => x.Kind == "message"), "own message must not appear twice");
            }
        }
        static void Chunked_answers_are_read()
        {
            using (var r = new Rig()) { r.Bottle.Chunked = true; r.Online(); Same(r.Post().Text, "Sent to 42 people."); }
        }
        static void Blocked_before_leaving()
        {
            using (var r = new Rig().Online(ST, RO))
            {
                foreach (var e in new[] { r.Post(@"\h\![open,x]\e"), r.Post(""), r.Post(channel: SC), r.Post(channel: RO), r.Post(channel: "ない"), r.Post(channel: ST + "\r\nCommand: x"), r.Post(ghost: "😀") }) True(!e.Ok && !e.Unsure);
                Same(r.Bottle.Sent().Count, 0);
                r.Post(ghost: "な\r\nTalk: x"); True(r.Bottle.Sent()[0].Contains("Ghost: なTalk: x\r\n"));
            }
        }
        static void Not_connected()
        {
            using (var r = new Rig()) { r.Make(o => o.AutoConnect = false).Hello(); True(!r.Post().Ok); Same(r.Bottle.Requests.Count, 0); }
        }
        static void The_same_message_twice()
        {
            using (var r = new Rig().Online()) { True(r.Post().Ok); True(!r.Post().Ok); Same(r.Bottle.Sent().Count, 1); True(!r.Bottle.Sent()[0].Contains("Ghost:")); }
        }
        static void Refused_then_allowed_again()
        {
            using (var r = new Rig().Online())
            {
                r.Bottle.Answer = "refuse";
                var e = r.Post();
                True(!e.Ok && !e.Unsure && e.Text.Contains("だめ")); True(r.Rows("sent")[0].Note.Contains("Not sent")); Same(r.Bottle.Sent().Count, 1, "never resent by itself");
                r.Bottle.Answer = "ok"; True(r.Post().Ok);
            }
        }
        static void No_answer_is_reported_as_unsure()
        {
            using (var r = new Rig().Online())
            {
                r.Bottle.Answer = "hang up"; r.Bottle.Echo = false;
                var e = r.Post();
                True(!e.Ok && e.Unsure); True(r.Rows("sent")[0].Note.Contains("may or may not")); True(!r.Post().Ok, "the same message is held back"); Same(r.Bottle.Sent().Count, 1);
                r.Bottle.Push("broadcastMessage", "MID: late", "Channel: " + ST, @"Script: \t\hやあ\e");
                r.Win.Wait("change", x => x.Item.Mid == "late" && x.Item.Note == "");
            }
        }
        static void No_answer_but_it_came_back() { using (var r = new Rig().Online()) { r.Bottle.Answer = "hang up"; True(r.Post().Ok); } }
        static void Unreachable_means_not_sent()
        {
            using (var r = new Rig().Online())
            {
                var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); r.Bottle.Cgi.Port = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop();
                var e = r.Post(); True(!e.Ok && !e.Unsure);
            }
        }
        static void A_channel_closed_by_bottle()
        {
            using (var r = new Rig().Online())
            {
                int n = r.Win.Count; r.Bottle.Push("closeChannel", "Channel: " + ST);
                r.Win.Wait("channels", e => e.Channels.All(c => c.Name != ST), n); True(!r.Post().Ok); Same(r.Bottle.Sent().Count, 0);
            }
        }

        // ---------------------------------------------------------------- receiving
        static void Shown_logged_performed()
        {
            using (var r = new Rig().Online())
            {
                var e = r.Msg("m1", "やあ", "IfGhost: なる");
                True(e.New); Same(Show(e.Item.Rows), "0,0,やあ"); var heard = r.Ghost.Wait(1)[0];
                Same(heard, "SEND SSTP/1.4\r\nSender: SSTP Bottle / " + ST + " / なる\r\nOption: nobreak\r\nScript: \\hやあ\\e\r\nX-Bottle-IfGhost: なる\r\nCharset: UTF-8\r\n\r\n");
            }
        }
        static void A_busy_ghost_is_tried_again()
        {
            using (var r = new Rig()) { r.Ghost.Busy = 2; r.Make(o => o.Channels = new List<string> { ST }); r.Core.Stage.Wait = 50; r.Core.Hello(); r.Win.Wait("channels", e => e.Channels.Any(c => c.Joined)); r.Msg("m1", "やあ"); Same(r.Ghost.Wait(1).Count, 1); Same(r.Ghost.Busy, 0); }
        }
        static void Play_choices()
        {
            using (var r = new Rig().Online(o => o.Play = "own"))
            {
                r.Msg("m1", "ひとつ", "IfGhost: なる"); r.Msg("m2", "みっつ"); r.Msg("m3", "ふたつ", "IfGhost: ｓakura");
                r.Core.Stage.Join(); Same(string.Concat(r.Ghost.Wait(1).Select(h => Regex.Match(h, "ひとつ|ふたつ|みっつ").Value)), "ふたつ");
                r.Core.Set(o => o.Play = "none"); r.Core.Settle(); r.Msg("m4", "よっつ"); r.Core.Stage.Join();
                r.Core.Play(r.Core.Log.ByMid("m1").Id); True(r.Ghost.Wait(2)[1].Contains("ひとつ"));
            }
        }
        static void Hostile_messages_do_not_break_the_log_or_the_connection()
        {
            using (var r = new Rig().Online())
            {
                var e = r.Msg("m1", "x\\s[" + new string('9', 5000) + "]y");
                True(e.Item.Rows.Max(x => x.Face) <= 99999); True(e.Item.Note.Contains("Not passed to the ghost"));
                e = r.Msg("m2", string.Concat(Enumerable.Repeat("\\ha\\ub", 1000))); Same(e.Item.Rows.Count + "," + e.Item.Rows.Last().Text.Count(c => c == '\n'), "100,1900");
                True(r.Msg("m3", new string('あ', 60000), "IfGhost: " + new string('な', 999)).Item.Script.Length <= Script.MaxLength + 1);
                r.Bottle.Push("allUsers", "Num: ①"); r.Bottle.Push("channelUsers", "Channel: " + ST, "Num: ②"); r.Bottle.Push("forceBroadcastInformation", "Type: Vote", "MID: m1", "Num: " + new string('9', 30));
                r.Msg("m3b", "ここまで読んだ");
                r.Core.Link.Reading = _ => { throw new InvalidCastException(); };
                r.Bottle.Push("broadcastMessage", "MID: m4", "Channel: " + ST, "Script: z"); r.Win.Wait("entry", x => x.Item.Text.Contains("couldn't be read"));
                r.Core.Link.Reading = null;
                r.Msg("m5", "まだつながっている"); Same(r.Core.Now.Name, "on"); Same(string.Join(",", r.Rows().Where(x => x.Mid != null).Select(x => x.Mid)), "m1,m2,m3,m3b,m5");
                int n = r.Win.Count; r.Bottle.Raw(new byte[300000].Select(_ => (byte)'x').ToArray()); True(r.Win.Wait("state", x => x.State.Name == "waiting", n).State.Text.Contains("oversized"));
            }
        }
        static void Messages_split_anywhere_are_put_back_together()
        {
            using (var r = new Rig().Online())
            {
                foreach (var b in Text.Sjis.GetBytes("broadcastMessage\r\nMID: s1\r\nno colon here\r\nChannel: " + ST + "\r\nScript: \\h表示ソ能\\e\r\n\r\n")) { r.Bottle.Raw(new[] { b }); if (b == 92) Thread.Sleep(5); }
                Same(r.Win.Wait("entry", e => e.Item.Mid == "s1").Item.Text, "表示ソ能");
            }
        }
        static void Poses_in_a_shell()
        {
            using (var r = new Rig())
            {
                var folder = r.Shell("descript\n{\nversion,1\n}\nsurface0\n{\ncollision0,1,2,3,4,頭\n}\nsurface3,surface20-23,!21 {\nelement0,base,Parts\\a.png,0,0  // a comment\n}\nsurface23\n{\nelement1,overlay,gone.png,0,0\n}\nsurface30\n{\n}\n"
                    + "surface.append30,31\n{\nanimation0.pattern0,overlay,100,50,97,104\n}\nsurface40\n{\ncollision0,1,2,3,4,x\n}\nsurface50-400000000\n{\n}\nkero.surface.alias\n{\n14,[10]\n15,[10,99]\nsmile,[3]\n}",
                    "surface0.png", "surface0005.PNG", "surface10.png", "surface10.pna", "surfacex.png", @"parts\a.png");
                Same(string.Join("|", Poses.In(folder).Select(p => string.Join(",", p.OrderBy(x => x)))), "0,3,5,10,20,22,30|0,3,5,10,14,20,22,30");
                Same(Poses.In(folder + @"\none"), null); Same(Poses.In(r.Dir), null);
            }
        }
        static void Only_the_poses_it_has()
        {
            var poses = new[] { new HashSet<int> { 0, 5 }, new HashSet<int> { 10 } };
            Same(Poses.Only(@"\h\s[0]a\s[15]b\s5\s4\u\s[10]c\s[5]d\h\s[5]\e", poses), @"\h\s[0]ab\s5\u\s[10]cd\h\s[5]\e");
            Same(Poses.Only(@"\s[-1]\s[05]\_s\\s[15]\\\s[15]", poses), @"\s[-1]\s[05]\_s\\s[15]\\");
        }
        static void Missing_poses_never_reach_the_ghost()
        {
            using (var r = new Rig().Online())
            {
                const string script = @"\h\s[5]あ\s[23]い\u\s[15]う\s[10]え\e";
                r.Core.Stage.Add(script, "x", "なる", false); True(r.Ghost.Wait(1)[0].Contains(@"Script: \h\s[5]あい\uう\s[10]え\e"), "its poses can't be found out");
                r.Core.Stage.Add(script, "x", "sakura", false); True(r.Ghost.Wait(2)[1].Contains("Script: " + script), "written for the ghost on screen");
                r.Ghost.Shell = r.Shell("", "surface10.png", "surface23.png"); r.Core.Stage.Add(script, "x", "sakura", true); True(r.Ghost.Wait(3)[2].Contains(@"Script: \hあ\s[23]い\uう\s[10]え\e"));
            }
        }
        static void A_preview_never_reaches_bottle()
        {
            using (var r = new Rig().Online()) { r.Core.Try(new Draft { Scripting = true, Script = @"\t\hためし\e" }); True(r.Ghost.Wait(1)[0].Contains(@"Script: \hためし\e")); Same(r.Bottle.Sent().Count, 0); }
        }
        static void No_ghost_program()
        {
            using (var r = new Rig())
            {
                var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); int port = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop();
                var said = new List<string>(); var s = new Stage(new Settings(r.Dir), port, said.Add); s.Start();
                s.Add(@"\hあ\e", "x", "", false); s.Add(@"\hあ\e", "x", "", false); s.Join(); Same(said.Count, 1, "says so once"); True(said[0].StartsWith("No ghost program")); s.Add(@"\hあ\e", "x", "", true); s.Join(); Same(said.Count, 2);
            }
        }
        static void Watch_words()
        {
            using (var r = new Rig().Online(o => o.Watch = new List<string> { "ぼとる", "Bottle" }))
            {
                True(r.Msg("m0", "BOTTLE").Item.Watch); True(r.Msg("m1", "ﾎﾞﾄﾙとぼとる").Item.Watch); True(!r.Msg("m2", "こんにちは").Item.Watch); Same(string.Join(",", r.Rows("watch").Select(x => x.Mid)), "m0,m1");
            }
        }
        static void A_forbidden_script_is_shown_not_performed()
        {
            using (var r = new Rig().Online()) { True(r.Msg("m1", @"\![open,x]あ").Item.Note.Contains("Not passed")); r.Core.Stage.Join(); Same(r.Ghost.Heard.Count, 0); }
        }
        static void Counts_and_votes()
        {
            using (var r = new Rig().Online())
            {
                var i = r.Msg("m1", "やあ").Item.Id;
                r.Bottle.Push("allUsers", "Num: 88"); r.Bottle.Push("channelUsers", "Channel: " + ST, "Num: 31"); r.Bottle.Push("forceBroadcastInformation", "Type: Vote", "MID: m1", "Num: 2"); r.Bottle.Push("forceBroadcastInformation", "Type: Agree", "MID: m1", "Num: 6");
                Same(r.Win.Wait("people").Number, 88); r.Win.Wait("channels", e => e.Channels[0].Users == "31"); r.Win.Wait("change", e => e.Item.Votes == 2 && e.Item.Agrees == 6);
                r.Core.Vote(i, false); r.Win.Wait("change", e => e.Item.Votes == 4 && e.Item.Voted); r.Core.Vote(i, false); r.Core.Settle();
                Same(r.Bottle.Sent("voteMessage").Single(), "Command: voteMessage\r\nAgent: Test agent\r\nLUID: " + ID + "\r\nMID: m1\r\nVoteType: Vote\r\n");
                r.Bottle.Answer = "refuse"; r.Core.Vote(i, true); True(r.Win.Wait("toast", e => e.Bad).Text.Contains("投票済み")); True(!r.Core.Log.Get(i).Agreed);
            }
        }
        static void An_admin_notice()
        {
            using (var r = new Rig().Online()) { r.Bottle.Push("forceBroadcastMessage", "MID: n1", "DialogMessage: 停止します"); var e = r.Win.Wait("entry", x => x.Item.Kind == "notice"); Same(e.Item.Text, "停止します"); True(e.New); }
        }

        // ---------------------------------------------------------------- the connection
        static void Reconnects_rejoins_and_skips_repeats()
        {
            using (var r = new Rig().Online(ST, SC))
            {
                r.Msg("m1", "やあ"); r.Bottle.Drops = 1;        // and the first retry meets a server error
                int n = r.Win.Count; r.Bottle.HangUp();
                r.Win.Wait("state", e => e.State.Name == "waiting", n); r.Win.Wait("channels", e => e.Channels.Count(c => c.Joined) == 2, n);
                r.Bottle.Push("broadcastMessage", "MID: m1", "Channel: " + ST, @"Script: \hやあ\e"); r.Msg("m2", "ま"); Same(string.Join(",", r.Rows().Where(x => x.Kind == "message").Select(x => x.Mid)), "m1,m2");
            }
        }
        static void The_older_way_of_joining()
        {
            Link.ConfirmWait = 0.3;
            try
            {
                using (var r = new Rig()) { r.Bottle.TakesEntry = false; r.Online(ST, SC); var asked = r.Bottle.Sent("setChannels"); Same(asked.Count, 2); True(asked[1].EndsWith("Num: 2\r\nCh1: " + ST + "\r\nCh2: " + SC + "\r\n")); }
            }
            finally { Link.ConfirmWait = 15; }
        }
        static void Quiet_is_not_disconnected()
        {
            double was = Link.IdleLimit; int tick = Link.Tick; Link.IdleLimit = 0.7; Link.Tick = 50;
            try
            {
                using (var r = new Rig())
                {
                    r.Bottle.Beat = 200; r.Make(o => o.Channels = new List<string> { ST }).Hello(); r.Win.Wait("state", e => e.State.Name == "on");
                    Thread.Sleep(2000); Same(r.Core.Now.Name + r.Bottle.Streams.Count, "on1"); r.Bottle.Beat = 0; True(r.Win.Wait("state", e => e.State.Name == "waiting").State.Text.Contains("nothing received"), "now it really is dead");
                }
            }
            finally { Link.IdleLimit = was; Link.Tick = tick; }
        }
        static void Changing_channels()
        {
            using (var r = new Rig().Online())
            {
                r.Core.Join(new List<string> { SC, "ない" }); r.Win.Wait("channels", e => string.Join("", e.Channels.Select(c => c.Joined ? 1 : 0)) == "010");
                True(r.Bottle.Sent("setChannels").Last().EndsWith("Num: 1\r\nEntry: 学園街\r\n")); Same(string.Join(",", new Settings(r.Dir).Now.Channels), "学園街,ない");
                int n = r.Win.Count; r.Core.Join(new List<string>()); r.Win.Wait("channels", e => !e.Channels.Any(c => c.Joined || c.Wanted), n);
            }
        }
        static void After_sleep()
        {
            using (var r = new Rig().Online())
            {
                int n = r.Win.Count; r.Core.Woke(); True(r.Win.Wait("state", e => e.State.Name == "waiting", n).State.Text.Contains("asleep"));
                r.Core.Woke(); r.Win.Wait("channels", e => e.Channels.Any(c => c.Joined), n + 2); Thread.Sleep(1000); Same(r.Core.Now.Name, "on", "a second wake while waiting tries at once, and stays on");
            }
        }
        static void Disconnecting_frees_the_id()
        {
            using (var r = new Rig().Online())
            {
                Func<FileStream> hold = () => new FileStream(r.Dir + @"\lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                Throws<IOException>(() => hold()); r.Core.Disconnect(); r.Win.Wait("state", e => e.State.Name == "off");
                using (hold()) { int m = r.Win.Count; r.Core.ConnectToBottle(); True(r.Win.Wait("state", e => e.State.Name == "error", m).State.Text.Contains("Another copy")); }
                int n = r.Win.Count, before = r.Bottle.Streams.Count; r.Core.ConnectToBottle(); r.Win.Wait("state", e => e.State.Name == "on", n); Same(r.Bottle.Streams.Count, before + 1);
            }
        }
        static void Gives_up_then_tries_after_wake()
        {
            var was = Link.RetryWaits; Link.RetryWaits = new[] { 0.05 };
            try
            {
                using (var r = new Rig())
                {
                    r.Bottle.Drops = 2; r.Make(o => o.Channels = new List<string> { ST }).Hello(); r.Win.Wait("state", e => e.State.Name == "error"); r.Core.Woke(); r.Win.Wait("channels", e => e.Channels.Any(c => c.Joined)); Same(r.Core.Now.Name, "on");
                }
            }
            finally { Link.RetryWaits = was; }
        }

        // ---------------------------------------------------------------- what's saved
        static void Export_has_no_formulas()
        {
            using (var r = new Rig())
            {
                r.Make().Log.Add(new Message { Mid = "m1", Channel = "x", Ghost = "@SUM(1)", Script = "=HYPERLINK(\"http://x.example\")\\e", Text = "x" });
                r.Core.Log.Export(r.Dir + @"\out.tsv"); var row = File.ReadAllLines(r.Dir + @"\out.tsv")[1].Split('\t'); Same(row[3] + row[7], "'@SUM(1)'=HYPERLINK(\"http://x.example\")\\e");
            }
        }
        static void Search_pages_export_clear()
        {
            using (var r = new Rig())
            {
                var log = r.Make(o => o.AutoConnect = false).Log; bool more;
                for (int i = 0; i < 250; i++) log.Add(new Message { Mid = "m" + i, Channel = ST, Ghost = "なる", Script = @"\h" + i + @"\e", Text = "no" + i + " 100%_" });
                log.Add(new Message { Kind = "event", Text = "Disconnected no5" });
                var page = log.Page(out more); Same(page.Count + "" + more + page.Last().Kind, Log.PageSize + "Trueevent"); var older = log.Page(out more, before: page[0].Id); Same(older.Count + "" + more + older.Last().Id, Log.PageSize + "True" + (page[0].Id - 1));
                Same(log.Page(out more, "no249 %_").Single().Mid, "m249"); Same(log.Page(out more, "%%%").Count, 0); Same(log.Page(out more, "なる").Count, Log.PageSize); Same(log.Page(out more, "", "all", SC).Count, 0);
                log.Add(new Message { Kind = "sent", Script = "a\tb", Text = "a\tb" }); var o1 = r.Dir + @"\x.tsv"; Same(log.Export(o1), 251); var lines = File.ReadAllLines(o1); Same(lines.Length, 252); True(lines.All(l => l.Count(c => c == '\t') == 8));
                r.Core.ClearLog(); r.Core.Settle(); Same(log.Page(out more).Count, 0);
            }
        }
        static void Persistent_logs_off_and_on()
        {
            using (var r = new Rig())
            {
                r.Make(o => o.AutoConnect = false); var log = r.Core.Log; log.Add(new Message { Mid = "old", Text = "old" });
                r.Core.Set(o => o.Persist = false); r.Core.Settle(); var row = log.Add(new Message { Mid = "new", Text = "new" }); log.Change(1, "votes", 9);
                Same(string.Join(",", r.Rows().Select(x => x.Mid)), "old,new"); Same(log.Add(new Message { Mid = "old" }), null, "repeats are still noticed"); Same(string.Join(",", r.OnDisk()), "old");
                bool more; var again = new Log(r.Dir, false).Page(out more).Single(); Same(again.Mid + again.Votes, "old0", "the next start");
                r.Core.Set(o => o.Persist = true); r.Core.Settle(); log.Change(row.Id, "votes", 2); log.Add(new Message { Mid = "newer" }); Same(string.Join(",", r.OnDisk()), "old,new,newer"); Same(string.Join(",", r.Rows().Select(x => x.Votes)), "9,2,0");
                r.Core.Set(o => o.Persist = false); r.Core.ClearLog(); r.Core.Settle(); Same(r.Rows().Count + r.OnDisk().Count, 0, "deleting while off empties the disk");
            }
        }
        static void Never_persistent_writes_no_log()
        {
            using (var r = new Rig()) { r.Make(o => { o.Persist = false; o.AutoConnect = false; }).Log.Add(new Message { Mid = "m", Text = "secret" }); r.Core.ClearLog(); r.Core.Settle(); True(!File.Exists(r.Dir + @"\log.sqlite3")); }
        }
        static void Persistent_logs_that_cannot_be_saved()
        {
            using (var r = new Rig())
            {
                r.Make(o => { o.Persist = false; o.AutoConnect = false; }).Log.Add(new Message { Mid = "m", Text = "m" }); r.Core.Log.Open = _ => { throw new IOException("disk full"); };
                r.Core.Set(o => { o.Persist = true; o.Sound = false; }); r.Win.Wait("toast", e => e.Text.Contains("disk full")); r.Core.Settle(); Same(r.Core.Settings.Now.Persist + "" + r.Core.Settings.Now.Sound + r.Rows().Count, "FalseFalse1");
            }
        }
        const string Other = "zyx987.CBAzyx987.CBAzyx987.CBAzyx987.CBA";
        static string File1(Rig r, string text) { var path = r.Dir + @"\x"; File.WriteAllText(path, text); return path; }
        static string[] Ids(string dir) { return Directory.GetFiles(dir, "luid*").Select(Path.GetFileName).OrderBy(x => x).ToArray(); }

        static void The_id_is_only_told_when_asked()
        {
            using (var r = new Rig())
            {
                r.Make(o => o.AutoConnect = false).Hello(); r.Core.Settle(); True(!r.Win.All.Any(e => e.ToString().Contains(ID)));
                r.Core.ShowId(); Same(r.Win.Wait("id").Text, ID);
            }
            using (var r = new Rig(false)) { r.Make().ShowId(); Same(r.Win.Wait("id").Text, ""); True(!File.Exists(r.Dir + @"\luid")); }
        }
        static void Moving_an_id_to_another_computer()
        {
            using (var a = new Rig()) using (var b = new Rig(false)) using (var keep = new Rig(false))
            {
                var path = keep.Dir + @"\My ID.pigeonid";
                a.Make(o => o.AutoConnect = false).Log.Add(new Message { Mid = "m", Channel = ST, Text = "ひみつ" });
                a.Core.ExportId(path); True(a.Win.Wait("toast").Text.Contains("Saved your ID"));
                Same(File.ReadAllText(path), string.Format(IdFile.Contents, ID), "the ID and nothing else");
                b.Make().Hello(); b.Win.Wait("state", e => e.State.Name == "needs_id");
                b.Core.ImportId(path); b.Win.Wait("state", e => e.State.Name == "off"); b.Core.Settle();
                Same(b.Core.Store.Load(), ID); Same(string.Join(" ", Ids(b.Dir)), "luid"); Same(b.Rows().Count, 0);
                Same(b.Bottle.Requests.Count + b.Bottle.Streams.Count, 0, "it doesn't connect by itself");
                True(!a.Win.All.Concat(b.Win.All).Any(e => e.ToString().Contains(ID)));
                b.Core.ImportId(path); b.Win.Wait("toast", e => e.Text.Contains("already has that ID"));
            }
        }
        static void Importing_over_another_id_asks_first()
        {
            using (var r = new Rig().Online())
            {
                var path = File1(r, "\ufeff" + string.Format(IdFile.Contents, Other).Replace("\n", "\r\n"));      // as Notepad might save it
                r.Core.ImportId(path); Same(r.Win.Wait("replace id").Text, path); r.Core.Settle();
                Same(r.Core.Store.Load() + r.Core.Now.Name, ID + "on");
                r.Core.ImportId(path, true); r.Core.Settle(); Same(r.Core.Store.Load() + r.Core.Now.Name, Other + "off");
                var kept = Ids(r.Dir).Single(x => x.StartsWith("luid-replaced-")); Same(File.ReadAllText(r.Dir + "\\" + kept).Trim(), ID);
                True(r.Win.Wait("toast", e => e.Text.Contains("ready")).Text.Contains(kept)); Same(Ids(r.Dir).Length, 2);
                int n = r.Bottle.Streams.Count; r.Core.Woke(); r.Core.Settle(); Same(r.Bottle.Streams.Count, n, "waking doesn't connect");
                n = r.Win.Count; r.Core.ConnectToBottle(); r.Win.Wait("state", e => e.State.Name == "on", n); Same(r.Core.Link.Id, Other);
                r.Core.ImportId(File1(r, ID), true); r.Core.Settle(); r.Core.ImportId(File1(r, Other), true); r.Core.Settle(); Same(Ids(r.Dir).Length, 4, "nothing is ever lost");
            }
        }
        static void Files_that_are_not_an_id()
        {
            using (var r = new Rig(false))
            {
                r.Make();
                foreach (var bad in new[] { "", "hello", string.Format(IdFile.Contents, "short"), string.Format(IdFile.Contents, ID + "\nID: " + ID), string.Format(IdFile.Contents, ID + " x"), "ID: " + ID, ID + "\n" + ID, "Pigeon ID\n", new string('x', 9000), new string('\0', 50) })
                { int n = r.Win.Count; r.Core.ImportId(File1(r, bad)); True(r.Win.Wait("toast", null, n).Text.Contains("isn't a Pigeon ID file"), bad); }
                r.Core.ImportId(r.Dir + @"\gone"); r.Win.Wait("toast", e => e.Text.Contains("couldn't be read"));
                r.Core.ExportId(r.Dir + @"\y"); r.Win.Wait("toast", e => e.Text.Contains("no ID on this PC"));
                r.Core.ImportId(File1(r, ID + "\n")); r.Core.Settle(); Same(r.Core.Store.Load(), ID, "a plain copy of the file Pigeon keeps");
                r.Core.ExportId(r.Dir + @"\luid"); r.Win.Wait("toast", e => e.Text.Contains("somewhere else")); Same(r.Core.Store.Load(), ID);
                r.Core.ExportId(r.Dir + @"\no\such\folder"); r.Win.Wait("toast", e => e.Text.Contains("couldn't be saved there"));
            }
        }
        static void A_damaged_id_can_be_replaced()
        {
            using (var r = new Rig())
            {
                File.WriteAllText(r.Dir + @"\luid", "dam"); r.Make(); var path = File1(r, string.Format(IdFile.Contents, ID));
                r.Core.ImportId(path); r.Win.Wait("replace id"); r.Core.ImportId(path, true); r.Core.Settle(); Same(r.Core.Store.Load(), ID);
            }
        }
        static void Importing_while_another_copy_is_connected()
        {
            using (var r = new Rig(false))
            {
                r.Make();
                using (new FileStream(r.Dir + @"\lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None)) { r.Core.ImportId(File1(r, ID)); r.Win.Wait("toast", e => e.Text.Contains("Another copy")); }
                Same(r.Core.Store.Load(), null);
            }
        }
        static void Jugs_folder_is_brought_along()
        {
            using (var r = new Rig())
            {
                string old = r.Dir + @"\Jug", folder = r.Dir + @"\Pigeon";
                IdStore.TakeOver(old, folder); True(!Directory.Exists(folder), "nothing to bring");
                Directory.CreateDirectory(old); File.WriteAllText(old + @"\luid", ID);
                using (File.Open(old + @"\luid", FileMode.Open, FileAccess.Read, FileShare.None)) True(Throws<IOException>(() => IdStore.TakeOver(old, folder)).Message.Contains("couldn't be moved"));
                True(!Directory.Exists(folder) && File.Exists(old + @"\luid"), "nothing changed when it can't be moved");
                IdStore.TakeOver(old, folder); Same(new IdStore(folder).Load(), ID); True(!Directory.Exists(old));
                Directory.CreateDirectory(old); File.WriteAllText(old + @"\luid", Other); IdStore.TakeOver(old, folder); Same(new IdStore(folder).Load(), ID, "never over what's there");
            }
        }
        static void Damaged_settings()
        {
            using (var r = new Rig())
            {
                foreach (var bad in new[] { "{", "[]", "", "nonsense", "{\"play\": [1], \"channels\": 5, \"draft\": 3}", "{\"play\": \"bogus\", \"draft\": {\"rows\": [1, {\"who\": \"x\"}]}}" })
                { File.WriteAllText(r.Dir + @"\settings.json", bad); var o = new Settings(r.Dir).Now; Same(o.Play + o.Watch.Count + o.Persist + o.Notify, "all0TrueTrue", bad); }
                var d = new Draft { Rows = { new Line(1, 11, "やあ\n\"") }, Ghost = "なる", Channel = ST }; new Settings(r.Dir).Change(o => { o.Draft = d; o.Watch = new List<string> { " 手紙 ", "", "手紙" }; });
                var back = new Settings(r.Dir).Now; Same(Show(back.Draft.Rows) + back.Draft.Ghost + back.Draft.Channel + string.Join(",", back.Watch), "1,11,やあ\n\"なる" + ST + "手紙");
            }
        }
        static void Files_from_a_mac_work()
        {
            using (var r = new Rig())
            {
                File.WriteAllText(r.Dir + @"\settings.json", "{\n \"channels\": [\n  \"学園街\"\n ],\n \"autoconnect\": false,\n \"play\": \"own\",\n \"awake\": true,\n \"watch\": [\"手紙\"],\n \"sound\": true,\n \"notify\": true,\n \"persist\": true,\n"
                    + " \"draft\": {\"rows\": [{\"who\": 1, \"face\": 11, \"text\": \"や\\nあ\"}], \"mode\": \"rows\", \"ghost\": \"なる\", \"channel\": \"学園街\"}\n}");
                var o = new Settings(r.Dir).Now; Same(o.Channels[0] + o.AutoConnect + o.Play + o.Watch[0] + Show(o.Draft.Rows), SC + "Falseown手紙1,11,や\nあ");
            }
        }

        /// <summary>Runs the tests in several processes at once. They mostly wait, and share nothing.</summary>
        static int InParts(int n)
        {
            var all = Enumerable.Range(1, n).Select(i => Process.Start(new ProcessStartInfo(System.Reflection.Assembly.GetEntryAssembly().Location, i + "/" + n)
                { UseShellExecute = false, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8 })).ToList();
            var said = all.Select(p => p.StandardOutput.ReadToEndAsync()).ToList();
            int bad = 0;
            for (int i = 0; i < n; i++) { Console.Write(said[i].Result); all[i].WaitForExit(); if (all[i].ExitCode != 0) bad++; }
            Console.WriteLine(bad == 0 ? "All parts passed." : bad + " parts FAILED.");
            return bad;
        }

        static int Main(string[] args)
        {
            Console.OutputEncoding = new UTF8Encoding(false);
            if (args.Length == 0) return InParts(6);
            var part = Regex.Match(args[0], @"^([0-9]+)/([0-9]+)$");        // "2/6": the second of six parts; otherwise, part of a test's name
            Link.RetryWaits = Enumerable.Repeat(0.2, 8).ToArray(); Link.Jitter = 0;
            int bad = 0, good = 0, number = 0;
            foreach (var t in typeof(CoreTests).GetMethods(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)
                .Where(m => m.GetParameters().Length == 0 && m.ReturnType == typeof(void) && m.Name.Contains("_") && !m.Name.StartsWith("<") || m.Name == "Numbers").OrderBy(m => m.MetadataToken))
            {
                if (part.Success ? number++ % int.Parse(part.Groups[2].Value) != int.Parse(part.Groups[1].Value) - 1 : !t.Name.Contains(args[0])) continue;
                try { t.Invoke(null, null); good++; Console.WriteLine("ok    " + t.Name.Replace('_', ' ')); }
                catch (System.Reflection.TargetInvocationException e) { bad++; Console.WriteLine("FAIL  " + t.Name.Replace('_', ' ') + ": " + (e.InnerException.GetType() == typeof(Exception) ? e.InnerException.Message : e.InnerException.ToString())); }
            }
            Console.WriteLine(bad == 0 ? "All " + good + " tests passed." : bad + " tests FAILED.");
            return bad;
        }
    }
}
