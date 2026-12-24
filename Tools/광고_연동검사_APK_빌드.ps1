# 일반 게임과 함께 설치할 수 있는 광고 검사 APK. 실제 출시 빌드 및 업로드 키와 분리합니다.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$editor = 'C:\Program Files\Unity\Hub\Editor\6000.6.10f1\Editor\Unity.exe'
$mirror = Join-Path $env:TEMP ('WKH_AdCheck_' + [guid]::NewGuid().ToString('N').Substring(0,10))
$log = Join-Path $mirror 'check.log'
if (!(Test-Path -LiteralPath $editor)) { throw 'Unity 6000.6.10f1이 필요합니다.' }
if ((Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $root 'Assets\WoollyDefense\Resources\LevelPlayAndroid.json') | ConvertFrom-Json).enabled -ne $false) { throw '송출 중지 상태에서 검사하세요.' }
New-Item -ItemType Directory -Path $mirror | Out-Null
Write-Host "검사용 임시 사본 $mirror"
foreach ($dir in 'Assets','Packages','Tools','ProjectSettings') {
    & robocopy (Join-Path $root $dir) (Join-Path $mirror $dir) /E /XJ /R:1 /W:1 /XD .git __pycache__ /XF google-services.json /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "복사 실패 $dir" }
}
Copy-Item -LiteralPath (Join-Path $mirror 'Tools\AdCheckBuild.cs') -Destination (Join-Path $mirror 'Assets\WoollyDefense\Editor\AdCheckBuild.cs')
New-Item -ItemType File -Path (Join-Path $mirror '.wkh-ad-check') | Out-Null
$p = Start-Process -FilePath $editor -WindowStyle Hidden -Wait -PassThru -ArgumentList @(
    '-batchmode','-nographics','-quit','-projectPath',('"' + $mirror + '"'),'-buildTarget','Android',
    '-executeMethod','WoollyDefense.EditorTools.AdCheckBuild.Run','-logFile',('"' + $log + '"'))
$apk = Join-Path $mirror 'Builds\Android\WollyDefense-AdCheck.apk'
if ($p.ExitCode -ne 0 -or !(Test-Path -LiteralPath $apk) -or !(Select-String -LiteralPath $log -SimpleMatch '[AdCheck] APK 빌드 완료' -Quiet)) { throw "빌드 실패. 로그 $log" }
$out = Join-Path $root 'Builds\Android'
New-Item -Path $out -ItemType Directory -Force | Out-Null
$dest = Join-Path $out ('WollyDefense-AdCheck-' + (Get-Date -Format 'yyyyMMdd_HHmmss') + '.apk')
Copy-Item -LiteralPath $apk -Destination $dest
Write-Host "검사 전용 APK $dest"
Write-Host '메뉴에서 광고 검사를 누르세요. Test만 선택하세요. Live는 사용하지 마세요.'
