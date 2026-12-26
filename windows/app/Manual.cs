// The manual's window. It shows MANUAL.md, the same file people read on GitHub, with its sections down the side.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace Pigeon
{
    class ManualWindow : Window
    {
        public readonly ListBox Sections = new ListBox { Padding = new Thickness(8), Width = 220 };
        public readonly RichTextBox Page = new RichTextBox { IsReadOnly = true, IsDocumentEnabled = true, BorderThickness = new Thickness(0), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(26, 14, 26, 20) };
        public readonly TextBox Search = new TextBox { Tag = "Search the manual", Margin = new Thickness(16, 12, 16, 4) };
        readonly List<Paragraph> heads = new List<Paragraph>();
        bool following;

        public ManualWindow(string source)
        {
            Theme.Set(this);
            Title = "Pigeon Manual";
            Width = 880; Height = 680; MinWidth = 680; MinHeight = 420;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Page.SetResourceReference(BackgroundProperty, "Page");
            Page.SetResourceReference(ForegroundProperty, "Text");
            Page.SetResourceReference(System.Windows.Controls.Primitives.TextBoxBase.SelectionBrushProperty, "Accent");
            Page.SetResourceReference(ContextMenuProperty, "ReadMenu");
            Page.IsInactiveSelectionHighlightEnabled = true;        // so what a search finds shows while you're typing in the box
            AutomationProperties.SetName(Page, "Manual");
            AutomationProperties.SetName(Sections, "Sections");
            AutomationProperties.SetName(Search, "Search the manual");
            var all = new DockPanel();
            var side = new DockPanel();
            Search.Dock(Dock.Top).In(side);
            Sections.In(side);
            side.Dock(Dock.Left).In(all);
            Page.In(all);
            Content = all;
            Page.Document = Draw(source);
            foreach (var h in heads) Sections.Items.Add(new ListBoxItem { Content = Ui.Label(Plain(h)) });
            Sections.SelectedIndex = 0;
            Sections.SelectionChanged += (o, e) => { if (!following) Jump(Sections.SelectedIndex); };
            Page.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((o, e) => Follow()));
            Search.TextChanged += (o, e) => Find(false);
            Search.PreviewKeyDown += (o, e) => { if (e.Key == Key.Enter) { Find(true); e.Handled = true; } };
            PreviewKeyDown += (o, e) =>
            {
                if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.F) { Search.Focus(); Search.SelectAll(); e.Handled = true; }
                if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.W || e.Key == Key.Escape) { Close(); e.Handled = true; }
            };
        }
        static string Plain(TextElement e) { return new TextRange(e.ContentStart, e.ContentEnd).Text; }
        public string Words { get { return Plain2(Page.Document); } }
        static string Plain2(FlowDocument d) { return new TextRange(d.ContentStart, d.ContentEnd).Text; }

        static readonly Regex pieces = new Regex(@"\*\*(?<bold>.+?)\*\*|`(?<code>[^`]+)`|\[(?<name>[^\]]+)\]\((?<link>[^)]+)\)|(?<text>(?:\\[^\w\s]|[^*`\[\\]|[*\[\\])+?(?=\*\*|`|\[|$))");
        /// <summary>Just the Markdown the manual uses: headings, paragraphs, two kinds of list, bold, code and links.</summary>
        FlowDocument Draw(string source)
        {
            var doc = new FlowDocument { PagePadding = new Thickness(0), FontSize = 14, LineHeight = 21, TextAlignment = TextAlignment.Left };
            doc.SetResourceReference(FlowDocument.FontFamilyProperty, "Words");
            doc.SetResourceReference(FlowDocument.ForegroundProperty, "Text");
            foreach (var raw in source.Split('\n'))
            {
                var l = raw.TrimEnd('\r');
                if (l == "") continue;
                var p = new Paragraph { Margin = new Thickness(0, 0, 0, 10) };
                var number = Regex.Match(l, @"^([0-9]+)\. (.*)$");
                if (l.StartsWith("## ")) { l = l.Substring(3); p.FontSize = 21; p.LineHeight = 28; p.FontWeight = FontWeights.SemiBold; p.Margin = new Thickness(0, 20, 0, 8); heads.Add(p); }
                else if (l.StartsWith("# ")) { l = l.Substring(2); p.FontSize = 28; p.LineHeight = 36; p.FontWeight = FontWeights.SemiBold; }
                else if (l.StartsWith("- ") || number.Success)
                {
                    p.Margin = new Thickness(24, 0, 0, 6); p.TextIndent = -20;
                    var mark = new Run(number.Success ? number.Groups[1].Value + ".  " : "•   ");
                    mark.SetResourceReference(TextElement.ForegroundProperty, "Soft");
                    p.Inlines.Add(mark);
                    l = number.Success ? number.Groups[2].Value : l.Substring(2);
                }
                Write(p.Inlines, l);
                doc.Blocks.Add(p);
            }
            return doc;
        }
        static void Write(InlineCollection to, string s)
        {
            foreach (Match m in pieces.Matches(s))
                if (m.Groups["bold"].Success) { var b = new Span { FontWeight = FontWeights.SemiBold }; Write(b.Inlines, m.Groups["bold"].Value); to.Add(b); }
                else if (m.Groups["code"].Success) { var r = new Run(m.Groups["code"].Value) { FontSize = 13 }; r.SetResourceReference(TextElement.FontFamilyProperty, "Code"); to.Add(r); }
                else if (m.Groups["link"].Success)
                {
                    var address = m.Groups["link"].Value;
                    var h = new Hyperlink(new Run(m.Groups["name"].Value)) { NavigateUri = new Uri(address), ToolTip = address };
                    h.SetResourceReference(TextElement.ForegroundProperty, "Accent");
                    h.RequestNavigate += (o, e) => App.Browse(address);
                    to.Add(h);
                }
                else to.Add(new Run(m.Groups["text"].Value));
        }

        double Y(int i) { return heads[i].ContentStart.GetCharacterRect(LogicalDirection.Forward).Top + Page.VerticalOffset; }
        public void Jump(int i)
        {
            if (i < 0) return;
            following = true;
            Page.ScrollToVerticalOffset(i == 0 ? 0 : Y(i) - 16);
            Page.UpdateLayout();
            following = false;
        }
        /// <summary>Keeps the section you're reading marked down the side.</summary>
        void Follow()
        {
            if (following || heads.Count == 0 || !IsLoaded) return;
            int i = Enumerable.Range(0, heads.Count).LastOrDefault(n => Y(n) <= Page.VerticalOffset + 60);
            if (i == Sections.SelectedIndex) return;
            following = true;
            Sections.SelectedIndex = i;
            Sections.ScrollIntoView(Sections.SelectedItem);
            following = false;
        }

        /// <summary>Selects the next place these words appear, going round to the top at the end.</summary>
        public void Find(bool next)
        {
            var words = Search.Text.Trim();
            if (words == "") { Page.Selection.Select(Page.Document.ContentStart, Page.Document.ContentStart); return; }
            var text = new StringBuilder();
            var starts = new List<KeyValuePair<int, TextPointer>>();        // where each run of text starts, in the text so far
            for (var p = Page.Document.ContentStart; p != null; p = p.GetNextContextPosition(LogicalDirection.Forward))
            {
                var kind = p.GetPointerContext(LogicalDirection.Forward);
                if (kind == TextPointerContext.Text) { starts.Add(new KeyValuePair<int, TextPointer>(text.Length, p)); text.Append(p.GetTextInRun(LogicalDirection.Forward)); }
                else if (kind == TextPointerContext.ElementEnd && p.Parent is Paragraph) text.Append('\n');
            }
            Func<int, TextPointer> at = i => { var s = starts.Last(x => x.Key <= i); return s.Value.GetPositionAtOffset(i - s.Key); };
            int from = 0;
            if (!Page.Selection.IsEmpty)
                foreach (var s in starts)
                    if (s.Value.CompareTo(Page.Selection.Start) <= 0) from = s.Key + s.Value.GetOffsetToPosition(Page.Selection.Start) + (next ? 1 : 0);
            var all = text.ToString();
            int found = from < all.Length ? all.IndexOf(words, from, StringComparison.CurrentCultureIgnoreCase) : -1;
            if (found < 0) found = all.IndexOf(words, StringComparison.CurrentCultureIgnoreCase);
            if (found < 0) return;
            Page.Selection.Select(at(found), at(found + words.Length));
            Page.ScrollToVerticalOffset(Page.VerticalOffset + Page.Selection.Start.GetCharacterRect(LogicalDirection.Forward).Top - Page.ActualHeight / 3);
        }
    }
}
