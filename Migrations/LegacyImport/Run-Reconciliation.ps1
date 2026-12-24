<#
.SYNOPSIS
    Runs 01_Reconciliation.sql against the target database and writes every result set to a
    Markdown file under Plan/import-runs/.

.EXAMPLE
    .\Run-Reconciliation.ps1 -TargetConnectionString "Server=(localdb)\MSSQLLocalDB;Database=FUExamsDb;Integrated Security=True;TrustServerCertificate=True"
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)] [string] $TargetConnectionString,
    [string] $OutputPath,
    [string] $Label = 'reconciliation',
    # An Entra ID access token for an Azure SQL target; leave empty when the connection string carries its own credentials.
    [string] $TargetAccessToken
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Data

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$sqlPath = Join-Path $scriptDir '01_Reconciliation.sql'
if (-not $OutputPath) {
    $runsDir = Join-Path (Resolve-Path (Join-Path $scriptDir '..\..')).Path 'Plan\import-runs'
    if (-not (Test-Path $runsDir)) { New-Item -ItemType Directory -Path $runsDir | Out-Null }
    $OutputPath = Join-Path $runsDir ("{0:yyyy-MM-dd-HHmm}-{1}.md" -f (Get-Date), $Label)
}

$sql = Get-Content -Path $sqlPath -Raw
$builder = New-Object System.Data.SqlClient.SqlConnectionStringBuilder $TargetConnectionString

$lines = New-Object System.Collections.Generic.List[string]
$lines.Add("# FWUEMIS import reconciliation")
$lines.Add("")
$lines.Add(("Run on {0:yyyy-MM-dd HH:mm} (local time) against database ``{1}`` on ``{2}``. Produced by Run-Reconciliation.ps1 from 01_Reconciliation.sql; read-only." -f (Get-Date), $builder.InitialCatalog, $builder.DataSource))
$lines.Add("")

function Format-Cell([object] $value) {
    if ($null -eq $value -or $value -is [System.DBNull]) { return '' }
    if ($value -is [datetime]) { return $value.ToString('yyyy-MM-dd HH:mm') }
    return ([string]$value).Replace('|', '\|').Replace("`r", ' ').Replace("`n", ' ')
}

$connection = New-Object System.Data.SqlClient.SqlConnection $TargetConnectionString
if ($TargetAccessToken) { $connection.AccessToken = $TargetAccessToken }
$connection.Open()
$command = $connection.CreateCommand()
$command.CommandTimeout = 0
$command.CommandText = $sql
$reader = $command.ExecuteReader()

$pendingHeading = $null
do {
    $fieldCount = $reader.FieldCount
    if ($fieldCount -eq 1 -and $reader.GetName(0) -eq '__section') {
        if ($reader.Read()) { $pendingHeading = [string]$reader.GetValue(0) }
        continue
    }

    if ($pendingHeading) {
        $lines.Add("## $pendingHeading")
        $lines.Add("")
        $pendingHeading = $null
    }

    $names = @(0..($fieldCount - 1) | ForEach-Object { $reader.GetName($_) })
    $lines.Add('| ' + ($names -join ' | ') + ' |')
    $lines.Add('| ' + (($names | ForEach-Object { '---' }) -join ' | ') + ' |')
    $rowCount = 0
    while ($reader.Read()) {
        $cells = @(0..($fieldCount - 1) | ForEach-Object { Format-Cell $reader.GetValue($_) })
        $lines.Add('| ' + ($cells -join ' | ') + ' |')
        $rowCount++
    }
    if ($rowCount -eq 0) { $lines.Add('| ' + ((1..$fieldCount | ForEach-Object { '(none)' }) -join ' | ') + ' |') }
    $lines.Add("")
} while ($reader.NextResult())

$reader.Close()
$connection.Close()

[System.IO.File]::WriteAllLines($OutputPath, $lines, (New-Object System.Text.UTF8Encoding $false))
Write-Host "Reconciliation written to $OutputPath"
$OutputPath
