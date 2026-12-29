param([string]$OutputPath)

$ErrorActionPreference = 'Stop'
$projectPath = $PSScriptRoot
$sourcesPath = Join-Path $PSScriptRoot 'src'
$exePath = if ($OutputPath) { [IO.Path]::GetFullPath($OutputPath) } else { Join-Path $PSScriptRoot 'AnbyPet.exe' }
$spritePath = Join-Path $projectPath 'anby-desktop-pet-v1.png'
$petAssetsPath = Join-Path $projectPath 'assets'
$petResources = @{
    'actions\idle.png' = 'PetFull.png'
    'actions\body-empty.png' = 'PetEmpty.png'
    'actions\burger.png' = 'PetBurger.png'
    'actions\blink-half.png' = 'PetBlinkHalf.png'
    'actions\blink-closed.png' = 'PetBlinkClosed.png'
    'actions\task-eyes.png' = 'PetAttention.png'
    'full-body\seat-legs-relaxed.png' = 'PetSeatLegs.png'
    'lounge\idle.png' = 'LoungeIdle.png'
    'lounge\no-burger.png' = 'LoungeEmpty.png'
    'lounge\blink.png' = 'LoungeBlink.png'
    'lounge\brace.png' = 'FullBodyLoungeBrace.png'
    'lounge\cushion.png' = 'LoungeCushion.png'
    'lounge\actions\stretch.png' = 'LoungeStretch.png'
    'lounge\actions\tuck.png' = 'LoungeTuck.png'
    'lounge\actions\listen.png' = 'LoungeListen.png'
    'lounge\actions\restock.png' = 'LoungeRestock.png'
    'lounge\actions\blanket.png' = 'LoungeBlanket.png'
    'vignettes\plane.png' = 'VignettePlane.png'
    'vignettes\airship.png' = 'VignetteAirship.png'
    'vignettes\creature.png' = 'VignetteCreature.png'
    'vignettes\encounter-ready.png' = 'VignetteEncounterReady.png'
    'vignettes\encounter-dodge.png' = 'VignetteEncounterDodge.png'
    'vignettes\encounter-strike.png' = 'VignetteEncounterStrike.png'
    'vignettes\encounter-recover.png' = 'VignetteEncounterRecover.png'
    'full-body\seat-crouch.png' = 'FullBodySeatCrouch.png'
    'full-body\seat-extend.png' = 'FullBodySeatExtend.png'
    'full-body\stand.png' = 'FullBodyStand.png'
    'full-body\walk-01.png' = 'FullBodyWalk01.png'
    'full-body\walk-06.png' = 'FullBodyWalk06.png'
    'full-body\gait-01.png' = 'FullBodyGait01.png'
    'full-body\gait-02.png' = 'FullBodyGait02.png'
    'full-body\gait-03.png' = 'FullBodyGait03.png'
    'full-body\gait-04.png' = 'FullBodyGait04.png'
    'full-body\gait-05.png' = 'FullBodyGait05.png'
    'full-body\gait-06.png' = 'FullBodyGait06.png'
    'full-body\gait-07.png' = 'FullBodyGait07.png'
    'full-body\gait-08.png' = 'FullBodyGait08.png'
    'full-body\task-focused.png' = 'FullBodyFocused.png'
    'full-body\task-complete.png' = 'FullBodyComplete.png'
    'full-body\task-anomaly.png' = 'FullBodyAnomaly.png'
}
$petArguments = @(foreach ($assetName in $petResources.Keys) {
    $assetPath = Join-Path $petAssetsPath $assetName
    if (-not (Test-Path -LiteralPath $assetPath -PathType Leaf)) {
        throw "Missing pet artwork $assetPath."
    }
    '/resource:{0},AnbyPet.{1}' -f $assetPath, $petResources[$assetName]
})
$capturePath = Join-Path $projectPath 'third_party\PresentMon\PresentMon-2.6.0-x64.exe'
$captureNotice = Join-Path $projectPath 'third_party\PresentMon\LICENSE.txt'
$captureDigest = 'B2A706BC6AD475749E3B7E3409263AA1E6906D45BDCF993F6DBC0F660188F1AF'
$compilerPath = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compilerPath -PathType Leaf)) {
    throw 'The Windows .NET Framework x64 C# compiler was not found.'
}
if ((Get-FileHash -LiteralPath $capturePath).Hash -ne $captureDigest) {
    throw 'PresentMon does not match the pinned official 2.6.0 release.'
}

Add-Type -AssemblyName System.Drawing
$iconPath = Join-Path $PSScriptRoot ('.anby-icon-' + [guid]::NewGuid().ToString('N') + '.ico')
$sprite = [System.Drawing.Bitmap]::new($spritePath)
try {
    $layers = @(
        foreach ($size in @(16, 24, 32, 48, 64)) {
            $picture = [System.Drawing.Bitmap]::new($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
            $graphics = [System.Drawing.Graphics]::FromImage($picture)
            $stream = [System.IO.MemoryStream]::new()
            try {
                $graphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
                $rectangle = [System.Drawing.Rectangle]::new(0, 0, $size, $size)
                $graphics.DrawImage($sprite, $rectangle, 278, 6, 478, 478, [System.Drawing.GraphicsUnit]::Pixel)
                $picture.Save($stream, [System.Drawing.Imaging.ImageFormat]::Png)
                [pscustomobject]@{ Size = $size; Bytes = $stream.ToArray() }
            } finally {
                $stream.Dispose()
                $graphics.Dispose()
                $picture.Dispose()
            }
        }
    )
    $writer = [System.IO.BinaryWriter]::new([System.IO.File]::Open($iconPath, [System.IO.FileMode]::CreateNew))
    try {
        $writer.Write([uint16]0)
        $writer.Write([uint16]1)
        $writer.Write([uint16]$layers.Count)
        $offset = 6 + 16 * $layers.Count
        foreach ($layer in $layers) {
            $writer.Write([byte]$layer.Size)
            $writer.Write([byte]$layer.Size)
            $writer.Write([byte]0)
            $writer.Write([byte]0)
            $writer.Write([uint16]1)
            $writer.Write([uint16]32)
            $writer.Write([uint32]$layer.Bytes.Length)
            $writer.Write([uint32]$offset)
            $offset += $layer.Bytes.Length
        }
        foreach ($layer in $layers) { $writer.Write([byte[]]$layer.Bytes) }
    } finally { $writer.Dispose() }

    $manifestPath = Join-Path $sourcesPath 'app.manifest'
    $sources = @(Get-ChildItem -LiteralPath $sourcesPath -Filter '*.cs' -File | ForEach-Object FullName)
    & $compilerPath /nologo /target:winexe /platform:x64 /optimize+ /warnaserror+ /codepage:65001 `
        "/out:$exePath" "/win32manifest:$manifestPath" "/win32icon:$iconPath" `
        @petArguments "/resource:$iconPath,AnbyPet.Tray.ico" `
        "/resource:$capturePath,AnbyPet.PresentMon.exe" "/resource:$captureNotice,AnbyPet.PresentMon.LICENSE.txt" `
        /reference:System.dll /reference:System.Core.dll /reference:System.Drawing.dll `
        /reference:System.Windows.Forms.dll /reference:System.Web.Extensions.dll /reference:System.Management.dll @sources
    if ($LASTEXITCODE -ne 0) { throw "Compilation failed with code $LASTEXITCODE." }
    Get-Item -LiteralPath $exePath | Select-Object FullName,Length
} finally {
    $sprite.Dispose()
    if (Test-Path -LiteralPath $iconPath -PathType Leaf) { Remove-Item -LiteralPath $iconPath }
}
