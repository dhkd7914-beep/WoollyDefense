#requires -Version 7.0
# Installs into the named Unity host only. Run with the host editor closed.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Project,
    [string]$Cache = (Join-Path ([IO.Path]::GetTempPath()) 'vfxforge-combat-upstream'),
    [switch]$GraphSample
)
$ErrorActionPreference='Stop'
$root=(Resolve-Path -LiteralPath $Project).ProviderPath
if (!(Test-Path -LiteralPath "$root/Packages/manifest.json") -or !(Test-Path -LiteralPath "$root/Assets")) {throw "Not a Unity project: $root"}
if (Test-Path -LiteralPath "$root/Temp/UnityLockfile"){throw 'Close the project before adding packages.'}
$manifest=Get-Content -Raw -LiteralPath "$root/Packages/manifest.json"|ConvertFrom-Json
if ($manifest.dependencies.'com.pudinkiller.vfx-mesh-lab') {throw 'The project already declares VFX Mesh Lab. Do not shadow it with an embedded package.'}
New-Item -ItemType Directory -Path $Cache -Force | Out-Null
function Get-CombatArchive([string]$Name,[string]$Repo,[string]$Commit,[string]$Hash){
    $zip=Join-Path $Cache "$Name.zip"
    if (!(Test-Path -LiteralPath $zip)){
        Invoke-WebRequest -Uri "https://codeload.github.com/$Repo/zip/$Commit" -OutFile $zip
    }
    if ((Get-FileHash -Algorithm SHA256 -LiteralPath $zip).Hash -ne $Hash){throw "SHA-256 mismatch for $Name. Check the pinned archive."}
    $unpacked=Join-Path $Cache ("verified-"+[guid]::NewGuid().ToString('N'))
    Expand-Archive -LiteralPath $zip -DestinationPath $unpacked
    return (Join-Path $unpacked (($Repo.Split('/')[-1])+'-'+$Commit))
}
$lab=Get-CombatArchive mesh PudinKiller/VFXMeshLab 10a0c1a148a7c0149544442cbd2fab7c93004185 C00BB7468601B6487C90C6F863B1CE0AC3B4F13E130BD40B386AAE2E77E29FC1
$shader=Get-CombatArchive shader excifroge/VFX-Essential-Shader 60b13751ea408cc2c88542c0538b9618f40b5abd F14617702D01244C6D71DA63B9FBC7492FD480850CE40787E2A7336ED82FBCCF
$files=[ordered]@{}
function Add-CombatSource([string]$Source,[string]$Target,[string[]]$Names) {
    foreach($name in $Names){
        $item=Get-Item -LiteralPath (Join-Path $Source $name)
        $list=if($item.PSIsContainer){Get-ChildItem -LiteralPath $item.FullName -File -Recurse}else{$item}
        foreach($file in $list){
            $dest=Join-Path $Target ([IO.Path]::GetRelativePath($Source,$file.FullName))
            if ((Test-Path -LiteralPath $dest) -and (Get-FileHash -LiteralPath $file.FullName).Hash -ne (Get-FileHash -LiteralPath $dest).Hash) { throw "Existing file differs: $dest" }
            $files[$dest]=$file.FullName
        }
    }
}
Add-CombatSource $lab "$root/Packages/com.pudinkiller.vfx-mesh-lab" @('Editor','Editor.meta','package.json','package.json.meta','README.md','README.md.meta','LICENSE.md','LICENSE.md.meta','CHANGELOG.md','CHANGELOG.md.meta')
Add-CombatSource $shader "$root/Assets/VFXEssentialShader" @('Shaders','Editor','LICENSE.md')
if ($GraphSample) {
    $graphs=@(Get-ChildItem -Directory -LiteralPath "$root/Library/PackageCache" -Filter 'com.unity.visualeffectgraph@*' | Where-Object { (Get-Content -Raw -LiteralPath "$($_.FullName)/package.json"|ConvertFrom-Json).version -eq '17.3.0' })
    if ($graphs.Count -ne 1) { throw 'Resolve Visual Effect Graph 17.3.0 in the host first.' }
    $output="$root/Assets/VfxForge/Art/GraphSamples"
    $src=$graphs[0].FullName
    foreach ($path in @('Common/Textures/TX_Chomper_D.tga','VFXLearningTemplates/Textures/TX_Chomper_Feather_N.tga','VFXLearningTemplates/Textures/TX_Chomper_Feather_A.png','VFXLearningTemplates/VFX/SampleSkinnedMesh.vfx')){
        $folder=[IO.Path]::GetDirectoryName("$src/Samples~/$path")
        $leaf=[IO.Path]::GetFileName($path)
        $exists=Get-ChildItem -File -LiteralPath "$root/Assets" -Recurse -Filter "$leaf.meta" | Where-Object { $_.FullName -ne [IO.Path]::GetFullPath("$output/$leaf.meta") }
        if ($exists) { throw "Sample asset may already exist in the project: $leaf. Skip -GraphSample and point the brief to the imported sample." }
        Add-CombatSource $folder $output @($leaf,"$leaf.meta")
    }
    Add-CombatSource $src $output @('LICENSE.md')
}
foreach($dst in $files.Keys){
    if(Test-Path -LiteralPath $dst){continue}
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($dst)) | Out-Null
    [IO.File]::Copy($files[$dst],$dst,$false)
}
Write-Output "Verified $($files.Count) files in $root"
