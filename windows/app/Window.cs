// The window: a sidebar, the messages, and a place to write. It draws what the core reports and asks it to do things.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Hato
{
    // ---------------------------------------------------------------- the sidebar

    class Sidebar : DockPanel
    {
        static readonly string[][] views = { new[] { "all", "All", "\uE8BD" }, new[] { "watch", "Flagged", "\uE7C1" }, new[] { "sent", "Sent by You", "\uE724" } };
        /// <summary>A channel's row.</summary>
        class Row : ListBoxItem
        {
            public Channel Channel;
            public readonly CheckBox Tick = new CheckBox { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 10, 0) };
            readonly TextBlock name = Ui.Label(""), detail = Ui.Label("", 12, false, "Soft");
            public Row(Action<Row> ticked)
            {
                var d = new DockPanel();
                Tick.Dock(Dock.Left).In(d);
                Ui.Stack(false, name, detail).In(d);
                Content = d;
                Tick.Click += (o, e) => ticked(this);
                KeyDown += (o, e) => { if (e.Key == Key.Space && e.OriginalSource == this) { Tick.IsChecked = Tick.IsChecked != true; ticked(this); e.Handled = true; } };
            }
            public void Show(Channel c)
            {
                Channel = c;
                name.Text = Text.Clean(c.Name);
                detail.Text = Ui.Detail(c);
                Tick.IsChecked = c.Wanted;
                ToolTip = c.Info != "" ? c.Info : null;
                AutomationProperties.SetName(this, Ui.Title(c) + ", " + detail.Text);
                AutomationProperties.SetName(Tick, "Join " + Ui.Title(c));
            }
            public string Words { get { return name.Text + " " + detail.Text; } }
        }

        public readonly ListBox List = new ListBox { Padding = new Thickness(8, 4, 8, 8) };
        public readonly TextBlock State = Ui.Label("Starting…", 13, true), Why = Ui.Label("", 12, false, "Soft", true);
        public readonly Button Connect;
        readonly Ellipse dot = new Ellipse { Width = 9, Height = 9, Margin = new Thickness(1, 1, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        readonly TextBlock hint = Ui.Label("", 12, false, "Soft", true).Gap(10, 4, 10, 4);
        readonly ListBoxItem hintRow;
        bool loading;
        /// <summary>A view and a channel; one of them is always the default.</summary>
        public Action<string, string> Chosen = (v, c) => { };
        public Action<string, bool> Ticked = (c, on) => { };
        public Action Connecting = () => { };

        public Sidebar()
        {
            Connect = Ui.Button("Connect", () => Connecting());
            Connect.HorizontalAlignment = HorizontalAlignment.Left;
            var foot = Ui.Stack(false, Ui.Stack(true, dot, State), Why.Gap(0, 6), Connect.Gap(0, 10)).Gap(18, 12, 16, 16);
            foot.Dock(Dock.Bottom).In(this);
            Ui.Rule().Gap(16, 0, 16).Dock(Dock.Bottom).In(this);
            AutomationProperties.SetName(List, "Messages and channels");
            AutomationProperties.SetLiveSetting(State, AutomationLiveSetting.Polite);
            hintRow = new ListBoxItem { Content = hint, IsEnabled = false, Padding = new Thickness(0) };
            List.Items.Add(Heading("Messages"));
            foreach (var v in views)
            {
                var i = new ListBoxItem { Tag = v[0], Content = Ui.Stack(true, Ui.Glyph(v[2], 15).Gap(1, 0, 11), Ui.Label(v[1])) };
                AutomationProperties.SetName(i, v[1]);
                List.Items.Add(i);
            }
            List.Items.Add(Heading("Channels"));
            List.Items.Add(hintRow);
            List.SelectedIndex = 1;
            List.SelectionChanged += (o, e) =>
            {
                if (loading) return;
                var row = List.SelectedItem as Row;
                var item = List.SelectedItem as ListBoxItem;
                if (row != null) Chosen("all", row.Channel.Name);
                else if (item != null && item.Tag is string) Chosen((string)item.Tag, "");
            };
            List.In(this);
        }
        static ListBoxItem Heading(string s) { return new ListBoxItem { Content = Ui.Label(s, 12, true, "Soft"), IsEnabled = false, Padding = new Thickness(10, 10, 10, 3) }; }
        IEnumerable<Row> Rows { get { return List.Items.OfType<Row>(); } }

        public void Show(List<Channel> channels, string why)
        {
            if (!Rows.Select(r => r.Channel.Name).SequenceEqual(channels.Select(c => c.Name)) || channels.Count == 0)
            {
                var row = List.SelectedItem as Row;
                var picked = row != null ? row.Channel.Name : null;
                loading = true;
                while (List.Items.Count > views.Length + 2) List.Items.RemoveAt(List.Items.Count - 1);
                if (channels.Count == 0) { hint.Text = why; List.Items.Add(hintRow); }
                foreach (var c in channels) { var r = new Row(x => Ticked(x.Channel.Name, x.Tick.IsChecked == true)); r.Show(c); List.Items.Add(r); }
                loading = false;
                if (picked != null && !Pick("all", picked)) Pick("all");
            }
            else foreach (var both in Rows.ToList().Zip(channels, (r, c) => new { r, c })) both.r.Show(both.c);
        }
        /// <summary>Selects a view, or a channel. False if it isn't listed.</summary>
        public bool Pick(string view, string channel = "")
        {
            var item = channel != "" ? Rows.FirstOrDefault(r => r.Channel.Name == channel) : List.Items.OfType<ListBoxItem>().FirstOrDefault(i => i.Tag as string == view);
            if (item != null) List.SelectedItem = item;
            return item != null;
        }
        public void Status(string color) { dot.SetResourceReference(Shape.FillProperty, color); }
        // For the tests
        public string Words { get { return string.Join("\n", Rows.Select(r => r.Words)); } }
        public CheckBox TickOf(string channel) { return Rows.First(r => r.Channel.Name == channel).Tick; }
    }

    // ---------------------------------------------------------------- writing

    /// <summary>One line of dialogue: who says it, with which face, and the words.</summary>
    class LineRow : Grid
    {
        public readonly Line Line;
        public readonly ComboBox Who = new ComboBox { VerticalAlignment = VerticalAlignment.Top };
        public readonly TextBox Face = new TextBox { TextAlignment = TextAlignment.Right, MinHeight = 30, VerticalAlignment = VerticalAlignment.Top, MaxLength = 5 };
        public readonly WritingBox Box;
        public LineRow(Line l, int number, Action changed, Action<LineRow> removed)
        {
            Line = l;
            foreach (var w in new[] { 100.0, 8, 50, 22, 8, 0, 4, 30 }) ColumnDefinitions.Add(new ColumnDefinition { Width = w > 0 ? new GridLength(w) : new GridLength(1, GridUnitType.Star) });
            Margin = new Thickness(0, 0, 0, 6);
            Box = new WritingBox("Line " + number, 30, 110, number == 1 ? "What should the ghost say?" : "") { Written = l.Text };
            Who.Items.Add("Main"); Who.Items.Add("Partner");
            Who.SelectedIndex = l.Who;
            Face.Text = l.Face.ToString();
            const string tip = "Face number. Common ones: 0 normal, 2 surprised, 4 troubled, 5 smiling, 7 angry; partner 10";
            Face.ToolTip = tip;
            AutomationProperties.SetName(Who, "Who speaks");
            AutomationProperties.SetName(Face, "Face number");
            Action tint = () => Box.SetResourceReference(Control.BackgroundProperty, l.Who == 0 ? "MainTint" : "PartnerTint");
            tint();
            Who.SelectionChanged += (o, e) => { l.Who = Who.SelectedIndex; l.Face = l.Who == 0 ? 0 : 10; Face.Text = l.Face.ToString(); tint(); changed(); };
            Face.TextChanged += (o, e) => { int n; l.Face = Line.Clamp(int.TryParse(Face.Text, out n) ? n : l.Who == 0 ? 0 : 10); changed(); };
            Face.LostKeyboardFocus += (o, e) => Face.Text = l.Face.ToString();
            Action<int> step = by => Face.Text = Line.Clamp(l.Face + by).ToString();
            Face.PreviewKeyDown += (o, e) => { if (e.Key == Key.Up || e.Key == Key.Down) { step(e.Key == Key.Up ? 1 : -1); e.Handled = true; } };
            var steps = new UniformGrid { Columns = 1, Height = 30, VerticalAlignment = VerticalAlignment.Top };
            foreach (var by in new[] { 1, -1 })
            {
                var amount = by;
                var b = new RepeatButton { Content = Ui.Glyph(by > 0 ? "\uE70E" : "\uE70D", 8), Focusable = false, Padding = new Thickness(0) };
                b.SetResourceReference(StyleProperty, "Quiet");
                AutomationProperties.SetName(b, by > 0 ? "Next face" : "Previous face");
                b.Click += (o, e) => step(amount);
                steps.Children.Add(b);
            }
            Box.TextChanged += (o, e) => { l.Text = Box.Written; changed(); };
            var remove = Ui.Button("", () => removed(this), "\uE711", true, "Remove this line", 11);
            remove.VerticalAlignment = VerticalAlignment.Top;
            remove.Height = 30;
            AutomationProperties.SetName(remove, "Remove line " + number);
            Who.At(0).In(this); Face.At(0, 2).In(this); steps.At(0, 3).In(this); Box.At(0, 5).In(this); remove.At(0, 7).In(this);
        }
    }

    class Compose : Grid
    {
        class Place { public string Name = "", Title; public override string ToString() { return Title; } }
        public readonly ComboBox To = new ComboBox { MinWidth = 120 }, Ghost = new ComboBox { IsEditable = true, IsTextSearchEnabled = false };
        public readonly RadioButton AsDialogue = new RadioButton { Content = "Dialogue", IsChecked = true, GroupName = "Write as" }, AsScript = new RadioButton { Content = "Script", GroupName = "Write as" };
        public readonly WritingBox ScriptBox = new WritingBox("Script", 92, 180, "", true) { Visibility = Visibility.Collapsed };
        public readonly TextBlock Verdict = Ui.Label("", 12, false, "Soft", true);
        public readonly Button Add, Clear, Trying, Send;
        readonly StackPanel lines = new StackPanel();
        readonly ScrollViewer scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        public List<LineRow> Rows { get { return lines.Children.Cast<LineRow>().ToList(); } }
        public Checked Checked = new Checked { Problems = { "…" } };
        public bool Sending { get; private set; }
        public bool Scripting { get; private set; }
        List<Channel> channels = new List<Channel>();
        string wantedChannel = "";
        int seq;
        bool filling;
        readonly DispatcherTimer checking = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) }, saving = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) };
        public Core Core;
        public Action<Question, Action<bool>> Ask = (q, then) => { };
        public Action<string> Toast = s => { };

        public Compose()
        {
            Margin = new Thickness(16, 12, 16, 14);
            for (int i = 0; i < 4; i++) RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Add = Ui.Button("Add Line", AddLine);
            Clear = Ui.Button("Clear", Wipe);
            Trying = Ui.Button("Try on My Ghost", () => Core.Try(Draft));
            Send = Ui.Button("Send…", Review);
            Send.SetResourceReference(StyleProperty, "Main");
            Send.IsEnabled = Trying.IsEnabled = false;

            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            AsDialogue.SetResourceReference(StyleProperty, "Segment"); AsScript.SetResourceReference(StyleProperty, "Segment");
            var kinds = new Border { CornerRadius = new CornerRadius(5), Padding = new Thickness(1), Child = Ui.Stack(true, AsDialogue, AsScript) };
            kinds.SetResourceReference(Border.BackgroundProperty, "Picked");
            kinds.Dock(Dock.Right).In(top);
            var where = new Grid();                     // the ghost's box gets what's left, up to a limit
            foreach (var w in new[] { GridLength.Auto, GridLength.Auto, GridLength.Auto, new GridLength(1000, GridUnitType.Star), new GridLength(1, GridUnitType.Star) }) where.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
            where.ColumnDefinitions[3].MaxWidth = 210;
            Ui.Label("To").Gap(0, 0, 8).At(0).In(where); To.Gap(0, 0, 16).At(0, 1).In(where); Ui.Label("For ghost").Gap(0, 0, 8).At(0, 2).In(where); Ghost.Gap(0, 0, 16).At(0, 3).In(where);
            where.In(top);
            AutomationProperties.SetName(To, "Channel to send to");
            AutomationProperties.SetName(Ghost, "For ghost");
            Ghost.ToolTip = "The main character this is written for. Leave it empty for the channel's usual ghost.";
            top.At(0).In(this);
            scroll.Content = lines;
            scroll.At(1).In(this);
            ScriptBox.Gap(0, 0, 0, 6).At(1).In(this);
            Verdict.Gap(0, 4, 0, 10).At(2).In(this);
            Verdict.MaxHeight = 50;
            AutomationProperties.SetLiveSetting(Verdict, AutomationLiveSetting.Polite);
            var foot = new DockPanel { LastChildFill = false };
            Add.Gap(0, 0, 8).Dock(Dock.Left).In(foot); Clear.Dock(Dock.Left).In(foot); Send.Dock(Dock.Right).In(foot); Trying.Gap(0, 0, 8).Dock(Dock.Right).In(foot);
            foot.At(3).In(this);

            To.SelectionChanged += (o, e) => { if (filling) return; wantedChannel = Channel; Hint(); Check(); };
            Ghost.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((o, e) => Check()));
            ScriptBox.TextChanged += (o, e) => Check();
            AsScript.Click += (o, e) => { if (!Scripting) UseScript(Checked.Script); };
            AsDialogue.Click += (o, e) =>
            {
                if (!Scripting) return;
                AsScript.IsChecked = true;              // the answer to this switches it, unless something would be lost
                Core.ToRows(ScriptBox.Written);
            };
            checking.Tick += (o, e) => { checking.Stop(); Core.Check(Draft, ++seq); };
            saving.Tick += (o, e) => Save();
            SizeChanged += (o, e) => Fit();
            SetRows(new List<Line>());
            Show(channels);
        }
        /// <summary>Leaves most of the window to the messages, and room for the ghost's name beside the channel's.</summary>
        public void Fit() { To.MaxWidth = Math.Max(120, Math.Min(260, ActualWidth - 380)); var w = Window.GetWindow(this); scroll.MaxHeight = Math.Max(76, (w != null && w.ActualHeight > 0 ? w.ActualHeight : 720) * 0.27); }

        // The draft
        Draft Draft
        {
            get
            {
                return new Draft { Scripting = Scripting, Script = Scripting ? ScriptBox.Written : "", Rows = Scripting ? new List<Line>() : Rows.Select(r => new Line(r.Line.Who, r.Line.Face, r.Line.Text)).ToList(), Ghost = Ghost.Text, Channel = Channel != "" ? Channel : wantedChannel };
            }
        }
        public string Channel { get { var p = To.SelectedItem as Place; return p != null ? p.Name : ""; } }
        void SetRows(List<Line> rows, int focus = -1)
        {
            lines.Children.Clear();
            if (rows.Count == 0) rows.Add(new Line());
            for (int i = 0; i < rows.Count; i++)
                lines.Children.Add(new LineRow(rows[i], i + 1, Check, gone => { SetRows(Rows.Where(r => r != gone).Select(r => r.Line).ToList()); Check(); }));
            if (focus < 0) return;
            UpdateLayout();
            Rows[focus].Box.Focus();
            scroll.ScrollToEnd();
        }
        void AddLine()
        {
            var all = Rows.Select(r => r.Line).ToList();
            all.Add(new Line(all.Last().Who == 0 ? 1 : 0));
            SetRows(all, all.Count - 1);
            Check();
        }
        void Wipe() { SetRows(new List<Line>()); ScriptBox.Written = ""; Check(); }
        public void Restore(Draft d)
        {
            wantedChannel = d.Channel;
            Ghost.Text = d.Ghost;
            if (d.Rows.Count > 0) SetRows(d.Rows.Select(l => new Line(l.Who, l.Face, l.Text)).ToList());
            if (d.Scripting) UseScript(d.Script);
        }
        public void Check()
        {
            Checked.Problems = new List<string> { "…" };
            Ready();
            checking.Stop(); checking.Start();
            saving.Stop(); saving.Start();
        }
        void Save() { saving.Stop(); Core.SaveDraft(Draft); }
        public void Flush() { if (saving.IsEnabled) Save(); }

        void Ready()
        {
            bool fine = Checked.Problems.Count == 0;
            Send.IsEnabled = fine && Channel != "" && !Sending;
            Trying.IsEnabled = fine;
            Send.Content = Sending ? "Sending…" : "Send…";
        }
        public void Got(Checked c)
        {
            if (c.Seq != seq || checking.IsEnabled) return;
            Checked = c;
            if (c.Script == "" && c.Rows.Count == 0) Tell("");
            else if (c.Problems.Count > 0) Tell(c.Problems[0], "Red");
            else if (c.Warnings.Count > 0) Tell(c.Warnings[0], "Orange");
            else Tell(c.Bytes + " bytes. " + (Scripting ? "Ready." : "Script: " + c.Script));
            Ready();
        }
        void Tell(string s, string color = "Soft") { Verdict.Text = s; Verdict.SetResourceReference(TextBlock.ForegroundProperty, color); }

        // Dialogue or script
        public void UseScript(string s) { ScriptBox.Written = s; Swap(true); }
        public void GotRows(List<Line> rows, List<string> lost)
        {
            if (lost.Count > 0) { Toast("This stays as a script: dialogue lines can't hold " + string.Join(" ", lost) + "."); return; }
            SetRows(rows);
            Swap(false);
        }
        void Swap(bool s)
        {
            Scripting = s;
            AsScript.IsChecked = s; AsDialogue.IsChecked = !s;
            scroll.Visibility = Add.Visibility = s ? Visibility.Collapsed : Visibility.Visible;
            ScriptBox.Visibility = s ? Visibility.Visible : Visibility.Collapsed;
            Check();
        }

        // Where it goes
        public IEnumerable<string> Open { get { return To.Items.Cast<Place>().Select(p => p.Name).Where(n => n != ""); } }
        public void Show(List<Channel> now)
        {
            channels = now;
            var open = now.Where(c => c.Open).ToList();
            if (To.Items.Count == 0 || !open.Select(c => c.Name).SequenceEqual(Open))       // left alone if nothing changed, in case it's being used
            {
                var old = Channel != "" ? Channel : wantedChannel;
                filling = true;
                To.Items.Clear();
                foreach (var c in open) To.Items.Add(new Place { Name = c.Name, Title = Ui.Title(c) });
                if (open.Count == 0) To.Items.Add(new Place { Title = "Join a channel first" });
                To.IsEnabled = open.Count > 0;
                To.SelectedIndex = 0;
                if (old != "") wantedChannel = old;
                Pick(old);
                filling = false;
            }
            Hint();
            Ready();
        }
        void Hint() { var c = channels.FirstOrDefault(x => x.Name == Channel); Ghost.Tag = c != null && c.Ghost != "" ? c.Ghost : "the usual one"; }
        void Pick(string name) { var p = To.Items.Cast<Place>().FirstOrDefault(x => x.Name == name && name != ""); if (p != null) To.SelectedItem = p; }
        public void Ghosts(List<string> names) { var t = Ghost.Text; Ghost.Items.Clear(); foreach (var n in names) Ghost.Items.Add(n); Ghost.Text = t; }
        public void AddGhost(string name) { if (!Ghost.Items.Contains(name)) Ghost.Items.Add(name); }

        public void Reply(Message m)
        {
            Pick(m.Channel); Ghost.Text = m.Ghost;
            if (Scripting) ScriptBox.Focus(); else Rows.Last().Box.Focus();
            Check();
        }
        public void EditAgain(Message m) { Ghost.Text = m.Ghost; Pick(m.Channel); UseScript(m.Script); }

        // Sending. What was shown in the question is exactly what goes out.
        public void Review()
        {
            var c = channels.FirstOrDefault(x => x.Name == Channel);
            if (!Send.IsEnabled || c == null) return;
            var what = Checked;
            var name = Ghost.Text.Trim();
            var s = "To " + Text.Clean(c.Name) + " (" + c.Users + " here), written for " + (name != "" ? name : "the channel's usual ghost" + (c.Ghost != "" ? " (" + c.Ghost + ")" : "")) + ".";
            if (c.WarnPost) s += "\n\n" + (c.Info != "" ? c.Info : "This channel asks people to check before sending.");
            foreach (var w in what.Warnings) s += "\n\n" + w;
            Ask(new Question
            {
                Title = "Send this to everyone?", Yes = "Send", No = "Keep Editing", Risky = true, Extra = new Bubbles(what.Rows),
                Text = s + "\n\nBottle is public. This goes to everyone in the channel and into Bottle's public log, and it can't be taken back. Your name isn't shown."
            }, yes =>
            {
                if (!yes || Sending) return;
                Sending = true;
                Ready();
                Core.Post(c.Name, what.Script, name);
            });
        }
        public void Posted(bool ok, string text)
        {
            Sending = false;
            Toast(text);
            if (ok) Wipe(); else { Ready(); Tell(text, "Red"); }
        }
    }

    // ---------------------------------------------------------------- settings

    /// <summary>Changes take effect right away.</summary>
    class SettingsWindow : Window
    {
        static readonly string[][] plays = { new[] { "all", "Every message" }, new[] { "own", "Only messages written for it" }, new[] { "none", "Nothing (just show them here)" } };
        public readonly ComboBox Play = new ComboBox { HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 240 };
        public readonly WritingBox Flagged = new WritingBox("Flag messages that mention", 92, 92);
        public readonly CheckBox Sound, Notify, Auto, Awake, Persist;
        public readonly Button Wipe, ShowId, CopyId, MoveOut, BringIn;
        public readonly TextBox Id = new TextBox { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Stretch };
        public Core Core;
        public Action Wiping = () => { }, Exporting = () => { }, Importing = () => { };
        string shownId = "";
        bool showing, askedForId;
        Options now;

        public SettingsWindow()
        {
            Theme.Set(this);
            Title = "Hato Settings";
            SizeToContent = SizeToContent.WidthAndHeight;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            foreach (var p in plays) Play.Items.Add(p[1]);
            AutomationProperties.SetName(Play, "Your ghost performs");
            Play.SelectionChanged += (o, e) => { if (!showing) { var id = plays[Play.SelectedIndex][0]; Core.Set(x => x.Play = id); } };
            Sound = Tick("Play a sound when one is flagged", (o, on) => o.Sound = on);
            Notify = Tick("Show a notification when one is flagged", (o, on) => o.Notify = on);
            Auto = Tick("Connect when Hato opens", (o, on) => o.AutoConnect = on);
            Awake = Tick("Keep the PC awake while connected", (o, on) => o.Awake = on);
            Persist = Tick("Persistent logs", (o, on) => o.Persist = on);
            Wipe = Ui.Button("Delete the Log…", () => Wiping());
            Wipe.HorizontalAlignment = HorizontalAlignment.Left;
            Flagged.LostKeyboardFocus += (o, e) => SaveWords();

            var g = new Grid { Margin = new Thickness(24, 20, 24, 24) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(340) });
            Action<string, double, UIElement> row = (name, top, e) =>
            {
                int i = g.RowDefinitions.Count;
                g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var l = Ui.Label(name).Gap(0, 18 + top, 14);
                l.VerticalAlignment = VerticalAlignment.Top; l.HorizontalAlignment = HorizontalAlignment.Right;
                l.At(i).In(g);
                ((FrameworkElement)e).Gap(0, 18).At(i, 1).In(g);
            };
            row("Your ghost performs:", 6, Play);
            row("Flag messages that mention:", 6, Ui.Stack(false, Flagged, Soft("One word or name per line."), Sound.Gap(0, 10), Notify.Gap(0, 8), Soft("To allow or block these, open Windows Settings > System > Notifications.")));
            row("Connection:", 1, Ui.Stack(false, Auto, Awake.Gap(0, 8), Soft("Closing a laptop's lid still puts it to sleep.")));
            row("Log:", 1, Ui.Stack(false, Persist, Soft("Keeps messages on this PC after you quit. When off, new messages are forgotten when you quit; ones already saved stay until you delete the log."), Wipe.Gap(0, 10)));
            ShowId = Ui.Button("Show", () => { if (shownId != "") GotId(""); else { askedForId = true; Core.ShowId(); } });
            CopyId = Ui.Button("Copy", CopyTheId);
            MoveOut = Ui.Button("Export ID…", () => Exporting());
            BringIn = Ui.Button("Import ID…", () => Importing());
            Id.SetResourceReference(FontFamilyProperty, "Code");
            AutomationProperties.SetName(Id, "Your ID");
            row("Your ID:", 6, Ui.Stack(false, Id, Ui.Stack(true, ShowId, CopyId.Gap(8)).Gap(0, 8), Soft("It works like a password: anyone who has it can use Bottle as you."),
                Ui.Stack(true, MoveOut, BringIn.Gap(8)).Gap(0, 12), Soft("Export saves your ID in a file, as a backup or to use elsewhere. Import uses an ID you already have.")));
            GotId("");
            Content = new ScrollViewer { Content = g, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = Math.Max(300, SystemParameters.WorkArea.Height - 60) };     // for small screens
            PreviewKeyDown += (o, e) => { if (e.Key == Key.Escape || e.Key == Key.W && Keyboard.Modifiers == ModifierKeys.Control) { Close(); e.Handled = true; } };
        }
        /// <summary>The ID stays hidden until asked for, and is forgotten again when the window closes.</summary>
        public void GotId(string id)
        {
            bool asked = askedForId;
            askedForId = false;
            if (!asked && id != "") return;                 // it came after the window closed
            shownId = id;
            Id.Text = id != "" ? id : asked ? "You don't have one yet." : new string('•', 24);
            Id.Focusable = id != "";
            ShowId.Content = id != "" ? "Hide" : "Show";
            CopyId.Content = "Copy";
            CopyId.IsEnabled = id != "";
        }
        /// <summary>To this PC's clipboard only: not its history, and not your other devices.</summary>
        public static DataObject Private(string s)
        {
            var d = new DataObject();
            d.SetText(s);
            d.SetData("ExcludeClipboardContentFromMonitorProcessing", new System.IO.MemoryStream(new byte[4]));
            d.SetData("CanIncludeInClipboardHistory", new System.IO.MemoryStream(new byte[4]));
            d.SetData("CanUploadToCloudClipboard", new System.IO.MemoryStream(new byte[4]));
            return d;
        }
        void CopyTheId()
        {
            try { Clipboard.SetDataObject(Private(shownId), true); CopyId.Content = "Copied"; }
            catch (System.Runtime.InteropServices.ExternalException) { CopyId.Content = "Try Again"; }      // another program is using it
        }
        static TextBlock Soft(string s) { return Ui.Label(s, 12, false, "Soft", true).Gap(0, 5); }
        CheckBox Tick(string s, Action<Options, bool> set)
        {
            var c = new CheckBox { Content = s, HorizontalAlignment = HorizontalAlignment.Left };
            c.Click += (o, e) => { bool on = c.IsChecked == true; Core.Set(x => set(x, on)); };
            return c;
        }
        public void Show(Options o)
        {
            now = o;
            showing = true;
            Play.SelectedIndex = Math.Max(0, Array.FindIndex(plays, p => p[0] == o.Play));
            Sound.IsChecked = o.Sound; Notify.IsChecked = o.Notify; Auto.IsChecked = o.AutoConnect; Awake.IsChecked = o.Awake; Persist.IsChecked = o.Persist;
            if (!Flagged.IsKeyboardFocused) Flagged.Written = string.Join("\n", o.Watch);
            showing = false;
        }
        public void SaveWords()
        {
            var words = Flagged.Written.Split('\n').Select(w => w.Trim()).Where(w => w != "").Distinct().ToList();
            if (now != null && !words.SequenceEqual(now.Watch)) Core.Set(o => o.Watch = words);
        }
        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            SaveWords();
            askedForId = false;
            GotId("");
            if (!Quitting) { e.Cancel = true; Hide(); if (Owner != null) Owner.Activate(); }
            base.OnClosing(e);
        }
        public bool Quitting;
    }

    // ---------------------------------------------------------------- the whole window

    class MainWindow : Window, INews
    {
        public readonly Sidebar Side = new Sidebar();
        public readonly MessageList List = new MessageList();
        public readonly Compose Compose = new Compose();
        public readonly Toast Notes = new Toast();
        public readonly SettingsWindow Settings = new SettingsWindow();
        public readonly TextBox Search = new TextBox { Width = 230, VerticalAlignment = VerticalAlignment.Center, Tag = "Search the log" };
        public readonly Menu Bar = new Menu { VerticalAlignment = VerticalAlignment.Center };
        public Core Core { get; private set; }
        List<Channel> channels = new List<Channel>();
        readonly Dictionary<string, bool> ticking = new Dictionary<string, bool>();        // clicks the core hasn't answered yet
        public Status Status = new Status();
        public Options Options { get; private set; }
        int? people;
        string view = "all", channel = "", text = "";
        int seq;
        readonly ColumnDefinition sideColumn = new ColumnDefinition { Width = new GridLength(240), MinWidth = 200, MaxWidth = 300 };
        readonly DispatcherTimer clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        /// <summary>What App does with news that concerns the PC itself. Called after the window has drawn it.</summary>
        public Action<Message> Arrived = m => { };
        public Action Changed = () => { };
        /// <summary>Asks something over the window. The window check replaces it.</summary>
        public Action<Question, Action<bool>> Present;

        public MainWindow()
        {
            Theme.Set(this);
            Title = "Hato";
            Width = 1020; Height = 740; MinWidth = 860; MinHeight = 580;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            SaveIdAs = () => { var d = new Microsoft.Win32.SaveFileDialog { FileName = "Hato ID.hatoid", Filter = idFiles, DefaultExt = ".hatoid" }; return d.ShowDialog(this) == true ? d.FileName : null; };
            OpenId = () => { Reveal(); var d = new Microsoft.Win32.OpenFileDialog { Title = "Import ID", Filter = idFiles }; return d.ShowDialog(this) == true ? d.FileName : null; };
            Present = (q, then) =>
            {
                Reveal();
                var w = new QuestionWindow(q) { Owner = this };
                bool yes = w.ShowDialog() == true;
                if (w.ChoseOther) q.Otherwise(); else then(yes);
            };

            var all = new Grid();
            all.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            all.RowDefinitions.Add(new RowDefinition());
            all.ColumnDefinitions.Add(sideColumn);
            all.ColumnDefinitions.Add(new ColumnDefinition());
            var strip = new DockPanel { Margin = new Thickness(8, 6, 12, 6) };
            Bar.Dock(Dock.Left).In(strip);
            var magnifier = Ui.Glyph("\uE721", 13, "Soft");
            magnifier.HorizontalAlignment = HorizontalAlignment.Right; magnifier.IsHitTestVisible = false; magnifier.Margin = new Thickness(0, 0, 9, 0);
            var find = new Grid();
            Search.Padding = new Thickness(6, 5, 28, 6);
            Search.In(find); magnifier.In(find);
            find.Dock(Dock.Right).In(strip);
            var tools = Ui.Stack(true, Ui.Button("", () => Core.SkipQueue(), "\uE893", true, "Skip Queue: drop messages waiting for the ghost to perform them", 15), Ui.Button("", () => Export(), "\uEDE1", true, "Export the log", 15));
            foreach (Button b in tools.Children) b.Padding = new Thickness(9, 7, 9, 7);
            tools.HorizontalAlignment = HorizontalAlignment.Right;
            tools.Gap(0, 0, 8).In(strip);
            strip.At(0, 0, 2).In(all);
            Side.At(1).In(all);
            var main = new Grid();
            main.RowDefinitions.Add(new RowDefinition { MinHeight = 160 });
            main.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            main.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            List.At(0).In(main); Ui.Rule().At(1).In(main); Compose.At(2).In(main); Notes.At(0).In(main);
            var frame = new Border { Child = main, BorderThickness = new Thickness(1, 1, 0, 0), CornerRadius = new CornerRadius(8, 0, 0, 0) };
            frame.SetResourceReference(Border.BorderBrushProperty, "Edge");
            frame.At(1, 1).In(all);
            var split = new GridSplitter { Width = 6, HorizontalAlignment = HorizontalAlignment.Right, Background = Brushes.Transparent, Focusable = false };
            split.At(1).In(all);
            Content = all;
            SizeChanged += (o, e) => Compose.Fit();

            AutomationProperties.SetName(Search, "Search");
            Search.PreviewKeyDown += (o, e) => { if (e.Key == Key.Escape) { Search.Text = ""; e.Handled = true; } };
            var typing = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            Search.TextChanged += (o, e) => { typing.Stop(); typing.Start(); };
            typing.Tick += (o, e) => { typing.Stop(); var t = Search.Text.Trim(); if (t != text) { text = t; Look(); } };
            Side.Chosen = (v, c) =>
            {
                if (v == view && c == channel) return;
                view = v; channel = c;
                Search.Tag = c == "" ? "Search the log" : "Search this channel";
                Look();
            };
            Side.Connecting = ConnectOrNot;
            Side.Ticked = (name, on) =>
            {
                var c = channels.FirstOrDefault(x => x.Name == name);
                if (c == null) return;
                c.Wanted = ticking[name] = on;
                Core.Join(name, on);
            };
            List.Did = Did;
            List.Older = () => { if (List.Items.Count > 0) Look(List.Items.Keys.First()); };
            Compose.Ask = (q, then) => Present(q, then);
            Compose.Toast = Notes.Say;
            Settings.Wiping = AskToWipe; Settings.Exporting = ExportId; Settings.Importing = ImportId;
            clock.Tick += (o, e) => DrawState();
            MakeMenus();
            DrawChannels(); DrawState();
        }
        public void Use(Core c) { Core = c; Compose.Core = c; Settings.Core = c; }
        public void Flush() { Settings.SaveWords(); Compose.Flush(); }

        /// <summary>Brings the window back, wherever it was.</summary>
        public void Reveal()
        {
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Show();
            Activate();
        }

        // Menus
        public Action Quit = () => { }, Help = () => { };
        void MakeMenus()
        {
            Func<string, Action, Key, ModifierKeys, MenuItem> item = (name, act, key, with) =>
            {
                var i = new MenuItem { Header = name };
                i.Click += (o, e) => act();
                if (key != Key.None)
                {
                    var g = new KeyGesture(key, with, (with == ModifierKeys.Control ? "Ctrl+" : "") + (key == Key.OemComma ? "," : key.ToString()));
                    i.InputGestureText = g.DisplayString;
                    var c = new RoutedCommand();
                    CommandBindings.Add(new CommandBinding(c, (o, e) => act()));
                    InputBindings.Add(new InputBinding(c, g));
                }
                return i;
            };
            Action<string, object[]> menu = (name, items) =>
            {
                var m = new MenuItem { Header = name };
                foreach (var i in items) m.Items.Add(i);
                Bar.Items.Add(m);
            };
            var side = item("Show _Sidebar", ToggleSidebar, Key.B, ModifierKeys.Control);
            side.IsChecked = true;
            sidebarItem = side;
            const ModifierKeys ctrl = ModifierKeys.Control;
            menu("_File", new object[] { item("_Export Log…", () => Export(), Key.E, ctrl), new Separator(), item("Export I_D…", ExportId, Key.None, ModifierKeys.None), item("_Import ID…", ImportId, Key.None, ModifierKeys.None), new Separator(), item("_Settings…", OpenSettings, Key.OemComma, ctrl), new Separator(), item("_Close Window", Close, Key.W, ctrl), item("E_xit and Disconnect", () => Quit(), Key.Q, ctrl) });
            menu("_Edit", new object[] { new MenuItem { Command = ApplicationCommands.Undo }, new MenuItem { Command = ApplicationCommands.Redo }, new Separator(), new MenuItem { Command = ApplicationCommands.Cut }, new MenuItem { Command = ApplicationCommands.Copy },
                new MenuItem { Command = ApplicationCommands.Paste }, new MenuItem { Command = ApplicationCommands.SelectAll }, new Separator(), item("Search the _Log", Find, Key.F, ctrl) });
            menu("_View", new object[] { side, item("_Full Screen", FullScreen, Key.F11, ModifierKeys.None) });
            menu("_Help", new object[] { item("Hato _Manual", () => Help(), Key.F1, ModifierKeys.None), new Separator(), item("Open _Bottle's Website", () => App.Browse("http://bottle.mikage.to/"), Key.None, ModifierKeys.None), item("_About Hato", About, Key.None, ModifierKeys.None) });
        }
        MenuItem sidebarItem;
        public void ToggleSidebar()
        {
            bool show = Side.Visibility != Visibility.Visible;
            Side.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            sideColumn.MinWidth = show ? 200 : 0;
            sideColumn.Width = new GridLength(show ? 240 : 0);
            sidebarItem.IsChecked = show;
        }
        void FullScreen()
        {
            bool on = WindowStyle != WindowStyle.None;
            WindowState = WindowState.Normal;
            WindowStyle = on ? WindowStyle.None : WindowStyle.SingleBorderWindow;
            if (on) WindowState = WindowState.Maximized;
        }
        void Find() { Reveal(); Search.Focus(); Search.SelectAll(); }
        public void OpenSettings() { Reveal(); if (Settings.Owner == null) Settings.Owner = this; Settings.Show(); Settings.Activate(); }
        void About()
        {
            var v = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
            Present(new Question { Title = "Hato " + v.Major + "." + v.Minor, Text = "An unofficial Windows app for SSTP Bottle. It isn't connected with or endorsed by Bottle's administrators.\n\nMIT license. Messages belong to the people who wrote them.\n\nThe pigeon is from a 1906 book of pigeon breeds, credited to Anton Schöner.", Yes = "OK" }, yes => { });
        }
        void Export()
        {
            Reveal();
            var d = new Microsoft.Win32.SaveFileDialog { FileName = "Hato log.tsv", Filter = "Tab-separated text (*.tsv)|*.tsv|All files (*.*)|*.*", DefaultExt = ".tsv" };
            if (d.ShowDialog(this) == true) Core.Export(d.FileName);
        }

        /// <summary>Lets you choose where to save the ID, or which file to import. The window check replaces them.</summary>
        public Func<string> SaveIdAs = () => null, OpenId = () => null;
        const string idFiles = "Hato ID (*.hatoid)|*.hatoid|All files (*.*)|*.*";
        public void ExportId()
        {
            if (Settings.IsVisible) Settings.Close();
            if (Status.Name == "needs_id") { Notes.Say("There's no ID on this PC yet."); return; }
            Present(new Question
            {
                Title = "Export your ID?", Yes = "Save…", No = "Cancel",
                Text = "This saves your ID in a file that Hato can import. Your log and settings aren't included.\n\nAnyone who has the file can use Bottle as you, so keep it private."
            }, yes => { var path = yes ? SaveIdAs() : null; if (path != null) Core.ExportId(path); });
        }
        public void ImportId()
        {
            if (Settings.IsVisible) Settings.Close();
            var path = OpenId();
            if (path != null) Core.ImportId(path);
        }
        void INews.Id(string id) { Later(() => Settings.GotId(id)); }
        void INews.ReplaceId(string path)
        {
            Later(() => Present(new Question
            {
                Title = "Replace the ID on this PC?", Yes = "Replace", No = "Keep Current ID", Risky = true,
                Text = "The file holds a different ID from the one you're using now. Bottle asks each person to keep one ID.\n\nThis disconnects you. Your current ID is kept in Hato's folder, in case you want it back."
            }, yes => { if (yes) Core.ImportId(path, true); }));
        }

        // Status
        void DrawState()
        {
            var s = Status.Name;
            string name = s, why = Status.Text, button = "Connect", color = "Bar";
            switch (s)
            {
                case "off": name = "Not connected"; break;
                case "connecting": name = "Connecting…"; button = "Disconnect"; color = "Orange"; break;
                case "on": name = "Connected"; why = people != null ? people + (people == 1 ? " person" : " people") + " on Bottle" : ""; button = "Disconnect"; color = "Green"; break;
                case "waiting":
                    int t = Math.Max(0, (int)Math.Round((Status.RetryAt - DateTime.UtcNow).TotalSeconds));
                    name = "Reconnecting soon"; button = "Try Now"; color = "Orange";
                    why = "Lost the connection: " + why + ". Trying again in " + (t > 90 ? Math.Round(t / 60.0) + " minutes" : t + " seconds") + ".";
                    break;
                case "needs_id": name = "Not set up"; why = "You need an anonymous ID first."; button = "Get Started…"; break;
                case "error": name = "Stopped"; color = "Red"; break;
            }
            Side.State.Text = name;
            Side.Why.Text = why;
            Side.Why.Visibility = why == "" ? Visibility.Collapsed : Visibility.Visible;
            Side.Why.SetResourceReference(TextBlock.ForegroundProperty, s == "error" ? "Red" : "Soft");
            Side.Status(color);
            Side.Connect.Content = button;
            AutomationProperties.SetName(Side.Connect, button);
            Title = "Hato - " + name;
            if (s == "waiting") clock.Start(); else clock.Stop();
        }
        void DrawChannels()
        {
            Side.Show(channels, Status.Name == "on" ? "Bottle didn't list any." : "Connect to see them.");
            Compose.Show(channels);
        }
        void ConnectOrNot()
        {
            if (Status.Name == "needs_id") AskForId("");
            else if (Status.Name == "on" || Status.Name == "connecting") Core.Disconnect();
            else Core.ConnectToBottle();
        }

        // Questions
        void AskForId(string problem)
        {
            Present(new Question
            {
                Title = "Get an anonymous ID", Yes = "Get My ID", No = "Not Now",
                Text = (problem != "" ? problem + "\n\n" : "") + "Bottle gives each person one anonymous ID, and asks that you keep using the same one. This gets yours and saves it on this PC, where only your Windows account can read it."
                    + "\n\nIf you already have an ID, import it instead.",
                Other = "Import an ID…", Otherwise = ImportId
            }, yes => { if (yes) Core.GetId(); });
        }
        void AskToWipe()
        {
            Settings.Close();
            Present(new Question { Title = "Delete the whole log?", Yes = "Delete", No = "Keep It", Risky = true, Text = "Every message saved on this PC will be deleted, including your own. This can't be undone. Export first if you want a copy." },
                yes => { if (yes) Core.ClearLog(); });
        }
        void Did(Message m, Act act, string link)
        {
            switch (act)
            {
                case Act.Play: Core.Play(m.Id); break;
                case Act.Reply: Compose.Reply(m); break;
                case Act.Edit: Compose.EditAgain(m); break;
                case Act.Vote: Core.Vote(m.Id, false); break;
                case Act.Agree: Core.Vote(m.Id, true); break;
                case Act.Copy:
                    try { Clipboard.SetDataObject(m.Script, true); Notes.Say("Copied."); }
                    catch (System.Runtime.InteropServices.ExternalException) { Notes.Say("Another program is using the clipboard. Try again."); }
                    break;
                case Act.Link:
                    Uri u;
                    if (!Uri.TryCreate(link, UriKind.Absolute, out u) || u.Scheme != "http" && u.Scheme != "https" || u.Host == "") { Notes.Say("That address can't be opened."); return; }
                    // The real site, spelled out, because an address can be made to look like another one's.
                    Present(new Question { Title = "Open a link to " + u.IdnHost + "?", Yes = "Open", No = "Cancel", Risky = true, Text = Text.Cut(Text.Clean(link), 500) + (link.Length > 500 ? "…" : "") + "\n\nSomeone on Bottle sent it. It opens in your browser." },
                        yes => { if (yes) App.Browse(u.AbsoluteUri); });
                    break;
            }
        }

        // The log
        void Look(long? before = null) { Core.Search(text, view, channel, before, ++seq); }
        /// <summary>Brings the window forward with this view, ready to read. For a clicked notification.</summary>
        public void Open(string v)
        {
            Reveal();
            if (text != "") { text = ""; Search.Text = ""; Look(); }
            Side.Pick(v);
        }
        bool Fits(Message m)
        {
            if (text != "") return false;
            if (channel != "") return m.Channel == channel && m.Kind != "event";
            return view == "all" || view == "watch" && m.Watch || view == "sent" && m.Kind == "sent";
        }

        // ---------------------------------------------------------------- news from the core, on its own threads
        void Later(Action a) { Dispatcher.BeginInvoke(a); }
        void INews.State(Status s)
        {
            Later(() =>
            {
                Status = s;
                if (s.Name != "on") foreach (var c in channels) c.Open = c.Joined = c.Live = false;
                DrawState(); DrawChannels(); Changed();
                if (s.Name == "needs_id" && s.Text != "") AskForId(s.Text);
            });
        }
        void INews.People(int total) { Later(() => { people = total; DrawState(); }); }
        void INews.Channels(List<Channel> list)
        {
            Later(() =>
            {
                foreach (var c in list)
                {
                    bool on;
                    if (!ticking.TryGetValue(c.Name, out on)) continue;
                    if (c.Wanted == on) ticking.Remove(c.Name); else c.Wanted = on;         // sent before the click, so the click wins
                }
                channels = list;
                DrawChannels();
            });
        }
        void INews.Options(Options o)
        {
            Later(() =>
            {
                bool first = Options == null;
                Options = o;
                Settings.Show(o);
                if (first) { if (o.Draft != null) Compose.Restore(o.Draft); Compose.Check(); }
                Changed();
            });
        }
        void INews.Page(List<Message> items, bool more, long? before, int s)
        {
            Later(() =>
            {
                if (s != 0 && s != seq) return;
                List.More = more;
                List.Empty.Text = text != "" || view != "all" ? "Nothing in the log matches." : channel != "" ? "No messages from this channel in the log yet."
                    : "Nothing here yet. Join a channel, and messages will appear as people send them. It can be quiet for hours.";
                if (before != null) foreach (var m in items) List.Put(m); else List.Replace(items);
                List.Show(before != null ? Keep.Place : Keep.End);
            });
        }
        void INews.Entry(Message m, bool isNew)
        {
            Later(() =>
            {
                if (List.Items.ContainsKey(m.Id) || Fits(m)) { List.Put(m); List.Show(m.Kind == "sent" ? Keep.End : Keep.AsIs); }
                if (m.Ghost != "") Compose.AddGhost(m.Ghost);
                if (isNew) Arrived(m);
            });
        }
        void INews.Change(Message m) { Later(() => { if (List.Items.ContainsKey(m.Id)) { List.Put(m); List.Show(); } }); }
        void INews.Ghosts(List<string> names) { Later(() => Compose.Ghosts(names)); }
        void INews.Checked(Checked c) { Later(() => Compose.Got(c)); }
        void INews.Rows(List<Line> rows, List<string> lost) { Later(() => Compose.GotRows(rows, lost)); }
        void INews.Posted(bool ok, string text, bool unsure) { Later(() => Compose.Posted(ok, text)); }
        void INews.Toast(string text, bool bad)
        {
            Later(() =>
            {
                Notes.Say(text);
                if (!bad) return;                       // a vote may have failed, so let it be pressed again
                foreach (var c in List.Cards.Where(c => c.Right.Any(b => !b.IsEnabled)).ToList()) List.Put(c.Message);
                List.Show();
            });
        }
    }
}
