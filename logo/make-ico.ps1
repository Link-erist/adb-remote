# Combines renders\<size>.png into app.ico. Sizes below 128 are stored as bitmaps,
# which every part of Windows and .NET can read; larger ones are stored as PNG to save space.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$images = foreach ($s in $sizes) {
    $png = Join-Path $PSScriptRoot "renders\$s.png"
    $m = New-Object IO.MemoryStream
    if ($s -ge 128) {
        $bytes = [IO.File]::ReadAllBytes($png); $m.Write($bytes, 0, $bytes.Length)
    } else {
        $b = New-Object Drawing.Bitmap $png
        if ($b.Width -ne $s -or $b.Height -ne $s) { throw "$png is not ${s}x$s" }
        $w = New-Object IO.BinaryWriter $m
        $w.Write([int]40); $w.Write([int]$s); $w.Write([int]($s * 2))
        $w.Write([int16]1); $w.Write([int16]32)
        foreach ($i in 1..6) { $w.Write([int]0) }
        for ($y = $s - 1; $y -ge 0; $y--) {
            for ($x = 0; $x -lt $s; $x++) { $w.Write([int]$b.GetPixel($x, $y).ToArgb()) }
        }
        # Empty 1-bit mask: transparency comes from the alpha channel.
        $w.Write((New-Object byte[] ([math]::Floor(($s + 31) / 32) * 4 * $s)))
        $w.Flush(); $b.Dispose()
    }
    , $m.ToArray()
}
$out = [IO.File]::Create((Join-Path $PSScriptRoot 'app.ico'))
$w = New-Object IO.BinaryWriter $out
$w.Write([int16]0); $w.Write([int16]1); $w.Write([int16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $d = $sizes[$i] % 256
    $w.Write([byte]$d); $w.Write([byte]$d); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([int16]1); $w.Write([int16]32)
    $w.Write([int]$images[$i].Length); $w.Write([int]$offset)
    $offset += $images[$i].Length
}
foreach ($img in $images) { $w.Write([byte[]]$img) }
$w.Dispose()
