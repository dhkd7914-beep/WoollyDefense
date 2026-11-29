# Google Play 업로드 키 만들기 (한 번만)
#   실행:  powershell -ExecutionPolicy Bypass -File "D:\Project_1\WollyDefece\WollyDefence\Tools\업로드키_만들기.ps1"
#
# - 키 파일은 저장소 밖에 만든다:  D:\Project_1\WollyDefece\_Release\woollydefense-upload.jks  (git 에 올라가지 않음)
# - 비밀번호는 keytool 이 직접 묻는다 (화면에 보이지 않음). 이 비밀번호를 잃어버리면 이 키로 더는 업로드할 수 없다.
#   (Play 앱 서명을 쓰면 Play Console 에서 업로드 키 재설정을 요청할 수는 있지만 며칠 걸린다)
# - 만든 뒤 키 파일과 비밀번호를 안전한 곳(비밀번호 관리자, 외장 드라이브 등)에 따로 백업해 둘 것.

$ErrorActionPreference = 'Stop'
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
if (Test-Path $keystore) {
    Write-Host "이미 업로드 키가 있습니다: $keystore" -ForegroundColor Yellow
    Write-Host "새로 만들면 Play Console 에 등록된 키와 달라져 업로드가 거부됩니다. 지우지 말고 그대로 쓰세요."
    exit 1
}
New-Item -ItemType Directory -Force $releaseDir | Out-Null

Write-Host ""
Write-Host "업로드 키를 만듭니다: $keystore" -ForegroundColor Cyan
Write-Host "곧 '키 저장소 비밀번호'를 두 번 묻습니다. 6자 이상으로 정하고 꼭 따로 적어 두세요."
Write-Host ""
& $keytool -genkeypair -v -storetype PKCS12 -keystore $keystore -alias $alias `
    -keyalg RSA -keysize 2048 -validity 10000 `
    -dname 'CN=Woolly Defense, O=KindHero, C=KR'
if ($LASTEXITCODE -ne 0 -or -not (Test-Path $keystore)) { throw "키를 만들지 못했습니다 (keytool 종료 코드 $LASTEXITCODE)" }

# Play Console 이 업로드 인증서를 물을 때 쓰는 공개 인증서 (비밀 아님)
$cert = Join-Path $releaseDir 'upload_certificate.pem'
Write-Host ""
Write-Host "공개 인증서를 내보냅니다 — 방금 정한 비밀번호를 한 번 더 넣어 주세요."
& $keytool -exportcert -rfc -keystore $keystore -alias $alias -file $cert
Write-Host ""
Write-Host "완료" -ForegroundColor Green
Write-Host "  업로드 키   : $keystore"
Write-Host "  공개 인증서 : $cert"
Write-Host "다음: Tools\스토어용_AAB_빌드.ps1 로 스토어용 AAB 를 만드세요."
