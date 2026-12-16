$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationCore,WindowsBase
$assets = Join-Path (Split-Path $PSScriptRoot) 'assets'
$avatar = Join-Path $assets 'yostar-logo-write.png'
$visual = [Windows.Media.DrawingVisual]::new()
[Windows.Media.RenderOptions]::SetBitmapScalingMode($visual,[Windows.Media.BitmapScalingMode]::HighQuality)
$draw = $visual.RenderOpen()
$draw.DrawImage([Windows.Media.Imaging.BitmapImage]::new([Uri]$avatar),[Windows.Rect]::new(0,0,256,256))
$draw.Close()
$ico = [IO.BinaryWriter]::new([IO.File]::Create((Join-Path $assets 'app.ico')))
$sizes = @(16,24,32,48,64,128,256)
$ico.Write([uint16]0)
$ico.Write([uint16]1)
$ico.Write([uint16]$sizes.Count)
$offset = 6 + 16*$sizes.Count
$images = @()
foreach ($n in $sizes) {
    $bmp = [Windows.Media.Imaging.RenderTargetBitmap]::new($n,$n,96*$n/256,96*$n/256,[Windows.Media.PixelFormats]::Pbgra32)
    $bmp.Render($visual)
    $enc = [Windows.Media.Imaging.PngBitmapEncoder]::new()
    $enc.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bmp))
    $ms = [IO.MemoryStream]::new()
    $enc.Save($ms)
    $bytes = $ms.ToArray()
    $images += ,$bytes
    if ($n -eq 256) { [IO.File]::WriteAllBytes((Join-Path $assets 'mark.png'),$bytes) }
    $ico.Write([byte]($n%256))
    $ico.Write([byte]($n%256))
    $ico.Write([uint16]0)
    $ico.Write([uint16]1)
    $ico.Write([uint16]32)
    $ico.Write([int]$bytes.Length)
    $ico.Write([int]$offset)
    $offset += $bytes.Length
}
foreach ($bytes in $images) { $ico.Write([byte[]]$bytes) }
$ico.Close()
