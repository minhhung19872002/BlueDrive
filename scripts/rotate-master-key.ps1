<#
.SYNOPSIS
  Đổi khóa chủ mã hóa (STORAGE_MASTER_KEY).
.DESCRIPTION
  Trước và sau khi đổi, script mở thử mọi tệp đã lưu; sau khi đổi mà có tệp không mở được thì tự quay lại khóa cũ.
  Tệp đã lưu không phải mã lại: chỉ các khóa dữ liệu trong CSDL được bọc lại bằng khóa mới, trong một transaction. api và worker dừng trong
  lúc chạy. Không in khóa ra màn hình. Chạy dở (mất điện, mất kết nối) thì chạy lại: script dùng tiếp khóa mới đã sinh.
.EXAMPLE
  powershell -File scripts/rotate-master-key.ps1
#>
param([switch]$Yes)
$ErrorActionPreference = 'Stop'
if (-not $Yes) {
    $answer = Read-Host "api và worker sẽ dừng trong lúc đổi khóa. Hãy sao lưu trước. Gõ 'DOI KHOA' để tiếp tục"
    if ($answer -ne 'DOI KHOA') { Write-Host 'Đã hủy.'; exit 1 }
}
Push-Location (Join-Path (Split-Path -Parent $PSScriptRoot) 'deploy')
try {
    $utf8 = New-Object System.Text.UTF8Encoding $false
    $envFile = Join-Path (Get-Location) '.env'
    $pending = Join-Path (Get-Location) '.env.new-master-key'
    $text = [IO.File]::ReadAllText($envFile)
    if ($text -notmatch '(?m)^STORAGE_MASTER_KEY=\S') { throw 'deploy/.env không có STORAGE_MASTER_KEY.' }
    # Files that do not open now would look like a failure of the new key. (An unfinished run has the database under the new key already.)
    if (-not (Test-Path $pending)) {
        docker compose run --rm --no-deps worker verify-files quick
        if ($LASTEXITCODE -ne 0) { throw 'Có tệp không mở được với khóa hiện tại (xem ở trên): chưa đổi gì.' }
    }
    # Written before the database changes, so the new key can never be lost.
    if (-not (Test-Path $pending)) {
        $bytes = [byte[]]::new(32); [System.Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
        [IO.File]::WriteAllText($pending, [Convert]::ToBase64String($bytes), $utf8)
    }
    $key = [IO.File]::ReadAllText($pending).Trim()
    if ([Convert]::FromBase64String($key).Length -ne 32) { throw 'Tệp deploy/.env.new-master-key hỏng.' }
    docker compose stop api worker
    $env:NEW_STORAGE_MASTER_KEY = $key
    docker compose run --rm --no-deps -e NEW_STORAGE_MASTER_KEY worker rotate-master-key
    $code = $LASTEXITCODE
    $env:NEW_STORAGE_MASTER_KEY = $null
    if ($code -ne 0) {
        docker compose start api worker
        throw 'Đổi khóa thất bại. Hệ thống chạy lại với khóa cũ; xem lỗi ở trên rồi chạy lại script (giữ tệp deploy/.env.new-master-key).'
    }
    # Everything must open with the new key before the system starts with it; otherwise back to the old one.
    $env:Storage__MasterKey = $key
    docker compose run --rm --no-deps -e Storage__MasterKey worker verify-files quick
    if ($LASTEXITCODE -ne 0) {
        $env:NEW_STORAGE_MASTER_KEY = [regex]::Match($text, '(?m)^STORAGE_MASTER_KEY=([^\r\n]*)').Groups[1].Value
        docker compose run --rm --no-deps -e Storage__MasterKey -e NEW_STORAGE_MASTER_KEY worker rotate-master-key
        $code = $LASTEXITCODE
        $env:NEW_STORAGE_MASTER_KEY = $null; $env:Storage__MasterKey = $null
        if ($code -ne 0) { throw 'Không quay lại được khóa cũ. api và worker đang dừng; giữ nguyên deploy/.env và deploy/.env.new-master-key, phục hồi từ bản sao lưu nếu cần.' }
        docker compose start api worker
        throw 'Có tệp không mở được bằng khóa mới (xem ở trên). Đã quay lại khóa cũ, hệ thống chạy lại như trước.'
    }
    $env:Storage__MasterKey = $null
    $old = ".env.before-key-rotation-$(Get-Date -Format yyyyMMddHHmmss)"
    Copy-Item $envFile (Join-Path (Get-Location) $old)
    $line = "STORAGE_MASTER_KEY=$key"
    [IO.File]::WriteAllText($envFile, [regex]::Replace($text, '(?m)^STORAGE_MASTER_KEY=[^\r\n]*', { param($m) $line }), $utf8)
    Remove-Item $pending
    docker compose up -d --no-build --wait --wait-timeout 600 api worker
    if ($LASTEXITCODE -ne 0) { throw 'Đã đổi khóa nhưng dịch vụ chưa khởi động xong: xem docker compose logs api worker.' }
    Write-Host 'Đã đổi khóa chủ. Sao lưu deploy/.env ra nơi an toàn và chạy một bản sao lưu đầy đủ mới.' -ForegroundColor Green
    Write-Host "Bản sao lưu cũ vẫn cần khóa cũ (deploy/$old): xóa tệp đó khi đã xóa các bản sao lưu cũ."
}
finally { Pop-Location }
