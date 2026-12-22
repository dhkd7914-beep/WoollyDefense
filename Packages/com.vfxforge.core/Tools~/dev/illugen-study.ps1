#requires -Version 7.0
# One controlled visual trial. By default export again. -Run can point at a verified render.
[CmdletBinding()]
param(
    [string]$Set='resonance',
    [string]$Control='chime-resonate',
    [string]$Variant='chime-fracture',
    [string]$Project=$(if($env:VFXFORGE_PROJECT){$env:VFXFORGE_PROJECT}else{'G:/VfxTrial/codex'}),
    [string]$Unity=$(if($env:VFXFORGE_UNITY){$env:VFXFORGE_UNITY}else{'G:/Unity/Editor/6000.3.7f1/Editor/Unity.exe'}),
    [string]$Mcp=(Join-Path $env:LOCALAPPDATA 'VfxForge/illugen-mcp-0.1.1'),
    [string]$Out,
    [string]$Run
)
$ErrorActionPreference='Stop'
$root=(Resolve-Path -LiteralPath "$PSScriptRoot/../..").ProviderPath
$Project=(Resolve-Path -LiteralPath $Project).ProviderPath
foreach($s in @($Set,$Control,$Variant)){
    if($s -cnotmatch '^[A-Za-z][A-Za-z0-9_-]{0,47}$'){throw 'Use simple IDs for graph and scene names.'}
}
if(!$Out){$Out=Join-Path $root ("Documentation~/trials/media/illugen-"+$Set+"-"+(Get-Date -Format 'yyyyMMdd-HHmmss-fff'))}
$Out=[IO.Path]::GetFullPath($Out)
if(Test-Path -LiteralPath $Out){throw "Choose a new output folder: $Out"}
if(!$Run){$Run=Join-Path $Out 'graph'}
$Run=[IO.Path]::GetFullPath($Run)
$cached=Test-Path -LiteralPath "$Run/render-fingerprint.json"
$py=Join-Path $Mcp '.venv/Scripts/python.exe'
$graph="$root/Samples~/IlluGen/$Set.json"
$bindings="$root/Samples~/IlluGen/$Set.bindings.json"
$A="$root/Samples~/Workbench/$Control.json"
$B="$root/Samples~/Workbench/$Variant.json"
foreach($p in @($graph,$bindings,$py,$Unity,$A,$B,"$Project/Packages/manifest.json")){
    if(!(Test-Path -LiteralPath $p -PathType Leaf)){throw "Missing: $p"}
}
if(Test-Path -LiteralPath "$Project/Temp/UnityLockfile"){throw 'Close the Unity test host before a batch run.'}
if($Project.Contains(',') -or $root.Contains(',')){throw 'The shot command uses commas between file names.'}
foreach($exe in 'ffmpeg','ffprobe','python'){Get-Command $exe -ErrorAction Stop | Out-Null}
function Get-TrialScene([string]$Path){
    $s=Get-Content -LiteralPath $Path -Raw |ConvertFrom-Json
    if(!$s.fx[0].prefab){throw "Expected a prefab as the first cue: $Path"}
    $s.fx[0].prefab='test'
    return ($s|ConvertTo-Json -Depth 60 -Compress)
}
if((Get-TrialScene $A) -cne (Get-TrialScene $B)){throw 'Only the target prefab may differ in this comparison.'}
New-Item -ItemType Directory -Path $Out|Out-Null
& $py -B -s -X utf8 "$PSScriptRoot/illugen-forge.py" --server "$Mcp/illugen-stdio.py" --graph $graph --out $Run --render --cached *> "$Out/illugen.log"
if($LASTEXITCODE){throw "IlluGen failed. See $Out/illugen.log"}
$staged=& "$PSScriptRoot/stage-illugen-art.ps1" -Project $Project -Runs $Run -Set $Set -Bindings $bindings
$staged|Set-Content "$Out/staged.json" -Encoding utf8
$assets=@($staged|ConvertFrom-Json)
if(!$assets.Count){throw 'No staged IlluGen files'}
$cli=@('-batchmode','-force-d3d11','-projectPath',('"' + $Project + '"'),'-logFile',('"' + $Out + '/unity.log"'),
       '-executeMethod','VfxForge.Editor.AuthorBatch.Run','-authorBake',$Set,'-vfx','shot','--file',('"' + $A + ',' + $B + '"'),
       '--full','--video','--result',('"' + $Out + '/unity.json"'))
$editor=Start-Process -FilePath $Unity -ArgumentList $cli -WindowStyle Hidden -PassThru -Wait
if($editor.ExitCode){throw "Unity failed. See $Out/unity.log"}
$shots=(Get-Content -LiteralPath "$Out/unity.json" -Raw|ConvertFrom-Json).shots
if($shots.Count -ne 2){throw 'Expected two shots'}
$dirs=@($shots|ForEach-Object {Join-Path $Project $_.dir})
$receipts=@($dirs|ForEach-Object {Get-Content -LiteralPath "$_/receipt.json" -Raw|ConvertFrom-Json -AsHashtable})
foreach($s in $shots){if($s.findings.Count -or $s.warnings.Count){throw 'Review Unity findings and warnings.'}}
foreach($asset in $assets){
    $key='asset:'+$asset.asset
    if($receipts[0].dependencies.ContainsKey($key) -or !$receipts[1].dependencies.ContainsKey($key)){
        throw "Expected only the second shot to depend on $key"
    }
    if((Get-FileHash -LiteralPath $asset.target).Hash -ne $asset.sha256){throw "Changed: $key"}
}
$audio=@($dirs|ForEach-Object {(Get-FileHash -LiteralPath "$_/shot.wav").Hash})
$keys=@($shots|ForEach-Object {ConvertTo-Json -InputObject $_.keys -Compress})
if($audio[0] -ne $audio[1] -or $keys[0] -ne $keys[1]){throw 'Mixed WAV or contact time mismatch'}
$frames=@($dirs|ForEach-Object {
    $hash=& ffmpeg -v error -xerror -i "$_/shot.mp4" -map 0:v:0 -an -f hash -hash sha256 -
    if($LASTEXITCODE -or !$hash){throw 'Unable to compare decoded frames.'}
    $hash
})
if($frames[0] -eq $frames[1]){throw 'The decoded videos are identical.'}
$summary=[ordered]@{
    graph=$graph;run=$Run;render=if($cached){'verified-cache'}else{'fresh'}
    version=(Get-Content -LiteralPath "$Run/illugen_status.json" -Raw|ConvertFrom-Json).catalog_illugen_version
    maps=$assets;dependenciesChecked=$true;control=$dirs[0];variant=$dirs[1]
    sameWav=$true;wavSha256=$audio[0];keys=$shots[1].keys;videoHashes=$frames
    controlOpinions=$shots[0].opinions;variantOpinions=$shots[1].opinions
}
$summary|ConvertTo-Json -Depth 12|Set-Content -LiteralPath "$Out/study.json" -Encoding utf8
$cuts=@(
    @{label='IlluGen  ·  같은 장면 비교';labels=@('기존','전용 그래프');shots=$dirs;crop=$false},
    @{label='IlluGen  ·  '+$Variant;shots=@($dirs[1])}
)
ConvertTo-Json -InputObject $cuts -Depth 5|Set-Content "$Out/reel.json" -Encoding utf8
& python -B -X utf8 "$PSScriptRoot/author-reel.py" "$Out/reel.json" "$Out/watch"
if($LASTEXITCODE){throw 'Failed to assemble or verify the comparison.'}
Write-Output "$Out/watch/steps-small.mp4"
