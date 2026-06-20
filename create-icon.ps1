Add-Type -AssemblyName System.Drawing
Add-Type -TypeDefinition @'
using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;

public static class IcoBuilder
{
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr handle);

    // Build a multi-size ICO stream from an array of Bitmaps.
    // Each image is stored as a 32-bpp DIB (not PNG) so legacy tools accept it.
    public static void SaveMultiSizeIco(Bitmap[] bitmaps, string path)
    {
        int count = bitmaps.Length;
        byte[][] dibs = new byte[count][];
        for (int i = 0; i < count; i++)
            dibs[i] = ToDib(bitmaps[i]);

        using (var fs = File.Create(path))
        using (var w = new BinaryWriter(fs))
        {
            // ICONDIR
            w.Write((ushort)0);     // reserved
            w.Write((ushort)1);     // type = icon
            w.Write((ushort)count);

            // ICONDIRENTRY
            uint offset = (uint)(6 + count * 16);
            for (int i = 0; i < count; i++)
            {
                int sz = bitmaps[i].Width;
                w.Write((byte)(sz >= 256 ? 0 : sz)); // width
                w.Write((byte)(sz >= 256 ? 0 : sz)); // height
                w.Write((byte)0);      // color count
                w.Write((byte)0);      // reserved
                w.Write((ushort)1);    // planes
                w.Write((ushort)32);   // bit count
                w.Write((uint)dibs[i].Length);
                w.Write(offset);
                offset += (uint)dibs[i].Length;
            }

            // Image data
            for (int i = 0; i < count; i++)
                w.Write(dibs[i]);
        }
    }

    static byte[] ToDib(Bitmap bmp)
    {
        int w = bmp.Width, h = bmp.Height;
        using (var ms = new MemoryStream())
        using (var wr = new BinaryWriter(ms))
        {
            // BITMAPINFOHEADER (40 bytes)
            wr.Write((uint)40);     // biSize
            wr.Write((int)w);       // biWidth
            wr.Write((int)(h * 2)); // biHeight (XOR + AND)
            wr.Write((ushort)1);    // biPlanes
            wr.Write((ushort)32);   // biBitCount
            wr.Write((uint)0);      // biCompression
            wr.Write((uint)0);      // biSizeImage
            wr.Write((int)0);       // biXPelsPerMeter
            wr.Write((int)0);       // biYPelsPerMeter
            wr.Write((uint)0);      // biClrUsed
            wr.Write((uint)0);      // biClrImportant

            // XOR (color) data — BGRA, bottom-up
            var rect = new System.Drawing.Rectangle(0, 0, w, h);
            var data = bmp.LockBits(rect,
                System.Drawing.Imaging.ImageLockMode.ReadOnly,
                System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            try
            {
                byte[] row = new byte[w * 4];
                for (int y = h - 1; y >= 0; y--)
                {
                    IntPtr ptr = IntPtr.Add(data.Scan0, y * data.Stride);
                    Marshal.Copy(ptr, row, 0, row.Length);
                    wr.Write(row);
                }
            }
            finally { bmp.UnlockBits(data); }

            // AND mask (all zeros = use alpha channel), padded to DWORD per row
            int maskRowBytes = ((w + 31) / 32) * 4;
            byte[] maskRow = new byte[maskRowBytes];
            for (int y = 0; y < h; y++)
                wr.Write(maskRow);

            return ms.ToArray();
        }
    }
}
'@ -ReferencedAssemblies System.Drawing

# ── Draw Tux at a given size ──────────────────────────────────────────────────
function New-TuxBitmap([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g   = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode     = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.Clear([System.Drawing.Color]::Transparent)

    $s = $size / 48.0

    $brBlack  = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(25, 25, 25))
    $brWhite  = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::White)
    $brOrange = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(255, 140, 0))
    $brYellow = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(255, 200, 50))
    $brSkin   = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(240, 240, 240))

    function E($br, $x, $y, $w, $h) {
        $g.FillEllipse($br, [int]($x*$s), [int]($y*$s), [int]($w*$s), [int]($h*$s))
    }

    E $brBlack   4  12  40  33   # body
    E $brBlack  10   1  28  26   # head
    E $brSkin   11  20  26  22   # belly
    E $brSkin   14   6  20  16   # face
    E $brBlack  15   8   5   6   # left eye
    E $brBlack  28   8   5   6   # right eye
    E $brWhite  16   9   2   2   # left highlight
    E $brWhite  29   9   2   2   # right highlight

    $pts = @(                                           # beak
        [System.Drawing.PointF]::new([int](18*$s), [int](16*$s)),
        [System.Drawing.PointF]::new([int](30*$s), [int](16*$s)),
        [System.Drawing.PointF]::new([int](24*$s), [int](22*$s))
    )
    $g.FillPolygon($brOrange, $pts)

    $lw = New-Object System.Drawing.Drawing2D.GraphicsPath  # left wing
    $lw.AddArc([int](2*$s), [int](16*$s), [int](10*$s), [int](22*$s), 180, 180)
    $lw.CloseFigure(); $g.FillPath($brBlack, $lw)

    $rw = New-Object System.Drawing.Drawing2D.GraphicsPath  # right wing
    $rw.AddArc([int](36*$s), [int](16*$s), [int](10*$s), [int](22*$s), 0, 180)
    $rw.CloseFigure(); $g.FillPath($brBlack, $rw)

    E $brOrange  8  42  14   5   # left foot
    E $brOrange 26  42  14   5   # right foot
    E $brYellow  7  43   5   3   # toes
    E $brYellow 13  43   5   3
    E $brYellow 25  43   5   3
    E $brYellow 31  43   5   3

    $g.Dispose()
    foreach ($b in @($brBlack,$brWhite,$brOrange,$brYellow,$brSkin)) { $b.Dispose() }
    $lw.Dispose(); $rw.Dispose()
    return $bmp
}

# ── Generate and save ─────────────────────────────────────────────────────────
Write-Host "Generating Tux icon..." -ForegroundColor Cyan
$sizes  = @(16, 32, 48)
$bitmaps = $sizes | ForEach-Object { Write-Host "  ${_}x${_}"; New-TuxBitmap $_ }
$outPath = Join-Path $PSScriptRoot "tux.ico"
[IcoBuilder]::SaveMultiSizeIco($bitmaps, $outPath)
$bitmaps | ForEach-Object { $_.Dispose() }
Write-Host "Saved: $outPath" -ForegroundColor Green
