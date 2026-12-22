#requires -Version 7
# Stage existing static exports only. Optional -Bindings pins the exact art and its intended shader inputs.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string[]]$Runs,
    [Parameter(Mandatory)][string]$Set,
    [string]$Project=$(if($env:VFXFORGE_PROJECT){$env:VFXFORGE_PROJECT}else{'G:/VfxTrial/codex'}),
    [string]$Bindings
)
$ErrorActionPreference='Stop'
$reserved='\A(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])\z'
if ($Set -cnotmatch '\A[A-Za-z][A-Za-z0-9_-]{0,47}\z' -or $Set -match $reserved) {throw 'Unsafe set identifier.'}
$root=(Resolve-Path -LiteralPath $Project).ProviderPath
if (!(Test-Path -LiteralPath "$root/Packages/manifest.json" -PathType Leaf) -or (Test-Path -LiteralPath "$root/Temp/UnityLockfile")) {throw 'Expected a closed Unity project.'}

# Every child name comes from a constant or a validated identifier, never a path in the receipt.
function Get-ArtChild([string]$RootDir, [string]$Relative) {
    $p=$RootDir
    foreach ($segment in $Relative.Split('/')) {
        $p=Join-Path $p $segment
        if ((Test-Path -LiteralPath $p) -and ((Get-Item -LiteralPath $p -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Linked path is not allowed: $p"
        }
    }
    return $p
}
$assetRoot="Assets/VfxForge/Art/IlluGen/$Set"
$dst=Get-ArtChild $root $assetRoot
$rules=@{}
if ($Bindings) {
    $spec=Get-Content -Raw -LiteralPath $Bindings | ConvertFrom-Json
    if ($spec.version -ne 1 -or !$spec.assets.Count) {throw 'Expected a v1 binding list.'}
    foreach ($r in $spec.assets) {
        if (!$r.name -or $rules.ContainsKey($r.name) -or $r.sha256 -notmatch '\A[0-9a-f]{64}\z' -or
            [string]::IsNullOrWhiteSpace($r.role) -or [string]::IsNullOrWhiteSpace($r.uv)) {throw "Invalid binding: $($r.name)"}
        $rules[$r.name]=$r
    }
}
$files=@{}
foreach ($run in $Runs) {
    $src=(Resolve-Path -LiteralPath $run).ProviderPath
    $m=Get-Content -LiteralPath (Get-ArtChild $src 'project_render.json') -Raw | ConvertFrom-Json
    if ($m.ok -isnot [bool] -or !$m.ok -or !$m.exports.Count -or $m.exports.Count -ne $m.files.Count) {throw "Missing products in $src"}
    $listed=@($m.files | ForEach-Object { $_.Replace('\','/') })
    foreach ($e in $m.exports) {
        if ($e.file_type -notin 'Obj','Png','Fbx' -or $e.sequence -or $e.filename -cnotmatch '\A[A-Za-z][A-Za-z0-9_]+\z' -or
            $e.filename -match $reserved) {throw 'Expected a named static mesh or PNG.'}
        $key=$e.filename+'.'+$e.file_type.ToLowerInvariant()
        $p=Get-ArtChild $src "export/$key"
        $to=Get-ArtChild $dst $key
        $folder=[IO.Path]::GetDirectoryName($p).Replace('\','/')
        if ($listed -notcontains $p.Replace('\','/') -or ($e.directory -and $e.directory.Replace('\','/').TrimEnd('/') -ne $folder)) {throw "Outside export folder or unlisted: $key"}
        if ($files.ContainsKey($key) -or !(Test-Path -LiteralPath $p -PathType Leaf) -or (Get-Item -LiteralPath $p).Length -lt 50) {throw "Empty or duplicate $key"}
        $hash=(Get-FileHash -LiteralPath $p -Algorithm SHA256).Hash
        $rule=$rules[$key]
        if (($Bindings -and $rule.sha256 -ne $hash) -or ($null -ne $e.sha256 -and $e.sha256 -ne $hash)) {throw "Missing binding or SHA256 mismatch: $key"}
        $png=$e.file_type -eq 'Png'
        $space=if (!$png) {'none'} elseif ($e.srgb) {'sRGB'} else {'linear'}
        if ($rule -and ($rule.colorSpace -ne $space -or ($png -and ($rule.channels -cnotmatch '\A[RGBA]{1,4}\z' -or
            (!$e.alpha -and $rule.channels.Contains('A')) -or $rule.materialProperty -cnotmatch '\A_[A-Za-z0-9_]+\z')) -or
            (!$png -and ($rule.channels -ne 'none' -or $rule.materialProperty)))) {throw "Incompatible shader binding: $key"}
        $reuse=Test-Path -LiteralPath $to
        if ($reuse -and (Get-FileHash -LiteralPath $to -Algorithm SHA256).Hash -ne $hash) {throw "Existing file differs: $to"}
        $files[$key]=[pscustomobject]@{
            file=$p;target=$to;sha256=$hash;asset="$assetRoot/$key";reused=$reuse;frames=1
            role=if ($rule) {$rule.role} elseif ($png) {'texture'} else {'mesh'}
            channels=if ($rule) {$rule.channels} elseif (!$png) {'none'} elseif ($e.alpha) {'RGBA'} else {'RGB'}
            colorSpace=$space;uv=$rule.uv;materialProperty=$rule.materialProperty
        }
    }
}
if ($Bindings -and $rules.Count -ne $files.Count) {throw 'Unused binding.'}
[IO.Directory]::CreateDirectory($dst) | Out-Null
foreach ($f in $files.Values) {
    if (!$f.reused) {[IO.File]::Copy($f.file,$f.target,$false)}
    if ((Get-FileHash -LiteralPath $f.target -Algorithm SHA256).Hash -ne $f.sha256) {throw 'Import hash mismatch.'}
}
$files.Values | Sort-Object target | ConvertTo-Json -Depth 3
