# Google Play 업로드용 AAB 빌드 (업로드 키 서명 · 개발용 치트 제외 · 디버그 기호 포함 · versionCode 자동)
#   실행:  powershell -ExecutionPolicy Bypass -File "D:\Project_1\WollyDefece\WollyDefence\Tools\스토어용_AAB_빌드.ps1"
#
# - 기본은 내부 테스트용입니다. 공개 출시 빌드는 -PublicRelease 옵션을 붙입니다.
# - 공개 출시 빌드는 실제 광고가 나온다: 공개 사본에서만 LevelPlay를 켜고 AdMobTestMode를 0으로 바꾼 뒤 둘 다 복원한다.
#   광고 테스트 기기(AdMobTestDeviceIds)가 비어 있으면 빌드하지 않는다.
# - 먼저 Tools\업로드키_만들기.ps1 로 업로드 키를 만들어 둘 것.
# - Unity 에디터가 이 프로젝트를 열고 있어도 되도록, 확인용 복사본(_BatchVerify)에 최신 파일을 맞춘 뒤 거기서 빌드한다.
# - 비밀번호는 Windows 비밀번호 창으로 묻고, 빌드하는 Unity 프로세스에만 환경 변수로 넘긴다 (파일 · 로그에 남기지 않음).
# - 결과: Builds\Android\WoollyDefense_store_<versionCode>.aab  (빌드에 10~20분)

param([switch]$PublicRelease)

$ErrorActionPreference = 'Stop'
$buildMethod = if ($PublicRelease) { 'WoollyDefense.EditorTools.AndroidSetup.BuildPublicAab' } else { 'WoollyDefense.EditorTools.AndroidSetup.BuildAab' }
$bundleFile = if ($PublicRelease) { 'WoollyDefense-Public.aab' } else { 'WoollyDefense.aab' }
# 비밀번호는 Windows 비밀번호 창으로 받는다 (터미널에 따라 콘솔 입력이 안 되는 경우가 있어서)
function Read-KeyPassword([string]$message) {
    $c = Get-Credential -UserName 'upload' -Message $message
    if (-not $c) { throw "비밀번호 입력을 취소했습니다." }
    return $c.GetNetworkCredential().Password
}
$project = Split-Path -Parent $PSScriptRoot
$parent = Split-Path -Parent $project
$mirror = Join-Path $parent '_BatchVerify'
$keystore = Join-Path $parent '_Release\woollydefense-upload.jks'
$unity = 'C:\Program Files\Unity\Hub\Editor\6000.6.10f1\Editor\Unity.exe'
$keytool = 'C:\Program Files\Unity\Hub\Editor\6000.6.10f1\Editor\Data\PlaybackEngines\AndroidPlayer\OpenJDK\bin\keytool.exe'

if (-not (Test-Path $keystore)) { throw "업로드 키가 없습니다: $keystore — 먼저 Tools\업로드키_만들기.ps1 을 실행하세요." }
if (-not (Test-Path $unity)) { throw "Unity 6000.6.10f1 을 찾지 못했습니다: $unity" }

Write-Host "비밀번호 창이 뜹니다 (사용자 이름 칸은 그대로 두고 암호 칸만 입력)."
$pass = Read-KeyPassword "업로드 키 비밀번호를 입력하세요"
if ([string]::IsNullOrEmpty($pass)) { throw "비밀번호가 비어 있습니다." }
# 빌드 전에 비밀번호가 맞는지 확인 (틀리면 15분 빌드 뒤에야 알게 되므로)
$env:WOOLLY_KS_PW = $pass
& $keytool -list -keystore $keystore -storepass:env WOOLLY_KS_PW *> $null
$okPass = $LASTEXITCODE -eq 0
Remove-Item Env:WOOLLY_KS_PW -ErrorAction SilentlyContinue
if (-not $okPass) { throw "비밀번호가 맞지 않습니다." }

# 1) 확인용 복사본을 최신으로 (Assets · Tools 는 똑같이, ProjectSettings · Packages 는 바뀐 파일만 덮어씀)
Write-Host "확인용 복사본을 최신으로 맞춥니다: $mirror" -ForegroundColor Cyan
New-Item -ItemType Directory -Force $mirror | Out-Null
foreach ($d in 'Assets', 'Tools') { robocopy (Join-Path $project $d) (Join-Path $mirror $d) /MIR /XD __pycache__ /NFL /NDL /NJH /NJS /NP | Out-Null }
foreach ($d in 'ProjectSettings', 'Packages') { robocopy (Join-Path $project $d) (Join-Path $mirror $d) /E /NFL /NDL /NJH /NJS /NP | Out-Null }

# 운영 광고 요청은 공개 사본만 허용한다. 참여 광고사는 LevelPlay 관리자에서 관리한다.
$ruleFile = Join-Path $mirror 'Assets\WoollyDefense\Resources\Data\GameRule.json'
$ruleOriginal = $null
$mediationFile = Join-Path $mirror 'Assets\WoollyDefense\Resources\LevelPlayAndroid.json'
$mediationOriginal = $null
if ($PublicRelease) {
    $utf8 = New-Object System.Text.UTF8Encoding($false)
    $ruleText = [IO.File]::ReadAllText($ruleFile, $utf8)
    . (Join-Path $PSScriptRoot '광고_테스트폰_추가.ps1')
    $ruleText = Add-WoollyLocalTestDevices $ruleText (Join-Path $parent '_Release\ad-test-devices.txt')
    $modeRx = [regex]'("Key":\s*"AdMobTestMode"[^}]*?"IntValue":\s*)\d+'
    if ($modeRx.Matches($ruleText).Count -ne 1) { throw "GameRule.json 에서 AdMobTestMode 를 찾지 못했습니다." }
    $ruleOriginal = [IO.File]::ReadAllBytes($ruleFile)
    $mediationOriginal = [IO.File]::ReadAllBytes($mediationFile)
    $mediation = [IO.File]::ReadAllText($mediationFile, $utf8) | ConvertFrom-Json
    if ($mediation.enabled -ne $false) { throw "기본 프로젝트의 LevelPlay 송출은 꺼 두세요." }
    $mediation.enabled = $true
}

# 2) 빌드
$logDir = Join-Path $parent '_Release\build_logs'
New-Item -ItemType Directory -Force $logDir | Out-Null
$log = Join-Path $logDir ("store_aab_{0:yyyyMMdd_HHmm}.log" -f (Get-Date))
Write-Host "스토어용 AAB 를 빌드합니다 (10~20분). 로그: $log" -ForegroundColor Cyan
$env:WOOLLY_KEYSTORE = $keystore
$env:WOOLLY_KEYSTORE_PASS = $pass
$env:WOOLLY_REQUIRE_UPLOAD_KEY = '1'
try {
    if ($PublicRelease) {
        [IO.File]::WriteAllText($ruleFile, $modeRx.Replace($ruleText, '${1}0'), $utf8)
        [IO.File]::WriteAllText($mediationFile, ($mediation | ConvertTo-Json), $utf8)
        Write-Host "공개 사본에 LevelPlay 실광고와 테스트 폰 보호를 적용했습니다." -ForegroundColor Yellow
    }
    $p = Start-Process -FilePath $unity -WindowStyle Hidden -Wait -PassThru -ArgumentList @(
        '-batchmode', '-nographics', '-projectPath', "`"$mirror`"", '-buildTarget', 'Android',
        '-executeMethod', $buildMethod, '-logFile', "`"$log`"")
} finally {
    if ($mediationOriginal) { [IO.File]::WriteAllBytes($mediationFile, $mediationOriginal) }
    if ($ruleOriginal) { [IO.File]::WriteAllBytes($ruleFile, $ruleOriginal) }
    Remove-Item Env:WOOLLY_KEYSTORE_PASS -ErrorAction SilentlyContinue
    Remove-Item Env:WOOLLY_REQUIRE_UPLOAD_KEY -ErrorAction SilentlyContinue
    Remove-Item Env:WOOLLY_KEYSTORE -ErrorAction SilentlyContinue
    $pass = $null
}
$result = Select-String -Path $log -Pattern '\[Android\] Build result:.*' | Select-Object -Last 1
$errors = Select-String -Path $log -Pattern '\[Android\] 업로드 키|error CS|BuildFailedException|Keystore was tampered|password was incorrect' | Select-Object -First 5
if ($p.ExitCode -ne 0 -or -not $result -or $result.Line -notmatch 'Succeeded') {
    Write-Host "빌드 실패 (종료 코드 $($p.ExitCode))" -ForegroundColor Red
    $errors | ForEach-Object { Write-Host "  $($_.Line.Trim())" }
    Write-Host "자세한 내용: $log"
    exit 1
}

# 3) 결과 복사 · 서명 확인
$code = [regex]::Match($result.Line, 'versionCode (\d+)').Groups[1].Value
$src = Join-Path (Join-Path $mirror 'Builds\Android') $bundleFile
$outDir = Join-Path $project 'Builds\Android'
New-Item -ItemType Directory -Force $outDir | Out-Null
$outputName = if ($PublicRelease) { "WoollyDefense_public_$code.aab" } else { "WoollyDefense_store_$code.aab" }
$dst = Join-Path $outDir $outputName
Copy-Item $src $dst -Force
$owner = (& $keytool -printcert -jarfile $dst 2>$null | Select-String 'CN=' | Select-Object -First 1).Line

Write-Host ""
Write-Host "완료" -ForegroundColor Green
Write-Host "  AAB        : $dst  ($([math]::Round((Get-Item $dst).Length / 1MB, 1)) MB)"
Write-Host "  versionCode: $code"
Write-Host "  서명       : $owner"
if ($PublicRelease) { Write-Host "공개 출시용 AAB" } else { Write-Host "내부 테스트용 AAB" }
