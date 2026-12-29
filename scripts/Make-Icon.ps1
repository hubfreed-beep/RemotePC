$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$dest = Join-Path $PSScriptRoot '..\src\RemotePC\RemotePC.ico'
$w = [IO.BinaryWriter]::new([IO.File]::Create($dest))
$sizes = 16,24,32,48,64,128,256
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Length)
$offset = 6+16*$sizes.Length
$images = @()
foreach($n in $sizes){
  $bmp = [Drawing.Bitmap]::new($n,$n)
  $g=[Drawing.Graphics]::FromImage($bmp)
  $g.SmoothingMode='AntiAlias'
  $g.ScaleTransform($n/64.0,$n/64.0)
  $box=[Drawing.Drawing2D.GraphicsPath]::new()
  $box.AddArc(1,1,28,28,180,90); $box.AddArc(35,1,28,28,270,90)
  $box.AddArc(35,35,28,28,0,90); $box.AddArc(1,35,28,28,90,90); $box.CloseFigure()
  $g.FillPath([Drawing.SolidBrush]::new([Drawing.ColorTranslator]::FromHtml('#51E6C0')),$box)
  $p=[Drawing.Pen]::new([Drawing.ColorTranslator]::FromHtml('#0C252A'),4.5)
  $p.LineJoin='Round';$p.StartCap='Round';$p.EndCap='Round'
  $g.DrawRectangle($p,12,15,40,29)
  $g.DrawLine($p,26,51,38,51)
  $g.DrawLine($p,26,35,38,24)
  $g.DrawLine($p,28,24,38,24)
  $g.DrawLine($p,38,24,38,34)
  $stream=[IO.MemoryStream]::new()
  $bmp.Save($stream,[Drawing.Imaging.ImageFormat]::Png)
  $images+=,$stream.ToArray()
  $w.Write([byte]($n%256));$w.Write([byte]($n%256));$w.Write([uint16]0);$w.Write([uint16]1);$w.Write([uint16]32)
  $w.Write([int]$stream.Length); $w.Write([int]$offset); $offset+=$stream.Length
  $stream.Dispose();$box.Dispose();$g.Dispose();$bmp.Dispose();$p.Dispose()
}
foreach($data in $images){ $w.Write([byte[]]$data) }
$w.Dispose()
