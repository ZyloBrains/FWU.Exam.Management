<#
.SYNOPSIS
    Copies the FWUEMIS source tables into the target database as legacy.<Table> staging tables.

.DESCRIPTION
    Production is Azure SQL Database, which cannot query another database, so every import
    script reads legacy.* tables inside the target database. This loader creates each staging
    table with the source table's columns (same names, types, lengths, precision and
    nullability; image/text/ntext become varbinary(max)/varchar(max)/nvarchar(max); timestamp
    columns are skipped) and bulk copies the rows. A table that already exists is dropped and
    recreated, so running the loader again on the freeze date gives a fresh copy.

    Windows PowerShell 5.1, System.Data.SqlClient. No row of any application table is touched.

.EXAMPLE
    .\Load-LegacyStaging.ps1 `
        -SourceConnectionString "Server=(localdb)\MSSQLLocalDB;Database=FWUEMIS;Integrated Security=True;TrustServerCertificate=True" `
        -TargetConnectionString "Server=(localdb)\MSSQLLocalDB;Database=FUExamsDb;Integrated Security=True;TrustServerCertificate=True"

.EXAMPLE
    # Azure SQL target with an Entra ID token (for example from `az account get-access-token --resource https://database.windows.net/`)
    .\Load-LegacyStaging.ps1 `
        -SourceConnectionString "Server=(localdb)\MSSQLLocalDB;Database=FWUEMIS;Integrated Security=True;TrustServerCertificate=True" `
        -TargetConnectionString "Server=tcp:appsoftdb.database.windows.net,1433;Database=FWU.Exams;Encrypt=True" `
        -TargetAccessToken $token
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)] [string] $SourceConnectionString,
    [Parameter(Mandatory = $true)] [string] $TargetConnectionString,
    [string[]] $Tables = @(
        'StudentRegistration', 'StudentAdmission', 'StudentQualification', 'ExamRegistration',
        'ExamSubjectAndMarksRegistration', 'ExamSubjectAndMarksCorrection', 'ExamRollNoCoding',
        'PrintedDocument', 'PrintedDocumentReturn', 'GraceList', 'GraceListDetail', 'ExamSchedule',
        'ExamScheduleDetail', 'SubjectDetail', 'SubjectType', 'SubjectGroup', 'SubjectGroupDetail',
        'Program', 'ProgramGroup', 'ProgramYearPart', 'College', 'CollegeProgram', 'CollegeType',
        'Faculty', 'Level', 'AcademicYear', 'Batch', 'District', 'LocalLevel', 'Zone', 'Board',
        'PreviousLevel', 'Gender', 'EthnicGroup', 'Nationality', 'Country', 'ExamType', 'Division',
        'FeeName', 'FeeDetail', 'FeePaidDetail', 'Organization', 'GlobalSetting', 'GradeGroup',
        'GradeGroupMapping', 'GradePointAll', 'ExamCenter', 'ExamCenterDetail', 'User', 'UserType',
        'NepaliDate'
    ),
    [string] $SourceSchema = 'dbo',
    [string] $TargetSchema = 'legacy',
    # An Entra ID access token for the target (Azure SQL with Active Directory sign-in); leave
    # empty when the target connection string carries its own credentials.
    [string] $TargetAccessToken
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Data

function Get-ColumnDefinition {
    param([System.Data.DataRow] $Column)

    $type = $Column.DATA_TYPE.ToString().ToLowerInvariant()
    $length = $Column.CHARACTER_MAXIMUM_LENGTH
    $precision = $Column.NUMERIC_PRECISION
    $scale = $Column.NUMERIC_SCALE
    $dtPrecision = $Column.DATETIME_PRECISION

    switch ($type) {
        'image'     { $sqlType = 'varbinary(max)' }
        'text'      { $sqlType = 'varchar(max)' }
        'ntext'     { $sqlType = 'nvarchar(max)' }
        'timestamp' { return $null }
        'rowversion'{ return $null }
        { $_ -in 'char', 'varchar', 'nchar', 'nvarchar', 'binary', 'varbinary' } {
            $len = if ($length -eq -1) { 'max' } else { [string]$length }
            $sqlType = "$type($len)"
        }
        { $_ -in 'decimal', 'numeric' } { $sqlType = "$type($precision,$scale)" }
        { $_ -in 'datetime2', 'time', 'datetimeoffset' } { $sqlType = "$type($dtPrecision)" }
        default { $sqlType = $type }
    }

    $nullable = if ($Column.IS_NULLABLE -eq 'YES') { 'NULL' } else { 'NOT NULL' }
    return "[$($Column.COLUMN_NAME)] $sqlType $nullable"
}

$source = New-Object System.Data.SqlClient.SqlConnection $SourceConnectionString
$target = New-Object System.Data.SqlClient.SqlConnection $TargetConnectionString
if ($TargetAccessToken) { $target.AccessToken = $TargetAccessToken }
$source.Open()
$target.Open()

$ddl = $target.CreateCommand()
$ddl.CommandTimeout = 0
$ddl.CommandText = "IF SCHEMA_ID(N'$TargetSchema') IS NULL EXEC(N'CREATE SCHEMA [$TargetSchema]');"
[void]$ddl.ExecuteNonQuery()

$total = 0
$stopwatch = [System.Diagnostics.Stopwatch]::StartNew()
$results = @()

foreach ($table in $Tables) {
    $tableWatch = [System.Diagnostics.Stopwatch]::StartNew()

    $meta = $source.CreateCommand()
    $meta.CommandText = @"
SELECT COLUMN_NAME, DATA_TYPE, CHARACTER_MAXIMUM_LENGTH, NUMERIC_PRECISION, NUMERIC_SCALE, DATETIME_PRECISION, IS_NULLABLE
FROM INFORMATION_SCHEMA.COLUMNS
WHERE TABLE_SCHEMA = @schema AND TABLE_NAME = @table
ORDER BY ORDINAL_POSITION
"@
    [void]$meta.Parameters.AddWithValue('@schema', $SourceSchema)
    [void]$meta.Parameters.AddWithValue('@table', $table)
    $columns = New-Object System.Data.DataTable
    (New-Object System.Data.SqlClient.SqlDataAdapter $meta).Fill($columns) | Out-Null

    if ($columns.Rows.Count -eq 0) {
        Write-Warning "Source table $SourceSchema.$table not found; skipped."
        continue
    }

    $definitions = @()
    $copied = @()
    foreach ($column in $columns.Rows) {
        $definition = Get-ColumnDefinition -Column $column
        if ($null -eq $definition) { continue }
        $definitions += $definition
        $copied += $column.COLUMN_NAME
    }

    $ddl.CommandText = "IF OBJECT_ID(N'[$TargetSchema].[$table]') IS NOT NULL DROP TABLE [$TargetSchema].[$table];"
    [void]$ddl.ExecuteNonQuery()
    $ddl.CommandText = "CREATE TABLE [$TargetSchema].[$table] (`n    " + ($definitions -join ",`n    ") + "`n);"
    [void]$ddl.ExecuteNonQuery()

    $select = $source.CreateCommand()
    $select.CommandTimeout = 0
    $select.CommandText = 'SELECT ' + (($copied | ForEach-Object { "[$_]" }) -join ', ') + " FROM [$SourceSchema].[$table]"
    $reader = $select.ExecuteReader()

    $options = [System.Data.SqlClient.SqlBulkCopyOptions]'KeepNulls, TableLock'
    $bulk = New-Object System.Data.SqlClient.SqlBulkCopy($target, $options, $null)
    $bulk.DestinationTableName = "[$TargetSchema].[$table]"
    $bulk.BulkCopyTimeout = 0
    $bulk.BatchSize = 10000
    foreach ($name in $copied) { [void]$bulk.ColumnMappings.Add($name, $name) }
    $bulk.WriteToServer($reader)
    $reader.Close()
    $bulk.Close()

    $count = $target.CreateCommand()
    $count.CommandText = "SELECT COUNT_BIG(*) FROM [$TargetSchema].[$table]"
    $rows = [long]$count.ExecuteScalar()
    $total += $rows

    $results += [pscustomobject]@{ Table = $table; Rows = $rows; Seconds = [math]::Round($tableWatch.Elapsed.TotalSeconds, 1) }
    Write-Host ("{0,-36} {1,10:N0} rows  {2,6:N1}s" -f $table, $rows, $tableWatch.Elapsed.TotalSeconds)
}

$source.Close()
$target.Close()

Write-Host ("{0,-36} {1,10:N0} rows  {2,6:N1}s total" -f "$($results.Count) tables", $total, $stopwatch.Elapsed.TotalSeconds)
$results
