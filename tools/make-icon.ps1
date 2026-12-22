param(
    [string]$OutDir = (Join-Path $PSScriptRoot '..\assets')
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$sizes = @(256, 128, 64, 48, 32, 24, 20, 16)
$tempDir = Join-Path $env:TEMP ("zhongyi_icon_" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $tempDir | Out-Null

function New-RoundedRectPath([System.Drawing.RectangleF]$rect, [single]$radius) {
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = [single]($radius * 2)
    $path.AddArc($rect.X, $rect.Y, $d, $d, 180, 90)
    $path.AddArc($rect.Right - $d, $rect.Y, $d, $d, 270, 90)
    $path.AddArc($rect.Right - $d, $rect.Bottom - $d, $d, $d, 0, 90)
    $path.AddArc($rect.X, $rect.Bottom - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

function New-IconPng([int]$size, [string]$path) {
    $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::AntiAlias
    $g.Clear([System.Drawing.Color]::Transparent)

    $margin = [single]([Math]::Max(1.0, $size * 0.055))
    $rect = New-Object System.Drawing.RectangleF($margin, $margin, ($size - 2 * $margin), ($size - 2 * $margin))
    $radius = [single]($rect.Width * 0.225)
    $shape = New-RoundedRectPath $rect $radius

    $colorA = [System.Drawing.Color]::FromArgb(255, 0x2F, 0x6B, 0xFF)
    $colorB = [System.Drawing.Color]::FromArgb(255, 0x10, 0xA8, 0xC6)
    $gradient = New-Object System.Drawing.Drawing2D.LinearGradientBrush($rect, $colorA, $colorB, [single]45.0)
    $g.FillPath($gradient, $shape)

    # Soft highlight across the upper half.
    $g.SetClip($shape)
    $highlightRect = New-Object System.Drawing.RectangleF($rect.X, $rect.Y, $rect.Width, $rect.Height * 0.62)
    $highlight = New-Object System.Drawing.Drawing2D.LinearGradientBrush($highlightRect, [System.Drawing.Color]::FromArgb(44, 255, 255, 255), [System.Drawing.Color]::FromArgb(0, 255, 255, 255), [single]90.0)
    $g.FillRectangle($highlight, $highlightRect)
    $g.ResetClip()

    # Thin glass border.
    $borderPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(62, 255, 255, 255), [single]([Math]::Max(1.0, $size * 0.018)))
    $borderPen.Alignment = [System.Drawing.Drawing2D.PenAlignment]::Inset
    $g.DrawPath($borderPen, $shape)

    # Typographic glyph, centered by its actual outline bounds.
    $glyphChar = [string][char]0x8BD1
    $family = New-Object System.Drawing.FontFamily('Microsoft YaHei UI')
    $glyph = New-Object System.Drawing.Drawing2D.GraphicsPath
    $em = [single]($size * 0.62)
    $format = [System.Drawing.StringFormat]::GenericTypographic.Clone()
    try {
        $glyph.AddString($glyphChar, $family, [int][System.Drawing.FontStyle]::Bold, $em, (New-Object System.Drawing.PointF(0, 0)), $format)
    }
    catch {
        $glyph.Reset()
        $glyph.AddString($glyphChar, $family, [int][System.Drawing.FontStyle]::Regular, $em, (New-Object System.Drawing.PointF(0, 0)), $format)
    }
    $bounds = $glyph.GetBounds()
    $targetX = [single]($rect.X + ($rect.Width - $bounds.Width) / 2 - $bounds.X)
    $targetY = [single]($rect.Y + ($rect.Height - $bounds.Height) / 2 - $bounds.Y)
    $move = New-Object System.Drawing.Drawing2D.Matrix
    $move.Translate($targetX, $targetY)
    $glyph.Transform($move)

    $shadowGlyph = $glyph.Clone()
    $shadowMove = New-Object System.Drawing.Drawing2D.Matrix
    $shadowMove.Translate(0, [single]([Math]::Max(0.5, $size * 0.022)))
    $shadowGlyph.Transform($shadowMove)
    $shadowBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(45, 0, 20, 60))
    $g.FillPath($shadowBrush, $shadowGlyph)
    $glyphBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::White)
    $g.FillPath($glyphBrush, $glyph)

    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)

    $glyphBrush.Dispose()
    $shadowBrush.Dispose()
    $shadowMove.Dispose()
    $shadowGlyph.Dispose()
    $move.Dispose()
    $format.Dispose()
    $glyph.Dispose()
    $family.Dispose()
    $borderPen.Dispose()
    $highlight.Dispose()
    $gradient.Dispose()
    $shape.Dispose()
    $g.Dispose()
    $bmp.Dispose()
}

try {
    foreach ($size in $sizes) {
        New-IconPng -size $size -path (Join-Path $tempDir "icon_$size.png")
    }
    $script = Join-Path $PSScriptRoot 'build_ico.py'
    python $script $tempDir (Join-Path $OutDir 'app.ico')
    if ($LASTEXITCODE -ne 0) { throw "build_ico.py failed" }

    # Keep a 256px preview next to the icon for README screenshots.
    Copy-Item (Join-Path $tempDir 'icon_256.png') (Join-Path $OutDir 'app-icon.png') -Force
    Copy-Item (Join-Path $tempDir 'icon_32.png') (Join-Path $OutDir 'app-icon-32.png') -Force
}
finally {
    Remove-Item -Recurse -Force $tempDir -ErrorAction SilentlyContinue
}
