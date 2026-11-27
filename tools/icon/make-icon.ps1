# Draws the OPS Bar icon (black tile, bracket corners, a solid "status" square and OPS) at each size and packs a PNG-based .ico.
param([string]$out = "opsbar.ico")
Add-Type -AssemblyName System.Drawing
$sizes = 256, 64, 48, 32, 24, 16
$pngs = @()
foreach ($s in $sizes) {
  $b = New-Object System.Drawing.Bitmap $s, $s; $g = [System.Drawing.Graphics]::FromImage($b)
  $g.SmoothingMode = 'AntiAlias'; $g.TextRenderingHint = 'AntiAliasGridFit'; $g.Clear([System.Drawing.Color]::Transparent)
  $r = [Math]::Max(1, [int]($s * 0.12))
  $path = New-Object System.Drawing.Drawing2D.GraphicsPath
  $path.AddArc(0, 0, 2*$r, 2*$r, 180, 90); $path.AddArc($s-2*$r-1, 0, 2*$r, 2*$r, 270, 90); $path.AddArc($s-2*$r-1, $s-2*$r-1, 2*$r, 2*$r, 0, 90); $path.AddArc(0, $s-2*$r-1, 2*$r, 2*$r, 90, 90); $path.CloseFigure()
  $g.FillPath((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 8, 8, 8))), $path)
  $g.DrawPath((New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 70, 70, 70)), ([Math]::Max(1, $s/64))), $path)
  $white = [System.Drawing.Color]::FromArgb(255, 240, 240, 240)
  $pw = [Math]::Max(1.0, $s / 24.0); $pen = New-Object System.Drawing.Pen $white, $pw
  $m = $s * 0.16; $L = $s * 0.18
  if ($s -ge 24) {   # bracket corners (HUD frame)
    $g.DrawLines($pen, [System.Drawing.PointF[]]@((New-Object System.Drawing.PointF $m, ($m+$L)), (New-Object System.Drawing.PointF $m, $m), (New-Object System.Drawing.PointF ($m+$L), $m)))
    $g.DrawLines($pen, [System.Drawing.PointF[]]@((New-Object System.Drawing.PointF ($s-$m-$L), ($s-$m)), (New-Object System.Drawing.PointF ($s-$m), ($s-$m)), (New-Object System.Drawing.PointF ($s-$m), ($s-$m-$L))))
  }
  if ($s -ge 32) {
    $fs = $s * 0.27; $font = New-Object System.Drawing.Font 'Consolas', $fs, ([System.Drawing.FontStyle]::Bold), ([System.Drawing.GraphicsUnit]::Pixel)
    $sq = $s * 0.13; $g.FillRectangle((New-Object System.Drawing.SolidBrush $white), [float]($s*0.22), [float]($s*0.5 - $sq/2), [float]$sq, [float]$sq)
    $sf = New-Object System.Drawing.StringFormat; $sf.LineAlignment = 'Center'
    $g.DrawString('OPS', $font, (New-Object System.Drawing.SolidBrush $white), (New-Object System.Drawing.RectangleF ([float]($s*0.38)), 0, ([float]($s*0.62)), ([float]$s)), $sf)
  } else {   # tiny sizes: just the bold status square
    $sq = [Math]::Round($s * 0.42); $o = [Math]::Round(($s - $sq) / 2); $g.FillRectangle((New-Object System.Drawing.SolidBrush $white), $o, $o, $sq, $sq)
  }
  $g.Dispose(); $ms = New-Object System.IO.MemoryStream; $b.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png); $pngs += ,($ms.ToArray()); $b.Save("$out.$s.png")
}
$fsOut = [System.IO.File]::Create($out); $w = New-Object System.IO.BinaryWriter $fsOut
$w.Write([UInt16]0); $w.Write([UInt16]1); $w.Write([UInt16]$sizes.Count)
$off = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) { $s = $sizes[$i]; $d = if ($s -ge 256) { 0 } else { $s }
  $w.Write([byte]$d); $w.Write([byte]$d); $w.Write([byte]0); $w.Write([byte]0); $w.Write([UInt16]1); $w.Write([UInt16]32); $w.Write([UInt32]$pngs[$i].Length); $w.Write([UInt32]$off); $off += $pngs[$i].Length }
foreach ($p in $pngs) { $w.Write($p) }
$w.Close(); "wrote $out"
