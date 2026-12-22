#requires -Version 7.0
# Re-render one comparison in an isolated take. Does not change the original scene or brief.
[CmdletBinding()]
param(
    [string]$Project=$(if($env:VFXFORGE_PROJECT){$env:VFXFORGE_PROJECT}else{'G:/VfxTrial/codex'}),
    [string]$Root=(Join-Path $PSScriptRoot '../../Documentation~/trials/media/2026-12-17-trilogy'),
    [string]$Unity=$(if($env:VFXFORGE_UNITY){$env:VFXFORGE_UNITY}else{'G:/Unity/Editor/6000.3.7f1/Editor/Unity.exe'}),
    [string]$Mcp=(Join-Path $env:LOCALAPPDATA 'VfxForge/illugen-mcp-0.1.1'),
    [string]$Take=('illugen-' + (Get-Date -Format 'yyyyMMdd-HHmmss-fff')),
    [string]$Baseline
)
$ErrorActionPreference='Stop'
if ($Take -cnotmatch '^[A-Za-z][A-Za-z0-9_-]{0,62}$') {throw 'Use a new take identifier.'}
if (!$Baseline) {$Baseline=Join-Path $Root 'eclipse/shot.mp4'}
$Project=(Resolve-Path -LiteralPath $Project).Path
$Python=Join-Path $Mcp '.venv/Scripts/python.exe'
$Server=Join-Path $Mcp 'illugen-stdio.py'
$Out=[IO.Path]::GetFullPath((Join-Path $Root $Take))
if (Test-Path -LiteralPath $Out) {throw "Take exists: $Out"}
foreach($item in @($Python,$Server,$Unity,$Baseline,"$Project/Packages/manifest.json")){
    if (!(Test-Path -LiteralPath $item -PathType Leaf)) {throw "Missing: $item"}
}
foreach($cmd in 'ffmpeg','ffprobe','pwsh'){Get-Command $cmd -ErrorAction Stop | Out-Null}
if(Test-Path -LiteralPath "$Project/Temp/UnityLockfile"){throw 'This Unity project is already open.'}
& $Python -s -X utf8 "$PSScriptRoot/illugen-forge.py" --server $Server --out $Out --render --unity $Project
if($LASTEXITCODE){throw 'IlluGen render or staging failed'}
$result=Join-Path $Out 'unity.json'
$cli=@('-batchmode','-force-d3d11','-projectPath',('"' + $Project + '"'),
    '-logFile',('"' + $Out + '/unity.log"'),'-executeMethod','VfxForge.Editor.Batch.Run',
    '-vfx','compose','--file',('"' + $Out + '/variant/eclipse.json"'),
    '--video','--full','--result',('"' + $result + '"'))
$editor=Start-Process -FilePath $Unity -ArgumentList $cli -WindowStyle Hidden -PassThru -Wait
if($editor.ExitCode -or !(Test-Path -LiteralPath $result)){throw "Unity failed. See $Out/unity.log"}
$m=Get-Content -LiteralPath $result -Raw|ConvertFrom-Json
if($m.error -or !$m.shot.dir -or $m.shot.findings.Count -or $m.shot.warnings.Count){throw "Review $result before comparing"}
$movie=Join-Path $Project "$($m.shot.dir)/shot.mp4"
Copy-Item -LiteralPath $movie -Destination "$Out/shot.mp4"
& $Python -s -X utf8 "$PSScriptRoot/compare-illugen.py" $Baseline $result --project $Project --output "$Out/comparison.mp4"
if($LASTEXITCODE){throw 'Frame comparison failed'}
foreach($video in @("$Out/shot.mp4","$Out/comparison.mp4")){
    & ffmpeg -nostdin -loglevel error -xerror -i $video -f null -
    if($LASTEXITCODE){throw "Decode failed: $video"}
    $video
}
