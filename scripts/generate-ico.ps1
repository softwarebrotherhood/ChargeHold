Add-Type -AssemblyName System.Drawing

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$srcImage = Join-Path $scriptDir "..\docs\assets\icon.png"
$destIco = Join-Path $scriptDir "..\src\ChargeHold.UI\Resources\app.ico"
$installerIco = Join-Path $scriptDir "..\installer\app.ico"

if (-not (Test-Path $srcImage)) {
    throw "Source icon not found at $srcImage"
}

$bmp = [System.Drawing.Image]::FromFile($srcImage)

# Multi-resolution Windows icon sizes (16..64 + 128/256)
$sizes = @(16, 24, 32, 48, 64, 128, 256)
$streams = @()

foreach ($s in $sizes) {
    $resized = New-Object System.Drawing.Bitmap($s, $s, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($resized)
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)
    $g.DrawImage($bmp, 0, 0, $s, $s)
    $g.Dispose()

    $ms = New-Object System.IO.MemoryStream
    $resized.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $resized.Dispose()
    $streams += $ms
}

$bmp.Dispose()

$fs = [System.IO.File]::Create($destIco)
$bw = New-Object System.IO.BinaryWriter($fs)

$bw.Write([UInt16]0)
$bw.Write([UInt16]1)
$bw.Write([UInt16]$sizes.Count)

$offset = 6 + ($sizes.Count * 16)
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]
    $w = if ($s -ge 256) { 0 } else { [byte]$s }
    $h = if ($s -ge 256) { 0 } else { [byte]$s }
    $data = $streams[$i].ToArray()

    $bw.Write([byte]$w)
    $bw.Write([byte]$h)
    $bw.Write([byte]0)
    $bw.Write([byte]0)
    $bw.Write([UInt16]1)
    $bw.Write([UInt16]32)
    $bw.Write([UInt32]$data.Length)
    $bw.Write([UInt32]$offset)
    $offset += $data.Length
}

for ($i = 0; $i -lt $sizes.Count; $i++) {
    $bw.Write($streams[$i].ToArray())
    $streams[$i].Dispose()
}

$bw.Flush()
$bw.Close()
$fs.Close()

Copy-Item $destIco $installerIco -Force
Write-Host "Successfully generated multi-res app.ico at: $destIco"
