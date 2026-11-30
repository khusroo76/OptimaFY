<#
.SYNOPSIS
    Build, test and publish the seven OptimaFY hosts for a Windows / IIS target.

.DESCRIPTION
    Run this on the BUILD machine (it needs the .NET SDK), never on the UAT server.
    It mirrors scripts/release.sh: one folder per host under <OutputPath>\publish, plus
    VERSION.txt and SHA256SUMS.txt so the artifact can be identified on the server.

    The output is framework-dependent (win-x64). The server needs the ASP.NET Core 10
    Hosting Bundle; pass -SelfContained when it cannot have one.

.EXAMPLE
    .\publish-optimafy.ps1 -OutputPath D:\artifacts\OptimaFY

.EXAMPLE
    .\publish-optimafy.ps1 -OutputPath D:\artifacts\OptimaFY -SkipTests -SelfContained
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$OutputPath,

    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',

    [string]$Runtime = 'win-x64',

    [switch]$SelfContained,

    [switch]$SkipTests
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$hosts = @(
    'OptimumCore',
    'CaseEngine',
    'SpokeEngine',
    'InsuffEngine',
    'CaseSlaEngine',
    'NotificationEngine',
    'Gateway'
)

function Write-Step([string]$Text) {
    Write-Host ''
    Write-Host "== $Text" -ForegroundColor Cyan
}

function Invoke-DotNet {
    param([string[]]$Arguments)

    & dotnet @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet $($Arguments -join ' ') failed with exit code $LASTEXITCODE"
    }
}

$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
Push-Location $root
try {
    Write-Step 'Toolchain'
    $sdk = (& dotnet --version).Trim()
    Write-Host "  dotnet SDK $sdk in $root"

    Write-Step 'Restore and build'
    Invoke-DotNet @('build', 'OptimaFY.slnx', '-c', $Configuration, '--nologo')

    if (-not $SkipTests) {
        Write-Step 'Test'
        Invoke-DotNet @('test', 'OptimaFY.slnx', '-c', $Configuration, '--nologo', '--no-build')
    }
    else {
        Write-Host '  tests skipped (-SkipTests)' -ForegroundColor Yellow
    }

    $publishRoot = Join-Path $OutputPath 'publish'
    New-Item -ItemType Directory -Path $publishRoot -Force | Out-Null

    Write-Step "Publish to $publishRoot"
    foreach ($hostName in $hosts) {
        $arguments = @(
            'publish', "src\OptimaFY.$hostName",
            '-c', $Configuration,
            '-o', (Join-Path $publishRoot $hostName),
            '--nologo'
        )

        if ($SelfContained) {
            $arguments += @('-r', $Runtime, '--self-contained', 'true')
        }
        else {
            $arguments += @('-r', $Runtime, '--self-contained', 'false')
        }

        Invoke-DotNet $arguments
        Write-Host "  $hostName published"
    }

    Write-Step 'Stamp the artifact'
    $commit = (& git rev-parse --short HEAD).Trim()
    $build = (& git rev-list --count HEAD).Trim()

    $version = @(
        "product       OptimaFY"
        "configuration $Configuration"
        "runtime       $Runtime (self-contained: $($SelfContained.IsPresent))"
        "build         $build"
        "commit        $commit"
        "sdk           $sdk"
        "published     $((Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ'))"
        "hosts         $($hosts -join ', ')"
        "ports         Gateway 5080, Case 5081, Spoke 5082, Insuff 5083, Sla 5084, Notification 5085, Core 5087"
    ) -join [Environment]::NewLine

    Set-Content -Path (Join-Path $OutputPath 'VERSION.txt') -Value $version -Encoding UTF8

    $checksums = foreach ($file in Get-ChildItem -Path $publishRoot -Recurse -File) {
        $hash = (Get-FileHash -Path $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        "{0}  {1}" -f $hash, $file.FullName.Substring($publishRoot.Length + 1).Replace('\', '/')
    }

    Set-Content -Path (Join-Path $OutputPath 'SHA256SUMS.txt') -Value $checksums -Encoding UTF8

    Write-Host ''
    Write-Host "Artifact ready: $((Resolve-Path $OutputPath).Path)" -ForegroundColor Green
    Write-Host "  build $build, commit $commit, $($hosts.Count) hosts"
    Write-Host '  Next: copy the folder to the UAT server and run Install-OptimaFY.ps1 -SourcePath <folder>\publish'
}
finally {
    Pop-Location
}
