# Gera src\app.ico (16, 24, 32, 48, 64, 128 e 256 px, em PNG dentro do ICO).
# Desenho: fundo escuro arredondado com 4 quadrados coloridos (as 4 contas).
param([string]$Out = (Join-Path $PSScriptRoot '..\src\app.ico'))
Add-Type -AssemblyName System.Drawing

function New-RoundRect([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $p = New-Object Drawing.Drawing2D.GraphicsPath
    $d = 2 * $r
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

$colors = @('#3B82F6', '#EF4444', '#22C55E', '#EAB308')
$sizes = 16, 24, 32, 48, 64, 128, 256
$pngs = @()
foreach ($s in $sizes) {
    $bmp = New-Object Drawing.Bitmap $s, $s
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([Drawing.Color]::Transparent)
    $bg = New-RoundRect 0 0 $s $s ($s * 0.22)
    $g.FillPath((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(32, 33, 36))), $bg)
    $pad = $s * 0.17; $gap = [Math]::Max(1, $s * 0.07)
    $cell = ($s - 2 * $pad - $gap) / 2
    for ($i = 0; $i -lt 4; $i++) {
        $cx = $pad + ($i % 2) * ($cell + $gap)
        $cy = $pad + [Math]::Floor($i / 2) * ($cell + $gap)
        $rr = New-RoundRect $cx $cy $cell $cell ([Math]::Max(1, $cell * 0.25))
        $g.FillPath((New-Object Drawing.SolidBrush ([Drawing.ColorTranslator]::FromHtml($colors[$i]))), $rr)
    }
    $g.Dispose()
    $ms = New-Object IO.MemoryStream
    if ($s -ge 256) {
        # 256 px: PNG dentro do ICO (padrão do Windows para o tamanho grande)
        $bmp.Save($ms, [Drawing.Imaging.ImageFormat]::Png)
    } else {
        # Tamanhos pequenos: DIB 32 bits clássico (BGRA de baixo para cima + máscara AND), compatível com tudo
        $bw = New-Object IO.BinaryWriter $ms
        $bw.Write([UInt32]40); $bw.Write([Int32]$s); $bw.Write([Int32]($s * 2))
        $bw.Write([UInt16]1); $bw.Write([UInt16]32); $bw.Write([UInt32]0)
        $bw.Write([UInt32]($s * $s * 4)); $bw.Write([Int32]0); $bw.Write([Int32]0); $bw.Write([UInt32]0); $bw.Write([UInt32]0)
        for ($y = $s - 1; $y -ge 0; $y--) {
            for ($x = 0; $x -lt $s; $x++) {
                $c = $bmp.GetPixel($x, $y)
                $bw.Write([byte]$c.B); $bw.Write([byte]$c.G); $bw.Write([byte]$c.R); $bw.Write([byte]$c.A)
            }
        }
        $maskRow = [Math]::Ceiling($s / 32) * 4
        $bw.Write((New-Object byte[] ($maskRow * $s)))
        $bw.Flush()
    }
    $pngs += , $ms.ToArray()
    $bmp.Dispose()
}

$fs = [IO.File]::Create($Out)
$w = New-Object IO.BinaryWriter $fs
$w.Write([UInt16]0); $w.Write([UInt16]1); $w.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $dim = if ($s -ge 256) { 0 } else { $s }
    $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([UInt16]1); $w.Write([UInt16]32)
    $w.Write([UInt32]$pngs[$i].Length); $w.Write([UInt32]$offset)
    $offset += $pngs[$i].Length
}
foreach ($p in $pngs) { $w.Write($p) }
$w.Close()
"Icone gerado: $Out"
