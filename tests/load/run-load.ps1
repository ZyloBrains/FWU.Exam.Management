# Readiness audit: part of the load-test kit (see README.md).
# Runs one k6 test against the locally running app (see app.ps1) and samples the app and
# SQL Server processes while it runs.
# Usage: run-load.ps1 -Label base-500 -Vus 500 [-Ramp 60s] [-Hold 2m]
#        run-load.ps1 -Label login-20 -Mode login -Rate 20 [-Hold 90s]
#        add -Csv to record every request and the times SQL Server was told memory was low
#        (read them with tail-by-memory-signal.py; see README, "Check the test machine")
# Needs: k6 on PATH (or -K6 <path>), and the password of the synthetic accounts in the
#        LT_PASSWORD environment variable (the development seed password; never a real one).
param(
    [Parameter(Mandatory = $true)][string]$Label,
    [int]$Vus = 100, [string]$Ramp = '45s', [string]$Hold = '2m',
    [string]$Mode = 'mixed', [int]$Rate = 10,
    [string]$K6 = 'k6',
    [string]$WorkDir = (Join-Path $PSScriptRoot '.work'),
    [switch]$Csv
)
if (-not $env:LT_PASSWORD) { throw 'Set LT_PASSWORD to the password of the synthetic accounts.' }
$res = Join-Path $WorkDir 'results'; New-Item -ItemType Directory -Force $res | Out-Null
$appPid = [int](Get-Content (Join-Path $WorkDir 'app.pid'))
$app = Get-Process -Id $appPid -ErrorAction Stop
$sql = Get-Process sqlservr -ErrorAction SilentlyContinue | Sort-Object WorkingSet64 -Descending | Select-Object -First 1

# Every few seconds: CPU and memory of the app and SQL Server, the connections the app holds
# open to the synthetic database, and how many of them are running a statement.
$sampler = Start-Job -ArgumentList $appPid, $(if ($sql) { $sql.Id } else { 0 }), "$res\$Label.samples.csv" -ScriptBlock {
    param($appPid, $sqlPid, $file)
    "t,appCpuSec,appWsMB,appThreads,appHandles,sqlCpuSec,sqlWsMB,dbSessions,dbRunning" | Set-Content $file
    while ($true) {
        $a = Get-Process -Id $appPid -ErrorAction SilentlyContinue; if (-not $a) { break }
        $q = if ($sqlPid) { Get-Process -Id $sqlPid -ErrorAction SilentlyContinue } else { $null }
        $db = (sqlcmd -S "(localdb)\MSSQLLocalDB" -d master -h -1 -W -Q "SET NOCOUNT ON; SELECT CONCAT((SELECT COUNT(*) FROM sys.dm_exec_sessions WHERE database_id = DB_ID('FwuExam_LoadTest') AND is_user_process = 1 AND program_name = 'fwu-loadtest'), ',', (SELECT COUNT(*) FROM sys.dm_exec_requests r JOIN sys.dm_exec_sessions s ON s.session_id = r.session_id WHERE r.database_id = DB_ID('FwuExam_LoadTest') AND s.program_name = 'fwu-loadtest'))" 2>$null | Select-Object -First 1)
        if (-not $db) { $db = ',' }
        "{0:o},{1:F1},{2},{3},{4},{5:F1},{6},{7}" -f (Get-Date), $a.TotalProcessorTime.TotalSeconds, [int]($a.WorkingSet64 / 1MB), $a.Threads.Count, $a.HandleCount,
            $(if ($q) { $q.TotalProcessorTime.TotalSeconds } else { 0 }), $(if ($q) { [int]($q.WorkingSet64 / 1MB) } else { 0 }), $db.Trim() | Add-Content $file
        Start-Sleep -Seconds 5
    }
}
$app.Refresh(); $cpu0 = $app.TotalProcessorTime.TotalSeconds; $sqlCpu0 = if ($sql) { $sql.Refresh(); $sql.TotalProcessorTime.TotalSeconds } else { 0 }
$sw = [Diagnostics.Stopwatch]::StartNew()
$outArgs = @(); if ($Csv) { $env:K6_CSV_TIME_FORMAT = 'rfc3339_nano'; $outArgs = @('--out', "csv=$res\$Label.requests.csv") }
& $K6 run --quiet --no-usage-report @outArgs -e MODE=$Mode -e VUS=$Vus -e RATE=$Rate -e RAMP=$Ramp -e HOLD=$Hold -e OUT="$res\$Label.json" (Join-Path $PSScriptRoot 'fwu-load.js') 2>"$res\$Label.k6err.txt" | Tee-Object "$res\$Label.txt"
$sw.Stop()
$app.Refresh(); $cpu1 = $app.TotalProcessorTime.TotalSeconds; $sqlCpu1 = if ($sql) { $sql.Refresh(); $sql.TotalProcessorTime.TotalSeconds } else { 0 }
Stop-Job $sampler | Out-Null; Remove-Job $sampler -Force | Out-Null
$samples = Import-Csv "$res\$Label.samples.csv"
$peakWs = ($samples | Measure-Object -Property appWsMB -Maximum).Maximum
$peakSess = ($samples | Where-Object { $_.dbSessions -ne '' } | ForEach-Object { [int]$_.dbSessions } | Measure-Object -Maximum).Maximum
$peakRun = ($samples | Where-Object { $_.dbRunning -ne '' } | ForEach-Object { [int]$_.dbRunning } | Measure-Object -Maximum).Maximum
"app: cpu={0:N0}s over {1:N0}s = {2:N2} cores avg; peak working set {3} MB.  sql: cpu={4:N0}s = {5:N2} cores avg; db connections peak {6}, statements running at once peak {7}" -f `
    ($cpu1 - $cpu0), $sw.Elapsed.TotalSeconds, (($cpu1 - $cpu0) / $sw.Elapsed.TotalSeconds), $peakWs, ($sqlCpu1 - $sqlCpu0), (($sqlCpu1 - $sqlCpu0) / $sw.Elapsed.TotalSeconds), $peakSess, $peakRun |
    Tee-Object "$res\$Label.proc.txt"
if (Test-Path "$res\$Label.pages.txt") { Get-Content "$res\$Label.pages.txt" }
if ($Csv) {
    # SQL Server keeps its last ~128 memory notifications; save them before they roll off.
    sqlcmd -S "(localdb)\MSSQLLocalDB" -d master -W -s "," -h -1 -i (Join-Path $PSScriptRoot 'memory-signals.sql') | Set-Content "$res\$Label.memnotify.csv"
    "every request: $res\$Label.requests.csv; memory signals: $res\$Label.memnotify.csv"
}
