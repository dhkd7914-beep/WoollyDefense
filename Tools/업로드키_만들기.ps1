# Google Play 업로드 키 만들기 (한 번만)
#   실행:  powershell -ExecutionPolicy Bypass -File "D:\Project_1\WollyDefece\WollyDefence\Tools\업로드키_만들기.ps1"
#
# - 키 파일은 저장소 밖에 만든다:  D:\Project_1\WollyDefece\_Release\woollydefense-upload.jks  (git 에 올라가지 않음)
# - 비밀번호는 Windows 비밀번호 창에서 두 번 묻는다. 이 비밀번호를 잃어버리면 이 키로 더는 업로드할 수 없다.
#   (Play 앱 서명을 쓰면 Play Console 에서 업로드 키 재설정을 요청할 수는 있지만 며칠 걸린다)
# - 만든 뒤 키 파일과 비밀번호를 안전한 곳(비밀번호 관리자, 외장 드라이브 등)에 따로 백업해 둘 것.

$ErrorActionPreference = 'Stop'
# 비밀번호는 Windows 비밀번호 창으로 받는다 (터미널에 따라 콘솔 입력이 안 되는 경우가 있어서)
function Read-KeyPassword([string]$message) {
    $c = Get-Credential -UserName 'upload' -Message $message
    if (-not $c) { throw "비밀번호 입력을 취소했습니다." }
    return $c.GetNetworkCredential().Password
}
$project = Split-Path -Parent $PSScriptRoot
$releaseDir = Join-Path (Split-Path -Parent $project) '_Release'
$keystore = Join-Path $releaseDir 'woollydefense-upload.jks'
$alias = 'upload'
$unityRoot = 'C:\Program Files\Unity\Hub\Editor\6000.6.10f1\Editor\Data\PlaybackEngines\AndroidPlayer\OpenJDK\bin'
$keytool = Join-Path $unityRoot 'keytool.exe'

if (-not (Test-Path $keytool)) {
    $cmd = Get-Command keytool -ErrorAction SilentlyContinue
    if ($cmd) { $keytool = $cmd.Source } else { throw "keytool 을 찾지 못했습니다 (Unity Android 모듈의 OpenJDK 필요): $keytool" }
}
$cert = Join-Path $releaseDir 'upload_certificate.pem'
if (Test-Path $keystore) {
    # 2026-12-01 패키지를 com.wkh.woollydefense 로 바꾸면서 KindHero 이름이 든 예전 키는 따로 옮겨 두고 새로 만든다
    $oldOwner = if (Test-Path $cert) { (& $keytool -printcert -file $cert) -join "`n" } else { '' }
    if ($oldOwner -match 'O=KindHero') {
        $backup = Join-Path $releaseDir 'old_kindhero_key'
        if (Test-Path (Join-Path $backup 'woollydefense-upload.jks')) { throw "예전 키 보관 폴더에 이미 키가 있습니다: $backup — 확인 후 다시 실행하세요." }
        New-Item -ItemType Directory -Force $backup | Out-Null
        Move-Item -LiteralPath $keystore, $cert -Destination $backup
        Write-Host "예전 업로드 키(O=KindHero, 예전 앱 com.kindhero.woollydefense 용)를 옮겨 두었습니다: $backup" -ForegroundColor Yellow
        Write-Host "  지우지 말고 비밀번호와 함께 보관하세요 (예전 앱에 다시 올릴 일이 생기면 필요)."
    } else {
        Write-Host "이미 업로드 키가 있습니다: $keystore" -ForegroundColor Yellow
        Write-Host "새로 만들면 Play Console 에 등록된 키와 달라져 업로드가 거부됩니다. 지우지 말고 그대로 쓰세요."
        exit 1
    }
}
New-Item -ItemType Directory -Force $releaseDir | Out-Null

Write-Host ""
Write-Host "업로드 키를 만듭니다: $keystore" -ForegroundColor Cyan
Write-Host "비밀번호 창이 뜹니다 (사용자 이름 칸은 그대로 두고 암호 칸만 입력). 6자 이상으로 정하고 꼭 따로 적어 두세요."
$pw = Read-KeyPassword "업로드 키 비밀번호를 정하세요 (6자 이상)"
if ($pw.Length -lt 6) { throw "비밀번호는 6자 이상이어야 합니다." }
$pw2 = Read-KeyPassword "확인을 위해 같은 비밀번호를 한 번 더 입력하세요"
if ($pw -ne $pw2) { throw "두 비밀번호가 다릅니다. 다시 실행하세요." }
$pw2 = $null

# 비밀번호는 이 프로세스의 환경 변수로만 keytool 에 넘긴다 (명령줄 · 파일에 남지 않음)
$env:WOOLLY_KS_PW = $pw
try {
    & $keytool -genkeypair -v -storetype PKCS12 -keystore $keystore -alias $alias `
        -keyalg RSA -keysize 2048 -validity 10000 `
        -dname 'CN=Woolly Defense, O=WKH, C=KR' -storepass:env WOOLLY_KS_PW
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path $keystore)) { throw "키를 만들지 못했습니다 (keytool 종료 코드 $LASTEXITCODE)" }

    # Play Console 이 업로드 인증서를 물을 때 쓰는 공개 인증서 (비밀 아님)
    & $keytool -exportcert -rfc -keystore $keystore -alias $alias -file $cert -storepass:env WOOLLY_KS_PW
} finally {
    Remove-Item Env:WOOLLY_KS_PW -ErrorAction SilentlyContinue
    $pw = $null
}
Write-Host ""
Write-Host "완료" -ForegroundColor Green
Write-Host "  업로드 키   : $keystore"
Write-Host "  공개 인증서 : $cert"
Write-Host "다음: Tools\스토어용_AAB_빌드.ps1 로 스토어용 AAB 를 만드세요."
