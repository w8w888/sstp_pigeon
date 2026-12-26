// The pieces the window is made of: labels, buttons, chat bubbles, messages and the list.
// Messages come from strangers, so their text only ever goes in as plain strings, never as markup or live links.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Pigeon
{
    static class Ui
    {
        public static TextBlock Label(string text, double size = 13, bool bold = false, string color = "Text", bool wraps = false)
        {
            var t = new TextBlock { Text = text, FontSize = size, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center };
            if (wraps) t.TextWrapping = TextWrapping.Wrap; else t.TextTrimming = TextTrimming.CharacterEllipsis;
            t.SetResourceReference(TextBlock.ForegroundProperty, color);
            return t;
        }
        public static TextBlock Glyph(string code, double size = 14, string color = null)
        {
            var t = new TextBlock { Text = code, FontSize = size, VerticalAlignment = VerticalAlignment.Center };
            t.SetResourceReference(TextBlock.FontFamilyProperty, "Icons");
            if (color != null) t.SetResourceReference(TextBlock.ForegroundProperty, color);
            AutomationProperties.SetName(t, "");
            TextOptions.SetTextRenderingMode(t, TextRenderingMode.Grayscale);       // thin shapes get colored edges otherwise
            return t;
        }
        /// <summary>A button with words, an icon, or both. With only an icon, the tip is also what a screen reader says.</summary>
        public static Button Button(string text, Action act, string glyph = null, bool quiet = false, string tip = null, double size = 13)
        {
            var b = new Button { FontSize = size };
            if (glyph == null) b.Content = text;
            else
            {
                var s = new StackPanel { Orientation = Orientation.Horizontal };
                s.Children.Add(Glyph(glyph, size));
                if (text != "") s.Children.Add(new TextBlock { Text = text, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
                b.Content = s;
            }
            if (quiet) b.SetResourceReference(FrameworkElement.StyleProperty, "Quiet");
            if (tip != null) b.ToolTip = tip;
            AutomationProperties.SetName(b, text != "" ? text : tip ?? "");
            b.Click += (o, e) => act();
            return b;
        }
        public static string Title(Button b) { return AutomationProperties.GetName(b); }
        public static Border Rule() { var r = new Border { Height = 1, SnapsToDevicePixels = true }; r.SetResourceReference(Border.BackgroundProperty, "Edge"); return r; }
        public static T At<T>(this T e, int row, int column = 0, int span = 1) where T : UIElement { Grid.SetRow(e, row); Grid.SetColumn(e, column); Grid.SetColumnSpan(e, span); return e; }
        public static T Gap<T>(this T e, double left = 0, double top = 0, double right = 0, double bottom = 0) where T : FrameworkElement { e.Margin = new Thickness(left, top, right, bottom); return e; }
        public static T Dock<T>(this T e, Dock d) where T : UIElement { DockPanel.SetDock(e, d); return e; }
        public static T In<T>(this T e, Panel p) where T : UIElement { p.Children.Add(e); return e; }
        public static StackPanel Stack(bool across, params UIElement[] all) { var s = new StackPanel { Orientation = across ? Orientation.Horizontal : Orientation.Vertical }; foreach (var e in all) s.Children.Add(e); return s; }

        static readonly Dictionary<string, string> english = new Dictionary<string, string> {
            { "更新情報", "Site updates" }, { "駅前繁華街", "Station downtown" }, { "海浜公園街", "Seaside park" }, { "学園街", "School town" }, { "山の温泉街", "Mountain hot springs" } };
        static string English(Channel c) { string e; return english.TryGetValue(c.Name, out e) ? e : null; }
        public static string Title(Channel c) { var e = English(c); return Text.Clean(c.Name) + (e != null ? " (" + e + ")" : ""); }
        public static string Detail(Channel c)
        {
            return string.Join(", ", new[] { English(c), c.Live ? c.Users + " here" : null, c.Live && c.Wanted && !c.Joined ? "joining…" : null, c.NoPost ? "read-only" : null }.Where(x => x != null));
        }
    }

    /// <summary>Speech bubbles down the page: the main character on the left, the partner on the right.</summary>
    class Bubbles : Panel
    {
        const double Between = 5;
        public Bubbles(IEnumerable<Line> rows)
        {
            foreach (var r in rows)
            {
                var name = r.Who == 0 ? "Main character" : "Partner";
                var words = new TextBox { Text = r.Text, FontSize = 14 };
                words.SetResourceReference(FrameworkElement.StyleProperty, "Said");
                AutomationProperties.SetName(words, name);
                var b = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(9, 6, 9, 7), Child = words, Tag = r.Who, ToolTip = name + ", face " + r.Face };
                ToolTipService.SetInitialShowDelay(b, 900);
                b.SetResourceReference(Border.BackgroundProperty, r.Who == 0 ? "MainTint" : "PartnerTint");
                if (SystemParameters.HighContrast) { b.BorderThickness = new Thickness(1); b.SetResourceReference(Border.BorderBrushProperty, "Edge"); }
                Children.Add(b);
            }
        }
        public IEnumerable<string> Words { get { return Children.Cast<Border>().Select(b => ((TextBox)b.Child).Text); } }
        protected override Size MeasureOverride(Size s)
        {
            double wide = double.IsInfinity(s.Width) ? 600 : s.Width, tall = 0;
            foreach (UIElement e in Children) { e.Measure(new Size(wide * 0.88, double.PositiveInfinity)); tall += e.DesiredSize.Height + Between; }
            return new Size(wide, tall);
        }
        protected override Size ArrangeOverride(Size s)
        {
            double y = 0;
            foreach (Border e in Children)
            {
                var d = e.DesiredSize;
                e.Arrange(new Rect((int)e.Tag == 0 ? 0 : s.Width - d.Width, y, d.Width, d.Height));
                y += d.Height + Between;
            }
            return s;
        }
    }

    enum Act { Play, Reply, Copy, Edit, Vote, Agree, Link }

    /// <summary>One message, with everything you can do to it.</summary>
    class Card : Border
    {
        public readonly Message Message;
        public readonly List<Button> Left = new List<Button>(), Right = new List<Button>(), Links = new List<Button>();
        public readonly TextBlock Head;
        readonly Bubbles bubbles;

        public Card(Message m, Action<Message, Act, string> act)
        {
            Message = m;
            Head = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 7) };
            Action<string, bool, string> add = (s, bold, gap) =>
            {
                var r = new Run((Head.Inlines.Count == 0 ? "" : gap) + s) { FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal };
                r.SetResourceReference(TextElement.ForegroundProperty, bold ? "Text" : "Soft");
                Head.Inlines.Add(r);
            };
            add(m.When.ToString("t"), false, "");
            if (m.Kind == "notice") add("Notice from Bottle's admins", true, "   ");
            if (m.Kind == "sent") add("You", true, "   ");
            if (m.Channel != "") add(m.Channel, false, "   ");
            if (m.Ghost != "") { add("for", false, "   "); add(m.Ghost, true, " "); }
            if (m.Kind == "sent" && m.People != null) add("sent to " + m.People, false, "   ");
            if (m.Watch) add("Mentions a flagged word", true, "   ");

            var all = new StackPanel();
            all.Children.Add(Head);
            bubbles = new Bubbles(m.Rows.Count > 0 ? m.Rows : m.Text != "" ? new List<Line> { new Line(0, 0, m.Text) } : new List<Line>());
            all.Children.Add(bubbles);
            if (m.Note != "") all.Children.Add(Ui.Label(m.Note, 12, true, "Text", true).Gap(0, 2, 0, 4));
            foreach (var u in m.Links)
            {
                var address = u;
                var b = Ui.Button(Text.Clean(address), () => act(m, Act.Link, address), "\uE71B", true, null, 12);
                b.HorizontalAlignment = HorizontalAlignment.Left;
                b.SetResourceReference(Control.ForegroundProperty, "Accent");
                Links.Add(b);
                all.Children.Add(b.Gap(-8));
            }
            if (m.Script != "") Left.Add(Ui.Button("Play", () => act(m, Act.Play, null), "\uE768", true, null, 12));
            if (m.Kind == "message") Left.Add(Ui.Button("Reply", () => act(m, Act.Reply, null), "\uE97A", true, null, 12));
            if (m.Script != "") Left.Add(Ui.Button("Copy Script", () => act(m, Act.Copy, null), "\uE8C8", true, null, 12));
            if (m.Kind == "sent") Left.Add(Ui.Button("Edit Again", () => act(m, Act.Edit, null), "\uE70F", true, null, 12));
            if (m.Kind != "notice" && !string.IsNullOrEmpty(m.Mid))
            {
                Func<string, int, string> count = (s, n) => n == 0 ? s : s + " " + n;
                Button v = null, a = null;
                v = Ui.Button(count(m.Voted ? "Voted" : "Vote", m.Votes), () => { v.IsEnabled = false; act(m, Act.Vote, null); }, m.Voted ? "\uE735" : "\uE734", true, "For a message you enjoyed", 12);
                a = Ui.Button(count(m.Agreed ? "Agreed" : "Agree", m.Agrees), () => { a.IsEnabled = false; act(m, Act.Agree, null); }, "\uE8E1", true, "A lighter “me too”", 12);
                v.IsEnabled = !m.Voted; a.IsEnabled = !m.Agreed;
                Right.Add(v); Right.Add(a);
            }
            if (Left.Count + Right.Count > 0)
            {
                var foot = new DockPanel { Margin = new Thickness(-8, 1, -8, -4), LastChildFill = true };
                Ui.Stack(true, Right.ToArray()).Dock(Dock.Right).In(foot);
                var left = new WrapPanel();
                foreach (var b in Left) left.Children.Add(b);
                foot.Children.Add(left);
                all.Children.Add(foot);
            }
            Child = all;
            CornerRadius = new CornerRadius(8);
            Padding = new Thickness(13, 9, 13, 9);
            Margin = new Thickness(14, 4, 14, 4);
            BorderThickness = new Thickness(m.Kind == "notice" ? 2 : 1);
            SetResourceReference(BackgroundProperty, m.Watch ? "Flagged" : "Card");
            SetResourceReference(BorderBrushProperty, m.Kind == "sent" ? "Accent" : m.Kind == "notice" ? "Notice" : "Edge");
            // Clicking text to select it mustn't scroll the list, but moving between buttons with Tab should.
            AddHandler(RequestBringIntoViewEvent, new RequestBringIntoViewEventHandler((o, e) => { if (e.TargetObject is TextBox) e.Handled = true; }));
        }
        /// <summary>Everything written on it. For the tests.</summary>
        public string Words { get { return string.Concat(Head.Inlines.OfType<Run>().Select(r => r.Text)) + "\n" + string.Join("\n", bubbles.Words.Concat(new[] { Message.Note }).Concat(Links.Concat(Left).Concat(Right).Select(Ui.Title))); } }
    }

    enum Keep { AsIs, End, Place }

    /// <summary>The messages, oldest first, staying at the newest one unless you've scrolled up.</summary>
    class MessageList : Grid
    {
        const int Most = 250, Fewer = 150;              // after days of messages, the oldest leave the window (never the log)
        public readonly SortedDictionary<long, Message> Items = new SortedDictionary<long, Message>();
        public readonly ScrollViewer Scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Visible, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = true, FocusVisualStyle = null };
        readonly StackPanel page = new StackPanel { Margin = new Thickness(0, 6, 0, 8) };
        readonly Dictionary<string, UIElement> made = new Dictionary<string, UIElement>();
        List<string> rows = new List<string>();
        public readonly TextBlock Empty = Ui.Label("", 13, false, "Soft", true);
        public bool More;
        public Action<Message, Act, string> Did = (m, a, s) => { };
        public Action Older = () => { };
        bool stuck = true;
        readonly DispatcherTimer settle = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };

        public MessageList()
        {
            // Wrapping every message again is slow, so while the window is being resized it waits for a pause.
            Action fit = () => { settle.Stop(); page.Width = Math.Max(300, ActualWidth - 14); };
            page.HorizontalAlignment = HorizontalAlignment.Left;
            settle.Tick += (o, e) => fit();
            SizeChanged += (o, e) => { if (!e.WidthChanged) return; if (double.IsNaN(page.Width)) fit(); else { settle.Stop(); settle.Start(); } };
            SetResourceReference(BackgroundProperty, "Page");
            Scroll.Content = page;
            Children.Add(Scroll);
            Empty.TextAlignment = TextAlignment.Center;
            Empty.HorizontalAlignment = HorizontalAlignment.Center;
            Empty.MaxWidth = 340;
            Children.Add(Empty);
            AutomationProperties.SetName(Scroll, "Messages");
            Scroll.ScrollChanged += (o, e) =>
            {
                if (e.OriginalSource != Scroll) return;
                if (e.ExtentHeightChange == 0 && e.ViewportHeightChange == 0) stuck = AtEnd;
                else if (stuck) Scroll.ScrollToEnd();
            };
        }
        public bool AtEnd { get { return Scroll.VerticalOffset >= Scroll.ScrollableHeight - 60; } }
        public IEnumerable<Card> Cards { get { return page.Children.OfType<Card>(); } }

        public void Replace(IEnumerable<Message> list) { Items.Clear(); made.Clear(); rows.Clear(); page.Children.Clear(); foreach (var m in list) Items[m.Id] = m; }
        public void Put(Message m) { Items[m.Id] = m; made.Remove("m" + m.Id); }

        UIElement Make(string key)
        {
            UIElement e;
            if (made.TryGetValue(key, out e)) return e;
            if (key == "older") { var b = Ui.Button("Show Older Messages", () => Older()); b.HorizontalAlignment = HorizontalAlignment.Center; e = b.Gap(0, 8, 0, 6); }
            else if (key[0] == 'd') { var l = Ui.Label(key.Substring(1), 12, true, "Soft"); l.HorizontalAlignment = HorizontalAlignment.Center; e = l.Gap(14, 9, 14, 5); }
            else
            {
                var m = Items[long.Parse(key.Substring(1))];
                if (m.Kind == "event") { var l = Ui.Label(m.When.ToString("t") + "   " + m.Text, 12, false, "Soft", true); l.TextAlignment = TextAlignment.Center; e = l.Gap(24, 5, 24, 5); }
                else e = new Card(m, (x, a, s) => Did(x, a, s));
            }
            return made[key] = e;
        }

        /// <summary>Shows the current items. Only what changed is drawn again, so any selected text stays selected.</summary>
        public void Show(Keep keep = Keep.AsIs)
        {
            bool stick = keep == Keep.End || keep == Keep.AsIs && stuck;
            if (stick && Items.Count > Most) { foreach (var id in Items.Keys.Take(Items.Count - Fewer).ToList()) { Items.Remove(id); made.Remove("m" + id); } More = true; }
            double fromEnd = Scroll.ExtentHeight - Scroll.VerticalOffset;
            var now = new List<string>();
            if (More) now.Add("older");
            var day = "";
            foreach (var m in Items.Values)
            {
                var d = m.When.ToString("D");
                if (d != day) { now.Add("d" + d); day = d; }
                now.Add("m" + m.Id);
            }
            if (now.Count >= rows.Count && now.Take(rows.Count).SequenceEqual(rows))
            {
                for (int i = 0; i < now.Count; i++)
                {
                    var e = Make(now[i]);
                    if (i >= page.Children.Count) page.Children.Add(e);
                    else if (page.Children[i] != e) { page.Children.RemoveAt(i); page.Children.Insert(i, e); }
                }
            }
            else
            {
                page.Children.Clear();
                foreach (var k in now) page.Children.Add(Make(k));
            }
            rows = now;
            Empty.Visibility = Items.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
            if (stick) { stuck = true; Scroll.ScrollToEnd(); }          // and again if the size changes, in ScrollChanged
            else if (keep == Keep.Place) { Scroll.UpdateLayout(); Scroll.ScrollToVerticalOffset(Math.Max(0, Scroll.ExtentHeight - fromEnd)); }
        }
    }

    /// <summary>A plain text box that grows with what's typed. Nothing is "corrected", since Bottle's scripts must stay exactly as written.</summary>
    class WritingBox : TextBox
    {
        public WritingBox(string name, double least, double most, string hint = "", bool code = false)
        {
            SetResourceReference(StyleProperty, typeof(TextBox));
            MinHeight = least; MaxHeight = most;
            AcceptsReturn = true;                       // but not Tab, which moves on, as in a form
            TextWrapping = TextWrapping.Wrap;
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            Tag = hint;
            if (code) SetResourceReference(FontFamilyProperty, "Code");
            AutomationProperties.SetName(this, name);
        }
        public string Written { get { return Text.Replace("\r\n", "\n"); } set { Text = value; } }
    }

    /// <summary>A short message over the window that goes away by itself.</summary>
    class Toast : Border
    {
        readonly TextBlock words = Ui.Label("", 13, false, "Text", true);
        readonly DispatcherTimer timer = new DispatcherTimer();
        public string Words { get { return words.Text; } }
        public Toast()
        {
            words.TextAlignment = TextAlignment.Center;
            words.MaxWidth = 420;
            AutomationProperties.SetLiveSetting(words, AutomationLiveSetting.Assertive);
            Child = words;
            CornerRadius = new CornerRadius(8); Padding = new Thickness(16, 9, 16, 10); BorderThickness = new Thickness(1);
            HorizontalAlignment = HorizontalAlignment.Center; VerticalAlignment = VerticalAlignment.Top; Margin = new Thickness(12);
            SetResourceReference(BackgroundProperty, "Popup"); SetResourceReference(BorderBrushProperty, "Edge");
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 14, ShadowDepth = 2, Opacity = 0.25 };
            IsHitTestVisible = false;
            Visibility = Visibility.Collapsed;
            timer.Tick += (o, e) => { timer.Stop(); Visibility = Visibility.Collapsed; };
        }
        public void Say(string s)
        {
            words.Text = s;
            Visibility = Visibility.Visible;
            var peer = System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(words);
            if (peer != null) peer.RaiseAutomationEvent(System.Windows.Automation.Peers.AutomationEvents.LiveRegionChanged);
            timer.Stop();
            timer.Interval = TimeSpan.FromSeconds(2.5 + s.Length * 0.045);
            timer.Start();
        }
    }

    /// <summary>A question over a window. The window check answers these itself.</summary>
    class Question
    {
        public string Title, Text, Yes, No, Other;      // No is null when there's nothing to decide; Other is a third answer, if there is one
        public Action Otherwise;                        // what Other does
        public bool Risky;                              // Enter must not say yes by accident
        public UIElement Extra;
    }
    class QuestionWindow : Window
    {
        public readonly Button Yes, No, Other;
        public bool ChoseOther;
        public QuestionWindow(Question q)
        {
            Theme.Set(this);
            Title = "Pigeon";
            SizeToContent = SizeToContent.WidthAndHeight;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            var words = new StackPanel { Margin = new Thickness(24, 20, 24, 20), Width = 400 };
            Ui.Label(q.Title, 18, true, "Text", true).In(words);
            Ui.Label(q.Text, 13, false, "Text", true).Gap(0, 10).In(words);
            if (q.Extra != null) words.Children.Add(new ScrollViewer { Content = q.Extra, MaxHeight = 240, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 14, 0, 0) });
            Yes = Ui.Button(q.Yes, () => { DialogResult = true; });
            No = Ui.Button(q.No ?? "", () => { DialogResult = false; });
            No.IsCancel = true;
            if (q.No == null) { No.Visibility = Visibility.Collapsed; Yes.IsCancel = true; }
            if (!q.Risky) { Yes.IsDefault = true; Yes.SetResourceReference(StyleProperty, "Main"); }
            Other = Ui.Button(q.Other ?? "", () => { ChoseOther = true; DialogResult = false; });
            if (q.Other == null) Other.Visibility = Visibility.Collapsed;
            foreach (var b in new[] { Yes, No, Other }) b.MinWidth = 110;
            var foot = Ui.Stack(true, Yes, Other.Gap(8), No.Gap(8));
            foot.HorizontalAlignment = HorizontalAlignment.Right;
            var strip = new Border { Child = foot, Padding = new Thickness(24, 16, 24, 16) };
            strip.SetResourceReference(Border.BackgroundProperty, "Window");
            var top = new Border { Child = words };
            top.SetResourceReference(Border.BackgroundProperty, "Card");
            Content = Ui.Stack(false, top, Ui.Rule(), strip);
            Loaded += (o, e) => (q.Risky ? No : Yes).Focus();
        }
    }
}
