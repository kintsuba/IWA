param([Parameter(Mandatory)][string]$SkinRoot, [Parameter(Mandatory)][string]$AppDirectory)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$target = Join-Path $AppDirectory 'ClassicTitle'
New-Item -ItemType Directory -Force -Path $target | Out-Null
foreach ($relative in 'Table/MapOfWirth.png','Resource/Image/CardBg/NORMAL.png','Resource/Image/Card/COMMAND0.png','Resource/Image/Card/COMMAND1.png','Resource/Image/Other/TITLE.png') {
    $file = (Resolve-Path (Join-Path $SkinRoot $relative)).Path
    $name = Split-Path $file -Leaf
    $output = Join-Path (Resolve-Path $target).Path $name
    if ($name -in 'COMMAND0.png','COMMAND1.png','TITLE.png') {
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
