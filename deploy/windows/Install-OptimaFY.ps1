<#
.SYNOPSIS
    Installs the seven OptimaFY hosts into IIS on a Windows Server (UAT / production).

.DESCRIPTION
    Idempotent: re-run it after every release. It creates one IIS site and one application pool
    per host, writes appsettings.<Environment>.json with the connection strings and secrets for
    this server, sets ASPNETCORE_ENVIRONMENT, then health-checks every host through 127.0.0.1.

    What it does NOT do: install the .NET runtime (Hosting Bundle), create the SQL databases or
    install Kafka. Those are prerequisites - see docs/wiki/11-Deployment.md, "Prerequisites
    (Windows Server + IIS)". Pass -CreateDatabases to let it run deploy\sql\*.sql through sqlcmd.

    Layout it produces on the server:

        C:\inetpub\OptimaFY\
            Gateway\            appsettings.UAT.json, web.config, logs\
            CaseEngine\
            SpokeEngine\
            InsuffEngine\
            CaseSlaEngine\
            NotificationEngine\
            OptimumCore\
            _config\secrets.json    signing key, internal key, per-engine SQL passwords

    Ports (same as dev, so the gateway ReverseProxy config is identical):

        Gateway 5080 | CaseEngine 5081 | SpokeEngine 5082 | InsuffEngine 5083
        CaseSlaEngine 5084 | NotificationEngine 5085 | OptimumCore 5087

.PARAMETER SourcePath
    The publish output: a folder holding one sub-folder per host (as produced by
    publish-optimafy.ps1 or scripts/release.sh). This is copied, never modified in place.

.PARAMETER SqlPassword
    Password of the deployment login used to create databases/logins and to write the
    per-engine logins' passwords. Prompted for when omitted. Never written to disk.

.PARAMETER CreateDatabases
    Runs deploy\sql\create_databases.sql and deploy\sql\create_engine_logins.sql before
    configuring the hosts. Needs sqlcmd on the server and a dbcreator login.

.EXAMPLE
    .\Install-OptimaFY.ps1 -SourcePath D:\artifacts\OptimaFY\publish -SqlServer sql01 \
                           -CreateDatabases -OpenFirewall

.EXAMPLE
    .\Install-OptimaFY.ps1 -SourcePath D:\artifacts\OptimaFY\publish -WhatIf
#>
[CmdletBinding(SupportsShouldProcess = $true, ConfirmImpact = 'Medium')]
param(
    [Parameter(Mandatory = $true)]
    [string]$SourcePath,

    [string]$RootPath = 'C:\inetpub\OptimaFY',

    [string]$SitePrefix = 'OptimaFY',

    [string]$EnvironmentName = 'UAT',

    [string]$SqlServer = 'localhost',

    [int]$SqlPort = 1433,

    [string]$SqlUser = 'sa',

    [string]$SqlPassword,

    [string]$SqlScriptsPath,

    [string]$JwtIssuer = 'optima-fy-identity',

    [string]$JwtAudience = 'optima-fy',

    [string]$JwtSigningKey,

    [string]$InternalApiKey,

    [string]$KafkaBootstrapServers,

    [string[]]$Services = @(
        'Gateway',
        'CaseEngine',
        'SpokeEngine',
        'InsuffEngine',
        'CaseSlaEngine',
        'NotificationEngine',
        'OptimumCore'
    ),

    [switch]$CreateDatabases,

    [switch]$SkipPrerequisites,

    [switch]$OpenFirewall,

    [string]$HostingBundlePath,

    [switch]$FailOnUnhealthy,

    [switch]$SkipHealthCheck,

    [string]$AppPoolUser,

    [string]$AppPoolPassword,

    [switch]$Remove
)

$ErrorActionPreference = 'Stop'

$allHosts = @(
    [pscustomobject]@{ Name = 'Gateway'; Port = 5080; Database = $null; SqlLogin = $null },
    [pscustomobject]@{ Name = 'CaseEngine'; Port = 5081; Database = 'OptimaFY_CaseEngine'; SqlLogin = 'optimafy_case' },
    [pscustomobject]@{ Name = 'SpokeEngine'; Port = 5082; Database = 'OptimaFY_SpokeEngine'; SqlLogin = 'optimafy_spoke' },
    [pscustomobject]@{ Name = 'InsuffEngine'; Port = 5083; Database = 'OptimaFY_InsuffEngine'; SqlLogin = 'optimafy_insuff' },
    [pscustomobject]@{ Name = 'CaseSlaEngine'; Port = 5084; Database = 'OptimaFY_CaseSlaEngine'; SqlLogin = 'optimafy_sla' },
    [pscustomobject]@{ Name = 'NotificationEngine'; Port = 5085; Database = 'OptimaFY_NotificationEngine'; SqlLogin = 'optimafy_notification' },
    [pscustomobject]@{ Name = 'OptimumCore'; Port = 5087; Database = 'OptimaFY_OptimumCore'; SqlLogin = 'optimafy_core' }
)

function Write-Step([string]$Text) {
    Write-Host ''
    Write-Host "== $Text" -ForegroundColor Cyan
}

function Write-Note([string]$Text) {
    Write-Host "   $Text" -ForegroundColor DarkGray
}

function Write-Warn([string]$Text) {
    Write-Host "   $Text" -ForegroundColor Yellow
}

# -----------------------------------------------------------------------------
# 1. Guard rails: elevated shell, complete artifact, resolvable script paths
# -----------------------------------------------------------------------------

$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$principal = New-Object Security.Principal.WindowsPrincipal($identity)
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Run this script from an elevated PowerShell window (Run as Administrator).'
}

$SourcePath = (Resolve-Path -LiteralPath $SourcePath).Path
$hosts = @($allHosts | Where-Object { $Services -contains $_.Name })
if ($hosts.Count -eq 0) {
    throw "None of -Services ($($Services -join ', ')) is a known host. Valid: $($allHosts.Name -join ', ')"
}

foreach ($hostEntry in $hosts) {
    $dll = Join-Path (Join-Path $SourcePath $hostEntry.Name) "OptimaFY.$($hostEntry.Name).dll"
    if (-not (Test-Path -LiteralPath $dll)) {
        throw "Publish output incomplete: '$dll' not found. Run publish-optimafy.ps1 first and pass its 'publish' folder as -SourcePath."
    }
}

Import-Module WebAdministration -ErrorAction Stop

Start-Transcript -Path (Join-Path $env:TEMP "install-optimafy-$(Get-Date -Format yyyyMMdd-HHmmss).log") | Out-Null

Write-Step 'Target'
Write-Note "artifact     $SourcePath"
Write-Note "root         $RootPath"
Write-Note "environment  $EnvironmentName"
Write-Note "sql server   ${SqlServer},${SqlPort} (deploy login: $SqlUser)"
Write-Note "hosts        $($hosts.Name -join ', ')"

# -----------------------------------------------------------------------------
# 2. Secrets: generated once, reused on every re-run, never echoed
# -----------------------------------------------------------------------------

$configRoot = Join-Path $RootPath '_config'
$secretsPath = Join-Path $configRoot 'secrets.json'

if ($PSCmdlet.ShouldProcess($configRoot, 'Create the configuration folder')) {
    New-Item -ItemType Directory -Path $configRoot -Force | Out-Null
}

$secrets = @{}
if (Test-Path -LiteralPath $secretsPath) {
    $loaded = Get-Content -LiteralPath $secretsPath -Raw | ConvertFrom-Json
    foreach ($property in $loaded.PSObject.Properties) { $secrets[$property.Name] = [string]$property.Value }
    Write-Note "secrets      reusing $secretsPath"
}

$secretsChanged = $false

function New-RandomSecret([int]$Length = 48) {
    $bytes = New-Object byte[] $Length

    $generator = [Security.Cryptography.RandomNumberGenerator]::Create()
    try {
        $generator.GetBytes($bytes)
    }
    finally {
        $generator.Dispose()
    }

    return [Convert]::ToBase64String($bytes).Replace('+', '-').Replace('/', '_').TrimEnd('=')
}

if ($JwtSigningKey) { $secrets['JwtSigningKey'] = $JwtSigningKey }
if (-not $secrets.ContainsKey('JwtSigningKey') -or -not $secrets['JwtSigningKey']) {
    $secrets['JwtSigningKey'] = New-RandomSecret 48
    $secretsChanged = $true
}

if ($InternalApiKey) { $secrets['InternalApiKey'] = $InternalApiKey }
if (-not $secrets.ContainsKey('InternalApiKey') -or -not $secrets['InternalApiKey']) {
    $secrets['InternalApiKey'] = New-RandomSecret 36
    $secretsChanged = $true
}

if (-not $SqlPassword) {
    $securePassword = Read-Host -Prompt "SQL password for deploy login '$SqlUser'" -AsSecureString
    $SqlPassword = [Runtime.InteropServices.Marshal]::PtrToStringAuto(
        [Runtime.InteropServices.Marshal]::SecureStringToBSTR($securePassword))
}

foreach ($hostEntry in $hosts) {
    if (-not $hostEntry.SqlLogin) { continue }

    $key = "Sql_$($hostEntry.SqlLogin)"
    if (-not $secrets.ContainsKey($key) -or -not $secrets[$key]) {
        $secrets[$key] = New-RandomSecret 32
        $secretsChanged = $true
    }
}

if ($secretsChanged -and $PSCmdlet.ShouldProcess($secretsPath, 'Write the generated secrets')) {
    ($secrets | ConvertTo-Json -Depth 4) | Set-Content -LiteralPath $secretsPath -Encoding UTF8

    # Only administrators and SYSTEM may read the secrets: they are the keys to every token.
    & icacls.exe $secretsPath /inheritance:r /grant '*S-1-5-32-544:F' '*S-1-5-18:F' | Out-Null
    Write-Note "secrets      generated -> $secretsPath"
}


# -----------------------------------------------------------------------------
# 3. Prerequisites: IIS role services and the ASP.NET Core Module (Hosting Bundle)
# -----------------------------------------------------------------------------

if (-not $SkipPrerequisites) {
    Write-Step 'Prerequisites'

    $requiredFeatures = @(
        'Web-Server',
        'Web-WebSockets',
        'Web-Mgmt-Console',
        'Web-Http-Logging',
        'Web-Stat-Compression',
        'Web-Filtering'
    )

    $installFeature = Get-Command Install-WindowsFeature -ErrorAction SilentlyContinue
    if ($installFeature) {
        $missing = @()
        foreach ($featureName in $requiredFeatures) {
            $feature = Get-WindowsFeature -Name $featureName -ErrorAction SilentlyContinue
            if ($feature -and -not $feature.Installed) { $missing += $featureName }
        }

        if ($missing.Count -gt 0) {
            Write-Note "installing: $($missing -join ', ')"
            if ($PSCmdlet.ShouldProcess('IIS role services', "Install $($missing -join ', ')")) {
                Install-WindowsFeature -Name $missing -IncludeManagementTools | Out-Null
            }
        }
        else {
            Write-Note 'IIS role services present'
        }
    }
    else {
        Write-Warn 'Install-WindowsFeature is unavailable (client OS). Verify IIS is installed manually.'
    }

    $ancm = Get-WebGlobalModule -Name 'AspNetCoreModuleV2' -ErrorAction SilentlyContinue
    if (-not $ancm) {
        if ($HostingBundlePath) {
            if (-not (Test-Path -LiteralPath $HostingBundlePath)) {
                throw "Hosting Bundle installer not found: $HostingBundlePath"
            }

            Write-Note "installing Hosting Bundle: $HostingBundlePath"
            if ($PSCmdlet.ShouldProcess('ASP.NET Core Hosting Bundle', 'Install')) {
                $installer = Start-Process -FilePath $HostingBundlePath -ArgumentList @('/install', '/quiet', '/norestart') -Wait -PassThru
                if ($installer.ExitCode -ne 0 -and $installer.ExitCode -ne 3010) {
                    throw "The Hosting Bundle installer exited with code $($installer.ExitCode). Check %TEMP%\dd_*.log."
                }

                # IIS caches its module list, so the site would fail with 500.19 until it is restarted.
                & net.exe stop w3svc | Out-Null
                & net.exe start w3svc | Out-Null
            }

            $ancm = Get-WebGlobalModule -Name 'AspNetCoreModuleV2' -ErrorAction SilentlyContinue
        }

        if (-not $ancm) {
            throw @'
AspNetCoreModuleV2 is not registered in IIS, so no ASP.NET Core site can start.
Install the ASP.NET Core 10 Hosting Bundle (docs/wiki/11-Deployment.md, "Prerequisites"),
then re-run this script - or pass -HostingBundlePath <aspnetcore-runtime-x.y.z-win-x64.exe>.
'@
        }
    }

    Write-Note 'ASP.NET Core Module V2 present'

    if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
        Write-Warn 'dotnet is not on PATH for this shell; IIS uses the Hosting Bundle runtime, so this is only a warning.'
    }

    if (-not (Get-Command sqlcmd -ErrorAction SilentlyContinue)) {
        Write-Warn 'sqlcmd is not on PATH. -CreateDatabases will fail; the hosts will still be configured.'
    }
}


# -----------------------------------------------------------------------------
# 4. SQL Server: databases and one login per engine (optional, idempotent)
# -----------------------------------------------------------------------------

if ($CreateDatabases) {
    Write-Step 'SQL Server: databases and per-engine logins'

    $sqlcmdPath = (Get-Command sqlcmd -ErrorAction SilentlyContinue).Source
    if (-not $sqlcmdPath) {
        throw 'sqlcmd was not found. Install the SQL Server command-line tools, or apply deploy\sql\*.sql by hand and re-run without -CreateDatabases.'
    }

    $sqlScripts = $SqlScriptsPath
    if (-not $sqlScripts) {
        $candidates = @(
            (Join-Path (Split-Path -Parent $SourcePath) 'db'),
            (Join-Path $PSScriptRoot '..\..\deploy\sql'),
            (Join-Path $PSScriptRoot 'sql')
        )

        foreach ($candidate in $candidates) {
            if (Test-Path -LiteralPath (Join-Path $candidate 'create_databases.sql')) {
                $sqlScripts = (Resolve-Path -LiteralPath $candidate).Path
                break
            }
        }
    }

    if (-not $sqlScripts) {
        throw 'deploy\sql\create_databases.sql was not found. Pass -SqlScriptsPath <folder holding create_databases.sql>.'
    }

    Write-Note "scripts      $sqlScripts"
    $serverArgument = "$SqlServer,$SqlPort"

    if ($PSCmdlet.ShouldProcess($serverArgument, 'Create the six engine databases')) {
        & $sqlcmdPath -S $serverArgument -U $SqlUser -P $SqlPassword -b -i (Join-Path $sqlScripts 'create_databases.sql')
        if ($LASTEXITCODE -ne 0) { throw "create_databases.sql failed with exit code $LASTEXITCODE" }
    }

    # The login script takes one variable per engine; the values are the ones generated (or reused)
    # in secrets.json, so the hosts' connection strings and the logins can never drift apart.
    $loginVariables = @(
        "CorePassword=$($secrets['Sql_optimafy_core'])",
        "CasePassword=$($secrets['Sql_optimafy_case'])",
        "SpokePassword=$($secrets['Sql_optimafy_spoke'])",
        "InsuffPassword=$($secrets['Sql_optimafy_insuff'])",
        "SlaPassword=$($secrets['Sql_optimafy_sla'])",
        "NotificationPassword=$($secrets['Sql_optimafy_notification'])"
    )

    if ($PSCmdlet.ShouldProcess($serverArgument, 'Create the six engine logins')) {
        & $sqlcmdPath -S $serverArgument -U $SqlUser -P $SqlPassword -b -v $loginVariables -i (Join-Path $sqlScripts 'create_engine_logins.sql')
        if ($LASTEXITCODE -ne 0) { throw "create_engine_logins.sql failed with exit code $LASTEXITCODE" }
    }

    Write-Note 'databases and logins ready'
}


# -----------------------------------------------------------------------------
# 5. Configuration writers
# -----------------------------------------------------------------------------

$clientIds = @{
    Gateway            = 'optima-fy-gateway'
    CaseEngine         = 'optima-fy-case-engine'
    SpokeEngine        = 'optima-fy-spoke-engine'
    InsuffEngine       = 'optima-fy-insuff-engine'
    CaseSlaEngine      = 'optima-fy-casesla-engine'
    NotificationEngine = 'optima-fy-notification-engine'
    OptimumCore        = 'optima-fy-optimum-core'
}

$kafkaEnabled = [bool]$KafkaBootstrapServers
$kafkaServers = 'localhost:29092'
if ($kafkaEnabled) { $kafkaServers = $KafkaBootstrapServers }

$workflowEndpoints = [ordered]@{
    CaseEngineUrl         = 'http://127.0.0.1:5081'
    InsuffEngineUrl       = 'http://127.0.0.1:5083'
    NotificationEngineUrl = 'http://127.0.0.1:5085'
    InternalApiKey        = $secrets['InternalApiKey']
}

function New-ServiceSettings {
    [CmdletBinding(SupportsShouldProcess = $true)]
    param([pscustomobject]$HostEntry, [string]$Target)

    $name = $HostEntry.Name

    $settings = [ordered]@{
        Logging      = [ordered]@{
            LogLevel = [ordered]@{
                Default                                         = 'Information'
                'Microsoft.AspNetCore'                          = 'Warning'
                'Microsoft.EntityFrameworkCore.Database.Command' = 'Warning'
            }
        }
        AllowedHosts = '*'
        Kafka        = [ordered]@{
            Enabled           = $kafkaEnabled
            BootstrapServers  = $kafkaServers
            ClientId          = $clientIds[$name]
            SchemaRegistryUrl = $null
        }
        Messaging    = [ordered]@{
            UseInMemory = -not $kafkaEnabled
            TopicPrefix = ''
        }
        Jwt          = [ordered]@{
            Authority            = ''
            Audience             = $JwtAudience
            Issuer               = $JwtIssuer
            SigningKey           = $secrets['JwtSigningKey']
            RequireHttpsMetadata = $false
        }
        InternalAuth = [ordered]@{
            ApiKey     = $secrets['InternalApiKey']
            HeaderName = 'X-Internal-Api-Key'
        }
    }

    if ($HostEntry.Database) {
        $loginPassword = $secrets["Sql_$($HostEntry.SqlLogin)"]
        $connectionString = 'Server={0},{1};Database={2};User Id={3};Password={4};TrustServerCertificate=True;Encrypt=False;MultipleActiveResultSets=True' -f `
            $SqlServer, $SqlPort, $HostEntry.Database, $HostEntry.SqlLogin, $loginPassword

        $settings['ConnectionStrings'] = [ordered]@{ $name = $connectionString }
        $settings['Assignment'] = [ordered]@{ AutoAssign = $true; DefaultAgentId = 'agent.unassigned' }
        $settings['WorkingDay'] = [ordered]@{
            StartTime   = '08:00:00'
            EndTime     = '17:00:00'
            WorkingDays = @('Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday')
            Holidays    = @()
        }
        $settings['Outbox'] = [ordered]@{
            Enabled      = $true
            BatchSize    = 100
            PollInterval = '00:00:05'
            MaxAttempts  = 10
        }
        $settings['Workflows'] = [ordered]@{
            Enabled                       = $false
            UseEntityFrameworkPersistence = $false
            ConnectionStringName          = 'Workflows'
            AutoRegisterDefinitions       = $true
            EnableHttpActivities          = $true
            EnableScheduling              = $true
            ExposeApi                     = $false
            Endpoints                     = $workflowEndpoints
        }
        $settings['OptimumCore'] = [ordered]@{
            BaseUrl        = 'http://127.0.0.1:5087'
            InternalApiKey = $secrets['InternalApiKey']
        }
        $settings['Database'] = [ordered]@{ EnsureCreated = $true }
    }
    switch ($name) {
        'OptimumCore' {
            $settings['Database'] = [ordered]@{ EnsureCreated = $false; Migrate = $true }
            $settings['OptimumCore'] = [ordered]@{
                BaseUrl        = 'http://127.0.0.1:5087'
                InternalApiKey = $secrets['InternalApiKey']
                Bootstrap      = [ordered]@{
                    Enabled      = $true
                    EmployeeCode = 'EMP-1001'
                    Email        = 'admin@optimafy.local'
                    FullName     = 'OptimaFY Administrator'
                    Branch       = 'HQ'
                    RootCode     = 'HQ'
                    RootName     = 'OptimaFY'
                }
            }
        }
        'InsuffEngine' {
            $settings['Insufficiency'] = [ordered]@{
                SweepInterval             = '00:00:30'
                SweepBatchSize            = 500
                ResponseWindowWorkingDays = 21
                GreenMaxWorkingDays       = 9
                AmberMaxWorkingDays       = 13
                RedMaxWorkingDays         = 17
                PurpleMaxWorkingDays      = 21
                PauseWindowWhileReviewing = $true
                FollowUpChannels          = 'email,email,call,call,call,sms,whatsapp'
                EvidencePath              = Join-Path $Target 'evidence\insufficiencies'
                MaxEvidenceBytes          = 10485760
                MaxEvidencePerAttempt     = 10
                AllowedEvidenceTypes      = @('image/jpeg', 'image/png', 'image/webp', 'application/pdf')
                EscalationRecipient       = ''
                DefaultPageSize           = 25
                MaxPageSize               = 200
                MaxWorklistRows           = 1000
                DefaultAuditPageSize      = 50
            }
        }
        'NotificationEngine' {
            $settings['Notifications'] = [ordered]@{ SeedTemplates = $true; MaxAttempts = 3 }
        }
        'CaseSlaEngine' {
            $settings['Sla'] = [ordered]@{ SweepInterval = '00:05:00' }
        }
        'Gateway' {
            $clusterAddresses = [ordered]@{
                'case-engine'         = 'http://127.0.0.1:5081/'
                'spoke-engine'        = 'http://127.0.0.1:5082/'
                'insuff-engine'       = 'http://127.0.0.1:5083/'
                'sla-engine'          = 'http://127.0.0.1:5084/'
                'notification-engine' = 'http://127.0.0.1:5085/'
                'optimum-core'        = 'http://127.0.0.1:5087/'
            }

            $clusters = [ordered]@{}
            foreach ($clusterName in $clusterAddresses.Keys) {
                $clusters[$clusterName] = [ordered]@{
                    Destinations = [ordered]@{ primary = [ordered]@{ Address = $clusterAddresses[$clusterName] } }
                }
            }

            $settings['ReverseProxy'] = [ordered]@{
                Routes   = [ordered]@{
                    cases                  = [ordered]@{ ClusterId = 'case-engine'; Match = [ordered]@{ Path = '/api/cases/{**catch-all}' } }
                    'case-spokes'          = [ordered]@{ ClusterId = 'spoke-engine'; Match = [ordered]@{ Path = '/api/spokes/{**catch-all}' } }
                    'case-insufficiencies' = [ordered]@{ ClusterId = 'insuff-engine'; Match = [ordered]@{ Path = '/api/insufficiencies/{**catch-all}' } }
                    'case-sla'             = [ordered]@{ ClusterId = 'sla-engine'; Match = [ordered]@{ Path = '/api/sla/{**catch-all}' } }
                    notifications          = [ordered]@{ ClusterId = 'notification-engine'; Match = [ordered]@{ Path = '/api/notifications/{**catch-all}' } }
                    auth                   = [ordered]@{ ClusterId = 'optimum-core'; Match = [ordered]@{ Path = '/api/auth/{**catch-all}' } }
                    agents                 = [ordered]@{ ClusterId = 'optimum-core'; Match = [ordered]@{ Path = '/api/agents/{**catch-all}' } }
                    core                   = [ordered]@{ ClusterId = 'optimum-core'; Match = [ordered]@{ Path = '/api/core/{**catch-all}' } }
                }
                Clusters = $clusters
            }
            $settings['Workflows'] = [ordered]@{ Enabled = $false; Endpoints = $workflowEndpoints }
        }
    }
    $file = Join-Path $Target "appsettings.$EnvironmentName.json"

    if ($PSCmdlet.ShouldProcess($file, 'Write the environment settings')) {
        ($settings | ConvertTo-Json -Depth 12) | Set-Content -LiteralPath $file -Encoding UTF8
    }

    return $file
}

# IIS publishes web.config itself, but the environment name is a server fact, not a build fact:
# it is written here so the same artifact can run as UAT on one server and Production on another.
function Set-WebConfig {
    [CmdletBinding(SupportsShouldProcess = $true)]
    param([string]$Target, [string]$HostName)

    $content = @"
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <location path="." inheritInChildApplications="false">
    <system.webServer>
      <handlers>
        <add name="aspNetCore" path="*" verb="*" modules="AspNetCoreModuleV2" resourceType="Unspecified" />
      </handlers>
      <aspNetCore processPath=".\OptimaFY.$HostName.exe" stdoutLogEnabled="false" stdoutLogFile=".\logs\stdout" hostingModel="inprocess">
        <environmentVariables>
          <environmentVariable name="ASPNETCORE_ENVIRONMENT" value="$EnvironmentName" />
          <environmentVariable name="DOTNET_ENVIRONMENT" value="$EnvironmentName" />
        </environmentVariables>
      </aspNetCore>
    </system.webServer>
  </location>
</configuration>
"@

    $file = Join-Path $Target 'web.config'

    if ($PSCmdlet.ShouldProcess($file, 'Write web.config')) {
        Set-Content -LiteralPath $file -Value $content -Encoding UTF8
    }
}

function Set-OptimaFyAppPool {
    [CmdletBinding(SupportsShouldProcess = $true)]
    param([string]$Name, [string]$User, [string]$Password)

    if (-not $PSCmdlet.ShouldProcess("app pool $Name", 'Create or update')) { return }

    if (-not (Test-Path "IIS:\AppPools\$Name")) {
        New-WebAppPool -Name $Name | Out-Null
    }

    Set-ItemProperty "IIS:\AppPools\$Name" -Name managedRuntimeVersion -Value ''
    Set-ItemProperty "IIS:\AppPools\$Name" -Name managedPipelineMode -Value 'Integrated'
    Set-ItemProperty "IIS:\AppPools\$Name" -Name startMode -Value 'AlwaysRunning'
    Set-ItemProperty "IIS:\AppPools\$Name" -Name processModel.identityType -Value 4
    Set-ItemProperty "IIS:\AppPools\$Name" -Name processModel.loadUserProfile -Value $true
    Set-ItemProperty "IIS:\AppPools\$Name" -Name processModel.idleTimeout -Value ([TimeSpan]::Zero)
    Set-ItemProperty "IIS:\AppPools\$Name" -Name recycling.periodicRestart.time -Value ([TimeSpan]::Zero)

    if ($User) {
        Set-ItemProperty "IIS:\AppPools\$Name" -Name processModel.identityType -Value 3
        Set-ItemProperty "IIS:\AppPools\$Name" -Name processModel.userName -Value $User
        Set-ItemProperty "IIS:\AppPools\$Name" -Name processModel.password -Value $Password
    }
}

function Set-OptimaFySite {
    [CmdletBinding(SupportsShouldProcess = $true)]
    param([string]$Name, [string]$Path, [int]$Port, [string]$Pool)

    if (-not $PSCmdlet.ShouldProcess("site $Name on port $Port", 'Create or update')) { return }

    $site = Get-Website -Name $Name -ErrorAction SilentlyContinue
    if (-not $site) {
        New-Website -Name $Name -PhysicalPath $Path -Port $Port -ApplicationPool $Pool | Out-Null
    }
    else {
        Set-ItemProperty "IIS:\Sites\$Name" -Name physicalPath -Value $Path
        Set-ItemProperty "IIS:\Sites\$Name" -Name applicationPool -Value $Pool

        $bindingInformation = "*:${Port}:"
        $hasBinding = @($site.Bindings.Collection | Where-Object { $_.bindingInformation -eq $bindingInformation }).Count -gt 0
        if (-not $hasBinding) {
            New-WebBinding -Name $Name -Protocol http -Port $Port
        }
    }

    Set-ItemProperty "IIS:\Sites\$Name" -Name applicationDefaults.preloadEnabled -Value $true

    if ((Get-WebAppPoolState -Name $Pool).Value -ne 'Started') { Start-WebAppPool -Name $Pool }
    if ((Get-WebsiteState -Name $Name).Value -ne 'Started') { Start-Website -Name $Name }
}

function Set-OptimaFyAcl {
    [CmdletBinding(SupportsShouldProcess = $true)]
    param([string]$Path, [string]$Pool)

    if (-not $PSCmdlet.ShouldProcess($Path, "Grant IIS AppPool\$Pool access")) { return }

    $appPoolIdentity = "IIS AppPool\$Pool"

    # Read/execute everywhere: the assemblies and appsettings.<env>.json.
    & icacls.exe $Path /grant "${appPoolIdentity}:(OI)(CI)RX" /T /C /Q | Out-Null

    # Write where the host writes: stdout logs, the data-protection key ring and evidence uploads.
    foreach ($writable in @('logs', 'App_Data', 'evidence')) {
        $folder = Join-Path $Path $writable
        if (-not (Test-Path -LiteralPath $folder)) {
            New-Item -ItemType Directory -Path $folder -Force | Out-Null
        }
        & icacls.exe $folder /grant "${appPoolIdentity}:(OI)(CI)M" /T /C /Q | Out-Null
    }
}

function Wait-OptimaFyHealth {
    param([int]$Port, [string]$Path = '/health/live', [int]$TimeoutSeconds = 60)

    $url = "http://127.0.0.1:$Port$Path"
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)

    while ((Get-Date) -lt $deadline) {
        try {
            $response = Invoke-WebRequest -Uri $url -UseBasicParsing -TimeoutSec 10
            if ($response.StatusCode -eq 200) { return $true }
        }
        catch {
            Start-Sleep -Seconds 3
        }
    }

    return $false
}

# -----------------------------------------------------------------------------
# 6. Deploy: copy, configure, bind, restart
# -----------------------------------------------------------------------------

if ($Remove) {
    Write-Step 'Removing sites and application pools'

    foreach ($hostEntry in $hosts) {
        $siteName = "$SitePrefix-$($hostEntry.Name)"

        if (Get-Website -Name $siteName -ErrorAction SilentlyContinue) {
            if ($PSCmdlet.ShouldProcess($siteName, 'Stop and remove the IIS site')) {
                Stop-Website -Name $siteName -ErrorAction SilentlyContinue
                Remove-Website -Name $siteName
            }
        }

        if (Test-Path "IIS:\AppPools\$siteName") {
            if ($PSCmdlet.ShouldProcess($siteName, 'Remove the application pool')) {
                Remove-WebAppPool -Name $siteName
            }
        }

        Write-Note "removed $siteName (files kept in $(Join-Path $RootPath $hostEntry.Name))"
    }

    Stop-Transcript | Out-Null
    return
}

Write-Step 'Copy, configure, bind'

$deployed = @()

foreach ($hostEntry in $hosts) {
    $name = $hostEntry.Name
    $siteName = "$SitePrefix-$name"
    $poolName = $siteName
    $target = Join-Path $RootPath $name

    Write-Host "   $name  ->  $siteName : $($hostEntry.Port)" -ForegroundColor Gray

    # Stop the pool before overwriting: a running w3wp holds the DLLs open.
    if (Test-Path "IIS:\AppPools\$poolName") {
        if ($PSCmdlet.ShouldProcess($poolName, 'Stop the application pool before copying')) {
            Stop-WebAppPool -Name $poolName -ErrorAction SilentlyContinue
        }
    }

    if ($PSCmdlet.ShouldProcess($target, 'Copy the published files')) {
        New-Item -ItemType Directory -Path $target -Force | Out-Null
        Copy-Item -Path (Join-Path (Join-Path $SourcePath $name) '*') -Destination $target -Recurse -Force
        New-Item -ItemType Directory -Path (Join-Path $target 'logs') -Force | Out-Null

        # A stale stdout log hides the reason the last start failed.
        Remove-Item -LiteralPath (Join-Path $target 'logs\stdout*.log') -Force -ErrorAction SilentlyContinue
    }

    $settingsFile = New-ServiceSettings -HostEntry $hostEntry -Target $target -Confirm:$false
    Set-WebConfig -Target $target -HostName $name -Confirm:$false
    Set-OptimaFyAppPool -Name $poolName -User $AppPoolUser -Password $AppPoolPassword -Confirm:$false
    Set-OptimaFySite -Name $siteName -Path $target -Port $hostEntry.Port -Pool $poolName -Confirm:$false
    Set-OptimaFyAcl -Path $target -Pool $poolName -Confirm:$false

    $deployed += [pscustomobject]@{
        Host     = $name
        Site     = $siteName
        Port     = $hostEntry.Port
        Path     = $target
        Settings = $settingsFile
    }
}

Write-Step 'Restart the application pools'

foreach ($entry in $deployed) {
    if ($PSCmdlet.ShouldProcess($entry.Site, 'Recycle so the new files and settings load')) {
        Restart-WebAppPool -Name $entry.Site -ErrorAction SilentlyContinue
        Start-Sleep -Milliseconds 300
    }
}

$unhealthy = @()

if (-not $SkipHealthCheck -and -not $WhatIfPreference) {
    Write-Step 'Health checks'

    foreach ($entry in $deployed) {
        $live = Wait-OptimaFyHealth -Port $entry.Port
        $ready = $false

        if ($live) {
            $ready = Wait-OptimaFyHealth -Port $entry.Port -Path '/health/ready' -TimeoutSeconds 90
        }

        if ($ready) {
            Write-Host ("   {0,-20} :{1,-5} ready" -f $entry.Host, $entry.Port) -ForegroundColor Green
        }
        elseif ($live) {
            Write-Host ("   {0,-20} :{1,-5} live, not ready (usually SQL)" -f $entry.Host, $entry.Port) -ForegroundColor Yellow
            $unhealthy += $entry
        }
        else {
            Write-Host ("   {0,-20} :{1,-5} DOWN" -f $entry.Host, $entry.Port) -ForegroundColor Red
            $unhealthy += $entry
        }
    }

    if ($unhealthy.Count -gt 0) {
        Write-Warn 'Diagnostics for the hosts above:'
        Write-Warn '  1. Turn on stdout: web.config -> stdoutLogEnabled="true", then recycle the pool and read logs\stdout_*.log'
        Write-Warn '  2. Windows Event Viewer -> Windows Logs -> Application (source: IIS AspNetCore Module V2 / .NET Runtime)'
        Write-Warn '  3. IIS -> site -> SSL/authentication; and %SystemRoot%\System32\LogFiles\HTTPERR for 500.19/500.30'
        Write-Warn '  4. SQL: Get-Content <site>\appsettings.<env>.json, then Test-NetConnection -ComputerName <sql> -Port 1433'

        if ($FailOnUnhealthy) {
            throw "Unhealthy hosts: $($unhealthy.Host -join ', ')"
        }
    }
}




# -----------------------------------------------------------------------------
# 7. Firewall + handover
# -----------------------------------------------------------------------------

$gateway = $deployed | Where-Object { $_.Host -eq 'Gateway' } | Select-Object -First 1
$gatewayPort = 5080
if ($gateway) { $gatewayPort = $gateway.Port }
$gatewayUrl = "http://localhost:$gatewayPort"

if ($OpenFirewall) {
    Write-Step 'Firewall'

    if ($PSCmdlet.ShouldProcess('Inbound TCP', "Open the gateway port $gatewayPort")) {
        if (-not (Get-NetFirewallRule -DisplayName 'OptimaFY Gateway' -ErrorAction SilentlyContinue)) {
            New-NetFirewallRule -DisplayName 'OptimaFY Gateway' -Direction Inbound -Action Allow `
                -Protocol TCP -LocalPort $gatewayPort -Profile Domain, Private | Out-Null
        }

        if (-not (Get-NetFirewallRule -DisplayName 'OptimaFY Gateway (HTTPS)' -ErrorAction SilentlyContinue)) {
            New-NetFirewallRule -DisplayName 'OptimaFY Gateway (HTTPS)' -Direction Inbound -Action Allow `
                -Protocol TCP -LocalPort 443 -Profile Domain, Private | Out-Null
        }
    }

    Write-Note "gateway port $gatewayPort and 443 are open; the engine ports stay internal"
}

Write-Step 'Deployed'

$deployed | ForEach-Object {
    Write-Host ("   {0,-20} http://localhost:{1,-5} {2}" -f $_.Host, $_.Port, $_.Path) -ForegroundColor Gray
}

Write-Host ''
Write-Host 'Next steps' -ForegroundColor Cyan
Write-Host "  1. Gateway routes:      $gatewayUrl/gateway/routes   (anonymous)"
Write-Host "     Swagger:            $gatewayUrl/swagger (and on every host at /swagger)"
Write-Host "  2. First administrator: created by OptimumCore on its first start, from OptimumCore:Bootstrap in"
Write-Host "     $(Join-Path $RootPath "OptimumCore\appsettings.$EnvironmentName.json")  (EMP-1001 / admin@optimafy.local)"
Write-Host '  3. Token:'
Write-Host "       Invoke-RestMethod -Method Post -Uri $gatewayUrl/api/auth/agent-token "
Write-Host '         -ContentType ''application/json'' -Body ''{"employeeCode":"EMP-1001"}'''
Write-Host '     The token is at .value.accessToken; send it as "Authorization: Bearer <token>".'
Write-Host "  4. Permission-gated read:  $gatewayUrl/api/core/users?page=1&pageSize=25"
Write-Host '  5. Front-end developers start at docs/wiki/14-Implementation-Guide.md (one page per engine).'
Write-Host ''
Write-Host "Secrets:   $(Join-Path $RootPath '_config\secrets.json')" -ForegroundColor Gray
Write-Host 'Logs:      <host>\logs, Event Viewer, %SystemRoot%\System32\LogFiles\HTTPERR' -ForegroundColor Gray

Stop-Transcript | Out-Null

