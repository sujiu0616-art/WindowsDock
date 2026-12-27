# Renders the WindowsDock icon (art\icon.svg, the single 1024 px artboard) with headless Chrome and writes
# WindowsDock.ico (PNG-compressed frames 16..256 px) and WindowsDock-toast.png (the 256 px image the notification card embeds).
# All outlines come from Core\Squircle.cs and all rim colours from Core\RimStroke.cs (see art\icon.vectorcraft).
param([string]$Chrome = 'C:\Program Files\Google\Chrome\Application\chrome.exe')
$ErrorActionPreference = 'Stop'
$root = Resolve-Path "$PSScriptRoot\.."
$work = Join-Path ([IO.Path]::GetTempPath()) 'windowsdock-icon'
New-Item -ItemType Directory -Force $work | Out-Null
Add-Type -AssemblyName System.Drawing

function Render([string]$Svg, [int]$Size, [string]$Out) {
    $html = Join-Path $work "render-$Size.html"
    $svgUrl = 'file:///' + ((Join-Path $root $Svg) -replace '\\', '/')
    Set-Content $html "<!doctype html><html><head><style>html,body{margin:0;background:transparent}img{display:block;width:${Size}px;height:${Size}px}</style></head><body><img src='$svgUrl'></body></html>" -Encoding utf8
    $oldEap = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    & $Chrome --headless=new --disable-gpu --hide-scrollbars --force-device-scale-factor=1 --default-background-color=00000000 "--window-size=${Size},${Size}" --virtual-time-budget=3000 "--screenshot=${Out}" ("file:///" + ($html -replace '\\', '/')) 2>$null | Out-Null
    $ErrorActionPreference = $oldEap
    if (-not (Test-Path $Out)) { throw "render failed: $Out" }
}

function Scale([string]$Src, [int]$Size) {
    $img = [System.Drawing.Image]::FromFile($Src)
    $bmp = New-Object System.Drawing.Bitmap $Size, $Size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.InterpolationMode = 'HighQualityBicubic'; $g.SmoothingMode = 'HighQuality'; $g.PixelOffsetMode = 'HighQuality'; $g.CompositingQuality = 'HighQuality'
    $g.DrawImage($img, 0, 0, $Size, $Size)
    $g.Dispose(); $img.Dispose()
    return $bmp
}

$master = Join-Path $work 'master-1024.png'
Render 'art\icon.svg' 1024 $master

$sizes = 16, 20, 24, 32, 40, 48, 64, 96, 128, 256
$pngs = foreach ($n in $sizes) {
    $bmp = Scale $master $n
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    , $ms.ToArray()
}

# ICO: header, one directory entry per image, then the PNG data.
$ico = Join-Path $root 'WindowsDock.ico'
$fs = [System.IO.File]::Create($ico)
$w = New-Object System.IO.BinaryWriter $fs
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $n = $sizes[$i]
    $w.Write([byte]($(if ($n -ge 256) { 0 } else { $n }))); $w.Write([byte]($(if ($n -ge 256) { 0 } else { $n })))
    $w.Write([byte]0); $w.Write([byte]0); $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$pngs[$i].Length); $w.Write([uint32]$offset)
    $offset += $pngs[$i].Length
}
foreach ($p in $pngs) { $w.Write($p) }
$w.Close()

# 256 px notification card image (Core\DndNotifier embeds it as WindowsDock.ToastIcon.png).
$toast = Scale $master 256
$toast.Save((Join-Path $root 'WindowsDock-toast.png'), [System.Drawing.Imaging.ImageFormat]::Png)
$toast.Dispose()

'{0}: {1:N0} KB' -f $ico, ((Get-Item $ico).Length / 1KB)
'toast: {0:N0} KB' -f ((Get-Item (Join-Path $root 'WindowsDock-toast.png')).Length / 1KB)
