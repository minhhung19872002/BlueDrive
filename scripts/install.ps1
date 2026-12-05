<#
.SYNOPSIS
  Cài đặt trọn gói BlueDrive trên một máy chủ sạch (Windows/Linux có PowerShell 7 + Docker).
.DESCRIPTION
  1. Kiểm tra Docker / Docker Compose.
  2. Tạo deploy/.env với các khóa bí mật ngẫu nhiên (nếu chưa có).
  3. Build và khởi động toàn bộ dịch vụ, chờ hệ thống sẵn sàng.
  Đăng nhập là của BlueID (docs/chuyen-sang-blueid.md): cần issuer, mã tài nguyên BlueDrive, tenant nền tảng và tệp khoá riêng của client
  đã đăng ký ở BlueID. Quản trị viên là người có vai trò ứng dụng Drive.Admin ở BlueID.
.EXAMPLE
  powershell -File scripts/install.ps1 -BlueIdIssuer https://id.example.com/ -BlueIdResource https://api.drive.example.com -BlueIdPlatformTenant <guid> -BlueIdKeyFile C:\keys\bluedrive.key.pem
  powershell -File scripts/install.ps1 -Domain drive.example.gov.vn -AcmeEmail admin@example.gov.vn -BlueIdIssuer … -BlueIdResource … -BlueIdPlatformTenant … -BlueIdKeyFile …
#>
param(
    [string]$Domain = '',
    [string]$AcmeEmail = '',
    [int]$HttpPort = 80,
    [int]$HttpsPort = 443,
    [string]$BlueIdIssuer = '',
    [string]$BlueIdResource = '',
    [string]$BlueIdPlatformTenant = '',
    [string]$BlueIdKeyFile = '',
    [switch]$Demo,
    [switch]$EnableClamAv
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$deploy = Join-Path $root 'deploy'
$envFile = Join-Path $deploy '.env'

function Random-Secret([int]$length) {
    $chars = 'abcdefghijkmnpqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789'.ToCharArray()
    $bytes = [byte[]]::new($length)
    [System.Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
    -join ($bytes | ForEach-Object { $chars[$_ % $chars.Length] })
}

Write-Host '==> Kiểm tra Docker' -ForegroundColor Cyan
docker version --format '{{.Server.Version}}' | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'Docker chưa chạy. Vui lòng cài đặt/khởi động Docker trước.' }
docker compose version | Out-Null

if (-not (Test-Path $envFile)) {
    if (-not $BlueIdIssuer -or -not $BlueIdResource -or -not $BlueIdPlatformTenant -or -not $BlueIdKeyFile) {
        throw 'Cần -BlueIdIssuer, -BlueIdResource, -BlueIdPlatformTenant và -BlueIdKeyFile (BlueDrive đăng nhập qua BlueID).'
    }
    if (-not (Test-Path $BlueIdKeyFile)) { throw "Không tìm thấy tệp khoá $BlueIdKeyFile." }
    # The key stays on this server, readable by its owner: copied next to the stack, mounted read-only into api and worker.
    New-Item -ItemType Directory -Force (Join-Path $deploy 'blueid') | Out-Null
    Copy-Item $BlueIdKeyFile (Join-Path $deploy 'blueid/client.key.pem') -Force
    Write-Host '==> Tạo deploy/.env với khóa bí mật ngẫu nhiên' -ForegroundColor Cyan
    $masterKey = [byte[]]::new(32); [System.Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($masterKey)
    $gitSha = git -C $root rev-parse --short HEAD 2>$null
    if (-not $gitSha) { $gitSha = 'dev' }
    $baseUrl = if ($Domain) { "https://$Domain" } elseif ($HttpPort -ne 80) { "http://localhost:$HttpPort" } else { 'http://localhost' }
    # Windows PowerShell 5.1 reads BOM-less files as ANSI: without -Encoding the Vietnamese values end up double-encoded.
    $content = (Get-Content (Join-Path $deploy '.env.example') -Raw -Encoding UTF8)
    $replacements = [ordered]@{
        '(?m)^SITE_ADDRESS=.*$'          = "SITE_ADDRESS=$(if ($Domain) { $Domain } else { ':80' })"
        '(?m)^PUBLIC_BASE_URL=.*$'       = "PUBLIC_BASE_URL=$baseUrl"
        '(?m)^ACME_EMAIL=.*$'            = "ACME_EMAIL=$AcmeEmail"
        '(?m)^HTTP_PORT=.*$'             = "HTTP_PORT=$HttpPort"
        '(?m)^HTTPS_PORT=.*$'            = "HTTPS_PORT=$HttpsPort"
        '(?m)^POSTGRES_PASSWORD=.*$'     = "POSTGRES_PASSWORD=$(Random-Secret 32)"
        '(?m)^JWT_SECRET=.*$'            = "JWT_SECRET=$(Random-Secret 48)"
        '(?m)^ONLYOFFICE_JWT_SECRET=.*$' = "ONLYOFFICE_JWT_SECRET=$(Random-Secret 40)"
        '(?m)^STORAGE_MASTER_KEY=.*$'    = "STORAGE_MASTER_KEY=$([Convert]::ToBase64String($masterKey))"
        '(?m)^BLUEID_ISSUER=.*$'         = "BLUEID_ISSUER=$BlueIdIssuer"
        '(?m)^BLUEID_RESOURCE=.*$'       = "BLUEID_RESOURCE=$BlueIdResource"
        '(?m)^BLUEID_PLATFORM_TENANT_ID=.*$' = "BLUEID_PLATFORM_TENANT_ID=$BlueIdPlatformTenant"
        '(?m)^SEED_DEMO=.*$'             = "SEED_DEMO=$(if ($Demo) { 'true' } else { 'false' })"
        '(?m)^CLAMAV_ENABLED=.*$'        = "CLAMAV_ENABLED=$(if ($EnableClamAv) { 'true' } else { 'false' })"
        '(?m)^GIT_SHA=.*$'               = "GIT_SHA=$gitSha"
    }
    foreach ($k in $replacements.Keys) { $content = [regex]::Replace($content, $k, $replacements[$k]) }
    Set-Content -Path $envFile -Value $content -Encoding utf8
    # Secrets file readable by the owner only (Linux/macOS; Windows PowerShell 5.1 has no $IsWindows).
    if ($PSVersionTable.PSEdition -eq 'Core' -and -not $IsWindows) { chmod 600 $envFile }
    Write-Host '    QUAN TRỌNG: sao lưu deploy/.env ở nơi an toàn — mất STORAGE_MASTER_KEY sẽ không giải mã được dữ liệu.' -ForegroundColor Yellow
} else {
    Write-Host '==> Dùng deploy/.env hiện có' -ForegroundColor Cyan
}

Push-Location $deploy
try {
    $profiles = @(); if ($EnableClamAv -or (Select-String -Path $envFile -Pattern '^CLAMAV_ENABLED=true' -Quiet)) { $profiles = @('--profile', 'clamav') }
    Write-Host '==> Build và khởi động dịch vụ (lần đầu có thể mất 10-20 phút để tải image)' -ForegroundColor Cyan
    docker compose @profiles up -d --build
    if ($LASTEXITCODE -ne 0) { throw 'docker compose up thất bại.' }

    $port = (Select-String -Path $envFile -Pattern '^HTTP_PORT=(\d+)').Matches[0].Groups[1].Value
    $url = "http://localhost:$port/health"
    Write-Host "==> Chờ hệ thống sẵn sàng ($url)" -ForegroundColor Cyan
    $ok = $false
    for ($i = 0; $i -lt 90 -and -not $ok; $i++) {
        try { $ok = (Invoke-RestMethod $url -TimeoutSec 5).status -eq 'Healthy' } catch { Start-Sleep 5 }
    }
    if (-not $ok) { throw 'Hệ thống chưa sẵn sàng sau 7 phút. Xem log: docker compose logs api' }
    $publicUrl = (Select-String -Path $envFile -Pattern '^PUBLIC_BASE_URL=(.+)$').Matches[0].Groups[1].Value
    Write-Host ''
    Write-Host "BlueDrive đã sẵn sàng tại $publicUrl" -ForegroundColor Green
    Write-Host 'Đăng nhập bằng tài khoản BlueID; quản trị viên là người có vai trò ứng dụng Drive.Admin ở BlueID.' -ForegroundColor Green
    if ($Demo) { Write-Host 'Dữ liệu mẫu: xuất hiện sau vòng đồng bộ danh bạ BlueID đầu tiên của mỗi tổ chức (2 Space, tệp mẫu, một site).' -ForegroundColor Green }
}
finally { Pop-Location }
