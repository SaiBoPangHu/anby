#requires -Version 7.2
<#
.SYNOPSIS
对比发布版与自行构建的 AnbyPet 的方法体 IL 及托管资源。
.DESCRIPTION
只读检查两份本地 PE 文件，均不会执行。先单独核对发布版 SHA-256，
再运行本脚本。不会比对所有元数据、原生资源、可执行文件头或数字签名。
此项检查不可用作安全或真实性担保。
.EXAMPLE
.\Compare-AnbyBuild.ps1 -Release .\download\AnbyPet.exe -Rebuilt .\AnbyPet.exe
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Release,
    [Parameter(Mandatory)][string]$Rebuilt
)
$ErrorActionPreference = 'Stop'
function Get-AnbyManagedDigest([string]$File){
$ErrorActionPreference='Stop'
$bin=[IO.File]::OpenRead($File)
$sha=[Security.Cryptography.SHA256]::Create()
$pe=[System.Reflection.PortableExecutable.PEReader]::new($bin)
try {
    $md=[System.Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
    $dir=$pe.PEHeaders.CorHeader.ResourcesDirectory
    $mem=$pe.GetSectionData($dir.RelativeVirtualAddress)
    foreach($h in $md.ManifestResources){
        $r=$md.GetManifestResource($h);$name=$md.GetString($r.Name)
        $b=$mem.GetReader($r.Offset,$mem.Length-$r.Offset);$len=$b.ReadInt32();$v=$b.ReadBytes($len)
        [PSCustomObject]@{Kind='R';Name=$name;SHA256=[Convert]::ToHexString($sha.ComputeHash($v))}
    }
    foreach($th in $md.TypeDefinitions){
        $t=$md.GetTypeDefinition($th);$type=$md.GetString($t.Name)
        foreach($h in $t.GetMethods()){
            $def=$md.GetMethodDefinition($h)
            if($def.RelativeVirtualAddress -gt 0){
                $m=[System.Reflection.Metadata.PEReaderExtensions]::GetMethodBody($pe,$def.RelativeVirtualAddress)
                [PSCustomObject]@{Kind='M';Name=$type+'.'+$md.GetString($def.Name);SHA256=[Convert]::ToHexString($sha.ComputeHash($m.GetILBytes()))}
            }
        }
    }
} finally {$sha.Dispose();$pe.Dispose();$bin.Dispose()}

}
$releasePath = (Resolve-Path -LiteralPath $Release).ProviderPath
$rebuiltPath = (Resolve-Path -LiteralPath $Rebuilt).ProviderPath
if ($releasePath -eq $rebuiltPath) { throw '请指定两份不同路径下的文件。' }
$original = @(Get-AnbyManagedDigest $releasePath)
$local = @(Get-AnbyManagedDigest $rebuiltPath)
if (!$original.Count -or !$local.Count) { throw '未读取到 AnbyPet 托管方法或资源。' }
$changed = @(Compare-Object -ReferenceObject $original -DifferenceObject $local -Property Kind,Name,SHA256 -CaseSensitive)
if ($changed.Count) {
    $changed | Select-Object -First 25 | Format-Table Kind, Name, SideIndicator -AutoSize | Out-Host
    throw "检查不通过。共有 $($changed.Count) 条单侧记录，显示前 25 条。<= 为发布件，=> 为自行构建。"
}
[PSCustomObject]@{
    ReleaseSHA256 = (Get-FileHash -LiteralPath $releasePath -Algorithm SHA256).Hash
    RebuiltSHA256 = (Get-FileHash -LiteralPath $rebuiltPath -Algorithm SHA256).Hash
    MatchingIL = $original.Where({$_.Kind -eq 'M'}).Count
    MatchingManagedResources = $original.Where({$_.Kind -eq 'R'}).Count
}