<#
.SYNOPSIS
  Sample data for the real-tenant migration test (docs/chuyen-tu-microsoft365.md section 10b): seed, list, clean up.

.DESCRIPTION
  Works only inside one folder of one site's default document library, through Microsoft Graph with the test app's own
  credentials (Sites.Selected + a "fullcontrol" grant on that site only). Nothing outside the folder is written or deleted.

    seed      Creates the folder with Vietnamese names, nested folders, a file with several versions, a large file (upload
              session) and a file with unique permissions (shared with -ShareWith).
    manifest  Writes a JSON list of every item under the folder: path, size, QuickXorHash, version count, unique permissions.
              Compare it with BlueDrive's migration report (columns "QuickXorHash nguồn" / "QuickXorHash BlueDrive").
    cleanup   Deletes the folder (it goes to the site's recycle bin; empty that from the site if wanted).

  Credentials come from the environment only, never from parameters or files in the repository:
    M365_TEST_TENANT_ID, M365_TEST_CLIENT_ID, and either M365_TEST_CERT_THUMBPRINT (preferred: a certificate whose private key
    stays in Cert:\CurrentUser\My) or M365_TEST_CLIENT_SECRET

.EXAMPLE
  pwsh scripts/m365-test-site.ps1 seed -SiteUrl https://<tenant>.sharepoint.com/sites/<site> -ShareWith someone@<tenant-domain>
  pwsh scripts/m365-test-site.ps1 manifest -SiteUrl ... -Out $env:TEMP\m365-manifest.json
  pwsh scripts/m365-test-site.ps1 cleanup -SiteUrl ...
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory, Position = 0)][ValidateSet('seed', 'manifest', 'cleanup')][string]$Action,
    [Parameter(Mandatory)][string]$SiteUrl,
    [string]$Folder = 'BlueDrive migration test',
    [string]$ShareWith,
    [int]$LargeFileMb = 300,
    [int]$Versions = 4,
    [string]$Out,
    # Other clouds (GCC High, 21Vianet) or a local stand-in for trying the script.
    [string]$GraphBase = 'https://graph.microsoft.com/v1.0',
    [string]$LoginBase = 'https://login.microsoftonline.com'
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)

foreach ($name in 'M365_TEST_TENANT_ID', 'M365_TEST_CLIENT_ID') {
    if (-not [Environment]::GetEnvironmentVariable($name)) { throw "Set the environment variable $name first (never in the repository)." }
}
if (-not $env:M365_TEST_CERT_THUMBPRINT -and -not $env:M365_TEST_CLIENT_SECRET) {
    throw 'Set M365_TEST_CERT_THUMBPRINT (a certificate in Cert:\CurrentUser\My, preferred) or M365_TEST_CLIENT_SECRET.'
}

function ConvertTo-Base64Url([byte[]]$Bytes) { [Convert]::ToBase64String($Bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_') }

$tokenUrl = "$LoginBase/$($env:M365_TEST_TENANT_ID)/oauth2/v2.0/token"
$tokenBody = @{
    client_id  = $env:M365_TEST_CLIENT_ID
    scope      = "$(([Uri]$GraphBase).GetLeftPart([UriPartial]::Authority))/.default"
    grant_type = 'client_credentials'
}
if ($env:M365_TEST_CERT_THUMBPRINT) {
    # Client assertion signed with the certificate's private key, which stays in the user's certificate store (never exported).
    $cert = Get-Item "Cert:\CurrentUser\My\$($env:M365_TEST_CERT_THUMBPRINT.Trim())" -ErrorAction SilentlyContinue
    if (-not $cert -or -not $cert.HasPrivateKey) { throw 'M365_TEST_CERT_THUMBPRINT names no certificate with a private key in Cert:\CurrentUser\My.' }
    $now = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
    $utf8 = [Text.UTF8Encoding]::new($false)
    $header = @{ alg = 'RS256'; typ = 'JWT'; 'x5t#S256' = (ConvertTo-Base64Url ([Security.Cryptography.SHA256]::HashData($cert.RawData))) } | ConvertTo-Json -Compress
    $claims = @{ aud = $tokenUrl; iss = $env:M365_TEST_CLIENT_ID; sub = $env:M365_TEST_CLIENT_ID; jti = [guid]::NewGuid().ToString(); nbf = $now; exp = $now + 600 } | ConvertTo-Json -Compress
    $unsigned = "$(ConvertTo-Base64Url $utf8.GetBytes($header)).$(ConvertTo-Base64Url $utf8.GetBytes($claims))"
    $signature = [Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPrivateKey($cert).SignData($utf8.GetBytes($unsigned), [Security.Cryptography.HashAlgorithmName]::SHA256, [Security.Cryptography.RSASignaturePadding]::Pkcs1)
    $tokenBody.client_assertion_type = 'urn:ietf:params:oauth:client-assertion-type:jwt-bearer'
    $tokenBody.client_assertion = "$unsigned.$(ConvertTo-Base64Url $signature)"
}
else { $tokenBody.client_secret = $env:M365_TEST_CLIENT_SECRET }
$tokenReply = Invoke-RestMethod -Method Post -Uri $tokenUrl -Body $tokenBody
$headers = @{ Authorization = "Bearer $($tokenReply.access_token)" }
$graph = $GraphBase.TrimEnd('/')

function Invoke-Graph([string]$Method, [string]$Path, $Body, [string]$ContentType = 'application/json') {
    $uri = if ($Path -match '^https?://') { $Path } else { "$graph$Path" }
    $params = @{ Method = $Method; Uri = $uri; Headers = $headers }
    if ($null -ne $Body) {
        # Assigned in each branch: an if-expression would unroll a byte[] into object[] and send it as text.
        if ($Body -is [byte[]] -or $Body -is [string]) { $params.Body = $Body } else { $params.Body = $Body | ConvertTo-Json -Depth 10 }
        $params.ContentType = $ContentType
    }
    for ($attempt = 1; ; $attempt++) {
        try { return Invoke-RestMethod @params }
        catch {
            $status = [int]($_.Exception.Response.StatusCode ?? 0)
            if ($attempt -lt 5 -and ($status -eq 429 -or $status -ge 500)) { Start-Sleep -Seconds (2 * $attempt); continue }
            throw
        }
    }
}

function Get-PathSegment([string]$Path) { ($Path -split '/' | ForEach-Object { [Uri]::EscapeDataString($_) }) -join '/' }

$site = [Uri]$SiteUrl
$siteInfo = Invoke-Graph GET "/sites/$($site.Host):$($site.AbsolutePath.TrimEnd('/'))"
$drive = Invoke-Graph GET "/sites/$($siteInfo.id)/drive"
$driveId = $drive.id
Write-Host "Site and library found; working only under '$Folder'."

function Get-DriveItem([string]$Path) {
    try { Invoke-Graph GET "/drives/$driveId/root:/$(Get-PathSegment $Path)" } catch { $null }
}

function New-Folder([string]$Parent, [string]$Name) {
    $parentRef = if ($Parent) { "root:/$(Get-PathSegment $Parent):" } else { 'root' }
    Invoke-Graph POST "/drives/$driveId/$parentRef/children" @{ name = $Name; folder = @{}; '@microsoft.graph.conflictBehavior' = 'replace' }
}

function Write-DriveFile([string]$Path, [byte[]]$Bytes) {
    Invoke-Graph PUT "/drives/$driveId/root:/$(Get-PathSegment $Path):/content" $Bytes 'application/octet-stream'
}

function Send-Large([string]$Path, [long]$Size) {
    $session = Invoke-Graph POST "/drives/$driveId/root:/$(Get-PathSegment $Path):/createUploadSession" @{ item = @{ '@microsoft.graph.conflictBehavior' = 'replace' } }
    $chunk = 320KB * 32  # a multiple of 320 KiB, as Graph requires
    $buffer = [byte[]]::new($chunk)
    $random = [Random]::new(20261207)
    for ($offset = 0L; $offset -lt $Size; $offset += $chunk) {
        $length = [int][Math]::Min($chunk, $Size - $offset)
        $random.NextBytes($buffer)
        # Assigned in each branch: an if-expression would unroll the byte[] into object[] and send it as text.
        if ($length -eq $chunk) { $part = $buffer } else { $part = [byte[]]::new($length); [Array]::Copy($buffer, $part, $length) }
        Invoke-RestMethod -Method Put -Uri $session.uploadUrl -Body $part -ContentType 'application/octet-stream' `
            -Headers @{ 'Content-Range' = "bytes $offset-$($offset + $length - 1)/$Size" } | Out-Null
        Write-Progress -Activity "Uploading $Path" -PercentComplete ([int](100 * ($offset + $length) / $Size))
    }
    Write-Progress -Activity "Uploading $Path" -Completed
}

function Get-Tree([string]$Path) {
    $item = Get-DriveItem $Path
    if (-not $item) { return }
    $queue = [System.Collections.Generic.Queue[object]]::new()
    $queue.Enqueue(@{ Item = $item; Path = $Path })
    while ($queue.Count) {
        $current = $queue.Dequeue()
        $current
        if ($current.Item.PSObject.Properties['folder']) {
            $next = "/drives/$driveId/items/$($current.Item.id)/children?`$top=200"
            while ($next) {
                $page = Invoke-Graph GET $next
                foreach ($child in $page.value) { $queue.Enqueue(@{ Item = $child; Path = "$($current.Path)/$($child.name)" }) }
                $next = $page.PSObject.Properties['@odata.nextLink'] ? $page.'@odata.nextLink' : $null
            }
        }
    }
}

switch ($Action) {
    'seed' {
        if (Get-DriveItem $Folder) { throw "'$Folder' already exists: run cleanup first (or pass another -Folder)." }
        New-Folder '' $Folder | Out-Null
        foreach ($sub in 'Hồ sơ dự án', 'Hồ sơ dự án/Báo cáo quý', 'Tài liệu chung', 'Quyền riêng') {
            $parent = Split-Path "$Folder/$sub" -Parent
            New-Folder ($parent -replace '\\', '/') (Split-Path $sub -Leaf) | Out-Null
        }
        $utf8 = [Text.UTF8Encoding]::new($false)
        Write-DriveFile "$Folder/Tài liệu chung/Ghi chú cuộc họp.txt" $utf8.GetBytes("Biên bản họp thử nghiệm chuyển dữ liệu.`nNgày: 07/12/2026`n") | Out-Null
        Write-DriveFile "$Folder/Hồ sơ dự án/Báo cáo quý/Đề xuất ngân sách – bản nháp.txt" $utf8.GetBytes("Bản nháp đề xuất.`n") | Out-Null
        Write-DriveFile "$Folder/Tài liệu chung/Tên có ký tự đặc biệt # % & (1).txt" $utf8.GetBytes("Tên tệp có ký tự đặc biệt.`n") | Out-Null
        # Several versions: each upload of the same path is a new version of one item.
        $versioned = "$Folder/Hồ sơ dự án/Kế hoạch triển khai.txt"
        for ($v = 1; $v -le $Versions; $v++) { Write-DriveFile $versioned $utf8.GetBytes("Kế hoạch triển khai — phiên bản $v`n" * $v) | Out-Null }
        Send-Large "$Folder/Tài liệu chung/Tệp lớn ($LargeFileMb MB).bin" ([long]$LargeFileMb * 1MB)
        $restricted = Write-DriveFile "$Folder/Quyền riêng/Hợp đồng mật.txt" $utf8.GetBytes("Tệp có quyền riêng.`n")
        if ($ShareWith) {
            Invoke-Graph POST "/drives/$driveId/items/$($restricted.id)/invite" @{
                recipients = @(@{ email = $ShareWith }); roles = @('read'); requireSignIn = $true; sendInvitation = $false
            } | Out-Null
            Write-Host "Unique permission: 'Quyền riêng/Hợp đồng mật.txt' shared read-only with the given person."
        }
        else { Write-Warning 'No -ShareWith: the unique-permission file keeps inherited permissions.' }
        Write-Host "Seeded '$Folder'. Next: run the BlueDrive migration on this site, then 'manifest' to compare."
    }
    'manifest' {
        $rows = foreach ($node in Get-Tree $Folder) {
            $item = $node.Item
            $isFile = [bool]$item.PSObject.Properties['file']
            $versions = if ($isFile) { @((Invoke-Graph GET "/drives/$driveId/items/$($item.id)/versions").value).Count } else { $null }
            $permissions = @((Invoke-Graph GET "/drives/$driveId/items/$($item.id)/permissions").value)
            [ordered]@{
                path         = $node.Path
                kind         = $isFile ? 'file' : 'folder'
                size         = $isFile ? $item.size : $null
                quickXorHash = $isFile -and $item.file.PSObject.Properties['hashes'] ? $item.file.hashes.quickXorHash : $null
                versions     = $versions
                # Permissions not inherited from the parent (Graph marks inherited ones with inheritedFrom).
                uniquePermissions = @($permissions | Where-Object { -not $_.PSObject.Properties['inheritedFrom'] } | ForEach-Object {
                        [ordered]@{ roles = $_.roles; who = $_.PSObject.Properties['grantedToV2'] ? ($_.grantedToV2 | ConvertTo-Json -Compress -Depth 5) : $null }
                    }).Count
            }
        }
        $json = $rows | ConvertTo-Json -Depth 6
        if ($Out) { $json | Set-Content -Encoding utf8 $Out; Write-Host "Wrote $(@($rows).Count) items to $Out (outside the repository: it names people)." }
        else { $json }
    }
    'cleanup' {
        $item = Get-DriveItem $Folder
        if (-not $item) { Write-Host "'$Folder' is not there: nothing to clean."; return }
        Invoke-Graph DELETE "/drives/$driveId/items/$($item.id)" | Out-Null
        Write-Host "Deleted '$Folder' (now in the site's recycle bin)."
    }
}
