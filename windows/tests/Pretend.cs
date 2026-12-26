// A pretend Bottle and a pretend ghost program on this PC. The tests use these, so nothing ever leaves it.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Hato
{
    static class Serve
    {
        /// <summary>Runs this for each connection, and returns the port.</summary>
        public static int On(Action<Socket> handler)
        {
            var l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            new Thread(() =>
            {
                while (true)
                {
                    var s = l.AcceptSocket();
                    new Thread(() => { using (s) try { handler(s); } catch (SocketException) { } catch (ObjectDisposedException) { } }) { IsBackground = true }.Start();
                }
            }) { IsBackground = true }.Start();
            return ((IPEndPoint)l.LocalEndpoint).Port;
        }
        public static string[] ReadHttp(Socket s)
        {
            var all = new List<byte>();
            var b = new byte[4096];
            while (true)
            {
                var text = Encoding.GetEncoding(28591).GetString(all.ToArray());
                int gap = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                if (gap >= 0)
                {
                    int n = int.Parse(Regex.Match(text, @"Content-Length: (\d+)", RegexOptions.IgnoreCase).Groups[1].Value);
                    if (all.Count >= gap + 4 + n) return new[] { text.Substring(0, gap), Text.Sjis.GetString(all.ToArray(), gap + 4, n) };
                }
                int got = s.Receive(b);
                if (got == 0) throw new SocketException((int)SocketError.ConnectionReset);
                all.AddRange(b.Take(got));
            }
        }
    }

    class FakeBottle
    {
        public const string Id = "abc123.DEFabc123.DEFabc123.DEFabc123.DEFabc123.DEFabc123.DEFabc123.DEFabc123.DEF";
        public const string Station = "駅前繁華街", School = "学園街", News = "更新情報";      // News is read-only
        public readonly List<string[]> Requests = new List<string[]>(), Streams = new List<string[]>();
        public readonly Cgi Cgi = new Cgi("Test agent") { Host = "127.0.0.1" };
        public readonly Func<string, Stream> Connect;
        public bool Echo = true, TakesEntry = true, Chunked = false;
        public string Answer = "ok";
        public int Votes = 3, Drops, Beat = 1000, Slow = 0;     // Beat: milliseconds between blank lines, or 0 for none; Slow: how long joining takes
        int sent;
        Socket live;
        readonly object gate = new object();

        public FakeBottle()
        {
            Cgi.Port = Serve.On(OnCgi);
            int port = Serve.On(OnStream);
            Connect = id => Stream.Open(id, "127.0.0.1", port);
        }
        void OnStream(Socket s)
        {
            var r = Serve.ReadHttp(s);
            lock (gate) { Streams.Add(r); live = s; }
            s.Send(Encoding.ASCII.GetBytes("HTTP/1.0 200 OK\r\n\r\n"));
            for (int i = 0; i < 600 && live == s; i++)
            {
                Thread.Sleep(Beat > 0 ? Beat : 100);
                if (Beat > 0) s.Send(new byte[] { 13, 10 });
            }
        }
        public void HangUp() { Socket s; lock (gate) { s = live; live = null; } if (s != null) s.Close(); }
        public void Push(params string[] lines) { Raw(Text.Sjis.GetBytes(string.Join("\r\n", lines) + "\r\n\r\n")); }
        public void Raw(byte[] b) { var s = live; if (s == null) throw new SocketException((int)SocketError.NotConnected); s.Send(b); }

        void OnCgi(Socket s)
        {
            var r = Serve.ReadHttp(s);
            lock (gate) Requests.Add(r);
            var p = new Pairs(r[1].Split(new[] { "\r\n" }, StringSplitOptions.None));
            string cmd = p.First("Command"), o = "Result: OK\r\n";
            int code = 200;
            switch (cmd)
            {
                case "getNewId": o += "NewID: " + Id + "\r\n"; break;
                case "getChannels":
                    if (Drops > 0) { Drops--; code = 503; }
                    o += "Count: 3\r\n" + string.Concat(new[] { Station, School, News }.Select((n, i) =>
                        "CH" + (i + 1) + "_name: " + n + "\r\nCH" + (i + 1) + "_count: " + (i + 1) + "\r\nCH" + (i + 1) + "_nopost: " + (n == News ? 1 : 0) + "\r\n"));
                    break;
                case "setChannels":
                    if (Slow > 0) { Push("channelUsers", "Channel: " + Station, "Num: 7"); Thread.Sleep(Slow); }
                    var names = TakesEntry ? p.All("Entry") : Enumerable.Range(1, 9).SelectMany(i => p.All("Ch" + i)).ToList();
                    if (names.Count > 0 || TakesEntry) Push(new[] { "channelList", "Num: " + names.Count }.Concat(names.Select(n => "Entry: " + n + " (5)")).ToArray());
                    break;
                case "sendBroadcast":
                    if (Answer == "refuse") { o = "Result: Err\r\nExtraMessage: だめ " + Id + "\r\n"; break; }
                    sent++;
                    if (Echo)
                    {
                        Push(new[] { "broadcastMessage", "MID: own" + sent, "Channel: " + p.First("Channel"), "Script: " + p.First("Talk") }
                            .Concat(p.First("Ghost") != "" ? new[] { "IfGhost: " + p.First("Ghost") } : new string[0]).ToArray());
                        Thread.Sleep(150);
                    }
                    if (Answer == "hang up") return;
                    o += "Channel: " + p.First("Channel") + "\r\nNum: 42\r\n";
                    break;
                case "voteMessage":
                    if (Answer == "refuse") o = "Result: Err\r\nExtraMessage: 投票済み\r\n";
                    else o += "Votes: " + ++Votes + "\r\n";
                    break;
            }
            var body = Text.Sjis.GetBytes("Command: " + cmd + "\r\n" + o);
            var m = new MemoryStream();
            Action<string> text = t => { var b = Encoding.ASCII.GetBytes(t); m.Write(b, 0, b.Length); };
            text("HTTP/1.1 " + code + " X\r\nConnection: close\r\n" + (Chunked ? "Transfer-Encoding: chunked\r\n" : "") + "\r\n");
            if (Chunked)
            {
                for (int i = 0; i < body.Length; i += 7) { int n = Math.Min(7, body.Length - i); text(n.ToString("x") + "\r\n"); m.Write(body, i, n); text("\r\n"); }
                text("0\r\n\r\n");
            }
            else m.Write(body, 0, body.Length);
            s.Send(m.ToArray());
        }
        public List<string> Sent(string cmd = "sendBroadcast") { lock (gate) return Requests.Select(r => r[1]).Where(b => b.Contains("Command: " + cmd + "\r\n")).ToList(); }
    }

    /// <summary>A pretend SSP.</summary>
    class FakeGhost
    {
        public string Name = "Sakura", Shell = null;
        public int Busy;                                // how many times to say it's still talking
        public readonly List<string> Heard = new List<string>();
        public readonly int Port;
        public FakeGhost()
        {
            Port = Serve.On(s =>
            {
                var b = new byte[65536];
                var t = Encoding.UTF8.GetString(b, 0, s.Receive(b));
                Action<string> say = r => s.Send(Encoding.UTF8.GetBytes(r));
                if (t.Contains("Command: GetName")) say("SSTP/1.4 200 OK\r\nCharset: UTF-8\r\n\r\n" + Name + ",x\r\n\r\n");
                else if (t.Contains("Command: GetProperty[currentghost.shelllist.current.path]"))
                    say(Shell != null ? "SSTP/1.4 200 OK\r\nCharset: UTF-8\r\n\r\n" + Shell + "\r\n\r\n" : "SSTP/1.4 404 Not Found\r\n\r\n");
                else if (Busy > 0) { Busy--; say("SSTP/1.4 409 Conflict\r\n\r\n"); }
                else { lock (Heard) Heard.Add(t); say("SSTP/1.4 204 No Content\r\n\r\n"); }
            });
        }
        public List<string> Wait(int n)
        {
            for (int i = 0; i < 250; i++) { lock (Heard) if (Heard.Count >= n) return Heard.ToList(); Thread.Sleep(20); }
            throw new Exception("the ghost heard only " + Heard.Count);
        }
    }

    /// <summary>One piece of news, as the tests see it.</summary>
    class Event
    {
        public string What, Text = "";
        public Status State; public Message Item; public List<Channel> Channels; public Options Options; public Checked Checked; public List<Message> Items;
        public bool Ok, Unsure, Bad, New;
        public int Number;
        public override string ToString() { return What + ":" + (State != null ? State.Name + " " + State.Text : Item != null ? Item.Kind + " " + Item.Text + " " + Item.Note : Text); }
    }
    class Recorder : INews
    {
        public readonly List<Event> All = new List<Event>();
        void Add(Event e) { lock (All) { All.Add(e); Monitor.PulseAll(All); } }
        public void State(Status s) { Add(new Event { What = "state", State = s }); }
        public void People(int n) { Add(new Event { What = "people", Number = n }); }
        public void Channels(List<Channel> l) { Add(new Event { What = "channels", Channels = l }); }
        public void Options(Options o) { Add(new Event { What = "options", Options = o }); }
        public void Page(List<Message> items, bool more, long? before, int seq) { Add(new Event { What = "page", Items = items }); }
        public void Entry(Message m, bool n) { Add(new Event { What = "entry", Item = m, New = n }); }
        public void Change(Message m) { Add(new Event { What = "change", Item = m }); }
        public void Ghosts(List<string> n) { Add(new Event { What = "ghosts" }); }
        public void Checked(Checked c) { Add(new Event { What = "checked", Checked = c }); }
        public void Rows(List<Line> r, List<string> lost) { Add(new Event { What = "rows" }); }
        public void Posted(bool ok, string text, bool unsure) { Add(new Event { What = "posted", Ok = ok, Text = text, Unsure = unsure }); }
        public void Toast(string text, bool bad) { Add(new Event { What = "toast", Text = text, Bad = bad }); }
        public void Id(string id) { Add(new Event { What = "id", Text = id }); }
        public void ReplaceId(string path) { Add(new Event { What = "replace id", Text = path }); }
        public int Count { get { lock (All) return All.Count; } }
        public Event Wait(string what, Func<Event, bool> test = null, int since = 0)
        {
            var end = DateTime.UtcNow.AddSeconds(8);
            lock (All)
                while (true)
                {
                    var e = All.Skip(since).FirstOrDefault(x => x.What == what && (test == null || test(x)));
                    if (e != null) return e;
                    var left = end - DateTime.UtcNow;
                    if (left <= TimeSpan.Zero) throw new Exception("no " + what + "; got " + string.Join(" | ", All.Skip(Math.Max(0, All.Count - 6))));
                    Monitor.Wait(All, left);
                }
        }
    }
}
