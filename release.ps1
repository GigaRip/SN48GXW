# release.ps1 — build, sign, package, and publish an SN-48GX for Windows release.
#
# Usage:
#   .\release.ps1 0.1.1     explicit version (must be above the current published release)
#   .\release.ps1           auto-increment the patch of the current published release
#
# One-time prerequisites:
#   Everything build-release.ps1 lists for signing.
#   winget install OpenJS.NodeJS.LTS; npm install -g wrangler; wrangler login   # R2 upload
#   winget install GitHub.cli; gh auth login                 # publishes the GitHub release
#
# What it publishes, under https://downloads.sn48gx.com/windows/:
#   SN48GX-<version>-Setup.exe     the installer for that version
#   SN48GX-Setup.exe               the same file under a name that never changes, for the
#                                 website's download button
#   SN48GX-<version>-full.nupkg    what installed copies download to update
#   SN48GX-<version>-delta.nupkg   the same update as a small patch on the previous version
#   releases.win.json             the feed installed copies read
#
# Run from the repo root (where SN48GXW.sln lives).

[CmdletBinding()]
param(
    [Parameter(Position = 0)]
    [string]$Version,
    # Releases a checkout with uncommitted or unpushed changes. For a deliberate one-off.
    [switch]$AllowDirty
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

# ----------------------------- configuration -------------------------------
$PackId = 'SN48GX'                  # as in build-release.ps1
$Bucket = 'sn48gx-downloads'        # shared with the Mac releases, which sit at its root
$Prefix = 'windows'
$PublicBase = 'https://downloads.sn48gx.com/windows'   # as in Updater.cs
$Feed = 'releases.win.json'
$ReleaseNotesDir = 'ReleaseNotes'
$ReleasesDir = Join-Path $PSScriptRoot 'artifacts\releases'
# ---------------------------------------------------------------------------

Set-Location $PSScriptRoot

function Invoke-Checked([string]$What, [scriptblock]$Command) {
    & $Command
    if ($LASTEXITCODE -ne 0) { throw "$What failed (exit code $LASTEXITCODE)." }
}

# Wrangler sends a Content-Type only when given one, so each upload names its type.
function Publish-Object([string]$File, [string]$Name, [string]$ContentType, [string]$CacheControl) {
    $Arguments = @('r2', 'object', 'put', "$Bucket/$Prefix/$Name", '--file', $File, '--content-type', $ContentType, '--remote')
    if ($CacheControl) { $Arguments += '--cache-control', $CacheControl }
    Invoke-Checked "Uploading $Name" { wrangler @Arguments | Out-Null }
    Write-Host "    $Name"
}

if (-not (Get-Command wrangler -ErrorAction SilentlyContinue)) {
    throw 'wrangler not found: npm install -g wrangler, then wrangler login.'
}
# Wrangler otherwise prints a banner with every command.
$env:WRANGLER_HIDE_BANNER = 'true'

# --- Require a clean, fully-pushed checkout ---------------------------------
# The build is of the working directory and the tag written at the end marks HEAD, so a
# release must come from a commit that is both the whole story (nothing uncommitted) and
# already on the remote (nothing unpushed). Otherwise the tag points at code no one else
# can fetch.
if (-not $AllowDirty) {
    $Changes = git status --porcelain
    if ($Changes) {
        throw "The working tree is not clean. Commit or stash first, or pass -AllowDirty.`n$($Changes -join "`n")"
    }
    $Upstream = git rev-parse --abbrev-ref --symbolic-full-name '@{upstream}' 2>$null
    if ($LASTEXITCODE -ne 0) { throw 'HEAD has no upstream branch, so it can''t be confirmed pushed.' }
    $Unpushed = git rev-list --count "$Upstream..HEAD"
    if ([int]$Unpushed -ne 0) { throw "$Unpushed local commit(s) are not pushed to $Upstream. Push first, or pass -AllowDirty." }
}

# --- Resolve the target version against R2 (the source of truth) -----------
# The feed in R2 lists every published package; the highest version there is the current
# release. A missing feed means a genuine first release. Any other failure means the
# source of truth can't be read, and guessing a version would be worse than stopping.
if (Test-Path $ReleasesDir) { Remove-Item $ReleasesDir -Recurse -Force }
New-Item -ItemType Directory -Force $ReleasesDir | Out-Null
$PublishedFeed = Join-Path $ReleasesDir 'published.json'
$Published = @()
$FeedError = (wrangler r2 object get "$Bucket/$Prefix/$Feed" --file $PublishedFeed --remote 2>&1 | Out-String)
if ($LASTEXITCODE -eq 0 -and (Test-Path $PublishedFeed)) {
    $Published = @((Get-Content $PublishedFeed -Raw | ConvertFrom-Json).Assets)
} elseif ($FeedError -notmatch 'does not exist|not found|no such key|nosuchkey|404|10007') {
    throw "Cannot read the release feed ($Feed) from R2, so the current version is unknown.`n$FeedError"
}
$Current = $Published | Where-Object Type -eq 'Full' | Sort-Object { [version]$_.Version } | Select-Object -Last 1

if ($Version) {
    if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "'$Version' is not a version (x.y.z)." }
    if ($Current -and [version]$Version -le [version]$Current.Version) {
        throw "$Version is not above the published release $($Current.Version). Releases must move forward."
    }
} elseif ($Current) {
    $Now = [version]$Current.Version
    $Version = "$($Now.Major).$($Now.Minor).$($Now.Build + 1)"
    Write-Host "==> No version given; auto-incrementing $($Current.Version) -> $Version"
} else {
    throw 'No published release found in R2. Give the first version explicitly, e.g. .\release.ps1 0.1.0'
}

# --- Require release notes before the build (fail fast) ---------------------
# The notes go into the package, where the update prompt shows them, and onto the GitHub
# release.
$Notes = Join-Path $ReleaseNotesDir "$Version.md"
if (-not (Test-Path $Notes)) { throw "Release notes '$Notes' not found. Write them before releasing $Version." }
if (Select-String -Path $Notes -Pattern 'RELEASE-NOTES-TODO' -Quiet) {
    throw "'$Notes' still has the RELEASE-NOTES-TODO placeholder."
}

Write-Host "==> Releasing SN-48GX $Version"

# --- Fetch the current release, which the new one's delta is made from -------
if ($Current) {
    Write-Host "==> Fetching $($Current.FileName)"
    Invoke-Checked "Fetching $($Current.FileName)" {
        wrangler r2 object get "$Bucket/$Prefix/$($Current.FileName)" --file (Join-Path $ReleasesDir $Current.FileName) --remote | Out-Null
    }
    Copy-Item $PublishedFeed (Join-Path $ReleasesDir $Feed)
}

# --- Build, sign and package --------------------------------------------------
& (Join-Path $PSScriptRoot 'build-release.ps1') -Version $Version -ReleasesDir $ReleasesDir -ReleaseNotes $Notes
Set-Location $PSScriptRoot

$Setup = Join-Path $ReleasesDir "$PackId-win-Setup.exe"
$Full = Join-Path $ReleasesDir "$PackId-$Version-full.nupkg"
$Delta = Join-Path $ReleasesDir "$PackId-$Version-delta.nupkg"
$NewFeed = Join-Path $ReleasesDir $Feed

# The packaging tool writes the feed from the packages it has in front of it, which are
# this release and the one before. Older ones are still in R2, so their entries are
# carried over: a copy several versions behind can then update by patches.
$Assets = @((Get-Content $NewFeed -Raw | ConvertFrom-Json).Assets)
if (-not ($Assets | Where-Object { $_.Version -eq $Version -and $_.Type -eq 'Full' })) {
    throw "The new feed has no entry for $Version."
}
$Assets += $Published | Where-Object { $_.FileName -notin $Assets.FileName }
[ordered]@{ Assets = $Assets } | ConvertTo-Json -Depth 5 -Compress | Set-Content $NewFeed -Encoding utf8NoBOM

# --- Upload to R2 -------------------------------------------------------------
Write-Host '==> Uploading to R2'
Publish-Object $Full (Split-Path $Full -Leaf) 'application/octet-stream'
if (Test-Path $Delta) { Publish-Object $Delta (Split-Path $Delta -Leaf) 'application/octet-stream' }
Publish-Object $Setup "$PackId-$Version-Setup.exe" 'application/vnd.microsoft.portable-executable'
# The stable alias changes with every release, and Cloudflare caches a download for hours
# unless told otherwise. The short max-age keeps the old installer from being served on.
Publish-Object $Setup "$PackId-Setup.exe" 'application/vnd.microsoft.portable-executable' 'public, max-age=30'

# --- Check the download before the feed points anyone at it -------------------
# Cloudflare caches what an address answers, a "not found" included: a request made
# before the upload leaves a cached 404 that updaters then get in place of the package.
# Stopping here leaves the previous release in the feed.
Write-Host '==> Checking the published download'
$Expected = "200 $((Get-Item $Full).Length)"
$Got = ''
foreach ($Attempt in 1..5) {
    $Got = curl.exe -s -m 300 -o NUL -w '%{http_code} %{size_download}' "$PublicBase/$(Split-Path $Full -Leaf)"
    if ($Got -eq $Expected) { break }
    Write-Host "    attempt ${Attempt}: got '$Got', expected '$Expected'"
    Start-Sleep 3
}
if ($Got -ne $Expected) {
    throw ("$PublicBase/$(Split-Path $Full -Leaf) does not return the uploaded package. The file is in R2. " +
        "If the address answers 404, Cloudflare has cached an earlier 'not found': purge that URL " +
        "(dashboard > Caching > Configuration > Custom Purge) and run this script again. The feed has not been changed.")
}

# --- Publish the feed -----------------------------------------------------------
# The feed is rewritten each release, unlike the versioned packages, so its cache time is
# kept short for installed copies to see new versions promptly.
Write-Host '==> Uploading the feed'
Publish-Object $NewFeed $Feed 'application/json' 'public, max-age=30'

# --- Tag the released commit ----------------------------------------------------
# The tree was clean before the build, so HEAD is exactly what shipped. Best-effort: the
# release is already published, so a tag or push hiccup warns instead of failing.
Write-Host "==> Tagging v$Version"
$Tagged = $false
git rev-parse -q --verify "refs/tags/v$Version" *> $null
if ($LASTEXITCODE -eq 0) {
    Write-Host "    tag v$Version already exists; leaving it untouched"
    $Tagged = $true
} else {
    git tag "v$Version"
    if ($LASTEXITCODE -eq 0) {
        git push origin "v$Version"
        if ($LASTEXITCODE -eq 0) { $Tagged = $true }
        else { Write-Warning "Tag created locally but the push failed. Run: git push origin v$Version" }
    } else {
        Write-Warning "Could not create tag v$Version. Tag by hand: git tag v$Version; git push origin v$Version"
    }
}

# --- Publish the GitHub release --------------------------------------------------
# The repository page is where many visitors look for a download. Best-effort, like the tag.
Write-Host '==> Publishing the GitHub release'
$GitHubRelease = $null
if (-not (Get-Command gh -ErrorAction SilentlyContinue)) {
    Write-Warning "gh not found. Run 'winget install GitHub.cli' and 'gh auth login', then publish by hand."
} elseif (-not $Tagged) {
    Write-Warning "Tag v$Version is not on origin. Push it, then publish the release by hand."
} else {
    $VersionedSetup = Join-Path $ReleasesDir "$PackId-$Version-Setup.exe"
    Copy-Item $Setup $VersionedSetup -Force
    $GitHubNotes = Join-Path $ReleasesDir 'github-release-notes.md'
    (Get-Content $Notes -Raw).TrimEnd() + "`n`nRequires Windows 10 or later. Run the installer; SN-48GX then keeps itself up to date. More at https://sn48gx.com`n" |
        Set-Content $GitHubNotes -Encoding utf8NoBOM
    $GitHubRelease = gh release create "v$Version" $VersionedSetup --title "SN-48GX $Version" --notes-file $GitHubNotes --verify-tag --latest
    if ($LASTEXITCODE -ne 0) { Write-Warning 'Could not publish the GitHub release.'; $GitHubRelease = $null }
}

Write-Host ''
Write-Host '==> Done.'
Write-Host "    $PublicBase/$PackId-$Version-Setup.exe"
Write-Host "    $PublicBase/$PackId-Setup.exe  (stable alias)"
Write-Host "    $PublicBase/$Feed  (update feed)"
if ($GitHubRelease) { Write-Host "    $GitHubRelease  (GitHub release)" }
Write-Host ''
Write-Host '    Next: run the installer on another PC.'
