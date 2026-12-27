# Rebuilds the logo files from assets\logo-source.webp. Run only when the source changes.
$ErrorActionPreference = 'Stop'
$assets = Join-Path $PSScriptRoot '..\assets' | Resolve-Path
Add-Type -ReferencedAssemblies PresentationCore, WindowsBase, System.Xaml -TypeDefinition @'
using System; using System.Collections.Generic; using System.IO; using System.Windows; using System.Windows.Media; using System.Windows.Media.Imaging;
public static class Logo
{
    // The art sits on black, so brightness is the true transparency. The mask in the source file is ragged and is dropped.
    public static BitmapSource Clean(string file)
    {
        var f = BitmapDecoder.Create(new Uri(file), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        var c = new FormatConvertedBitmap(f, PixelFormats.Bgra32, null, 0); int w = c.PixelWidth, h = c.PixelHeight; var p = new byte[w * h * 4]; c.CopyPixels(p, w * 4, 0);
        for (var i = 0; i < p.Length; i += 4)
        {
            double a = p[i + 3] / 255.0, b = p[i] * a, g = p[i + 1] * a, r = p[i + 2] * a, m = Math.Max(r, Math.Max(g, b));
            var k = Math.Max(0, (m - 10) / 245); if (m < 1) { p[i] = p[i + 1] = p[i + 2] = p[i + 3] = 0; continue; }
            p[i] = (byte)(b / m * 255); p[i + 1] = (byte)(g / m * 255); p[i + 2] = (byte)(r / m * 255); p[i + 3] = (byte)(k * 255);
        }
        var o = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, p, w * 4); o.Freeze(); return o;
    }

    // Keeps only the A and its slash: fades out the ring around it and the lettering below.
    public static BitmapSource MarkOnly(BitmapSource s)
    {
        int w = s.PixelWidth, h = s.PixelHeight; var p = new byte[w * h * 4]; s.CopyPixels(p, w * 4, 0);
        for (var y = 0; y < h; y++) for (var x = 0; x < w; x++)
        {
            var d = Math.Sqrt((x - 755) * (x - 755) + (y - 508) * (y - 508)); var k = Math.Min(1, Math.Max(0, (345 - d) / 15));
            k *= Math.Min(1, Math.Max(0, (x > 600 ? 586 - y : 596 - y) / 6.0)); var i = (y * w + x) * 4 + 3; p[i] = (byte)(p[i] * k);
        }
        var o = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, p, w * 4); o.Freeze(); return o;
    }

    public static BitmapSource Draw(BitmapSource art, Rect crop, int width, int height, double pad, bool disc)
    {
        var v = new DrawingVisual(); RenderOptions.SetBitmapScalingMode(v, BitmapScalingMode.HighQuality);
        using (var d = v.RenderOpen())
        {
            if (disc) d.DrawEllipse(new SolidColorBrush(Color.FromRgb(8, 8, 10)), null, new Point(width / 2.0, height / 2.0), width / 2.0, height / 2.0);
            var s = Math.Min(width * (1 - 2 * pad) / crop.Width, height * (1 - 2 * pad) / crop.Height);
            var part = new CroppedBitmap(art, new Int32Rect((int)crop.X, (int)crop.Y, (int)crop.Width, (int)crop.Height));
            // Halve repeatedly first, so thin lines survive large reductions.
            BitmapSource b = part; while (b.PixelWidth > crop.Width * s * 2) b = new TransformedBitmap(b, new ScaleTransform(.5, .5));
            d.DrawImage(b, new Rect((width - crop.Width * s) / 2, (height - crop.Height * s) / 2, crop.Width * s, crop.Height * s));
        }
        var t = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32); t.Render(v); t.Freeze(); return t;
    }

    public static byte[] Png(BitmapSource b) { var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(b)); using (var m = new MemoryStream()) { e.Save(m); return m.ToArray(); } }

    public static void Ico(string file, IList<byte[]> images, int[] sizes)
    {
        using (var w = new BinaryWriter(File.Create(file)))
        {
            w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length); var at = 6 + 16 * sizes.Length;
            for (var i = 0; i < sizes.Length; i++) { w.Write((byte)(sizes[i] % 256)); w.Write((byte)(sizes[i] % 256)); w.Write((short)0); w.Write((short)1); w.Write((short)32); w.Write(images[i].Length); w.Write(at); at += images[i].Length; }
            foreach (var b in images) w.Write(b);
        }
    }
}
'@
$art = [Logo]::Clean((Join-Path $assets 'logo-source.webp'))
$markArt = [Logo]::MarkOnly($art)
$full = New-Object Windows.Rect 295, 48, 920, 920
$mark = New-Object Windows.Rect 540, 210, 510, 386
[IO.File]::WriteAllBytes("$assets\logo.png", [Logo]::Png([Logo]::Draw($art, $full, 512, 512, 0, $false)))
[IO.File]::WriteAllBytes("$assets\mark.png", [Logo]::Png([Logo]::Draw($markArt, $mark, 256, 194, 0, $false)))
$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$images = New-Object 'Collections.Generic.List[byte[]]'
foreach ($s in $sizes) {
    $b = if ($s -ge 128) { [Logo]::Draw($art, $full, $s, $s, .02, $true) } else { [Logo]::Draw($markArt, $mark, $s, $s, $(if ($s -le 24) { .05 } else { .1 }), $true) }
    $images.Add([Logo]::Png($b))
}
[Logo]::Ico("$assets\apex.ico", $images, $sizes)
# Setup wizard pictures: black background, matching the logo.
foreach ($i in @('wizard-small', 147, 147, $mark, .1, $markArt), @('wizard-large', 410, 797, $full, .06, $art)) {
    $b = [Logo]::Draw($i[5], $i[3], $i[1], $i[2], $i[4], $false)
    $v = New-Object Windows.Media.DrawingVisual; $d = $v.RenderOpen(); $r = New-Object Windows.Rect 0, 0, $i[1], $i[2]
    $d.DrawRectangle([Windows.Media.Brushes]::Black, $null, $r); $d.DrawImage($b, $r); $d.Close()
    $t = New-Object Windows.Media.Imaging.RenderTargetBitmap $i[1], $i[2], 96, 96, ([Windows.Media.PixelFormats]::Pbgra32); $t.Render($v)
    $e = New-Object Windows.Media.Imaging.BmpBitmapEncoder; $e.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create((New-Object Windows.Media.Imaging.FormatConvertedBitmap $t, ([Windows.Media.PixelFormats]::Bgr24), $null, 0)))
    $f = [IO.File]::Create("$assets\$($i[0]).bmp"); $e.Save($f); $f.Close()
}
