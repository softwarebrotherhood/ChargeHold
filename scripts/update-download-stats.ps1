<#
.SYNOPSIS
    Fetches GitHub Releases download_count stats, updates daily/weekly history JSON,
    and injects the latest numbers directly into docs/index.html.
.PARAMETER Repository
    GitHub repository in "owner/repo" format (default: softwarebrotherhood/ChargeHold).
.PARAMETER StatsJsonPath
    Path to the JSON history file (default: docs/data/download-stats.json).
.PARAMETER IndexHtmlPath
    Path to docs/index.html (default: docs/index.html).
.PARAMETER Token
    Optional GitHub token (uses $env:GITHUB_TOKEN automatically if present).
.PARAMETER DateOverride
    Optional yyyy-MM-dd date override for testing.
#>

[CmdletBinding()]
param(
    [string]$Repository = "softwarebrotherhood/ChargeHold",
    [string]$StatsJsonPath = "docs/data/download-stats.json",
    [string]$IndexHtmlPath = "docs/index.html",
    [string]$Token = $env:GITHUB_TOKEN,
    [string]$DateOverride
)

$ErrorActionPreference = "Stop"

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$rootDir = (Get-Item (Join-Path $scriptDir "..")).FullName

if (-not [System.IO.Path]::IsPathRooted($StatsJsonPath)) {
    $StatsJsonPath = Join-Path $rootDir $StatsJsonPath
}
if (-not [System.IO.Path]::IsPathRooted($IndexHtmlPath)) {
    $IndexHtmlPath = Join-Path $rootDir $IndexHtmlPath
}

$statsDir = Split-Path -Parent $StatsJsonPath
if (-not (Test-Path $statsDir)) {
    New-Item -ItemType Directory -Path $statsDir -Force | Out-Null
}

# 1. Fetch Releases from GitHub API
$headers = @{
    "User-Agent" = "ChargeHold-Stats-Updater"
    "Accept"     = "application/vnd.github+json"
}
if (-not [string]::IsNullOrWhiteSpace($Token)) {
    $headers["Authorization"] = "Bearer $Token"
}

$apiUrl = "https://api.github.com/repos/$Repository/releases?per_page=100"
Write-Host "Fetching releases from $apiUrl ..." -ForegroundColor Cyan
$releases = Invoke-RestMethod -Uri $apiUrl -Headers $headers -Method Get

$totalDownloads = 0
$installerDownloads = 0
$portableDownloads = 0
$zipDownloads = 0
$releaseSummaries = @()

foreach ($rel in $releases) {
    if ($rel.draft) { continue }

    $relTotal = 0
    $relInstaller = 0
    $relPortable = 0
    $relZip = 0

    foreach ($asset in $rel.assets) {
        $name = [string]$asset.name
        $count = [int]$asset.download_count

        # Count only executable and archive packages (skip checksum/text files)
        if ($name -match '\.(exe|msi|zip)$') {
            $relTotal += $count
            if ($name -match 'Setup.*\.exe$') {
                $relInstaller += $count
            } elseif ($name -match '\.exe$') {
                $relPortable += $count
            } elseif ($name -match '\.zip$') {
                $relZip += $count
            }
        }
    }

    $totalDownloads += $relTotal
    $installerDownloads += $relInstaller
    $portableDownloads += $relPortable
    $zipDownloads += $relZip

    $releaseSummaries += [PSCustomObject]@{
        tag       = [string]$rel.tag_name
        downloads = $relTotal
        installer = $relInstaller
        portable  = $relPortable
        zip       = $relZip
    }
}

# 2. Resolve Snapshot Date (UTC)
$utcNow = (Get-Date).ToUniversalTime()
if (-not [string]::IsNullOrWhiteSpace($DateOverride)) {
    $snapshotDate = $DateOverride
} elseif ($env:GITHUB_EVENT_NAME -eq "schedule") {
    # GitHub can queue 23:55 UTC cron jobs by 1-4 hours past midnight; attribute runs before 06:00 UTC to the closing day
    $snapshotDate = if ($utcNow.Hour -lt 6) {
        $utcNow.AddDays(-1).ToString("yyyy-MM-dd")
    } else {
        $utcNow.ToString("yyyy-MM-dd")
    }
} else {
    $snapshotDate = $utcNow.ToString("yyyy-MM-dd")
}

# 3. Load Existing History and Merge Snapshot
$history = New-Object System.Collections.Generic.List[object]
if (Test-Path $StatsJsonPath) {
    try {
        $existingJson = Get-Content -Path $StatsJsonPath -Raw | ConvertFrom-Json
        if ($existingJson.dailyHistory) {
            foreach ($entry in $existingJson.dailyHistory) {
                $history.Add([PSCustomObject]@{
                    date       = [string]$entry.date
                    total      = [int]$entry.total
                    delta      = [int]$entry.delta
                    isBaseline = [bool]($entry.PSObject.Properties["isBaseline"] -and $entry.isBaseline)
                })
            }
        }
    } catch {
        Write-Warning "Could not parse existing $StatsJsonPath, starting fresh history."
    }
}

# Sort existing history by date
$sortedHistory = @($history | Sort-Object date)

# Seed a baseline entry for yesterday on the very first run so today's 23:55 run computes a true delta
if ($sortedHistory.Count -eq 0) {
    $yesterdayDate = ([DateTime]::ParseExact($snapshotDate, "yyyy-MM-dd", [System.Globalization.CultureInfo]::InvariantCulture)).AddDays(-1).ToString("yyyy-MM-dd")
    $sortedHistory = @(
        [PSCustomObject]@{
            date       = $yesterdayDate
            total      = $totalDownloads
            delta      = 0
            isBaseline = $true
        }
    )
}

# Find the most recent entry strictly before $snapshotDate
$previousEntry = $sortedHistory | Where-Object { $_.date -lt $snapshotDate } | Select-Object -Last 1
$todayDelta = if ($previousEntry) {
    [Math]::Max(0, $totalDownloads - [int]$previousEntry.total)
} else {
    0
}

# Update or append $snapshotDate
$updatedList = @($sortedHistory | Where-Object { $_.date -ne $snapshotDate })
$updatedList += [PSCustomObject]@{
    date       = $snapshotDate
    total      = $totalDownloads
    delta      = $todayDelta
    isBaseline = $false
}

# Keep up to 90 days of daily snapshots
$updatedList = @($updatedList | Sort-Object date | Select-Object -Last 90)

# 4. Calculate Daily, Weekly (last 7 days), and Monthly (last 30 days) sums
$cutoff7 = ([DateTime]::ParseExact($snapshotDate, "yyyy-MM-dd", [System.Globalization.CultureInfo]::InvariantCulture)).AddDays(-6).ToString("yyyy-MM-dd")
$cutoff30 = ([DateTime]::ParseExact($snapshotDate, "yyyy-MM-dd", [System.Globalization.CultureInfo]::InvariantCulture)).AddDays(-29).ToString("yyyy-MM-dd")

$weeklyDownloads = 0
$monthlyDownloads = 0
foreach ($item in $updatedList) {
    if (-not $item.isBaseline) {
        if ($item.date -ge $cutoff7) { $weeklyDownloads += [int]$item.delta }
        if ($item.date -ge $cutoff30) { $monthlyDownloads += [int]$item.delta }
    }
}

$updatedAtIso = $utcNow.ToString("yyyy-MM-ddTHH:mm:ssZ")
$updatedAtDisplay = $utcNow.ToString("yyyy-MM-dd HH:mm 'UTC'")

$statsPayload = [PSCustomObject]@{
    repository         = $Repository
    updatedAt          = $updatedAtIso
    snapshotDate       = $snapshotDate
    totalDownloads     = $totalDownloads
    todayDownloads     = $todayDelta
    weeklyDownloads    = $weeklyDownloads
    monthlyDownloads   = $monthlyDownloads
    breakdown          = [PSCustomObject]@{
        installer = $installerDownloads
        portable  = $portableDownloads
        zip       = $zipDownloads
    }
    releases           = $releaseSummaries
    dailyHistory       = $updatedList
}

$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
$jsonText = $statsPayload | ConvertTo-Json -Depth 6
[System.IO.File]::WriteAllText($StatsJsonPath, $jsonText + "`n", $utf8NoBom)
Write-Host "Updated $StatsJsonPath (Total: $totalDownloads, Daily: $todayDelta, Weekly: $weeklyDownloads)" -ForegroundColor Green

# 5. Inject Updated Counters Directly into docs/index.html
if (Test-Path $IndexHtmlPath) {
    $html = [System.IO.File]::ReadAllText($IndexHtmlPath, $utf8NoBom)

    $formattedTotal = $totalDownloads.ToString("N0", [System.Globalization.CultureInfo]::InvariantCulture)
    $formattedDaily = "+$($todayDelta.ToString('N0', [System.Globalization.CultureInfo]::InvariantCulture))"
    $formattedWeekly = "+$($weeklyDownloads.ToString('N0', [System.Globalization.CultureInfo]::InvariantCulture))"

    $replacements = @{
        'TOTAL_DOWNLOADS'   = $formattedTotal
        'DAILY_DOWNLOADS'   = $formattedDaily
        'WEEKLY_DOWNLOADS'  = $formattedWeekly
        'UPDATED_AT'        = $updatedAtDisplay
    }

    foreach ($key in $replacements.Keys) {
        $val = $replacements[$key]
        $pattern = "(<!-- STATS:$key -->).*?(<!-- /STATS:$key -->)"
        $replacement = "`${1}$val`${2}"
        $html = [regex]::Replace($html, $pattern, $replacement, [System.Text.RegularExpressions.RegexOptions]::Singleline)
    }

    [System.IO.File]::WriteAllText($IndexHtmlPath, $html, $utf8NoBom)
    Write-Host "Injected live stats into $IndexHtmlPath" -ForegroundColor Green
} else {
    Write-Warning "Index file not found at $IndexHtmlPath"
}
