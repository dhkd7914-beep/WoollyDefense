# Google Play 설치본에서 확인한 테스트 기기 ID를 빌드 PC에만 보관합니다.
# 게임 프로젝트 바깥의 _Release 폴더에서 읽고 공개 빌드 사본에만 추가합니다.
function Get-WoollyTestIds([string]$Values) {
    foreach ($id in ($Values -split '[,;\s]+')) {
        if (!$id) { continue }
        if ($id -notmatch '^[0-9A-Fa-f]{32}$') { throw '테스트 기기 ID는 32자리 영문·숫자 조합이어야 합니다. 게임에서 다시 복사하세요.' }
        $id.ToUpperInvariant()
    }
}

function Add-WoollyLocalTestDevices([string]$Rules, [string]$DeviceFile) {
    $rx = [regex]'("Key":\s*"AdMobTestDeviceIds"[^}]*?"StrValue":\s*")([^"]*)(")'
    if ($rx.Matches($Rules).Count -ne 1) { throw '광고 테스트 기기 설정이 하나여야 합니다.' }
    $match = $rx.Match($Rules)
    $all = @(Get-WoollyTestIds $match.Groups[2].Value)
    if (Test-Path -LiteralPath $DeviceFile -PathType Leaf) {
        $all += @(Get-WoollyTestIds ([IO.File]::ReadAllText($DeviceFile)))
    }
    $all = @($all | Select-Object -Unique)
    if (!$all.Count) { throw '광고 테스트 기기가 없습니다. 먼저 테스트 폰을 등록하세요.' }
    $g = $match.Groups[2]
    return $Rules.Remove($g.Index,$g.Length).Insert($g.Index,($all -join ','))
}

if ($MyInvocation.InvocationName -ne '.') {
    $ErrorActionPreference = 'Stop'
    $projectRoot = Split-Path -Parent $PSScriptRoot
    $releaseDir = Join-Path (Split-Path -Parent $projectRoot) '_Release'
    $deviceFile = Join-Path $releaseDir 'ad-test-devices.txt'
    Write-Host '기기 소유자의 동의를 받은 뒤 Play 설치본의 메뉴에서 버전 표시를 5번 눌러 ID를 복사하세요.'
    $inputIds = @(Get-WoollyTestIds (Read-Host '기기 ID 입력'))
    if ($inputIds.Count -ne 1) { throw '기기 한 대씩 등록하세요.' }
    New-Item -ItemType Directory -Force -Path $releaseDir | Out-Null
    $existing = @()
    if (Test-Path -LiteralPath $deviceFile) {
        $existing = @(Get-WoollyTestIds ([IO.File]::ReadAllText($deviceFile)))
    }
    if ($existing -notcontains $inputIds[0]) {
        [IO.File]::AppendAllText($deviceFile,([Environment]::NewLine + $inputIds[0]),[Text.Encoding]::ASCII)
    }
    Write-Host '등록했습니다. 이 PC에서 다음 공개용 AAB를 만들고 Play에 업데이트하면 적용됩니다.'
}
