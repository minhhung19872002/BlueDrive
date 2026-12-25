<#
.SYNOPSIS
  Ký APK phát hành bằng khoá riêng của BlueDrive (build-apk.ps1 ký tạm bằng khoá debug mẫu của React Native, khoá đó ai cũng có).
  Lần đầu tự tạo khoá trong KeyDir, ngoài repo. MẤT KHOÁ là không phát hành được bản cập nhật cho ứng dụng đã cài: phải sao lưu
  cả thư mục (android-release.p12 và android-release.pass) ra nơi khác. Không đưa vào repo, chat, nhật ký.
.EXAMPLE
  pwsh -File scripts/sign-apk.ps1 -Apk mobile/build-output/bluedrive-1.1.0-arm64-v8a-armeabi-v7a.apk -Out mobile/build-output/BlueDrive-1.1.0.apk
#>
param([Parameter(Mandatory)][string]$Apk, [Parameter(Mandatory)][string]$Out,
  [string]$KeyDir = (Join-Path $HOME '.bluedrive-keys'), [string]$Image = 'reactnativecommunity/react-native-android:v22.0')
$ErrorActionPreference = 'Stop'
$apkFile = Get-Item $Apk
$outFile = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Out)
if (Test-Path $outFile) { throw "Đã có $outFile." }
New-Item -ItemType Directory -Force $KeyDir | Out-Null
$store = Join-Path $KeyDir 'android-release.p12'; $pass = Join-Path $KeyDir 'android-release.pass'
if (-not (Test-Path $store)) {
  if (Test-Path $pass) { throw "Có mật khẩu mà không có khoá trong ${KeyDir}: khôi phục android-release.p12 từ bản sao lưu." }
  # Only this Windows account reads the folder.
  icacls $KeyDir /inheritance:r /grant:r "${env:USERNAME}:(OI)(CI)F" | Out-Null
  [IO.File]::WriteAllText($pass, [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(24)))
  docker run --rm -v "${KeyDir}:/k" $Image keytool -genkeypair -keystore /k/android-release.p12 -storetype PKCS12 -storepass:file /k/android-release.pass `
    -alias bluedrive -keyalg RSA -keysize 4096 -validity 12000 -dname 'CN=BlueDrive, O=BLUESTAR Technology, C=VN'
  if ($LASTEXITCODE -ne 0) { throw 'Tạo khoá thất bại.' }
  Write-Host "Đã tạo khoá phát hành trong $KeyDir — sao lưu thư mục này." -ForegroundColor Yellow
}
$script = @'
set -e
T=$(ls -d $ANDROID_HOME/build-tools/* | tail -1)
$T/zipalign -c -P 16 4 "/in/$1" || { echo "APK is not aligned"; exit 1; }
$T/apksigner sign --ks /k/android-release.p12 --ks-type PKCS12 --ks-key-alias bluedrive --ks-pass file:/k/android-release.pass --out "/out/$2" "/in/$1"
$T/apksigner verify --print-certs "/out/$2" | grep -E "DN|SHA-256"
'@ -replace "`r", ''
docker run --rm -v "${KeyDir}:/k:ro" -v "$($apkFile.DirectoryName):/in:ro" -v "$(Split-Path $outFile):/out" $Image bash -c $script sign $apkFile.Name (Split-Path $outFile -Leaf)
if ($LASTEXITCODE -ne 0) { throw 'Ký APK thất bại.' }
Remove-Item "$outFile.idsig" -ErrorAction SilentlyContinue
Write-Host "APK: $outFile" -ForegroundColor Green
