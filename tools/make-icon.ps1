# Génère Assets\ZoneShot.ico (plusieurs tailles) et Assets\logo.png.
Add-Type -AssemblyName System.Drawing
$assets = Join-Path $PSScriptRoot "..\Assets"

function New-Logo([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([System.Drawing.Color]::Transparent)

    $r = $size * 0.24; $s = $size - 1
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc(0, 0, $r * 2, $r * 2, 180, 90)
    $path.AddArc($s - $r * 2, 0, $r * 2, $r * 2, 270, 90)
    $path.AddArc($s - $r * 2, $s - $r * 2, $r * 2, $r * 2, 0, 90)
    $path.AddArc(0, $s - $r * 2, $r * 2, $r * 2, 90, 90)
    $path.CloseFigure()
    # Fond graphite (couleur des surfaces de l'interface) avec un fin liseré.
    $brush = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(31, 32, 36))
    $g.FillPath($brush, $path)
    if ($size -ge 24) {
        $edge = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(64, 66, 72)), ([Math]::Max(1, $size / 64))
        $g.DrawPath($edge, $path)
    }

    # Deux équerres de recadrage ambre (couleur d'action de ZoneShot).
    $amber = [System.Drawing.Color]::FromArgb(255, 178, 36)
    $pen = New-Object System.Drawing.Pen $amber, ([Math]::Max(1.5, $size * 0.095))
    $pen.StartCap = 'Square'; $pen.EndCap = 'Square'; $pen.LineJoin = 'Miter'
    $a = $size * 0.27; $b = $size * 0.73; $l = $size * 0.2
    $g.DrawLines($pen, [System.Drawing.PointF[]]@([System.Drawing.PointF]::new($a, $a + $l), [System.Drawing.PointF]::new($a, $a), [System.Drawing.PointF]::new($a + $l, $a)))
    $g.DrawLines($pen, [System.Drawing.PointF[]]@([System.Drawing.PointF]::new($b, $b - $l), [System.Drawing.PointF]::new($b, $b), [System.Drawing.PointF]::new($b - $l, $b)))
    $dot = $size * 0.07
    $g.FillEllipse((New-Object System.Drawing.SolidBrush $amber), $size / 2 - $dot, $size / 2 - $dot, $dot * 2, $dot * 2)
    $g.Dispose()
    return $bmp
}

$sizes = 16, 24, 32, 48, 64, 128, 256
$pngs = foreach ($sz in $sizes) {
    $bmp = New-Logo $sz
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    , $ms.ToArray()
}

$out = New-Object System.IO.MemoryStream
$w = New-Object System.IO.BinaryWriter $out
$w.Write([UInt16]0); $w.Write([UInt16]1); $w.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $sz = $sizes[$i]; $len = $pngs[$i].Length
    $w.Write([byte]($sz % 256)); $w.Write([byte]($sz % 256)); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([UInt16]1); $w.Write([UInt16]32); $w.Write([UInt32]$len); $w.Write([UInt32]$offset)
    $offset += $len
}
foreach ($p in $pngs) { $w.Write($p) }
[System.IO.File]::WriteAllBytes((Join-Path $assets "ZoneShot.ico"), $out.ToArray())

$logo = New-Logo 128
$logo.Save((Join-Path $assets "logo.png"), [System.Drawing.Imaging.ImageFormat]::Png)
$logo.Dispose()
"Icône générée."
