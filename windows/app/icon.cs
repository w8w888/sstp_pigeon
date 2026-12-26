// Makes hato.ico, the app's icon, from ../../pigeon.jpg, the picture the Mac version uses too. Only needed if you change the picture:
//   build.bat icon
using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

static class IconMaker
{
    static BitmapSource picture;
    static readonly Int32Rect head = new Int32Rect(296, 8, 272, 272);       // all that can be made out when it's tiny

    /// <summary>The picture with rounded corners, or just the head for the small sizes.</summary>
    static BitmapSource Draw(int px)
    {
        const int Fine = 4;                                         // drawn larger, then averaged, so the edges and feathers stay clean
        int big = px * Fine;
        var v = new DrawingVisual();
        var from = px < 40 ? new CroppedBitmap(picture, head) : picture;
        var brush = new ImageBrush(from) { Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality);
        RenderOptions.SetBitmapScalingMode(v, BitmapScalingMode.HighQuality);
        using (var d = v.RenderOpen()) d.DrawRoundedRectangle(brush, null, new Rect(0, 0, big, big), big * 0.2, big * 0.2);
        var b = new RenderTargetBitmap(big, big, 96, 96, PixelFormats.Pbgra32);
        b.Render(v);
        var all = new byte[big * big * 4];
        b.CopyPixels(all, big * 4, 0);
        var o = new byte[px * px * 4];
        for (int y = 0; y < px; y++)
            for (int x = 0; x < px; x++)
                for (int c = 0; c < 4; c++)
                {
                    int sum = 0;
                    for (int j = 0; j < Fine; j++) for (int i = 0; i < Fine; i++) sum += all[((y * Fine + j) * big + x * Fine + i) * 4 + c];
                    o[(y * px + x) * 4 + c] = (byte)((sum + Fine * Fine / 2) / (Fine * Fine));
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
        picture = BitmapFrame.Create(new Uri(Path.GetFullPath(args[0])), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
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
