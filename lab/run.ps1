$ErrorActionPreference = 'Continue'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
Set-Service Spooler -StartupType Automatic; Start-Service Spooler
New-Item -ItemType Directory -Force C:\lab | Out-Null
$lab = (Resolve-Path lab/out/SpoolLab.exe).Path
Add-PrinterDriver -Name 'Generic / Text Only'; Add-PrinterDriver -Name 'MS Publisher Imagesetter'; Add-PrinterDriver -Name 'Microsoft PCL6 Class Driver'
Add-PrinterPort -Name 'SLOW' -PrinterHostAddress 127.0.0.1 -PortNumber 9155
Add-Printer -Name 'LAB SLOW' -DriverName 'Generic / Text Only' -PortName 'SLOW'; Set-Printer -Name 'LAB SLOW' -KeepPrintedJobs $true
Add-PrinterPort -Name 'C:\lab\v3.prn'; Add-Printer -Name 'LAB V3' -DriverName 'MS Publisher Imagesetter' -PortName 'C:\lab\v3.prn'; Set-Printer -Name 'LAB V3' -KeepPrintedJobs $true
Add-PrinterPort -Name 'C:\lab\v4.prn'; Add-Printer -Name 'LAB V4' -DriverName 'Microsoft PCL6 Class Driver' -PortName 'C:\lab\v4.prn'; Set-Printer -Name 'LAB V4' -KeepPrintedJobs $true
foreach ($gap in 0, 40, 400) {
  Write-Host "===== SLOW PRINTER, 6 receipts of 6 KB, $gap ms apart, slippos"
  $prn = Start-Process $lab -ArgumentList 'slowprinter', '9155', '6000', '22' -PassThru -NoNewWindow
  $w = Start-Process $lab -ArgumentList 'watch', '"LAB SLOW"', 'slippos', '20' -PassThru -NoNewWindow
  Start-Sleep 3
  & $lab burst 'LAB SLOW' 6 6000 $gap
  $w.WaitForExit(); $prn.WaitForExit()
  Get-PrintJob -PrinterName 'LAB SLOW' | Remove-PrintJob
}
Write-Host "===== FAST PRINTER, 6 receipts of 300 B, no gap (worst case)"
$prn = Start-Process $lab -ArgumentList 'slowprinter', '9155', '20000', '12' -PassThru -NoNewWindow
$w = Start-Process $lab -ArgumentList 'watch', '"LAB SLOW"', 'slippos', '10' -PassThru -NoNewWindow
Start-Sleep 3; & $lab burst 'LAB SLOW' 6 300 0; $w.WaitForExit(); $prn.WaitForExit()
Write-Host "===== DUMPS"
Copy-Item lab/r.html C:\lab\r.html
javac -encoding UTF-8 -d C:\lab lab/Receipt.java
foreach ($n in 'LAB V3', 'LAB V4') {
  foreach ($c in 'gdiplus', 'gdiplus-ltr', 'textrenderer', 'textout', 'drawtext', 'bitmap', 'wpf', 'metafile', 'ansi1256', 'html') {
    Get-PrintJob -PrinterName $n | Remove-PrintJob
    $pr = Start-Process $lab -ArgumentList $c, "`"$n`"" -PassThru -NoNewWindow; if (-not $pr.WaitForExit(40000)) { $pr.Kill() }
    Write-Host "CASE $n $c"; & $lab dump $n
  }
  Get-PrintJob -PrinterName $n | Remove-PrintJob
  java -cp C:\lab Receipt $n; Write-Host "CASE $n java"; & $lab dump $n
}
Write-Host "===== GLYPHS"
& $lab glyphs Tahoma Arial 'Times New Roman' 'Courier New' 'Segoe UI'
exit 0
