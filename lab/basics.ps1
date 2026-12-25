$ErrorActionPreference = 'Continue'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
Write-Host "OS: $((Get-CimInstance Win32_OperatingSystem).Caption) $((Get-CimInstance Win32_OperatingSystem).BuildNumber) $env:PROCESSOR_ARCHITECTURE"
Set-Service Spooler -StartupType Automatic; Start-Service Spooler
New-Item -ItemType Directory -Force C:\lab | Out-Null
$lab = (Resolve-Path lab/out/SpoolLab.exe).Path
$want = @{ 'LAB V3' = 'MS Publisher Imagesetter'; 'LAB V3B' = 'MS Publisher Color Printer'; 'LAB TEXT' = 'Generic / Text Only'; 'LAB V4' = 'Microsoft PCL6 Class Driver' }
foreach ($n in $want.Keys) {
  try { Add-PrinterDriver -Name $want[$n] -ErrorAction Stop } catch { Write-Host "no driver $($want[$n]): $_"; continue }
  $port = "C:\lab\$($n -replace ' ','_').prn"; Add-PrinterPort -Name $port; Add-Printer -Name $n -DriverName $want[$n] -PortName $port; Set-Printer -Name $n -KeepPrintedJobs $true
}
foreach ($n in 'LAB V3', 'LAB TEXT', 'LAB V4') {
  Write-Host "===== $n"
  foreach ($c in 'gdiplus', 'textout', 'bitmap') { $pr = Start-Process $lab -ArgumentList $c, "`"$n`"" -PassThru -NoNewWindow; if (-not $pr.WaitForExit(40000)) { $pr.Kill() } }
  Start-Sleep 1; & $lab read $n "C:\lab\spl\$($n -replace ' ','_')" | Select-Object -First 70
}
Add-PrinterPort -Name 'SLOW' -PrinterHostAddress 127.0.0.1 -PortNumber 9155
Add-Printer -Name 'LAB SLOW' -DriverName 'Generic / Text Only' -PortName 'SLOW'; Set-Printer -Name 'LAB SLOW' -KeepPrintedJobs $true
foreach ($gap in 0, 40) {
  Write-Host "===== SLOW PRINTER, 6 receipts, $gap ms apart"
  $prn = Start-Process $lab -ArgumentList 'slowprinter', '9155', '6000', '22' -PassThru -NoNewWindow
  $w = Start-Process $lab -ArgumentList 'watch', '"LAB SLOW"', 'slippos', '20' -PassThru -NoNewWindow
  Start-Sleep 3; & $lab burst 'LAB SLOW' 6 6000 $gap; $w.WaitForExit(); $prn.WaitForExit()
}
exit 0
