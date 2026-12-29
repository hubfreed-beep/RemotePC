using namespace System.Drawing
using namespace System.Drawing.Drawing2D
using namespace System.Drawing.Imaging

# Run on Windows. Both PNGs are rendered from paths, without source images.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$artDirectory = Join-Path $PSScriptRoot 'app\src\main\res\drawable-nodpi'
[void][System.IO.Directory]::CreateDirectory($artDirectory)
$ink = [ColorTranslator]::FromHtml('#091420')
$mint = [ColorTranslator]::FromHtml('#58E3BB')
$white = [ColorTranslator]::FromHtml('#F1F7FF')

function New-RpcTilePath([float]$x, [float]$y, [float]$width, [float]$height, [float]$radius) {
    $arc = 2 * $radius
    $right = $x + $width - $arc
    $bottom = $y + $height - $arc
    $path = [GraphicsPath]::new()
    $path.AddArc($x, $y, $arc, $arc, 180, 90)
    $path.AddArc($right, $y, $arc, $arc, 270, 90)
    $path.AddArc($right, $bottom, $arc, $arc, 0, 90)
    $path.AddArc($x, $bottom, $arc, $arc, 90, 90)
    $path.CloseFigure()
    return $path
}

function Draw-RpcScreen([Graphics]$canvas, [float]$x, [float]$y, [float]$size) {
    $state = $canvas.Save()
    $tile = New-RpcTilePath 0 0 192 192 46
    $screen = New-RpcTilePath 37 43 118 82 6
    $brush = [SolidBrush]::new($mint)
    $stroke = [Pen]::new($ink, 12)
    try {
        $canvas.TranslateTransform($x, $y)
        $canvas.ScaleTransform(($size / 192), ($size / 192))
        $canvas.FillPath($brush, $tile)
        $stroke.StartCap = $stroke.EndCap = [LineCap]::Round
        $stroke.LineJoin = [LineJoin]::Round
        $canvas.DrawPath($stroke, $screen)
        $canvas.DrawLine($stroke, 77, 149, 115, 149)
        $canvas.DrawLine($stroke, 78, 102, 114, 66)
        $canvas.DrawLines($stroke, [Point[]]@(
            [Point]::new(84, 66), [Point]::new(114, 66), [Point]::new(114, 96)
        ))
    } finally {
        $canvas.Restore($state)
        $stroke.Dispose()
        $brush.Dispose()
        $screen.Dispose()
        $tile.Dispose()
    }
}

function Draw-RpcBanner([Graphics]$canvas) {
    $canvas.Clear($ink)
    $font = [FontFamily]::new('Segoe UI')
    $wordmark = [GraphicsPath]::new()
    $brush = [SolidBrush]::new($white)
    $move = [Matrix]::new()
    $format = [StringFormat]::GenericTypographic
    try {
        $wordmark.AddString('RemotePC TV', $font, [int][FontStyle]::Bold, 31, [PointF]::Empty, $format)
        $bounds = $wordmark.GetBounds()
        $tileSize = 62
        $gap = 15
        $left = (320 - $tileSize - $gap - $bounds.Width) / 2
        Draw-RpcScreen $canvas $left ((180 - $tileSize) / 2) $tileSize
        $move.Translate(($left + $tileSize + $gap - $bounds.X), (90 - $bounds.Height / 2 - $bounds.Y))
        $wordmark.Transform($move)
        $canvas.FillPath($brush, $wordmark)
    } finally {
        $format.Dispose()
        $move.Dispose()
        $brush.Dispose()
        $wordmark.Dispose()
        $font.Dispose()
    }
}

function Export-RpcArt([string]$name, [int]$width, [int]$height, [scriptblock]$draw) {
    $scale = 6
    $surface = [Bitmap]::new(($width * $scale), ($height * $scale), [PixelFormat]::Format32bppPArgb)
    $canvas = [Graphics]::FromImage($surface)
    $output = [Bitmap]::new($width, $height, [PixelFormat]::Format32bppArgb)
    $raster = [Graphics]::FromImage($output)
    $sampling = [ImageAttributes]::new()
    try {
        $canvas.Clear([Color]::Transparent)
        $canvas.SmoothingMode = [SmoothingMode]::AntiAlias
        $canvas.PixelOffsetMode = [PixelOffsetMode]::Half
        $canvas.ScaleTransform($scale, $scale)
        & $draw $canvas
        $canvas.Flush()
        $raster.InterpolationMode = [InterpolationMode]::HighQualityBicubic
        $raster.PixelOffsetMode = [PixelOffsetMode]::Half
        $sampling.SetWrapMode([WrapMode]::TileFlipXY)
        $raster.DrawImage($surface, [Rectangle]::new(0, 0, $width, $height),
            0, 0, $surface.Width, $surface.Height, [GraphicsUnit]::Pixel, $sampling)
        $output.Save((Join-Path $artDirectory $name), [ImageFormat]::Png)
    } finally {
        $sampling.Dispose()
        $raster.Dispose()
        $output.Dispose()
        $canvas.Dispose()
        $surface.Dispose()
    }
}

Export-RpcArt 'rpc_tv_icon.png' 192 192 { param($g) Draw-RpcScreen $g 0 0 192 }
Export-RpcArt 'rpc_tv_banner.png' 320 180 { param($g) Draw-RpcBanner $g }
