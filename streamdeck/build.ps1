# Builds HalfSnap.streamDeckPlugin (double-click it to install into Stream Deck).
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$root = Split-Path -Parent $here
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$uuid = "com.halfsnap.controls"
$plugin = Join-Path $here "$uuid.sdPlugin"

if (Test-Path $plugin) { Remove-Item $plugin -Recurse -Force }
New-Item -ItemType Directory -Force "$plugin\imgs\keys", "$plugin\imgs\actions" | Out-Null

# ---------- icons ----------
Add-Type -ReferencedAssemblies System.Drawing @'
using System;
using System.Collections.Generic;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

public static class Icons
{
    static readonly Color Blue = Color.FromArgb(47, 140, 255);
    static readonly Color Teal = Color.FromArgb(31, 199, 160);
    static readonly Color Yellow = Color.FromArgb(255, 196, 0);
    static readonly Color Red = Color.FromArgb(255, 90, 95);
    static readonly Color Frame = Color.FromArgb(150, 160, 180);

    static GraphicsPath Round(RectangleF r, float rad)
    {
        var p = new GraphicsPath();
        float d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    // Draws on a 144x144 design canvas. key=true: dark tile + label; key=false: glyph only.
    public static void Save(string name, string label, int size, bool key, string path)
    {
        using (var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb))
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(Color.Transparent);
            g.ScaleTransform(size / 144f, size / 144f);

            if (key)
            {
                using (var bg = new LinearGradientBrush(new Rectangle(0, 0, 144, 144), Color.FromArgb(34, 38, 48), Color.FromArgb(14, 16, 21), 90f))
                    g.FillRectangle(bg, 0, 0, 144, 144);
            }
            else
            {
                // glyph-only: center the monitor vertically, slightly bigger
                g.TranslateTransform(0, 18);
            }

            Glyph(g, name, key);

            if (key && label != null)
            {
                Color lc = name == "resetall" ? Red
                         : name == "fakefs_on" ? Teal
                         : name == "fakefs_off" ? Color.FromArgb(130, 136, 150)
                         : Color.White;
                using (var f = new Font("Segoe UI", 19f, FontStyle.Bold, GraphicsUnit.Pixel))
                using (var b = new SolidBrush(lc))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    g.DrawString(label, f, b, new RectangleF(0, 100, 144, 34), sf);
            }
            bmp.Save(path, ImageFormat.Png);
        }
    }

    // ---------- The HalfSnap logo (full color, 256 design canvas) ----------
    public static Bitmap Logo(int size)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Color.Transparent);
            g.ScaleTransform(size / 256f, size / 256f);
            bool small = size <= 24;
            Color dark = Color.FromArgb(14, 20, 36);

            // tile
            using (var p = Round(new RectangleF(8, 8, 240, 240), 56))
            {
                using (var br = new LinearGradientBrush(new PointF(0, 8), new PointF(0, 248), Color.FromArgb(44, 64, 108), dark))
                    g.FillPath(br, p);
                if (!small)
                    using (var pen = new Pen(Color.FromArgb(70, 255, 255, 255), 4f)) g.DrawPath(pen, p);
            }

            // monitor
            RectangleF mon = small ? new RectangleF(24, 56, 208, 124) : new RectangleF(30, 62, 196, 98);
            float stroke = small ? 20 : 12;
            float inset = stroke / 2 + (small ? 6 : 9);
            float gap = small ? 12 : 9;
            float mid = (mon.Left + mon.Right) / 2;
            var left = RectangleF.FromLTRB(mon.Left + inset, mon.Top + inset, mid - gap / 2, mon.Bottom - inset);
            var right = RectangleF.FromLTRB(mid + gap / 2, mon.Top + inset, mon.Right - inset, mon.Bottom - inset);
            float hr = small ? 4 : 7;
            using (var br = new LinearGradientBrush(left, Color.FromArgb(92, 178, 255), Color.FromArgb(30, 110, 230), 90f))
            using (var p = Round(left, hr)) g.FillPath(br, p);
            using (var br = new LinearGradientBrush(right, Color.FromArgb(60, 232, 188), Color.FromArgb(14, 168, 130), 90f))
            using (var p = Round(right, hr)) g.FillPath(br, p);
            using (var pen = new Pen(Color.White, stroke))
            using (var p = Round(mon, small ? 14 : 16)) g.DrawPath(pen, p);

            if (!small)
            {
                using (var b = new SolidBrush(Color.White))
                {
                    g.FillRectangle(b, 116, mon.Bottom + stroke / 2 - 1, 24, 16);
                    using (var p = Round(new RectangleF(86, mon.Bottom + stroke / 2 + 14, 84, 12), 6)) g.FillPath(b, p);
                }
            }

            // picture-in-picture box overlapping the corner
            RectangleF pip = small ? RectangleF.FromLTRB(138, 136, 238, 198) : RectangleF.FromLTRB(150, 124, 234, 172);
            using (var pen = new Pen(dark, small ? 14 : 10))
            using (var p = Round(pip, small ? 8 : 10)) g.DrawPath(pen, p);
            using (var br = new LinearGradientBrush(pip, Color.FromArgb(255, 220, 80), Color.FromArgb(255, 168, 0), 90f))
            using (var p = Round(pip, small ? 8 : 10)) g.FillPath(br, p);
        }
        return bmp;
    }

    public static void SaveLogoPng(int size, string path) { using (var b = Logo(size)) b.Save(path, ImageFormat.Png); }

    // Logo on a dark Stream Deck key background.
    public static void SaveLogoKey(int size, string path)
    {
        using (var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb))
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            using (var bg = new LinearGradientBrush(new Rectangle(0, 0, size, size), Color.FromArgb(34, 38, 48), Color.FromArgb(14, 16, 21), 90f))
                g.FillRectangle(bg, 0, 0, size, size);
            int inner = size * 7 / 8;
            using (var logo = Logo(inner)) g.DrawImage(logo, (size - inner) / 2, (size - inner) / 2, inner, inner);
            bmp.Save(path, ImageFormat.Png);
        }
    }

    // Multi-size .ico: classic 32-bit DIB frames for small sizes, PNG for 256.
    public static void SaveIco(string path, int[] sizes)
    {
        var frames = new List<byte[]>();
        foreach (int s in sizes)
        {
            using (var bmp = Logo(s))
            using (var ms = new MemoryStream())
            {
                if (s >= 256) bmp.Save(ms, ImageFormat.Png);
                else
                {
                    var bw = new BinaryWriter(ms);
                    int maskRow = ((s + 31) / 32) * 4;
                    bw.Write(40); bw.Write(s); bw.Write(s * 2); bw.Write((short)1); bw.Write((short)32);
                    bw.Write(0); bw.Write(s * s * 4 + maskRow * s); bw.Write(0); bw.Write(0); bw.Write(0); bw.Write(0);
                    var data = bmp.LockBits(new Rectangle(0, 0, s, s), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                    var row = new byte[s * 4];
                    for (int y = s - 1; y >= 0; y--)
                    {
                        System.Runtime.InteropServices.Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), row, 0, row.Length);
                        bw.Write(row);
                    }
                    bmp.UnlockBits(data);
                    bw.Write(new byte[maskRow * s]);
                    bw.Flush();
                }
                frames.Add(ms.ToArray());
            }
        }
        using (var fs = File.Create(path))
        using (var w = new BinaryWriter(fs))
        {
            w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                int s = sizes[i];
                w.Write((byte)(s >= 256 ? 0 : s)); w.Write((byte)(s >= 256 ? 0 : s));
                w.Write((byte)0); w.Write((byte)0); w.Write((short)1); w.Write((short)32);
                w.Write(frames[i].Length); w.Write(offset);
                offset += frames[i].Length;
            }
            foreach (var f in frames) w.Write(f);
        }
    }

    static RectangleF Mon = new RectangleF(10, 30, 124, 52);

    static void Monitor(Graphics g, Color frame)
    {
        using (var pen = new Pen(frame, 4f))
        using (var path = Round(Mon, 6))
            g.DrawPath(pen, path);
        // stand
        using (var b = new SolidBrush(frame))
            g.FillRectangle(b, 62, 84, 20, 5);
    }

    static void Divider(Graphics g)
    {
        using (var pen = new Pen(Color.FromArgb(120, Frame), 2f) { DashStyle = DashStyle.Dash })
            g.DrawLine(pen, 72, Mon.Top + 4, 72, Mon.Bottom - 4);
    }

    static RectangleF HalfRect(int side)
    {
        float inset = 6;
        float w = Mon.Width / 2 - inset * 1.5f;
        float x = side == 0 ? Mon.Left + inset : 72 + inset / 2;
        return new RectangleF(x, Mon.Top + inset, w, Mon.Height - inset * 2);
    }

    static void FillRound(Graphics g, Color c, RectangleF r, float rad)
    {
        using (var b = new SolidBrush(c))
        using (var p = Round(r, rad))
            g.FillPath(b, p);
    }

    static void Arrow(Graphics g, Color c, PointF from, PointF to, float width)
    {
        using (var pen = new Pen(c, width))
        {
            pen.CustomEndCap = new AdjustableArrowCap(2.6f, 2.6f, true);
            pen.StartCap = LineCap.Round;
            g.DrawLine(pen, from, to);
        }
    }

    static void CircleArrow(Graphics g, Color c, float cx, float cy, float r, float width)
    {
        using (var pen = new Pen(c, width))
        {
            pen.CustomEndCap = new AdjustableArrowCap(2.4f, 2.4f, true);
            pen.StartCap = LineCap.Round;
            g.DrawArc(pen, cx - r, cy - r, r * 2, r * 2, -60, 290);
        }
    }

    static RectangleF PipAt(float cx, float cy, float w)
    {
        float h = w * 9 / 16;
        return new RectangleF(cx - w / 2, cy - h / 2, w, h);
    }

    static void Glyph(Graphics g, string name, bool key)
    {
        switch (name)
        {
            case "left":
            case "right":
            {
                int side = name == "left" ? 0 : 1;
                FillRound(g, Blue, HalfRect(side), 3);
                Monitor(g, Frame); Divider(g);
                var r = HalfRect(side);
                float cy = r.Top + r.Height / 2, cx = r.Left + r.Width / 2;
                Arrow(g, Color.White, new PointF(cx + (side == 0 ? 14 : -14), cy), new PointF(cx + (side == 0 ? -12 : 12), cy), 5);
                break;
            }
            case "fill":
            {
                var r = HalfRect(1);
                FillRound(g, Teal, r, 3);
                Monitor(g, Frame); Divider(g);
                using (var pen = new Pen(Color.White, 4f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    float l = r.Left + 5, t = r.Top + 5, rr = r.Right - 5, b = r.Bottom - 5, k = 9;
                    g.DrawLines(pen, new[] { new PointF(l, t + k), new PointF(l, t), new PointF(l + k, t) });
                    g.DrawLines(pen, new[] { new PointF(rr - k, t), new PointF(rr, t), new PointF(rr, t + k) });
                    g.DrawLines(pen, new[] { new PointF(l, b - k), new PointF(l, b), new PointF(l + k, b) });
                    g.DrawLines(pen, new[] { new PointF(rr - k, b), new PointF(rr, b), new PointF(rr, b - k) });
                }
                break;
            }
            case "restore":
                Monitor(g, Frame);
                CircleArrow(g, Color.White, 72, 56, 15, 5);
                break;
            case "pip":
                Monitor(g, Frame);
                FillRound(g, Yellow, PipAt(108, 66, 34), 3);
                break;
            case "pipleft":
            case "pipright":
            case "piptop":
            case "pipbottom":
            {
                Monitor(g, Frame); Divider(g);
                float px = name == "pipleft" ? 34 : name == "pipright" ? 110 : 72;
                float py = name == "piptop" ? 45 : name == "pipbottom" ? 67 : 56;
                var pr = PipAt(px, py, 30);
                FillRound(g, Yellow, pr, 3);
                PointF a, b;
                if (name == "pipleft") { a = new PointF(96, 56); b = new PointF(58, 56); }
                else if (name == "pipright") { a = new PointF(48, 56); b = new PointF(86, 56); }
                else if (name == "piptop") { a = new PointF(108, 72); b = new PointF(108, 42); }
                else { a = new PointF(108, 40); b = new PointF(108, 70); }
                Arrow(g, Color.White, a, b, 5);
                break;
            }
            case "bigger":
            case "smaller":
            {
                Monitor(g, Frame);
                bool big = name == "bigger";
                var pr = PipAt(72, 56, big ? 58 : 30);
                FillRound(g, Yellow, pr, 3);
                using (var pen = new Pen(Color.FromArgb(30, 30, 30), 5f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    float s = big ? 9 : 6;
                    g.DrawLine(pen, 72 - s, 56, 72 + s, 56);
                    if (big) g.DrawLine(pen, 72, 56 - s, 72, 56 + s);
                }
                break;
            }
            case "opacity":
            {
                // checkerboard behind a translucent PiP
                var area = new RectangleF(Mon.Left + 6, Mon.Top + 6, Mon.Width - 12, Mon.Height - 12);
                using (var b1 = new SolidBrush(Color.FromArgb(70, 76, 90)))
                    for (int y = 0; y < 4; y++)
                        for (int x = 0; x < 14; x++)
                            if ((x + y) % 2 == 0) g.FillRectangle(b1, area.Left + x * area.Width / 14, area.Top + y * area.Height / 4, area.Width / 14, area.Height / 4);
                Monitor(g, Frame);
                FillRound(g, Color.FromArgb(140, Yellow), PipAt(72, 56, 54), 3);
                break;
            }
            case "clickthrough":
            {
                Monitor(g, Frame);
                var pr = PipAt(66, 54, 48);
                using (var pen = new Pen(Yellow, 3f) { DashStyle = DashStyle.Dash })
                    g.DrawRectangle(pen, pr.X, pr.Y, pr.Width, pr.Height);
                // mouse cursor
                var pts = new[] { new PointF(76, 46), new PointF(76, 76), new PointF(83, 69), new PointF(88, 80), new PointF(93, 78), new PointF(88, 67), new PointF(97, 67) };
                using (var b = new SolidBrush(Color.White)) g.FillPolygon(b, pts);
                using (var pen = new Pen(Color.Black, 2f)) g.DrawPolygon(pen, pts);
                break;
            }
            case "fakefs_on":
            case "fakefs_off":
            {
                bool on = name == "fakefs_on";
                Monitor(g, Frame);
                // the app's window, with the "fullscreen" corners kept inside it
                var win = new RectangleF(38, 39, 68, 34);
                FillRound(g, on ? Teal : Color.FromArgb(70, 76, 90), win, 3);
                using (var pen = new Pen(on ? Color.White : Color.FromArgb(150, 156, 170), 4f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    float l = win.Left + 6, t = win.Top + 6, rr = win.Right - 6, b = win.Bottom - 6, k = 8;
                    g.DrawLines(pen, new[] { new PointF(l, t + k), new PointF(l, t), new PointF(l + k, t) });
                    g.DrawLines(pen, new[] { new PointF(rr - k, t), new PointF(rr, t), new PointF(rr, t + k) });
                    g.DrawLines(pen, new[] { new PointF(l, b - k), new PointF(l, b), new PointF(l + k, b) });
                    g.DrawLines(pen, new[] { new PointF(rr - k, b), new PointF(rr, b), new PointF(rr, b - k) });
                }
                if (!on)
                    using (var pen = new Pen(Red, 5f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                        g.DrawLine(pen, 40, 76, 104, 36);
                break;
            }
            case "resetall":
                Monitor(g, Frame);
                CircleArrow(g, Red, 72, 56, 15, 5);
                using (var b = new SolidBrush(Red)) g.FillEllipse(b, 69, 53, 6, 6);
                break;
            case "logo":
            {
                Color w = Color.White;
                using (var pen = new Pen(w, 7f))
                using (var path = Round(new RectangleF(8, 32, 128, 60), 8))
                    g.DrawPath(pen, path);
                using (var pen = new Pen(w, 5f)) g.DrawLine(pen, 72, 36, 72, 88);
                using (var b = new SolidBrush(w)) g.FillRectangle(b, 92, 66, 34, 20);
                break;
            }
        }
    }
}
'@

# ---------- app icon ----------
$ico = Join-Path $root "HalfSnap.ico"
[Icons]::SaveIco($ico, [int[]](16, 20, 24, 32, 40, 48, 64, 128, 256))
[Icons]::SaveLogoPng(512, (Join-Path $root "HalfSnap-logo.png"))

# ---------- compile ----------
# csc chokes on very long paths, so build in a short temp folder and copy.
$tmp = Join-Path ([IO.Path]::GetTempPath()) "hsdeck"
New-Item -ItemType Directory -Force $tmp | Out-Null
Copy-Item "$root\HalfSnap.cs", "$here\HalfSnapDeck.cs", $ico $tmp -Force
Push-Location $tmp
& $csc /nologo /target:winexe /platform:x64 /optimize /out:HalfSnap.exe /win32icon:HalfSnap.ico /resource:HalfSnap.ico,HalfSnap.ico /r:System.Windows.Forms.dll /r:System.Drawing.dll HalfSnap.cs
$code1 = $LASTEXITCODE
& $csc /nologo /target:winexe /platform:x64 /optimize /out:HalfSnapDeck.exe /win32icon:HalfSnap.ico /r:System.Web.Extensions.dll HalfSnapDeck.cs
$code2 = $LASTEXITCODE
Pop-Location
if ($code1) { throw "HalfSnap build failed" }
if ($code2) { throw "Plugin build failed" }
Copy-Item "$tmp\HalfSnap.exe" "$root\HalfSnap.exe" -Force
Copy-Item "$tmp\HalfSnap.exe", "$tmp\HalfSnapDeck.exe" $plugin -Force

# name, label, action title, tooltip
$actions = @(
  @('left',         'LEFT',       'Snap Left Half',          'Snap the active window to the left half'),
  @('right',        'RIGHT',      'Snap Right Half',         'Snap the active window to the right half'),
  @('fill',         'FILL HALF',  'Borderless Fill Half',    'Toggle borderless fullscreen inside the half the window is on'),
  @('restore',      'RESTORE',    'Restore Window',          'Put the active window back how it was'),
  @('pip',          'PiP',        'Picture-in-Picture',      'Toggle picture-in-picture on the active window'),
  @('pipleft',      ([char]0x2190 + ' PiP'), 'PiP Move Left',  'Move the PiP window one spot left'),
  @('pipright',     ('PiP ' + [char]0x2192), 'PiP Move Right', 'Move the PiP window one spot right'),
  @('piptop',       ([char]0x2191 + ' PiP'), 'PiP Move Up',    'Move the PiP window to the top'),
  @('pipbottom',    ([char]0x2193 + ' PiP'), 'PiP Move Down',  'Move the PiP window to the bottom'),
  @('bigger',       'BIGGER',     'PiP Bigger',              'Make the PiP window bigger'),
  @('smaller',      'SMALLER',    'PiP Smaller',             'Make the PiP window smaller'),
  @('opacity',      'OPACITY',    'PiP Opacity',             'Cycle PiP opacity: 100 / 85 / 65 / 45 %'),
  @('clickthrough', 'CLICK-THRU', 'PiP Click-Through',       'Toggle letting the mouse click through the PiP window'),
  @('resetall',     'RESET ALL',  'Reset All Windows',       'Put every window HalfSnap changed back to normal')
)

$iconsOut = Join-Path $root "StreamDeck Key Icons"
New-Item -ItemType Directory -Force $iconsOut | Out-Null

$manifestActions = @()
foreach ($a in $actions) {
  $n = $a[0]
  [Icons]::Save($n, $a[1], 72,  $true,  "$plugin\imgs\keys\$n.png")
  [Icons]::Save($n, $a[1], 144, $true,  "$plugin\imgs\keys\$n@2x.png")
  [Icons]::Save($n, $null, 20,  $false, "$plugin\imgs\actions\$n.png")
  [Icons]::Save($n, $null, 40,  $false, "$plugin\imgs\actions\$n@2x.png")
  Copy-Item "$plugin\imgs\keys\$n@2x.png" "$iconsOut\$n.png"
  $manifestActions += [ordered]@{
    UUID = "$uuid.$n"; Name = $a[2]; Tooltip = $a[3]
    Icon = "imgs/actions/$n"
    States = @([ordered]@{ Image = "imgs/keys/$n"; ShowTitle = $false })
    SupportedInMultiActions = $true
    Controllers = @('Keypad')
  }
}
# Fake Fullscreen: a two-state key (ON / OFF) that the plugin keeps in sync with HalfSnap.
foreach ($st in @(@('fakefs_on', 'FAKE FS ON'), @('fakefs_off', 'FAKE FS OFF'))) {
  [Icons]::Save($st[0], $st[1], 72,  $true, "$plugin\imgs\keys\$($st[0]).png")
  [Icons]::Save($st[0], $st[1], 144, $true, "$plugin\imgs\keys\$($st[0])@2x.png")
  Copy-Item "$plugin\imgs\keys\$($st[0])@2x.png" "$iconsOut\$($st[0]).png"
}
[Icons]::Save('fakefs_on', $null, 20, $false, "$plugin\imgs\actions\fakefs.png")
[Icons]::Save('fakefs_on', $null, 40, $false, "$plugin\imgs\actions\fakefs@2x.png")
$manifestActions += [ordered]@{
  UUID = "$uuid.fakefs"; Name = 'Fake Fullscreen On/Off'
  Tooltip = 'When an app goes fullscreen, keep it inside its window: its half, its PiP box, or the shape it already was'
  Icon = 'imgs/actions/fakefs'
  States = @(
    [ordered]@{ Image = 'imgs/keys/fakefs_on';  ShowTitle = $false },
    [ordered]@{ Image = 'imgs/keys/fakefs_off'; ShowTitle = $false }
  )
  DisableAutomaticStates = $true
  SupportedInMultiActions = $true
  Controllers = @('Keypad')
}

# Plugin icon (shown in Stream Deck's plugin list) uses the full-color logo.
[Icons]::SaveLogoPng(28,  "$plugin\imgs\plugin.png")
[Icons]::SaveLogoPng(56,  "$plugin\imgs\plugin@2x.png")
[Icons]::SaveLogoPng(288, "$plugin\imgs\marketplace.png")
# Category icon in the actions list: Stream Deck expects a plain white glyph.
[Icons]::Save('logo', $null, 28, $false, "$plugin\imgs\category.png")
[Icons]::Save('logo', $null, 56, $false, "$plugin\imgs\category@2x.png")
# A logo key image, e.g. for a folder key that opens your HalfSnap page.
[Icons]::SaveLogoKey(72,  "$plugin\imgs\keys\halfsnap.png")
[Icons]::SaveLogoKey(144, "$plugin\imgs\keys\halfsnap@2x.png")
Copy-Item "$plugin\imgs\keys\halfsnap@2x.png" "$iconsOut\halfsnap.png"

$manifest = [ordered]@{
  Name = 'HalfSnap'
  Version = '1.6.0.0'
  Author = 'HalfSnap'
  Description = 'Split an ultrawide into two fullscreen halves, plus picture-in-picture controls.'
  UUID = $uuid
  Icon = 'imgs/plugin'
  Category = 'HalfSnap'
  CategoryIcon = 'imgs/category'
  CodePath = 'HalfSnapDeck.exe'
  SDKVersion = 2
  OS = @([ordered]@{ Platform = 'windows'; MinimumVersion = '10' })
  Software = [ordered]@{ MinimumVersion = '6.0' }
  Actions = $manifestActions
}
$json = $manifest | ConvertTo-Json -Depth 8
[IO.File]::WriteAllText("$plugin\manifest.json", $json, (New-Object Text.UTF8Encoding $false))

# ---------- package (.streamDeckPlugin is a zip of the .sdPlugin folder) ----------
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$out = Join-Path $root "HalfSnap.streamDeckPlugin"
if (Test-Path $out) { Remove-Item $out -Force }
$zip = [IO.Compression.ZipFile]::Open($out, 'Create')
try {
  Get-ChildItem $plugin -Recurse -File | Where-Object Name -ne 'plugin.log' | ForEach-Object {
    $rel = "$uuid.sdPlugin/" + $_.FullName.Substring($plugin.Length + 1).Replace('\', '/')
    [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $_.FullName, $rel) | Out-Null
  }
} finally { $zip.Dispose() }

"Built: $out"
"Icons: $iconsOut"
