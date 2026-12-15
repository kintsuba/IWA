param([Parameter(Mandatory)][string]$SkinRoot, [Parameter(Mandatory)][string]$AppDirectory)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$target = Join-Path $AppDirectory 'ClassicTitle'
New-Item -ItemType Directory -Force -Path $target | Out-Null
$actionImages = Get-ChildItem -LiteralPath (Join-Path $SkinRoot 'Resource/Image/Card') -Filter 'ACTION*.png' -File |
    ForEach-Object { 'Resource/Image/Card/' + $_.Name }
$skillStones = 5..9 | ForEach-Object { "Resource/Image/Stone/HAND$_.png" } |
    Where-Object { Test-Path -LiteralPath (Join-Path $SkinRoot $_) }
foreach ($relative in (@('Table/Book.png','Table/MapOfWirth.png','Resource/Image/CardBg/NORMAL.png','Resource/Image/Card/COMMAND0.png','Resource/Image/Card/COMMAND1.png','Resource/Image/Other/TITLE.png','Table/AdventurersInn.png','Resource/Image/Card/FATHER.png','Resource/Image/Card/COMMAND2.png','Resource/Image/Card/COMMAND3.png','Resource/Image/Card/COMMAND4.png','Resource/Image/Card/COMMAND5.png','Resource/Image/Card/COMMAND6.png','Resource/Image/Card/COMMAND7.png','Resource/Image/Card/COMMAND9.png','Resource/Image/Card/COMMAND10.png','Resource/Image/Card/COMMAND11.png') + @($actionImages) + @($skillStones))) {
    $file = (Resolve-Path (Join-Path $SkinRoot $relative)).Path
    $name = Split-Path $file -Leaf
    $output = Join-Path (Resolve-Path $target).Path $name
    if ($relative.StartsWith('Resource/Image/Card/') -or $relative -in $skillStones -or $name -eq 'TITLE.png') {
        $source = [Drawing.Bitmap]::new($file)
        try {
            $bitmap = [Drawing.Bitmap]::new($source)
            try {
                $bitmap.MakeTransparent($source.GetPixel(0,0))
                $bitmap.Save($output,[Drawing.Imaging.ImageFormat]::Png)
            } finally { $bitmap.Dispose() }
        } finally { $source.Dispose() }
    } else { Copy-Item -LiteralPath $file -Destination $output -Force }
}

# Reboot slides the two-colour strip under the Classic frame one pixel at a time.
# Bake the positions once so a scaled card never shows colour between the windows.
$framePath = Join-Path $SkinRoot 'Resource/Image/Status/LIFEGUAGE.png'
$barPath = Join-Path $SkinRoot 'Resource/Image/Status/LIFEBAR.png'
if ((Test-Path -LiteralPath $framePath) -and (Test-Path -LiteralPath $barPath)) {
    $frame = [Drawing.Bitmap]::new($framePath)
    $bar = [Drawing.Bitmap]::new($barPath)
    try {
        $key = $frame.GetPixel(0,0)
        $steps = $frame.Width + 1
        for ($i = 0; $i -le $steps; $i++) {
            $image = [Drawing.Bitmap]::new($frame.Width, $frame.Height)
            try {
                $graphics = [Drawing.Graphics]::FromImage($image)
                try {
                    $graphics.DrawImageUnscaled($bar, ($i - $steps), 1)
                    $graphics.DrawImageUnscaled($frame, 0, 0)
                } finally { $graphics.Dispose() }
                $image.MakeTransparent($key)
                $image.Save((Join-Path $target "LIFE$i.png"), [Drawing.Imaging.ImageFormat]::Png)
            } finally { $image.Dispose() }
        }
    } finally { $bar.Dispose(); $frame.Dispose() }
}

# Face images use the same top-left transparency key as menu card artwork.
foreach ($group in Get-ChildItem -LiteralPath (Join-Path $SkinRoot 'Face') -Directory) {
    $destination = Join-Path $target "Face/$($group.Name)"
    New-Item -ItemType Directory -Force -Path $destination | Out-Null
    foreach ($face in Get-ChildItem -LiteralPath $group.FullName -Filter '*.png' -File) {
        $source = [Drawing.Bitmap]::new($face.FullName)
        try {
            $bitmap = [Drawing.Bitmap]::new($source)
            try {
                $bitmap.MakeTransparent($source.GetPixel(0,0))
                $bitmap.Save((Join-Path $destination $face.Name), [Drawing.Imaging.ImageFormat]::Png)
            } finally { $bitmap.Dispose() }
        } finally { $source.Dispose() }
    }
}
