// Starts the core and the window, and looks after what concerns the PC itself: the tray icon, notifications,
// the taskbar, staying awake, and there being only one Pigeon.
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using Microsoft.Win32;

[assembly: AssemblyTitle("Pigeon")]                // the name Windows shows on notifications
[assembly: AssemblyProduct("Pigeon")]
[assembly: AssemblyDescription("An unofficial client for SSTP Bottle")]
[assembly: AssemblyCopyright("MIT license")]
[assembly: AssemblyVersion(Pigeon.Edition.Version + ".0.0")]
[assembly: TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]

namespace Pigeon
{
    /// <summary>The icon near the clock, and the notifications that come from it.</summary>
    sealed class Tray : IDisposable
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct Data
        {
            public int Size; public IntPtr Window; public int Id, Flags, Message; public IntPtr Icon;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
            public int State, StateMask;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
            public int Version;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Title;
            public int InfoFlags; public Guid Item; public IntPtr BalloonIcon;
        }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern bool Shell_NotifyIconW(int what, ref Data d);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr LoadImageW(IntPtr module, IntPtr name, int type, int w, int h, int flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int RegisterWindowMessageW(string name);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr w);
        [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandleW(string name);
        const int Add = 0, Modify = 1, Delete = 2, Mine = 0x8001;
        readonly HwndSource window;
        readonly int restarted = RegisterWindowMessageW("TaskbarCreated");
        readonly IntPtr small, large;
        string tip = "Pigeon";
        public Action Clicked = () => { }, NoteClicked = () => { };
        public ContextMenu Menu;

        public Tray()
        {
            var me = GetModuleHandleW(null);
            small = LoadImageW(me, (IntPtr)32512, 1, GetSystemMetrics(49), GetSystemMetrics(50), 0);
            large = LoadImageW(me, (IntPtr)32512, 1, GetSystemMetrics(11), GetSystemMetrics(12), 0);
            window = new HwndSource(new HwndSourceParameters("Pigeon tray") { Width = 0, Height = 0, WindowStyle = 0 });
            window.AddHook(Hook);
            Send(Add, 7);
        }
        void Send(int what, int flags, string title = "", string info = "")
        {
            var d = new Data { Size = Marshal.SizeOf(typeof(Data)), Window = window.Handle, Id = 1, Flags = flags, Message = Mine, Icon = small, Tip = Text.Cut(tip, 127), Info = Text.Cut(info, 255), Title = Text.Cut(title, 63), InfoFlags = 4 | 0x10 | 0x20, BalloonIcon = large };
            Shell_NotifyIconW(what, ref d);             // 4: our icon, 0x10: no sound (Pigeon plays its own if you want one), 0x20: a large icon
        }
        public string Tip { set { if (value != tip) { tip = value; Send(Modify, 4); } } }
        public void Note(string title, string info) { Send(Modify, 0x10, title, info == "" ? " " : info); }
        public void ClearNote() { Send(Modify, 0x10); }
        IntPtr Hook(IntPtr h, int message, IntPtr w, IntPtr l, ref bool handled)
        {
            if (message == restarted) Send(Add, 7);     // Explorer started again, so the icon is gone
            if (message != Mine) return IntPtr.Zero;
            switch ((int)l)
            {
                case 0x202: Clicked(); break;           // left button up
                case 0x205:                             // right button up
                    SetForegroundWindow(h);             // or the menu wouldn't close when you click elsewhere
                    Menu.IsOpen = true;
                    break;
                case 0x405: NoteClicked(); break;
            }
            return IntPtr.Zero;
        }
        public void Dispose() { Send(Delete, 0); window.Dispose(); }
    }

    static class App
    {
        [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint flags);
        [DllImport("user32.dll")] static extern bool FlashWindowEx(ref Flash f);
        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int process);
        [StructLayout(LayoutKind.Sequential)] struct Flash { public int Size; public IntPtr Window; public int Flags, Count, Timeout; }

        public static void Browse(string address)
        {
            if (!address.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !address.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return;
            try { using (Process.Start(new ProcessStartInfo(address) { UseShellExecute = true })) { } }
            catch (System.ComponentModel.Win32Exception) { MessageBox.Show("Windows couldn't open your browser.", "Pigeon"); }
        }

        public static string ReadManual() { using (var s = new StreamReader(Theme.Resource("MANUAL.md"), Encoding.UTF8)) return s.ReadToEnd(); }

        /// <summary>The count on the taskbar button.</summary>
        static ImageSource Badge(int n)
        {
            var v = new DrawingVisual();
            using (var d = v.RenderOpen())
            {
                d.DrawEllipse(new SolidColorBrush(Color.FromRgb(196, 43, 28)), null, new Point(16, 16), 16, 16);
                var t = new FormattedText(n > 99 ? "99" : n.ToString(), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), 20, Brushes.White, 1);
                d.DrawText(t, new Point(16 - t.Width / 2, 16 - t.Height / 2));
            }
            var b = new RenderTargetBitmap(32, 32, 96, 96, PixelFormats.Pbgra32);
            b.Render(v);
            b.Freeze();
            return b;
        }

        static MainWindow window;
        static Core core;
        static Tray tray;
        static ManualWindow manual;
        static bool quitting, saidStillHere, active;
        static int unseen;
        static string noteOpens = "all";

        [STAThread]
        static void Main()
        {
            bool first;
            using (var only = new Mutex(true, @"Local\Pigeon for SSTP Bottle", out first))
            using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Pigeon for SSTP Bottle: show"))
            {
                if (!first) { AllowSetForegroundWindow(-1); show.Set(); return; }       // it's already running, so bring it forward
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                Theme.Load();
                var folders = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string folder = Path.Combine(folders, "Pigeon"), old = Path.Combine(folders, "Jug");        // the app's first name
                Mutex jug;
                if (!Directory.Exists(folder) && Directory.Exists(old) && Mutex.TryOpenExisting(@"Local\Jug for SSTP Bottle", out jug))
                {
                    MessageBox.Show("Jug is now called Pigeon, and it's still running. To bring over your ID, settings and log, right-click Jug's icon near the clock, choose Exit and Disconnect, then open Pigeon again.", "Pigeon", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                window = new MainWindow();
                try
                {
                    IdStore.TakeOver(old, folder);
                    core = new Core(folder, window);
                }
                catch (Exception e)
                {
                    if (!(e is IOException || e is UnauthorizedAccessException)) throw;
                    MessageBox.Show("Pigeon couldn't open its folder or log: " + e.Message, "Pigeon", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }
                window.Use(core);
                core.Start();
                window.Quit = Quit;
                window.Help = Help;
                window.Changed = Changed;
                window.Arrived = Arrived;
                window.TaskbarItemInfo = new TaskbarItemInfo();
                window.Closing += (o, e) =>
                {
                    if (quitting) return;
                    e.Cancel = true;                    // closing it keeps receiving; the icon near the clock brings it back
                    window.Flush();
                    if (window.Settings.IsVisible) window.Settings.Close();
                    window.Hide();
                    if (!saidStillHere) { saidStillHere = true; noteOpens = "all"; tray.Note("Pigeon is still running", "Click its icon near the clock to bring it back. To quit, right-click the icon."); }
                };
                MakeTray();
                app.Activated += (o, e) => { active = true; Seen(); };
                app.Deactivated += (o, e) => active = false;
                app.SessionEnding += (o, e) => { window.Flush(); core.Settle(); };
                SystemEvents.PowerModeChanged += (o, e) => { if (e.Mode == PowerModes.Resume) core.Woke(); };
                var waiting = new Thread(() => { while (true) { show.WaitOne(); app.Dispatcher.BeginInvoke((Action)(() => window.Reveal())); } }) { IsBackground = true };
                waiting.Start();
                window.Show();
                core.Hello();
                app.Run();
                only.ReleaseMutex();
            }
            core.Stop();                                // a message being sent may still finish
            Environment.Exit(0);
        }

        static void Quit()
        {
            if (quitting) return;
            quitting = true;
            window.Flush();
            SetThreadExecutionState(0x80000000);
            tray.Dispose();
            window.Settings.Quitting = true;
            Application.Current.Shutdown();
        }

        static void MakeTray()
        {
            tray = new Tray { Clicked = () => window.Reveal(), NoteClicked = () => window.Open(noteOpens) };
            Func<string, Action, MenuItem> item = (name, act) => { var i = new MenuItem { Header = name }; i.Click += (o, e) => act(); return i; };
            var m = new ContextMenu { Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
            m.Items.Add(item("_Open Pigeon", () => window.Reveal()));
            m.Items.Add(item("_Settings…", () => window.OpenSettings()));
            m.Items.Add(new Separator());
            m.Items.Add(item("E_xit and Disconnect", Quit));
            tray.Menu = m;
        }

        static void Help()
        {
            if (manual == null) { manual = new ManualWindow(ReadManual()); manual.Closed += (o, e) => manual = null; }
            manual.Show();
            manual.Activate();
        }

        /// <summary>The status or the settings changed.</summary>
        static void Changed()
        {
            var s = window.Status.Name;
            bool live = s == "on" || s == "connecting" || s == "waiting";
            SetThreadExecutionState(live && window.Options != null && window.Options.Awake ? 0x80000001 : 0x80000000);       // the screen may still turn off
            Tell();
        }
        static void Tell() { tray.Tip = window.Title + (unseen > 0 ? "\n" + unseen + " flagged" : ""); }

        static void Seen()
        {
            if (unseen == 0) return;
            unseen = 0;
            window.TaskbarItemInfo.Overlay = null;
            tray.ClearNote();
            Tell();
        }

        /// <summary>A message just arrived. Flagged ones and notices ask for attention.</summary>
        static void Arrived(Message m)
        {
            bool official = m.Kind == "notice";
            if (!m.Watch && !official || window.Options == null) return;
            if (window.Options.Sound) System.Media.SystemSounds.Asterisk.Play();
            if (active) return;
            unseen++;
            window.TaskbarItemInfo.Overlay = Badge(unseen);
            var f = new Flash { Size = Marshal.SizeOf(typeof(Flash)), Window = new WindowInteropHelper(window).Handle, Flags = 2 | 12 };      // the taskbar button, until you look
            FlashWindowEx(ref f);
            Tell();
            if (!window.Options.Notify) return;
            noteOpens = official ? "all" : "watch";
            tray.Note(official ? "Notice from Bottle's admins" : "Flagged message" + (m.Channel != "" ? " in " + m.Channel : ""), m.Text);
        }
    }
}
