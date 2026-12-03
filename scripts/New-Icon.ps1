Add-Type -AssemblyName System.Drawing
$assetRoot = Join-Path (Split-Path $PSScriptRoot -Parent) 'assets'
$entries = @()
foreach ($size in @(16,24,32,48,64,128,256)) {
    $bitmap = [Drawing.Bitmap]::new($size,$size)
    $graphics = [Drawing.Graphics]::FromImage($bitmap)
    $graphics.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $graphics.Clear([Drawing.Color]::Transparent)
    $pen = [Drawing.Pen]::new([Drawing.Color]::FromArgb(16,125,119),[single]($size*0.065))
    $graphics.DrawEllipse($pen,[single]($size*.09),[single]($size*.09),[single]($size*.82),[single]($size*.82))
    $points = [Drawing.PointF[]]::new(10)
    for ($i=0;$i -lt 10;$i++) {
        $radius = if ($i%2 -eq 0) { $size*.32 } else { $size*.145 }
        $angle = -[Math]::PI/2 + $i*[Math]::PI/5
        $points[$i] = [Drawing.PointF]::new([single]($size/2+$radius*[Math]::Cos($angle)),[single]($size/2+$radius*[Math]::Sin($angle)))
    }
    $brush = [Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(16,125,119))
    $graphics.FillPolygon($brush,$points)
    $stream = [IO.MemoryStream]::new(); $bitmap.Save($stream,[Drawing.Imaging.ImageFormat]::Png)
    $entries += ,@($size,$stream.ToArray())
    if ($size -eq 256) { $bitmap.Save((Join-Path $assetRoot 'embroiderer.png'),[Drawing.Imaging.ImageFormat]::Png) }
    $stream.Dispose(); $graphics.Dispose(); $bitmap.Dispose(); $pen.Dispose(); $brush.Dispose()
}
$output = [IO.BinaryWriter]::new([IO.File]::Create((Join-Path $assetRoot 'embroiderer.ico')))
$output.Write([uint16]0);$output.Write([uint16]1);$output.Write([uint16]$entries.Count)
$offset = 6 + 16*$entries.Count
foreach ($entry in $entries) {
    $dimension = if ($entry[0] -eq 256) { 0 } else { $entry[0] }
    $output.Write([byte]$dimension);$output.Write([byte]$dimension);$output.Write([byte]0);$output.Write([byte]0)
    $output.Write([uint16]1);$output.Write([uint16]32);$output.Write([uint32]$entry[1].Length);$output.Write([uint32]$offset)
    $offset += $entry[1].Length
}
foreach ($entry in $entries) { $output.Write([byte[]]$entry[1]) }
$output.Dispose()
