// Colors that follow Windows: light or dark, your accent color, and high contrast.
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Pigeon
{
    static class Theme
    {
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr w, int what, ref int value, int size);
        static readonly ResourceDictionary colors = new ResourceDictionary();
        public static bool Dark { get; private set; }

        public static System.IO.Stream Resource(string name) { return Assembly.GetExecutingAssembly().GetManifestResourceStream(name); }
        public static ImageSource Icon { get { using (var s = Resource("pigeon.ico")) return BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad); } }

        public static void Load()
        {
            Follow();
            var all = Application.Current.Resources.MergedDictionaries;
            all.Add(colors);
            using (var s = Resource("Theme.xaml")) all.Add((ResourceDictionary)XamlReader.Load(s));
            SystemEvents.UserPreferenceChanged += (o, e) => Application.Current.Dispatcher.BeginInvoke((Action)Follow);
        }

        /// <summary>Uses whatever Windows is set to now.</summary>
        static void Follow()
        {
            var light = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1);
            var accent = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\DWM", "AccentColor", null);
            var c = accent is int ? Color.FromRgb((byte)(int)accent, (byte)((int)accent >> 8), (byte)((int)accent >> 16)) : Color.FromRgb(0, 103, 192);
            Use(light is int && (int)light == 0, c, SystemParameters.HighContrast);
        }

        static double Light(Color c)
        {
            Func<byte, double> f = b => { double x = b / 255.0; return x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); };
            return 0.2126 * f(c.R) + 0.7152 * f(c.G) + 0.0722 * f(c.B);
        }
        static double Contrast(Color a, Color b) { double x = Light(a), y = Light(b); return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05); }
        static Color Mix(Color a, Color b, double part)
        {
            Func<byte, byte, byte> m = (x, y) => (byte)Math.Round(x + (y - x) * part);
            return Color.FromRgb(m(a.R, b.R), m(a.G, b.G), m(a.B, b.B));
        }

        public static void Use(bool dark, Color accent, bool contrast = false)
        {
            Dark = contrast ? Light(SystemColors.WindowColor) < 0.2 : dark;
            var card = dark ? Color.FromRgb(0x2b, 0x2b, 0x2b) : Colors.White;
            for (int i = 0; i < 12 && Contrast(accent, card) < 4.5; i++) accent = Mix(accent, dark ? Colors.White : Colors.Black, 0.12);     // links and marks must stay readable
            Action<string, string, string, Color> set = (name, l, d, system) =>
            {
                var b = new SolidColorBrush(contrast ? system : (Color)ColorConverter.ConvertFromString(dark ? d : l));
                b.Freeze();
                colors[name] = b;
            };
            Func<double, string> tint = part => Color.FromArgb((byte)(part * 255), accent.R, accent.G, accent.B).ToString();
            Color back = SystemColors.WindowColor, text = SystemColors.WindowTextColor, mark = SystemColors.HighlightColor, onMark = SystemColors.HighlightTextColor;
            set("Window", "#F3F3F3", "#202020", back);
            set("Page", "#F9F9F9", "#272727", back);
            set("Card", "#FFFFFF", "#2F2F2F", back);
            set("Popup", "#FCFCFC", "#2C2C2C", back);
            set("Field", "#FFFFFF", "#343434", back);
            set("Edge", "#DADADA", "#454545", text);
            set("Text", "#1B1B1B", "#FFFFFF", text);
            set("Soft", "#5C5C5C", "#C5C5C5", text);
            set("Faint", "#6E6E6E", "#A3A3A3", text);
            set("Bar", "#9A9A9A", "#7A7A7A", text);
            set("Hover", "#0D000000", "#14FFFFFF", Color.FromArgb(60, mark.R, mark.G, mark.B));
            set("Press", "#1A000000", "#0AFFFFFF", Color.FromArgb(110, mark.R, mark.G, mark.B));
            set("Picked", "#12000000", "#1CFFFFFF", Color.FromArgb(90, mark.R, mark.G, mark.B));
            set("Chosen", "#FFFFFF", "#454545", Color.FromArgb(90, mark.R, mark.G, mark.B));
            set("Accent", accent.ToString(), accent.ToString(), mark);
            var on = Contrast(accent, Colors.White) >= 4.5 ? "#FFFFFF" : "#000000";
            set("OnAccent", on, on, onMark);
            set("MainTint", tint(0.13), tint(0.26), Colors.Transparent);
            set("PartnerTint", "#26F08A24", "#3DF29B45", Colors.Transparent);
            set("Flagged", "#FFF6D1", "#4A421E", back);
            set("Notice", "#D9730D", "#F2A25C", text);
            set("Red", "#B3261E", "#FF9C94", text);
            set("Orange", "#8A5000", "#FFC57A", text);
            set("Green", "#12853B", "#6CCB5F", text);
            foreach (Window w in Application.Current.Windows) Dress(w);
        }

        /// <summary>Makes the title bar match, where Windows allows it.</summary>
        static void Dress(Window w)
        {
            var h = new WindowInteropHelper(w).Handle;
            int dark = Dark ? 1 : 0;
            if (h != IntPtr.Zero) try { DwmSetWindowAttribute(h, 20, ref dark, 4); } catch (DllNotFoundException) { }
        }
        /// <summary>What every window has in common.</summary>
        public static void Set(Window w)
        {
            w.SetResourceReference(System.Windows.Controls.Control.BackgroundProperty, "Window");
            w.SetResourceReference(System.Windows.Controls.Control.ForegroundProperty, "Text");
            w.SetResourceReference(System.Windows.Controls.Control.FontFamilyProperty, "Words");
            w.FontSize = 13;
            w.UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(w, TextFormattingMode.Display);
            w.Icon = Icon;
            w.SourceInitialized += (o, e) => Dress(w);
        }
    }
}
