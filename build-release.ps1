# build-release.ps1 — build the SN-48GX installer and update package, signed with Azure
# Artifact Signing, without publishing anything. release.ps1 publishes releases.
#
# Usage:
#   .\build-release.ps1              test, publish, sign, package
#   .\build-release.ps1 -NoSign      package only (SmartScreen will warn elsewhere)
#
# The packages land in artifacts\releases, which git ignores:
#   SN48GX-win-Setup.exe         the installer to hand to someone
#   SN48GX-<version>-full.nupkg  the same version as the updater takes it
#   releases.win.json           the feed the updater reads
# The app carries its own .NET, so nothing else has to be installed where it runs.
#
# One-time prerequisites for signing:
#   - The "Artifact Signing Certificate Profile Signer" role on the signing account, for
#     the identity you sign in with. Owning the account does not grant it.
#   - A sign-in with the Azure CLI, which is remembered from then on:
#       winget install Microsoft.AzureCLI
#       az login --tenant <the Tenant ID below>
#     Without it a browser window asks you to sign in, once for every file signed.
#   - The Windows SDK (for signtool.exe) and the .NET 10 runtime, which the signing
#     client runs on: winget install Microsoft.DotNet.Runtime.10
#
# Run from the repo root (where SN48GXW.sln lives).

[CmdletBinding()]
param(
    # The version to build. Left out, it is the one in the project file.
    [string]$Version,
    # Where the packages go. A version already there is what the new one's delta is made from.
    [string]$ReleasesDir,
    # A Markdown file of release notes to put in the package.
    [string]$ReleaseNotes,
    # The directory to sign in to: Tenant ID under Microsoft Entra ID in the Azure portal.
    [string]$Tenant = 'a7e38700-1823-4b60-8b68-a9ebc62e6104',
    [switch]$NoSign
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$Project = 'SN48GX.App\SN48GX.App.csproj'
$Runtime = 'win-x64'
# The name the app is installed and updated under. It names the install folder and the
# packages, and a copy installed under one name never sees updates published under another.
$PackId = 'SN48GX'
# The account's "Account URI" in the Azure portal. It goes with the account's region.
$Endpoint = 'https://eus.codesigning.azure.net'
$SigningAccount = 'softwarenerd-signing'
$CertificateProfile = 'gigarip-public'
$SigningClient = 'Microsoft.ArtifactSigning.Client'
$SigningClientVersion = '1.0.151'
$TimestampServer = 'http://timestamp.acs.microsoft.com'
$OutDir = Join-Path $PSScriptRoot 'artifacts'
$BuildDir = Join-Path $OutDir 'build'

function Invoke-Checked([string]$What, [scriptblock]$Command) {
    & $Command
    if ($LASTEXITCODE -ne 0) { throw "$What failed (exit code $LASTEXITCODE)." }
}

Set-Location $PSScriptRoot
if (-not $Version) {
    $Version = (dotnet msbuild $Project -getProperty:Version).Trim()
    if ($LASTEXITCODE -ne 0 -or -not $Version) { throw 'Could not read the version from the project.' }
}
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "'$Version' is not a version (x.y.z)." }
if (-not $ReleasesDir) { $ReleasesDir = Join-Path $OutDir 'releases' }
if ($ReleaseNotes -and -not (Test-Path $ReleaseNotes)) { throw "Release notes '$ReleaseNotes' not found." }

if (Test-Path $BuildDir) { Remove-Item $BuildDir -Recurse -Force }
New-Item -ItemType Directory -Force $BuildDir, $ReleasesDir | Out-Null
$ReleasesDir = (Resolve-Path $ReleasesDir).Path

Write-Host "==> Testing"
Invoke-Checked 'The tests' { dotnet test --nologo -v quiet -c Release }
Invoke-Checked 'Restoring the packaging tool' { dotnet tool restore | Out-Null }

Write-Host "==> Publishing SN-48GX $Version for $Runtime"
$PublishDir = Join-Path $BuildDir 'publish'
Invoke-Checked 'Publishing' {
    dotnet publish $Project --nologo -v quiet -c Release -r $Runtime --self-contained `
        -p:Version=$Version -p:DebugType=none -o $PublishDir
}
if (-not (Test-Path (Join-Path $PublishDir 'SN48GX.exe'))) { throw "Publishing left no SN48GX.exe." }

$Pack = @(
    'pack', '--packId', $PackId, '--packVersion', $Version, '--packDir', $PublishDir,
    '--mainExe', 'SN48GX.exe', '--packTitle', 'SN-48GX', '--packAuthors', 'GigaRip LLC',
    '--icon', 'SN48GX.App\Assets\SN48GX.ico', '--runtime', $Runtime, '--outputDir', $ReleasesDir
)
if ($ReleaseNotes) { $Pack += '--releaseNotes', (Resolve-Path $ReleaseNotes).Path }

$SignTool = $null
if (-not $NoSign) {
    $SignTool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\10.*\x64\signtool.exe" -ErrorAction SilentlyContinue |
        Sort-Object { [version]$_.Directory.Parent.Name } | Select-Object -Last 1
    if (-not $SignTool) { throw 'signtool.exe was not found. Install the Windows SDK.' }

    # Without its runtime the signing client fails without a word.
    if (-not (dotnet --list-runtimes | Select-String '^Microsoft\.NETCore\.App 1\d\.')) {
        throw 'The signing client needs the .NET 10 runtime: winget install Microsoft.DotNet.Runtime.10'
    }

    # The signing client is the piece signtool loads to reach Artifact Signing. It is
    # fetched from nuget.org once and kept.
    $ClientDir = Join-Path $OutDir "signing-client\$SigningClientVersion"
    $Dlib = Join-Path $ClientDir 'bin\x64\Azure.CodeSigning.Dlib.dll'
    if (-not (Test-Path $Dlib)) {
        Write-Host "==> Fetching $SigningClient $SigningClientVersion"
        $Id = $SigningClient.ToLowerInvariant()
        $Package = Join-Path $BuildDir "$Id.zip"
        Invoke-WebRequest "https://api.nuget.org/v3-flatcontainer/$Id/$SigningClientVersion/$Id.$SigningClientVersion.nupkg" -OutFile $Package
        Expand-Archive $Package -DestinationPath $ClientDir -Force
        if (-not (Test-Path $Dlib)) { throw "The signing client package has no $Dlib." }
    }

    $Metadata = Join-Path $BuildDir 'signing-metadata.json'
    @{
        Endpoint               = $Endpoint
        CodeSigningAccountName = $SigningAccount
        CertificateProfileName = $CertificateProfile
        # Neither exists off Azure, and waiting for them to fail takes a while.
        ExcludeCredentials     = @('ManagedIdentityCredential', 'WorkloadIdentityCredential')
    } | ConvertTo-Json | Set-Content $Metadata -Encoding utf8

    # The packaging tool signs the app's own files, its updater and the installer, by
    # running this once for each batch of files. signtool is found on the path so that
    # the command has no quoted program name for the tool to trip over.
    $env:AZURE_TENANT_ID = $Tenant
    $env:Path = "$($SignTool.DirectoryName);$env:Path"
    $Pack += '--signTemplate',
        "signtool.exe sign /fd SHA256 /tr $TimestampServer /td SHA256 /dlib `"$Dlib`" /dmdf `"$Metadata`" {{file...}}",
        # One batch for all the app's files means one sign-in for them, not several.
        '--signParallel', '500'
    Write-Host "==> Packaging and signing as $CertificateProfile ($SigningAccount)"
} else {
    Write-Host '==> Packaging'
}
Invoke-Checked 'Packaging' { dotnet vpk @Pack }

$Setup = Join-Path $ReleasesDir "$PackId-win-Setup.exe"
$Full = Join-Path $ReleasesDir "$PackId-$Version-full.nupkg"
foreach ($File in $Setup, $Full) { if (-not (Test-Path $File)) { throw "Packaging left no $File." } }
if ($SignTool) {
    Invoke-Checked 'Checking the installer''s signature' { & $SignTool.FullName verify /pa /q $Setup }
} else {
    Write-Host '==> Not signed.'
}
Write-Host "==> $Setup"
