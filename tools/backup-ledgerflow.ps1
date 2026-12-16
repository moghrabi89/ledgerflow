[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidateNotNullOrEmpty()]
    [string]$ServerInstance,

    [ValidateNotNullOrEmpty()]
    [string]$DatabaseName = "LedgerFlow",

    [Parameter(Mandatory)]
    [ValidateNotNullOrEmpty()]
    [string]$DestinationDirectory,

    [ValidateSet("Daily", "Weekly", "Monthly", "PreMigration")]
    [string]$BackupClass = "Daily",

    [string]$SqlUsername,

    [ValidateNotNullOrEmpty()]
    [string]$SqlPasswordEnvironmentVariable = "LEDGERFLOW_BACKUP_SQL_PASSWORD",

    [switch]$TrustServerCertificate,

    [switch]$PlanOnly
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

function Quote-SqlIdentifier {
    param([Parameter(Mandatory)][string]$Value)

    return "[" + $Value.Replace("]", "]]") + "]"
}

function Quote-SqlUnicodeLiteral {
    param([Parameter(Mandatory)][string]$Value)

    return "N'" + $Value.Replace("'", "''") + "'"
}

if ([string]::IsNullOrWhiteSpace($DatabaseName)) {
    throw "DatabaseName cannot be empty."
}

if ([string]::IsNullOrWhiteSpace($DestinationDirectory)) {
    throw "DestinationDirectory cannot be empty."
}

$safeDatabaseName = [regex]::Replace($DatabaseName, "[^A-Za-z0-9_.-]", "_")
if ([string]::IsNullOrWhiteSpace($safeDatabaseName)) {
    $safeDatabaseName = "LedgerFlow"
}

$timestamp = [DateTimeOffset]::UtcNow.ToString(
    "yyyyMMddTHHmmssfffZ",
    [System.Globalization.CultureInfo]::InvariantCulture)

$fileName = "{0}_{1}_{2}.bak" -f $safeDatabaseName, $BackupClass, $timestamp
$backupPath = Join-Path -Path $DestinationDirectory -ChildPath $fileName
$copyOnly = $BackupClass -eq "PreMigration"

$backupOptions = [System.Collections.Generic.List[string]]::new()
$backupOptions.Add("CHECKSUM")
$backupOptions.Add("INIT")
$backupOptions.Add("STATS = 5")
if ($copyOnly) {
    $backupOptions.Add("COPY_ONLY")
}

$quotedDatabase = Quote-SqlIdentifier -Value $DatabaseName
$quotedBackupPath = Quote-SqlUnicodeLiteral -Value $backupPath
$sql = @"
SET NOCOUNT ON;
BACKUP DATABASE $quotedDatabase
TO DISK = $quotedBackupPath
WITH $($backupOptions -join ", ");
RESTORE VERIFYONLY
FROM DISK = $quotedBackupPath
WITH CHECKSUM;
"@.Trim()

$plan = [pscustomobject]@{
    ServerInstance = $ServerInstance
    DatabaseName = $DatabaseName
    BackupClass = $BackupClass
    BackupPath = $backupPath
    CopyOnly = $copyOnly
    Verification = "RESTORE VERIFYONLY WITH CHECKSUM"
    Sql = $sql
}

if ($PlanOnly) {
    $plan | ConvertTo-Json -Depth 3
    return
}

if (-not (Test-Path -LiteralPath $DestinationDirectory)) {
    New-Item -ItemType Directory -Path $DestinationDirectory -Force | Out-Null
}

$sqlcmd = Get-Command sqlcmd -ErrorAction Stop
$sqlcmdArguments = @(
    "-S", $ServerInstance,
    "-d", "master",
    "-b",
    "-r", "1",
    "-Q", $sql
)

if ($TrustServerCertificate) {
    $sqlcmdArguments += "-C"
}

$previousSqlCmdUser = $env:SQLCMDUSER
$previousSqlCmdPassword = $env:SQLCMDPASSWORD

try {
    if ([string]::IsNullOrWhiteSpace($SqlUsername)) {
        $sqlcmdArguments += "-E"
    }
    else {
        $sqlCredentialValue = [Environment]::GetEnvironmentVariable(
            $SqlPasswordEnvironmentVariable,
            [System.EnvironmentVariableTarget]::Process)

        if ([string]::IsNullOrWhiteSpace($sqlCredentialValue)) {
            throw "SQL authentication was requested, but the configured password environment variable is empty."
        }

        $env:SQLCMDUSER = $SqlUsername
        $env:SQLCMDPASSWORD = $sqlCredentialValue
        $sqlcmdArguments += @("-U", $SqlUsername)
    }

    & $sqlcmd.Source @sqlcmdArguments
    if ($LASTEXITCODE -ne 0) {
        throw "sqlcmd failed with exit code $LASTEXITCODE."
    }
}
finally {
    $env:SQLCMDUSER = $previousSqlCmdUser
    $env:SQLCMDPASSWORD = $previousSqlCmdPassword
}

Write-Output ("Verified {0} backup created at {1}" -f $BackupClass, $backupPath)
