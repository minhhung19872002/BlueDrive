<#
.SYNOPSIS
  BlueDrive CI: build + test backend, dependency vulnerability gate (High/Critical), build + lint web, validate docker compose.
.EXAMPLE
  powershell -File scripts/ci.ps1            # full
  powershell -File scripts/ci.ps1 -SkipIntegration
#>
param(
    [switch]$SkipIntegration,
    [switch]$SkipWeb,
    [switch]$SkipMobile,
    [switch]$SkipDocker,
    [switch]$SkipAudit,
    [switch]$E2E
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

function Step($name, [scriptblock]$block) {
    Write-Host "==> $name" -ForegroundColor Cyan
    & $block
    if ($LASTEXITCODE -ne 0) { Write-Host "FAILED: $name" -ForegroundColor Red; exit $LASTEXITCODE }
}

Step 'dotnet build' { dotnet build BlueDrive.slnx -c Release --nologo }
if (-not $SkipAudit) {
    # npm audit reads package-lock.json only; skip it when the web and mobile parts are skipped (their CI jobs audit them).
    $audit = @{ SkipNpm = ($SkipWeb -and $SkipMobile) }
    Step 'dependency vulnerability scan (NuGet + npm, High/Critical)' { & "$PSScriptRoot/check-vulnerabilities.ps1" @audit }
}
Step 'unit tests' { dotnet test tests/BlueDrive.UnitTests -c Release --no-build --nologo }
Step 'desktop sync engine tests (reconciler, scenarios, simulation)' { dotnet test desktop/tests/BlueDrive.Sync.Tests -c Release --no-build --nologo }
if ($env:OS -eq 'Windows_NT') {
    Step 'desktop Files On-Demand tests (Cloud Files API, Windows only)' { dotnet test desktop/tests/BlueDrive.Sync.Windows.Tests -c Release --no-build --nologo }
    Step 'desktop app tests (view models, headless windows)' { dotnet test desktop/tests/BlueDrive.Desktop.Tests -c Release --no-build --nologo }
    Step 'desktop Windows 11 context menu (BlueDrive.Shell, COM)' { dotnet build desktop/src/BlueDrive.Shell -c Release --nologo -v q }
}
if (-not $SkipIntegration) {
    Step 'integration tests (Testcontainers, cần Docker)' { dotnet test tests/BlueDrive.IntegrationTests -c Release --no-build --nologo }
}
if (-not $SkipWeb) {
    Push-Location web
    Step 'npm ci' { npm ci --no-audit --no-fund }
    Step 'npm run lint' { npm run lint }
    Step 'npm run build' { npm run build }
    Step 'responsive layout (Playwright, API stubbed)' { npx playwright test -c playwright.layout.config.ts }
    Pop-Location
}
if (-not $SkipMobile) {
    Push-Location mobile
    Step 'mobile npm ci' { npm ci --no-audit --no-fund }
    Step 'mobile typecheck' { npx tsc --noEmit }
    Step 'mobile tests' { npm test }
    Step 'mobile lint' { npx expo lint }
    Pop-Location
}
if ($E2E) {
    Push-Location web
    Step 'Playwright E2E (cần stack đang chạy, E2E_BASE_URL/E2E_USERNAME/E2E_PASSWORD)' { npx playwright test }
    Pop-Location
}
if (-not $SkipDocker) {
    $env:POSTGRES_PASSWORD = 'ci'; $env:JWT_SECRET = 'ci_secret_ci_secret_ci_secret_ci_secret'
    $env:BLUEID_ISSUER = 'https://id.example/'; $env:BLUEID_RESOURCE = 'https://api.drive.example'; $env:BLUEID_PLATFORM_TENANT_ID = '00000000-0000-4000-8000-000000000001'
    $env:STORAGE_MASTER_KEY = 'AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA='; $env:ONLYOFFICE_JWT_SECRET = 'ci_office_ci_office_ci_office_ci_office'
    Step 'docker compose config' { docker compose -f deploy/docker-compose.yml config --quiet }
}
Write-Host 'CI OK' -ForegroundColor Green
