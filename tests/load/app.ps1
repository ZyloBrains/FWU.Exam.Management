# Readiness audit: part of the load-test kit (see README.md).
# Starts or stops a published build of the web app against the SYNTHETIC load-test database.
# Usage:  app.ps1 start <publishDir> [-Cores 2] [-Port 7443]      app.ps1 stop      app.ps1 status
#
# The app runs with ASPNETCORE_ENVIRONMENT=LoadTest: never Development (no seeders, production
# cookie and error settings) and never Production (appsettings.Production.json, which names the
# real database, is not loaded). The connection string is forced to FwuExam_LoadTest on LocalDB,
# and outbound HTTP (SMS, email API, payment gateways) is pointed at a dead local port.
param(
    [Parameter(Mandatory = $true, Position = 0)][ValidateSet('start', 'stop', 'status')][string]$Action,
    [Parameter(Position = 1)][string]$PublishDir,
    [int]$Cores = 0,
    [int]$Port = 7443,
    [int]$MaxPool = 0,
    [string]$WorkDir = (Join-Path $PSScriptRoot '.work')
)
New-Item -ItemType Directory -Force $WorkDir | Out-Null
$pidFile = Join-Path $WorkDir 'app.pid'

function Stop-App {
    if (Test-Path $pidFile) {
        $id = [int](Get-Content $pidFile)
        $p = Get-Process -Id $id -ErrorAction SilentlyContinue
        if ($p -and $p.ProcessName -eq 'dotnet') { Stop-Process -Id $id -Force; "stopped pid $id" } else { "pid $id not running" }
        Remove-Item $pidFile -Force
    } else { "no app recorded" }
}

if ($Action -eq 'stop') { Stop-App; return }
if ($Action -eq 'status') {
    if (Test-Path $pidFile) {
        Get-Process -Id ([int](Get-Content $pidFile)) -ErrorAction SilentlyContinue |
            ForEach-Object { "pid=$($_.Id) ws=$([int]($_.WorkingSet64 / 1MB))MB cpu=$([int]$_.TotalProcessorTime.TotalSeconds)s threads=$($_.Threads.Count)" }
    } else { "no app recorded" }
    return
}

Stop-App | Out-Null
$conn = 'Server=(localdb)\MSSQLLocalDB;Database=FwuExam_LoadTest;Trusted_Connection=True;TrustServerCertificate=True;Application Name=fwu-loadtest;'
if ($MaxPool -gt 0) { $conn += "Max Pool Size=$MaxPool;" }
$env:ASPNETCORE_ENVIRONMENT = 'LoadTest'
$env:ConnectionStrings__DefaultConnection = $conn
$env:HTTP_PROXY = 'http://127.0.0.1:9'; $env:HTTPS_PROXY = 'http://127.0.0.1:9'; $env:NO_PROXY = 'localhost,127.0.0.1'
# -Cores N approximates an N-core host: the runtime sizes its thread pool and GC for N cores
# and the process is pinned to N logical processors.
if ($Cores -gt 0) { $env:DOTNET_PROCESSOR_COUNT = "$Cores" } else { Remove-Item Env:DOTNET_PROCESSOR_COUNT -ErrorAction SilentlyContinue }
$out = Join-Path $WorkDir 'app.out.txt'; $err = Join-Path $WorkDir 'app.err.txt'
Remove-Item $out, $err -ErrorAction SilentlyContinue
$p = Start-Process -FilePath 'dotnet' -WorkingDirectory $PublishDir `
    -ArgumentList @('FWU.Exam.Management.Web.dll', '--connection', "`"$conn`"", '--urls', "https://localhost:$Port") `
    -RedirectStandardOutput $out -RedirectStandardError $err -PassThru -WindowStyle Hidden
$p.Id | Set-Content $pidFile
if ($Cores -gt 0) { $p.ProcessorAffinity = [IntPtr]((1 -shl $Cores) - 1) }
$deadline = (Get-Date).AddSeconds(90)
while ((Get-Date) -lt $deadline -and -not $p.HasExited) {
    Start-Sleep -Milliseconds 700
    if (Select-String -Path $out -Pattern 'Application started' -Quiet) { break }
}
if ($p.HasExited) { "app exited early"; Get-Content $out -Tail 15; Get-Content $err -Tail 15; return }
"started pid $($p.Id) on https://localhost:$Port cores=$Cores dir=$(Split-Path $PublishDir -Leaf)"
