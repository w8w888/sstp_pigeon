// Drives the real window against a pretend Bottle and ghost. It's placed beyond the edge of the screen, so it doesn't get in your way.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Hato
{
    static class CheckWindow
    {
        const string ST = FakeBottle.Station, SC = FakeBottle.School;
        static int bad;
        static string pictures;

        static void Breathe(int ms = 20)
        {
            var f = new DispatcherFrame();
            var t = new DispatcherTimer(TimeSpan.FromMilliseconds(ms), DispatcherPriority.Background, (o, e) => f.Continue = false, Dispatcher.CurrentDispatcher);
            Dispatcher.PushFrame(f);
            t.Stop();
        }
        static readonly Stopwatch since = Stopwatch.StartNew();
        static void Until(string name, Func<bool> test)
        {
            for (int i = 0; i < 300; i++) { Breathe(); if (test()) { Console.WriteLine("ok    " + name + (since.ElapsedMilliseconds > 1000 ? "   (" + since.ElapsedMilliseconds + " ms)" : "")); since.Restart(); return; } }
            bad++; Console.WriteLine("FAIL  " + name);
        }
        static void Picture(string name, Window w, bool dark = false)
        {
            Theme.Use(dark, Color.FromRgb(0, 103, 192));
            Breathe(150);
            var v = (FrameworkElement)w.Content;
            var size = new Size(v.ActualWidth + v.Margin.Left + v.Margin.Right, v.ActualHeight + v.Margin.Top + v.Margin.Bottom);
            var d = new DrawingVisual();
            using (var c = d.RenderOpen())
            {
                c.DrawRectangle(w.Background, null, new Rect(size));
                c.DrawRectangle(new VisualBrush(v) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(v.Margin.Left, v.Margin.Top, v.ActualWidth, v.ActualHeight) }, null, new Rect(v.Margin.Left, v.Margin.Top, v.ActualWidth, v.ActualHeight));
            }
            var b = new RenderTargetBitmap((int)(size.Width * 1.5), (int)(size.Height * 1.5), 144, 144, PixelFormats.Pbgra32);
            b.Render(d);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(b));
            using (var f = File.Create(Path.Combine(pictures, name + ".png"))) png.Save(f);
            if (dark) Theme.Use(false, Color.FromRgb(0, 103, 192));
        }
        static void Press(ButtonBase b)
        {
            if (!b.IsEnabled) { Console.WriteLine("  can't press it: it's off"); return; }
            var p = UIElementAutomationPeer.CreatePeerForElement(b);
            var toggle = p.GetPattern(PatternInterface.Toggle) as IToggleProvider;
            var pick = p.GetPattern(PatternInterface.SelectionItem) as ISelectionItemProvider;
            var press = p.GetPattern(PatternInterface.Invoke) as IInvokeProvider;
            if (press != null) press.Invoke(); else if (toggle != null) { toggle.Toggle(); b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); } else { pick.Select(); b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }
            Breathe();
        }
        static IEnumerable<T> Under<T>(DependencyObject o) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) { var c = VisualTreeHelper.GetChild(o, i); if (c is T) yield return (T)c; foreach (var x in Under<T>(c)) yield return x; }
        }
        static void Away(Window w) { w.WindowStartupLocation = WindowStartupLocation.Manual; w.Left = -20000; w.Top = -20000; w.ShowActivated = false; w.ShowInTaskbar = false; }

        /// <summary>Runs the parts side by side. Each has its own window, folder and pretend Bottle.</summary>
        static int InParts(params string[] names)
        {
            var all = names.Select(n => Process.Start(new ProcessStartInfo(System.Reflection.Assembly.GetEntryAssembly().Location, "\"" + pictures.TrimEnd('\\') + "\" " + n)
                { UseShellExecute = false, RedirectStandardOutput = true, StandardOutputEncoding = System.Text.Encoding.UTF8 })).ToList();
            var said = all.Select(p => p.StandardOutput.ReadToEndAsync()).ToList();
            int failed = 0;
            for (int i = 0; i < all.Count; i++) { Console.Write(said[i].Result); all[i].WaitForExit(); if (all[i].ExitCode != 0) failed++; }
            Console.WriteLine(failed == 0 ? "All window checks passed." : failed + " parts of the window check FAILED.");
            return failed;
        }

        [STAThread]
        static int Main(string[] args)
        {
            Console.OutputEncoding = new System.Text.UTF8Encoding(false);
            pictures = args.Length > 0 ? args[0] : Path.GetTempPath();
            if (args.Length < 2) return InParts("reading", "writing", "settings", "manual", "long");
            var part = args[1];
            var took = Stopwatch.StartNew();
            var dir = Path.Combine(Path.GetTempPath(), "hato-check-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            File.WriteAllText(dir + @"\luid", FakeBottle.Id);
            new Settings(dir).Change(o => { o.Channels = new List<string> { ST, SC }; o.Watch = new List<string> { "手紙" }; });
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.DispatcherUnhandledException += (o, e) => { bad++; Console.WriteLine("FAIL  something broke: " + e.Exception); e.Handled = true; };
            Theme.Load();
            Theme.Use(false, Color.FromRgb(0, 103, 192));
            var ui = new MainWindow();
            var server = new FakeBottle();
            var ghost = new FakeGhost();
            var core = new Core(dir, ui, server.Cgi, server.Connect, ghost.Port);
            ui.Use(core);
            Question asked = null;
            Action<bool> answer = null;
            ui.Present = (q, then) => { asked = q; answer = then; };        // questions wait here instead of appearing
            var arrived = new List<Message>();
            ui.Arrived = arrived.Add;
            Away(ui);
            ui.Show();
            core.Start();
            core.Hello();
            var list = ui.List; var compose = ui.Compose; var side = ui.Side;
            Func<List<Card>> cards = () => list.Cards.ToList();
            Func<string> shown = () => string.Join("\n", cards().Select(c => c.Words));
            Func<List<Card>> sent = () => cards().Where(c => c.Message.Kind == "sent").ToList();
            INews news = ui;

            Until("connects by itself", () => side.State.Text == "Connected");
            Until("joins its channels", () => compose.Open.Count() == 2);
            var talk = new[] {
                new[] { "なる", @"\t\u\s[10]\h\s[0]今日は冷えるね。\w9\nこたつから出られないよ。\w9\w9\uみかん、もう一個どう？\w9\w9\h\n\n\s[5]食べる！\e" },
                new[] { "", @"\t\hこのサイトいいよ\URL[http://example.com/]\e" },
                new[] { "うみ＆ハナミン", @"\t\u\s[10]\h\s[4]海で瓶を拾ったよ。\w9\w9\u\s[11]手紙が入ってる！\e" },
                new[] { "", @"\t\h<img src=x onerror=alert(1)><Button>太字</Button>{Binding x}\e" } };
            for (int i = 0; i < talk.Length; i++)
                server.Push(new[] { "broadcastMessage", "MID: p" + i, "Channel: " + (i == 1 ? SC : ST), "Script: " + talk[i][1] }.Concat(talk[i][0] != "" ? new[] { "IfGhost: " + talk[i][0] } : new string[0]).ToArray());
            server.Push("allUsers", "Num: 88"); server.Push("forceBroadcastInformation", "Type: Vote", "MID: p0", "Num: 3");
            Until("four messages shown", () => cards().Count == 4);
            Until("people count", () => side.Why.Text.StartsWith("88"));
            Until("vote count", () => shown().Contains("Vote 3"));
            Until("message text stays plain text", () => shown().Contains("<img src=x onerror=alert(1)><Button>太字</Button>{Binding x}"));
            Until("mention is flagged", () => cards().Count(c => c.Message.Watch) == 1 && arrived.Count == 4);
            if (part == "writing")
            {
                Until("read-only channel isn't offered", () => compose.Open.Count() == 2 && !compose.Open.Contains(FakeBottle.News));
                Until("Send is off with nothing written", () => !compose.Send.IsEnabled);
                Until("icons are in the font", () => { GlyphTypeface g; return new Typeface(new FontFamily("Segoe MDL2 Assets"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal).TryGetGlyphTypeface(out g) && "\uE768\uE97A\uE8C8\uE70F\uE734\uE735\uE8E1\uE71B\uE8BD\uE7C1\uE724\uE893\uEDE1\uE721\uE711\uE70D\uE70E\uE73E".All(c => g.CharacterToGlyphMap.ContainsKey(c)); });
                compose.Rows[0].Box.Text = "こんばんは。100%元気？";
                Press(compose.Add);
                compose.Rows[1].Box.Text = "おう。";
                compose.Ghost.Text = "なる";
                Until("Send turns on", () => compose.Send.IsEnabled);
                Until("second line is the partner's", () => compose.Rows[1].Line.Who == 1 && compose.Rows[1].Line.Face == 10);
                Press(compose.Trying);
                Until("Try reaches the ghost, not Bottle", () => ghost.Heard.Any(h => h.Contains("Preview / なる")) && server.Sent().Count == 0);
                Press(compose.Send);
                Until("asks before sending", () => asked != null && string.Join("\n", ((Bubbles)asked.Extra).Words) == "こんばんは。100%元気？\nおう。" && asked.Text.Contains("written for なる"));
                Until("Enter doesn't send", () => { var q = new QuestionWindow(new Question { Title = "x", Text = "x", Yes = "Send", No = "Keep Editing", Risky = asked.Risky }); return !q.Yes.IsDefault && q.No.IsCancel; });
                Picture("2-writing", ui);
                { var q = new QuestionWindow(asked); Away(q); q.Show(); Picture("3-confirm", q); q.Close(); }
                answer(false);
                Until("cancel keeps the draft and sends nothing", () => sent().Count == 0 && !compose.Sending && compose.Rows[0].Line.Text.StartsWith("こんばんは"));
                asked = null; Press(compose.Send); answer(true);
                Until("sent, logged, reach shown", () => sent().Count == 1 && sent()[0].Words.Contains("sent to 42"));
                Until("draft cleared after sending", () => compose.Rows.Count == 1 && compose.Rows[0].Box.Text == "");
                Until("own message can be voted on once back", () => sent()[0].Right.Count == 2 && Ui.Title(sent()[0].Right[0]).StartsWith("Vote"));
                Press(cards()[0].Right[0]);
                Until("vote", () => cards()[0].Words.Contains("Voted 4") && !cards()[0].Right[0].IsEnabled);
                server.Answer = "refuse"; Press(cards()[1].Right[1]);
                Until("a refused vote can be pressed again", () => ui.Notes.Words.Contains("wasn't counted") && cards()[1].Right[1].IsEnabled);
                server.Answer = "ok";
                Press(compose.AsScript);
                compose.ScriptBox.Text = @"\h見て\![open,x]\e";
                Until("forbidden tag explained", () => compose.Verdict.Text.Contains("allow this tag") && !compose.Send.IsEnabled);
                Picture("4-script-dark", ui, true);
                Until("list stays at the newest message", () => list.AtEnd);
                compose.ScriptBox.Text = @"\h見て\URL[http://a.jp/]\e";
                Press(compose.AsDialogue);
                Until("script with a link stays a script", () => compose.Scripting && compose.AsScript.IsChecked == true && ui.Notes.Words.Contains("URL"));
                compose.ScriptBox.Text = @"\hあ\uい\e";
                Press(compose.AsDialogue);
                Until("plain script becomes dialogue", () => !compose.Scripting && compose.Rows.Count == 2 && compose.Rows[1].Box.Text == "い" && compose.ScriptBox.Visibility != Visibility.Visible);
            }
            if (part == "reading")
            {
                Picture("1-start", ui);
                Press(cards()[1].Links[0]);
                Until("asks before opening a link", () => asked != null && asked.Title.Contains("link to example.com?") && asked.Text.Contains("http://example.com/") && asked.Risky);
                answer(false);
                list.Did(cards()[0].Message, Act.Link, "http://example.com@xn--.evil.example/%0d"); list.Did(cards()[0].Message, Act.Link, "file:///C:/Windows/notepad.exe");
                Until("only web addresses open", () => ui.Notes.Words.Contains("can't be opened"));
                ui.Search.Text = "こたつ";
                Until("search", () => cards().Count == 1);
                ui.Search.Text = ""; side.Pick("watch");
                Until("flagged view", () => cards().Count == 1 && cards()[0].Message.Watch);
                side.Pick("all");
                Until("back to all", () => cards().Count == 4);
                Action<long, string> arrive = (id, where) => news.Entry(new Message { Id = id, At = 1900000000, Mid = "y" + id, Channel = where, Text = "やあ" }, true);
                side.Pick("", SC);
                Until("clicking a channel shows only its messages", () => cards().Count == 1 && cards()[0].Message.Channel == SC);
                arrive(9001, ST); arrive(9002, SC);
                Until("only that channel's new messages are added", () => cards().Count == 2 && cards()[1].Message.Id == 9002);
                ui.Search.Text = "こたつ";
                Until("search stays inside the channel", () => cards().Count == 0 && list.Empty.Visibility == Visibility.Visible);
                ui.ShowActivated = false; ui.Open("watch");
                Until("a clicked notification opens Flagged", () => cards().Count == 1 && cards()[0].Message.Watch && ui.Search.Text == "");
                side.Pick("all");
                Until("all messages again", () => cards().Count == 4);
            }
            if (part == "settings")
            {
                // Several quick clicks, while Bottle is slow and its own news keeps arriving
                server.Slow = 400;
                var names = new[] { ST, SC, FakeBottle.News };
                foreach (var n in names) if (side.TickOf(n).IsChecked == true) Press(side.TickOf(n));
                bool slipped = false;
                var chosen = new List<string>();
                Action<int> watch = ms => { var w = Stopwatch.StartNew(); while (w.ElapsedMilliseconds < ms) { Breathe(5); server.Push("channelUsers", "Channel: " + ST, "Num: 8"); if (names.Any(n => (side.TickOf(n).IsChecked == true) != chosen.Contains(n))) slipped = true; } };
                watch(100);
                foreach (var n in names) { chosen.Add(n); Press(side.TickOf(n)); watch(250); }
                watch(1500);
                Until("ticks stay as you left them, however fast you click", () => !slipped);
                Until("and every channel is joined and saved", () => ui.Options.Channels.Count == 3 && names.All(n => side.TickOf(n).IsChecked == true) && !side.Words.Contains("joining"));
                server.Slow = 0;
                Press(side.TickOf(FakeBottle.News));
                Press(side.TickOf(SC));
                Until("leaving a channel", () => compose.Open.SequenceEqual(new[] { ST }));
                var settings = ui.Settings;
                Away(settings); settings.Show();
                Press(settings.Persist); settings.Play.SelectedIndex = 1;
                Until("settings saved", () => ui.Options.Play == "own");
                Until("persistent logs off, messages still shown", () => !ui.Options.Persist && cards().Count == 4);
                settings.Flagged.Text = "手紙\r\n\r\n こたつ "; settings.SaveWords();
                Until("flagged words saved", () => ui.Options.Watch.SequenceEqual(new[] { "手紙", "こたつ" }));
                Picture("5-settings", settings); Picture("5-settings-dark", settings, true);
                Until("Settings fits the screen", () => settings.ActualHeight <= SystemParameters.WorkArea.Height);
                Until("your ID starts hidden", () => settings.Id.Text.StartsWith("••") && !settings.CopyId.IsEnabled);
                Press(settings.ShowId);
                Until("shows your ID when asked", () => settings.Id.Text == FakeBottle.Id && settings.CopyId.IsEnabled && (string)settings.ShowId.Content == "Hide");
                Picture("5b-settings-id", settings);
                { var d = SettingsWindow.Private("x"); Until("copying it stays out of the clipboard history", () => d.GetText() == "x" && d.GetDataPresent("CanIncludeInClipboardHistory") && d.GetDataPresent("CanUploadToCloudClipboard")); }
                Press(settings.ShowId);
                Until("hides it again", () => settings.Id.Text.StartsWith("••") && !settings.CopyId.IsEnabled);
                Press(settings.ShowId);
                Until("shows it twice", () => settings.Id.Text == FakeBottle.Id);
                settings.Close(); settings.Show();
                Until("closing Settings hides it", () => settings.Id.Text.StartsWith("••"));
                news.Id("late"); Breathe(50);
                Until("an answer after closing stays hidden", () => settings.Id.Text.StartsWith("••"));
                Press(settings.Wipe);
                Until("asks before deleting the log", () => asked.Title.Contains("Delete") && asked.Risky && !settings.IsVisible);
                answer(false);
                side.Pick("", SC); Press(side.Connect);
                Until("disconnects", () => side.State.Text == "Not connected" && !compose.Send.IsEnabled);
                Until("channels stay readable while disconnected", () => cards().Count == 1 && !side.Words.Contains("here"));
                side.Pick("all");
                Until("all messages while disconnected", () => cards().Count == 4);
                var file = Path.Combine(Path.GetTempPath(), "hato-check-" + Guid.NewGuid().ToString("N") + ".hatoid");
                int saves = 0, opens = 0;
                ui.SaveIdAs = () => { saves++; return file; }; ui.OpenId = () => { opens++; return file; };
                asked = null; settings.Show(); Press(settings.MoveOut);
                Until("exporting your ID warns you first", () => asked != null && asked.Text.Contains("keep it private") && saves == 0 && !settings.IsVisible);
                answer(false); Breathe(50);
                Until("and can be called off", () => saves == 0 && !File.Exists(file));
                answer(true);
                Until("saves the ID in a file", () => saves == 1 && ui.Notes.Words.Contains("was exported") && File.ReadAllText(file).Contains("ID: " + FakeBottle.Id));
                File.WriteAllText(file, "Hato ID, version 1\n\nID: " + string.Concat(Enumerable.Repeat("zyx987.", 9)) + "\n");
                asked = null; settings.Show(); Press(settings.BringIn);
                Until("asks before replacing an ID", () => asked != null && asked.Title.Contains("Replace the ID") && asked.Risky && opens == 1);
                answer(true);
                Until("replaces it, and stays disconnected", () => ui.Notes.Words.Contains("was imported") && side.State.Text == "Not connected" && core.Store.Load().StartsWith("zyx987"));
                File.Delete(file); settings.Show();
                Press(settings.Notify);
                Until("notifications can be turned off", () => !ui.Options.Notify);
                ui.Width = 10; ui.Height = 10;
                Until("still at the newest message when made smaller", () => list.AtEnd);
                Press(compose.Add); Press(compose.Add); Press(compose.Add);
                Picture("6-small", ui);
                Until("the boxes at the top don't overlap when small", () => { Func<FrameworkElement, double, double> x = (e, far) => e.TransformToAncestor(ui).Transform(new Point(far * e.ActualWidth, 0)).X; return compose.Ghost.ActualWidth >= 80 && x(compose.To, 1) < x(compose.Ghost, 0) && x(compose.Ghost, 1) < x(compose.AsDialogue, 0); });
                Until("everything fits when small", () => Under<Button>(compose).All(b => { var p = b.TransformToAncestor(ui).Transform(new Point(b.ActualWidth, b.ActualHeight)); return p.X <= ui.ActualWidth && p.Y <= ui.ActualHeight; }) && list.ActualHeight >= 160);
                ui.ToggleSidebar(); Until("the sidebar hides", () => side.ActualWidth == 0 || !side.IsVisible); ui.ToggleSidebar();
                Until("and comes back", () => side.IsVisible && side.ActualWidth >= 200);

            }
            if (part == "manual")
            {
                var source = App.ReadManual();
                var manual = new ManualWindow(source);
                Away(manual); manual.Show(); Breathe(100);
                Until("the manual shows every section, without Markdown marks", () => source.Replace("\r", "").Split('\n').Count(l => l.StartsWith("## ")) == manual.Sections.Items.Count && manual.Sections.Items.Count > 10
                    && !new[] { "**", "`", "](", "#" }.Any(manual.Words.Contains));
                Until("tags in the manual keep their backslashes", () => manual.Words.Contains(@"\h and \u switch") && manual.Words.Contains(@"\\ writes a backslash"));
                Until("the manual opens at the top", () => manual.Page.VerticalOffset == 0 && manual.Sections.SelectedIndex == 0);
                Picture("8-manual", manual); Picture("8-manual-dark", manual, true);
                manual.Sections.SelectedIndex = 5;
                Until("choosing a section goes to it", () => manual.Page.VerticalOffset > 400 && manual.Sections.SelectedIndex == 5);
                manual.Page.ScrollToVerticalOffset(0);
                Until("scrolling marks the section you're in", () => manual.Sections.SelectedIndex == 0);
                manual.Search.Text = "sakurascript";
                Until("the manual can be searched", () => manual.Page.Selection.Text == "SakuraScript" && manual.Page.VerticalOffset > 400);
                manual.Close();

                news.State(new Status { Name = "needs_id" });
                Until("first time", () => side.State.Text == "Not set up");
                asked = null; Press(side.Connect);
                Until("offers to get an ID, or import one", () => asked != null && asked.Title.Contains("ID") && asked.Text.Contains("import it instead"));
                { bool open = false; ui.OpenId = () => { open = true; return null; }; asked.Otherwise(); Until("or to bring one", () => open); }
                Picture("9-first-time", ui);
                { var q = new QuestionWindow(asked); Away(q); q.Show(); Picture("9-get-id-dark", q, true); q.Close(); }
                answer(false);

            }
            if (part == "long")
            {
                // A long log, made up here
                Func<int, Message> made = i => new Message { Id = i, At = 1700000000 + i * 600.0, Mid = "x" + i, Channel = SC, Script = @"\hx\e", Rows = new List<Line> { new Line(i % 2, 0, string.Concat(Enumerable.Repeat("長い話です。", i % 40 + 1))) } };
                var w = Stopwatch.StartNew();
                news.Page(Enumerable.Range(1051, 50).Select(made).ToList(), true, null, 0);
                Breathe(1); ui.UpdateLayout();
                var ms = w.ElapsedMilliseconds;
                Until("a page of long messages opens quickly (" + ms + " ms), at the newest", () => ms < 1500 && list.AtEnd && cards().Count == 50);
                ui.Width = 1100; ui.Height = 720;
                Until("text fits the new width once resizing pauses", () => Math.Abs(cards()[0].ActualWidth + 28 - (list.ActualWidth - 14)) < 1);
                Until("still at the newest after resizing", () => list.AtEnd);
                list.Scroll.ScrollToVerticalOffset(2000); Breathe();
                news.Entry(made(1101), true);
                Until("a new message doesn't move you while reading back", () => Math.Abs(list.Scroll.VerticalOffset - 2000) < 1 && cards().Count == 51);
                double gap = list.Scroll.ExtentHeight - list.Scroll.VerticalOffset;
                news.Page(Enumerable.Range(1001, 50).Select(made).ToList(), false, 1051, 0);
                Until("older messages load without losing your place", () => cards().Count == 101 && Math.Abs(list.Scroll.ExtentHeight - list.Scroll.VerticalOffset - gap) < 2);
                Picture("7-long", ui);
                list.Scroll.ScrollToEnd(); Breathe();
                for (int i = 1102; i < 1280; i++) news.Entry(made(i), true);
                Until("after days of messages, the oldest leave the window", () => cards().Count <= 250 && list.More && cards().Last().Message.Id == 1279 && list.AtEnd);

            }

            ui.Flush();
            core.Stop(); server.HangUp();
            try { Directory.Delete(dir, true); } catch (IOException) { }
            Console.WriteLine((bad == 0 ? "Passed: " : bad + " FAILED: ") + part + " (" + took.Elapsed.TotalSeconds.ToString("0.0") + " s)");
            Environment.Exit(bad == 0 ? 0 : 1);
            return 0;
        }
    }
}
