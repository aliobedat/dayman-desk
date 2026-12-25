$ErrorActionPreference = 'Continue'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
Set-Service Spooler -StartupType Automatic; Start-Service Spooler
New-Item -ItemType Directory -Force C:\lab | Out-Null
$lab = (Resolve-Path lab/out/SpoolLab.exe).Path
$want = @{ 'LAB V3' = 'MS Publisher Imagesetter'; 'LAB TEXT' = 'Generic / Text Only'; 'LAB V4' = 'Microsoft PCL6 Class Driver' }
foreach ($n in $want.Keys) {
  Add-PrinterDriver -Name $want[$n]; $port = "C:\lab\$($n -replace ' ','_').prn"; Add-PrinterPort -Name $port
  Add-Printer -Name $n -DriverName $want[$n] -PortName $port; Set-Printer -Name $n -KeepPrintedJobs $true
}
javac -encoding UTF-8 -d C:\lab lab/Receipt.java
$html = "<html dir=rtl><head><meta charset=utf-8><title>browser</title></head><body style='font:12px Tahoma'><div>مطعم التجربة</div><div>رقم الفاتورة: 10432</div><table><tr><td>شاورما عربي<td>2<td>1.750<td>3.500<tr><td>Pepsi<td>3<td>0.500<td>1.500</table><div>المجموع 6.250 دينار</div><script>window.onload=()=>setTimeout(()=>window.print(),500)</script></body></html>"
[IO.File]::WriteAllText('C:\lab\r.html', $html, [Text.Encoding]::UTF8)
foreach ($n in 'LAB V3', 'LAB V4') {
  Write-Host "===== $n"
  foreach ($c in 'metafile', 'ansi1256', 'html') {
    $pr = Start-Process $lab -ArgumentList $c, "`"$n`"" -PassThru -NoNewWindow -RedirectStandardError "C:\lab\err.txt"
    if (-not $pr.WaitForExit(40000)) { $pr.Kill(); Write-Host "  $c : timeout" } elseif ($pr.ExitCode -ne 0) { Write-Host "  $c : exit $($pr.ExitCode)"; Get-Content C:\lab\err.txt | Select-Object -First 5 | Write-Host }
  }
  java -cp C:\lab Receipt $n
  (New-Object -ComObject WScript.Network).SetDefaultPrinter($n)
  foreach ($b in "$env:ProgramFiles\Google\Chrome\Application\chrome.exe", "${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe") {
    if (-not (Test-Path $b)) { Write-Host "no $b"; continue }
    $u = "C:\lab\u$(Get-Random)"
    $pr = Start-Process $b -ArgumentList '--kiosk-printing', '--no-first-run', '--no-default-browser-check', "--user-data-dir=$u", 'file:///C:/lab/r.html' -PassThru
    Start-Sleep 14; Get-Process chrome, msedge -ErrorAction SilentlyContinue | Stop-Process -Force
  }
  Start-Sleep 2
  & $lab read $n "C:\lab\spl\$($n -replace ' ','_')"
}
foreach ($n in 'LAB V3', 'LAB TEXT', 'LAB V4') {
  Write-Host "===== WATCH $n"
  Get-PrintJob -PrinterName $n | Remove-PrintJob
  $w = Start-Process $lab -ArgumentList 'watch', "`"$n`"", 'slip', '16' -PassThru -NoNewWindow
  Start-Sleep 3
  # three receipts back to back, as in a rush
  1..3 | ForEach-Object { & $lab ($(if ($n -eq 'LAB TEXT') { 'raw' } else { 'gdiplus' })) $n }
  $w.WaitForExit()
  Get-ChildItem "C:\lab\$($n -replace ' ','_').prn" | Format-Table Length | Out-String | Write-Host
}
Write-Host "===== SNIFF"
& $lab sniff example.com 80
Write-Host "===== ATTRIBUTES"
foreach ($n in 'LAB V3', 'LAB V4') {
  $p = Get-WmiObject Win32_Printer | Where-Object Name -eq $n
  Write-Host "$n attributes $($p.Attributes) rawonly $($p.RawOnly) direct $($p.Direct) keep $($p.KeepPrintedJobs)"
  $p.RawOnly = $true; try { $p.Put() | Out-Null } catch { Write-Host "rawonly: $_" }
  Get-PrintJob -PrinterName $n | Remove-PrintJob
  & $lab gdiplus $n; Start-Sleep 2; Write-Host "with RawOnly:"; & $lab read $n C:\lab\spl\rawonly | Select-Object -First 8
  $p.RawOnly = $false; $p.Put() | Out-Null
}
exit 0
