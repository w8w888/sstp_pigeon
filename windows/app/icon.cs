// Makes pigeon.ico, the app's icon, from the picture in icon.svg. Only needed if you change the picture:
//   build.bat icon
using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;

static class IconMaker
{
    const int Cells = 26;           // it's pixel art, this many squares across
    static byte[] art;              // one color for each square: blue, green, red, opacity

    static void Read(string svg)
    {
        var v = new DrawingVisual();
        RenderOptions.SetEdgeMode(v, EdgeMode.Aliased);
        using (var d = v.RenderOpen())
        {
            d.PushTransform(new ScaleTransform(Cells / 512.0, Cells / 512.0));
            foreach (var p in XDocument.Load(svg).Descendants().Where(e => e.Name.LocalName == "path"))
                d.DrawGeometry((Brush)new BrushConverter().ConvertFromString((string)p.Attribute("fill") ?? "#000"), null, Geometry.Parse("F1 " + (string)p.Attribute("d")));
        }
        var b = new RenderTargetBitmap(Cells, Cells, 96, 96, PixelFormats.Pbgra32);
        b.Render(v);
        art = new byte[Cells * Cells * 4];
        b.CopyPixels(art, Cells * 4, 0);
    }

    /// <summary>Scales the squares by area, so they stay sharp when large, blend evenly when small, and never show gaps between shapes.</summary>
    static BitmapSource Draw(int px)
    {
        var o = new byte[px * px * 4];
        double one = (double)Cells / px;
        Func<int, int, double> shared = (i, cell) => Math.Max(0, Math.Min((i + 1) * one, cell + 1) - Math.Max(i * one, cell)) / one;
        for (int y = 0; y < px; y++)
            for (int x = 0; x < px; x++)
                for (int c = 0; c < 4; c++)
                {
                    double sum = 0;
                    for (int v = (int)(y * one); v < Cells && v < (y + 1) * one; v++)
                        for (int u = (int)(x * one); u < Cells && u < (x + 1) * one; u++)
                            sum += art[(v * Cells + u) * 4 + c] * shared(x, u) * shared(y, v);
                    o[(y * px + x) * 4 + c] = (byte)Math.Min(255, Math.Round(sum));
                }
        return new FormatConvertedBitmap(BitmapSource.Create(px, px, 96, 96, PixelFormats.Pbgra32, null, o, px * 4), PixelFormats.Bgra32, null, 0);
    }

    /// <summary>One picture as an icon stores it: PNG for the largest, and the older format for the rest.</summary>
    static byte[] Pack(BitmapSource b)
    {
        int n = b.PixelWidth;
        var m = new MemoryStream();
        if (n >= 256) { var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(b)); e.Save(m); return m.ToArray(); }
        var w = new BinaryWriter(m);
        w.Write(40); w.Write(n); w.Write(n * 2); w.Write((short)1); w.Write((short)32); w.Write(0); w.Write(0); w.Write(0); w.Write(0); w.Write(0); w.Write(0);
        var all = new byte[n * n * 4];
        b.CopyPixels(all, n * 4, 0);
        for (int y = n - 1; y >= 0; y--) w.Write(all, y * n * 4, n * 4);
        w.Write(new byte[(n + 31) / 32 * 4 * n]);                   // the old mask, unused with 32-bit color
        return m.ToArray();
    }

    [STAThread]
    static void Main(string[] args)
    {
        Read(args[0]);
        var sizes = new[] { 16, 20, 24, 32, 40, 48, 64, 128, 256 };
        var pictures = sizes.Select(s => Pack(Draw(s))).ToArray();
        using (var w = new BinaryWriter(File.Create(args[1])))
        {
            w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
            int at = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                w.Write((byte)sizes[i]); w.Write((byte)sizes[i]); w.Write((short)0); w.Write((short)1); w.Write((short)32); w.Write(pictures[i].Length); w.Write(at);
                at += pictures[i].Length;
            }
            foreach (var p in pictures) w.Write(p);
        }
        if (args.Length < 3) return;                                // a sheet of every size, to look at
        var v = new DrawingVisual();
        using (var d = v.RenderOpen()) { d.DrawRectangle(Brushes.White, null, new Rect(0, 0, 700, 270)); d.DrawRectangle(new SolidColorBrush(Color.FromRgb(32, 32, 32)), null, new Rect(0, 270, 700, 270)); foreach (var y in new[] { 8, 278 }) { double x = 8; foreach (var s in sizes) { d.DrawImage(Draw(s), new Rect(x, y, s, s)); x += s + 8; } } }
        var sheet = new RenderTargetBitmap(700, 540, 96, 96, PixelFormats.Pbgra32);
        sheet.Render(v);
        var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(sheet));
        using (var f = File.Create(args[2])) png.Save(f);
    }
}
