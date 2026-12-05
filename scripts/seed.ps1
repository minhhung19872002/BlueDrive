<#
.SYNOPSIS
  Dữ liệu mẫu để trình diễn / vận hành thử: 2 Space, tệp mẫu các loại, một site BlueSite cho mỗi tổ chức BlueID.
.DESCRIPTION
  Bật SEED_DEMO=true trong deploy/.env và khởi động lại API. Mỗi tổ chức nhận dữ liệu mẫu sau vòng đồng bộ danh bạ BlueID kế tiếp, khi
  đã có ít nhất 3 người được cấp giấy phép drive.standard (dùng tối đa 5 người đầu theo tên đăng nhập). Người dùng là của BlueID.
#>
$ErrorActionPreference = 'Stop'
$deploy = Join-Path (Split-Path -Parent $PSScriptRoot) 'deploy'
$envFile = Join-Path $deploy '.env'
if (-not (Test-Path $envFile)) { throw 'Chưa có deploy/.env. Chạy scripts/install.ps1 trước.' }
$content = Get-Content $envFile -Raw -Encoding UTF8
$content = [regex]::Replace($content, '(?m)^SEED_DEMO=.*$', 'SEED_DEMO=true')
Set-Content $envFile $content -Encoding utf8
Push-Location $deploy
try {
    docker compose up -d api
    Write-Host 'Đã bật dữ liệu mẫu: xuất hiện sau vòng đồng bộ danh bạ BlueID kế tiếp (khi khởi động API và mỗi 15 phút).' -ForegroundColor Green
}
finally { Pop-Location }
