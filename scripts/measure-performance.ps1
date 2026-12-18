<#
.SYNOPSIS
  Samples NotchFlow's CPU and memory over time, for the numbers in docs/performance.md.
.DESCRIPTION
  Run NotchFlow, leave it in the state you want to measure (idle, music playing, cursor following),
  then run this script. It prints per-interval CPU % (normalised to all cores), private bytes and handle count,
  and a summary. Use -Minutes 60 or more to check for memory growth.
.EXAMPLE
  ./scripts/measure-performance.ps1 -Minutes 10 -IntervalSeconds 5 -Csv idle.csv
#>
param(
  [double] $Minutes = 5,
  [int] $IntervalSeconds = 5,
  [string] $Csv
)
$ErrorActionPreference = "Stop"
$p = Get-Process NotchFlow -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $p) { throw "NotchFlow is not running." }

$cores = [Environment]::ProcessorCount
$rows = @()
$end = (Get-Date).AddMinutes($Minutes)
$lastCpu = $p.TotalProcessorTime
$lastTime = Get-Date
while ((Get-Date) -lt $end) {
  Start-Sleep -Seconds $IntervalSeconds
  $p.Refresh()
  $now = Get-Date
  $cpu = ($p.TotalProcessorTime - $lastCpu).TotalMilliseconds / (($now - $lastTime).TotalMilliseconds * $cores) * 100
  $lastCpu = $p.TotalProcessorTime; $lastTime = $now
  $row = [pscustomobject]@{
    Time = $now.ToString("HH:mm:ss")
    CpuPercent = [math]::Round($cpu, 2)
    PrivateMB = [math]::Round($p.PrivateMemorySize64 / 1MB, 1)
    WorkingSetMB = [math]::Round($p.WorkingSet64 / 1MB, 1)
    Handles = $p.HandleCount
  }
  $rows += $row
  $row | Format-Table -HideTableHeaders
}

"`nSummary over $($rows.Count) samples:"
$rows | Measure-Object CpuPercent -Average -Maximum | Select-Object @{n="CPU avg %";e={[math]::Round($_.Average,2)}}, @{n="CPU max %";e={[math]::Round($_.Maximum,2)}}
"Private MB: first {0}, last {1}" -f $rows[0].PrivateMB, $rows[-1].PrivateMB
if ($Csv) { $rows | Export-Csv $Csv -NoTypeInformation; "Saved $Csv" }
