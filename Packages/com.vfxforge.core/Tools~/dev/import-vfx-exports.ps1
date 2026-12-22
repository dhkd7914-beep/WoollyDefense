#requires -Version 7.0
# Copy explicit, already exported VFX assets. Authoring apps and license activation are separate.
# The digest in the folder name lets old briefs keep referring to the exact same art.
[CmdletBinding(SupportsShouldProcess)]
param(
    [Parameter(Mandatory)][string]$Project,
    [Parameter(Mandatory)][string]$Set,
    [Parameter(Mandatory)][string[]]$InputFile
)
$ErrorActionPreference = 'Stop'
$root=(Resolve-Path -LiteralPath $Project).ProviderPath
if (!(Test-Path -LiteralPath "$root/Packages/manifest.json") -or !(Test-Path -LiteralPath "$root/Assets")) { throw 'Provide an existing Unity project.' }
if (Test-Path -LiteralPath "$root/Temp/UnityLockfile") { throw 'Close this Unity project before staging exported files.' }
if ($Set -cnotmatch '^[A-Za-z][A-Za-z0-9_-]{0,47}$') { throw 'Set must be a short identifier.' }
$names=@{}
$files=foreach ($file in $InputFile) {
    $src=Get-Item -LiteralPath $file
    if ($src.PSIsContainer -or $src.Extension -notin '.png','.tga','.exr','.fbx','.obj','.wav') { throw "Expected PNG, TGA, EXR, FBX, OBJ or WAV. Got $file" }
    if ($src.Length -eq 0 -or $src.Name -match '[#:]' -or $names.ContainsKey($src.Name)) { throw "Empty, invalid or duplicate file: $file" }
    $names[$src.Name]=$true
    $sha=(Get-FileHash -LiteralPath $src.FullName -Algorithm SHA256).Hash
    $asset='Assets/VfxForge/Art/Exports/'+$Set+'/'+$sha.Substring(0,12).ToLowerInvariant()+'/'+$src.Name
    $dst=Join-Path $root $asset
    if ((Test-Path -LiteralPath $dst) -and (Get-FileHash -Algorithm SHA256 -LiteralPath $dst).Hash -ne $sha) { throw "Existing asset was edited: $asset" }
    [pscustomobject]@{source=$src.FullName;asset=$asset;sha256=$sha}
}
foreach ($f in $files) {
    $target=Join-Path $root $f.asset
    if (!(Test-Path -LiteralPath $target) -and $PSCmdlet.ShouldProcess($f.asset,'Copy VFX export')) {
        [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target)) | Out-Null
        [IO.File]::Copy($f.source,$target,$false)
        if ((Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash -ne $f.sha256) { throw "Source changed while copying: $($f.source)" }
    }
}
ConvertTo-Json -InputObject @($files) -Depth 3
