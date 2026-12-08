<#
.SYNOPSIS
    Builds the Microsoft Store package: Salon.msixbundle (x64 + arm64), unsigned, with the Store
    identity from store-identity.json. Upload it in Partner Center; the Store signs it.

.DESCRIPTION
    This is what the Windows workflow's "store" job runs. It works on a PC with the .NET SDK too:

        ./windows/packaging/build-store.ps1 -BuildNumber 12

    1. Reads Name, Publisher, PublisherDisplayName and the reserved DisplayName from
       store-identity.json (Partner Center > the app > Product management > Product identity).
    2. Sets them, and the version <Major>.<Minor>.<BuildNumber>.0 (the Store reserves the fourth part
       and requires every submission to have a higher version), in the manifest for this build only;
       the file is restored afterwards.
    3. Builds an unsigned MSIX per platform, checks its identity, and bundles them with makeappx into
       <OutDir>/Salon-Store-<version>-<shortsha>/Salon.msixbundle.

    The sideloadable test build with its throwaway certificate is build-msix.ps1; nothing here signs.
#>
[CmdletBinding()]
param(
    # The third part of the Store version: the CI run number, which only ever grows.
    [ValidateRange(0, 65535)]
    [int]$BuildNumber = 0,

    [string]$OutDir,

    [ValidateSet('x64', 'arm64')]
    [string[]]$Platforms = @('x64', 'arm64'),

    [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$AppDir = Join-Path $RepoRoot 'windows\src\Salon.App'
$ManifestPath = Join-Path $AppDir 'Package.appxmanifest'
$PropsPath = Join-Path $RepoRoot 'windows\Directory.Build.props'
$IdentityPath = Join-Path $PSScriptRoot 'store-identity.json'
if (-not $OutDir) { $OutDir = Join-Path $RepoRoot 'artifacts' }

function Write-Step([string]$Message) { Write-Host "==> $Message" -ForegroundColor Cyan }

function Find-SdkTool([string]$Name) {
    # The Windows SDK build-tools package the app already restores (a pinned version), then the newest installed SDK.
    $nuget = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $HOME '.nuget\packages' }
    foreach ($root in @((Join-Path $nuget 'microsoft.windows.sdk.buildtools'), (Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin'))) {
        if (-not (Test-Path $root)) { continue }
        $found = Get-ChildItem -Path $root -Recurse -Filter $Name -ErrorAction SilentlyContinue |
            Where-Object { $_.Directory.Name -eq 'x64' } | Sort-Object FullName -Descending | Select-Object -First 1
        if ($found) { return $found.FullName }
    }
    throw "$Name not found (looked in the NuGet cache and the Windows SDK)."
}

function Get-PackagedManifest([string]$MsixPath) {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [System.IO.Compression.ZipFile]::OpenRead($MsixPath)
    try {
        $reader = New-Object System.IO.StreamReader($zip.GetEntry('AppxManifest.xml').Open())
        try { return [xml]$reader.ReadToEnd() } finally { $reader.Dispose() }
    } finally { $zip.Dispose() }
}

function Set-Attribute([string]$Text, [string]$Element, [string]$Attribute, [string]$Value) {
    $pattern = "(?<=<$Element\b[^>]*\b$Attribute="")[^""]*(?="")"
    if ($Text -notmatch $pattern) { throw "$Element/@$Attribute not found in Package.appxmanifest." }
    $escaped = [Security.SecurityElement]::Escape($Value)
    return ([regex]::new($pattern)).Replace($Text, [Text.RegularExpressions.MatchEvaluator]({ param($m) $escaped }.GetNewClosure()), 1)
}

function Set-ElementText([string]$Text, [string]$Element, [string]$Value) {
    $pattern = "(?<=<$Element>)[^<]*(?=</$Element>)"
    if ($Text -notmatch $pattern) { throw "<$Element> not found in Package.appxmanifest." }
    $escaped = [Security.SecurityElement]::Escape($Value)
    return ([regex]::new($pattern)).Replace($Text, [Text.RegularExpressions.MatchEvaluator]({ param($m) $escaped }.GetNewClosure()), 1)
}

# --- Identity and version ----------------------------------------------------------------------
$identity = Get-Content -LiteralPath $IdentityPath -Raw | ConvertFrom-Json
foreach ($key in 'name', 'publisher', 'publisherDisplayName', 'displayName') {
    if (-not "$($identity.$key)".Trim()) { throw "store-identity.json: '$key' is empty. Fill it in from Partner Center first." }
}
if ($identity.publisher -notmatch '^CN=') { throw "store-identity.json: publisher must look like 'CN=…', not '$($identity.publisher)'." }

[xml]$props = Get-Content -LiteralPath $PropsPath -Raw
$baseVersion = $props.SelectSingleNode('//Version').InnerText.Trim()
if ($baseVersion -notmatch '^(\d+)\.(\d+)\.\d+$') { throw "Version in Directory.Build.props must be X.Y.Z, not '$baseVersion'." }
$version = "$($Matches[1]).$($Matches[2]).$BuildNumber.0"

$sha = if ($env:GITHUB_SHA) { $env:GITHUB_SHA } else { (& git -C $RepoRoot rev-parse HEAD).Trim() }
$folderName = "Salon-Store-$version-$($sha.Substring(0, 7))"
$folder = Join-Path $OutDir $folderName
Write-Step "Store package $($identity.name) $version for $($Platforms -join ', ')"

$work = Join-Path ([IO.Path]::GetTempPath()) ("salon-store-" + [guid]::NewGuid().ToString('N'))
$bundleInput = Join-Path $work 'bundle'
New-Item -ItemType Directory -Path $bundleInput -Force | Out-Null
if (Test-Path $folder) { Remove-Item -LiteralPath $folder -Recurse -Force }
New-Item -ItemType Directory -Path $folder | Out-Null

$originalManifest = [IO.File]::ReadAllText($ManifestPath)
try {
    $text = $originalManifest
    $text = Set-Attribute $text 'Identity' 'Name' $identity.name
    $text = Set-Attribute $text 'Identity' 'Publisher' $identity.publisher
    $text = Set-Attribute $text 'Identity' 'Version' $version
    $text = Set-ElementText $text 'DisplayName' $identity.displayName
    $text = Set-ElementText $text 'PublisherDisplayName' $identity.publisherDisplayName
    $text = Set-Attribute $text 'uap:VisualElements' 'DisplayName' $identity.displayName
    [IO.File]::WriteAllText($ManifestPath, $text)

    foreach ($platform in $Platforms) {
        $msbuildPlatform = if ($platform -eq 'arm64') { 'ARM64' } else { 'x64' }
        $packageDir = Join-Path $work "packages\$platform\"
        Write-Step "Building the $platform MSIX"
        # Same build as build-msix.ps1 (see the notes there on mspdbcmf.exe), but unsigned: the Store signs.
        & dotnet build $AppDir -c $Configuration "-p:Platform=$msbuildPlatform" "-p:RuntimeIdentifier=win-$platform" `
            -warnaserror `
            -p:GenerateAppxPackageOnBuild=true `
            -p:AppxPackageSigningEnabled=false `
            -p:UapAppxPackageBuildMode=SideloadOnly `
            -p:AppxBundle=Never `
            -p:AppxSymbolPackageEnabled=false `
            -p:MsPdbCmfExeFullpath=no-symbols-package `
            "-p:AppxPackageDir=$packageDir"
        if ($LASTEXITCODE -ne 0) { throw "dotnet build failed for $platform (exit $LASTEXITCODE)." }

        $msix = @(Get-ChildItem -Path $packageDir -Recurse -Filter *.msix | Where-Object { $_.FullName -notmatch '\\Dependencies\\' })
        if ($msix.Count -ne 1) { throw "Expected one .msix for $platform, found $($msix.Count): $($msix.FullName -join ', ')" }
        $target = Join-Path $bundleInput "Salon_$platform.msix"
        Copy-Item -LiteralPath $msix[0].FullName -Destination $target

        $packaged = (Get-PackagedManifest $target).Package
        Write-Host ("Packaged: Name={0} Publisher={1} Version={2} Arch={3} DisplayName={4}" -f `
            $packaged.Identity.Name, $packaged.Identity.Publisher, $packaged.Identity.Version, $packaged.Identity.ProcessorArchitecture, $packaged.Properties.DisplayName)
        if ($packaged.Identity.Name -ne $identity.name) { throw "Packaged Name is '$($packaged.Identity.Name)'." }
        if ($packaged.Identity.Publisher -ne $identity.publisher) { throw "Packaged Publisher is '$($packaged.Identity.Publisher)'." }
        if ($packaged.Identity.Version -ne $version) { throw "Packaged Version is '$($packaged.Identity.Version)'." }
        if ($packaged.Identity.ProcessorArchitecture -ne $platform) { throw "Packaged architecture is '$($packaged.Identity.ProcessorArchitecture)'." }
    }

    Write-Step 'Bundling'
    $makeappx = Find-SdkTool 'makeappx.exe'
    $bundle = Join-Path $folder 'Salon.msixbundle'
    & $makeappx bundle /d $bundleInput /p $bundle /bv $version /o | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "makeappx bundle failed (exit $LASTEXITCODE)." }
} finally {
    [IO.File]::WriteAllText($ManifestPath, $originalManifest)
    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Step "Assembled $folder"
Get-ChildItem -LiteralPath $folder | Format-Table Name, Length -AutoSize | Out-Host

if ($env:GITHUB_OUTPUT) {
    Add-Content -LiteralPath $env:GITHUB_OUTPUT -Value "name=$folderName"
    Add-Content -LiteralPath $env:GITHUB_OUTPUT -Value "path=$folder"
}
