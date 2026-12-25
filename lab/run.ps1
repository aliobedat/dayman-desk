$ErrorActionPreference = 'Continue'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
Set-Service Spooler -StartupType Automatic; Start-Service Spooler
New-Item -ItemType Directory -Force C:\lab | Out-Null
$lab = (Resolve-Path lab/out/SpoolLab.exe).Path
Add-PrinterDriver -Name 'Generic / Text Only'; Add-PrinterDriver -Name 'MS Publisher Imagesetter'
Add-PrinterPort -Name 'SLOW' -PrinterHostAddress 127.0.0.1 -PortNumber 9155
Add-Printer -Name 'LAB SLOW' -DriverName 'Generic / Text Only' -PortName 'SLOW'; Set-Printer -Name 'LAB SLOW' -KeepPrintedJobs $true
Add-PrinterPort -Name 'C:\lab\v3.prn'; Add-Printer -Name 'LAB V3' -DriverName 'MS Publisher Imagesetter' -PortName 'C:\lab\v3.prn'; Set-Printer -Name 'LAB V3' -KeepPrintedJobs $true
foreach ($mode in 'slip', 'slip99') {
  foreach ($gap in 0, 40) {
    Write-Host "===== SLOW PRINTER, 5 receipts of 6 KB, $gap ms apart, $mode"
    $prn = Start-Process $lab -ArgumentList 'slowprinter', '9155', '6000', '20' -PassThru -NoNewWindow
    $w = Start-Process $lab -ArgumentList 'watch', '"LAB SLOW"', $mode, '18' -PassThru -NoNewWindow
    Start-Sleep 3
    & $lab burst 'LAB SLOW' 5 6000 $gap
    $w.WaitForExit(); $prn.WaitForExit()
    Get-PrintJob -PrinterName 'LAB SLOW' | Remove-PrintJob
  }
}
Write-Host "===== WATCHER DEAD: the attribute is on and nobody reads"
$prn = Start-Process $lab -ArgumentList 'slowprinter', '9155', '60000', '8' -PassThru -NoNewWindow
Start-Sleep 1; & $lab burst 'LAB SLOW' 3 2000 0; $prn.WaitForExit()
Get-PrintJob -PrinterName 'LAB SLOW' | Format-Table Id, DocumentName, JobStatus, Size | Out-String | Write-Host
Get-PrintJob -PrinterName 'LAB SLOW' | Remove-PrintJob
Write-Host "===== PRINT DIRECTLY"
$wmi = Get-WmiObject Win32_Printer | Where-Object Name -eq 'LAB SLOW'
$wmi.Direct = $true; try { $wmi.Put() | Out-Null } catch { Write-Host "direct: $_" }
$wmi = Get-WmiObject Win32_Printer | Where-Object Name -eq 'LAB SLOW'; Write-Host "direct $($wmi.Direct) keep $($wmi.KeepPrintedJobs) attributes $($wmi.Attributes)"
$prn = Start-Process $lab -ArgumentList 'slowprinter', '9155', '60000', '8' -PassThru -NoNewWindow
Start-Sleep 1; & $lab burst 'LAB SLOW' 1 2000 0; $prn.WaitForExit()
Get-PrintJob -PrinterName 'LAB SLOW' | Format-Table Id, DocumentName, JobStatus, Size | Out-String | Write-Host
Write-Host "===== BROWSER DUMP"
Copy-Item lab/r.html C:\lab\r.html
(New-Object -ComObject WScript.Network).SetDefaultPrinter('LAB V3')
Start-Process "$env:ProgramFiles\Google\Chrome\Application\chrome.exe" -ArgumentList '--kiosk-printing', '--no-first-run', '--no-default-browser-check', '--user-data-dir=C:\lab\u1', 'file:///C:/lab/r.html'
Start-Sleep 14; Get-Process chrome -ErrorAction SilentlyContinue | Stop-Process -Force
& $lab dump 'LAB V3'
exit 0
