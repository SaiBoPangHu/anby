# Build an isolated copy and exercise synthetic data only. No desktop pet startup.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$dest = Join-Path $root ('releases\test-' + [guid]::NewGuid().ToString('N'))
$testBin = Join-Path $dest 'tests'
[void][IO.Directory]::CreateDirectory($testBin)
$compiler = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (!(Test-Path -LiteralPath $compiler -PathType Leaf)) { throw 'Missing .NET Framework x64 compiler.' }
& (Join-Path $root 'build.ps1') -OutputPath (Join-Path $dest 'AnbyPet.exe')
$skip = @('AnbyGames.cs','FrameDiagnostics.cs','FrameRate.cs','MouseBattery.cs','SharedFrames.cs')
$src = @(Get-ChildItem -LiteralPath "$root\src" -Filter '*.cs' -File |
    Where-Object { $_.Name -notin $skip } | ForEach-Object FullName)
foreach ($case in 'VerifyCadence','VerifyTaskMonitor','VerifyQuotaTimeout') {
    $argsForCase = @('/nologo','/target:exe','/platform:x64','/optimize+','/warnaserror+','/codepage:65001',
        "/out:$testBin\$case.exe","$PSScriptRoot\$case.cs")
    if ($case -ne 'VerifyCadence') {
        $argsForCase += @("/main:AnbyPet.$case",'/reference:System.dll','/reference:System.Core.dll',
            '/reference:System.Drawing.dll','/reference:System.Windows.Forms.dll',
            '/reference:System.Web.Extensions.dll','/reference:System.Management.dll')
        $argsForCase += $src
    }
    & $compiler @argsForCase
    if ($LASTEXITCODE -ne 0) { throw "Failed to compile $case." }
    & "$testBin\$case.exe"
    if ($LASTEXITCODE -ne 0) { throw "Failed $case." }
}
Write-Output "PASS synthetic checks in $dest"
