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

    [string]$DocumentStoragePath = "",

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

$hasDocumentStorage = -not [string]::IsNullOrWhiteSpace($DocumentStoragePath)
$documentStorageBackupPath = $null
if ($hasDocumentStorage) {
    $documentStorageBackupPath = Join-Path -Path $DestinationDirectory -ChildPath ("{0}_{1}_{2}_document-storage" -f $safeDatabaseName, $BackupClass, $timestamp)
    $plan | Add-Member -NotePropertyName DocumentStoragePath -NotePropertyValue $DocumentStoragePath
    $plan | Add-Member -NotePropertyName DocumentStorageBackupPath -NotePropertyValue $documentStorageBackupPath
}

if ($PlanOnly) {
    $plan | ConvertTo-Json -Depth 3
    return
}

if ($hasDocumentStorage -and -not (Test-Path -LiteralPath $DocumentStoragePath -PathType Container)) {
    throw "DocumentStoragePath does not exist or is not a directory: $DocumentStoragePath"
}

if (-not (Test-Path -LiteralPath $DestinationDirectory)) {
    New-Item -ItemType Directory -Path $DestinationDirectory -Force | Out-Null
}

$sqlcmd = Get-Command sqlcmd -ErrorAction Stop
$sqlcmdArguments = @(
    "-x",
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

if ($hasDocumentStorage) {
    New-Item -ItemType Directory -Path $documentStorageBackupPath -Force | Out-Null
    $resolvedSourceRoot = (Resolve-Path -LiteralPath $DocumentStoragePath).Path.TrimEnd('\', '/')
    $sourceFiles = Get-ChildItem -LiteralPath $resolvedSourceRoot -File -Recurse | Sort-Object FullName
    $manifestFiles = [System.Collections.Generic.List[object]]::new()

    foreach ($sourceFile in $sourceFiles) {
        $relativePath = $sourceFile.FullName.Substring($resolvedSourceRoot.Length).TrimStart('\', '/')
        $targetFilePath = Join-Path -Path $documentStorageBackupPath -ChildPath $relativePath
        $targetParent = Split-Path -Path $targetFilePath -Parent
        if (-not (Test-Path -LiteralPath $targetParent)) {
            New-Item -ItemType Directory -Path $targetParent -Force | Out-Null
        }

        $sourceHash = (Get-FileHash -LiteralPath $sourceFile.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        Copy-Item -LiteralPath $sourceFile.FullName -Destination $targetFilePath -Force
        $targetHash = (Get-FileHash -LiteralPath $targetFilePath -Algorithm SHA256).Hash.ToLowerInvariant()

        if ($sourceHash -ne $targetHash) {
            throw "SHA-256 verification failed for copied document evidence file '$relativePath'."
        }

        $manifestFiles.Add([pscustomobject]@{
            RelativePath = $relativePath.Replace('\', '/')
            Length = $sourceFile.Length
            Sha256 = $targetHash
        })
    }

    $manifestPath = Join-Path -Path $documentStorageBackupPath -ChildPath "document-storage.sha256.json"
    $manifest = [pscustomobject]@{
        TimestampUtc = $timestamp
        BackupClass = $BackupClass
        DatabaseBackupPath = $backupPath
        SourcePath = $resolvedSourceRoot
        BackupPath = $documentStorageBackupPath
        FileCount = $manifestFiles.Count
        Files = $manifestFiles
    }
    $manifest | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $manifestPath -Encoding utf8
    Write-Output ("Verified {0} backup created at {1} with document-storage snapshot at {2} ({3} files)" -f $BackupClass, $backupPath, $documentStorageBackupPath, $manifestFiles.Count)
    return
}

Write-Output ("Verified {0} backup created at {1}" -f $BackupClass, $backupPath)
