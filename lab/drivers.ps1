# Lab only: do real receipt-printer drivers keep the POS's text in the queue? Drivers come from the Microsoft Update Catalog.
$ErrorActionPreference = 'Continue'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
Set-Service Spooler -StartupType Automatic; Start-Service Spooler
New-Item -ItemType Directory -Force C:\lab, C:\drv | Out-Null
$lab = (Resolve-Path lab/out/SpoolLab.exe).Path
[Net.ServicePointManager]::SecurityProtocol = 'Tls12'
Install-PackageProvider NuGet -Force -ErrorAction SilentlyContinue | Out-Null
Install-Module MSCatalogLTS -Force -Scope CurrentUser -AllowClobber; Import-Module MSCatalogLTS
$n = 0
foreach ($q in 'Star TSP100', 'Star POP10', 'Star SM-T400i', 'Citizen CT-S310', 'Xprinter', 'Partner Tech', 'Fujitsu FP', 'Wincor', 'Nixdorf', 'iDPRT', 'Munbyn', 'Zebra') {
  Write-Host "=== search $q"
  try { $r = @(Get-MSCatalogUpdate -Search $q -ErrorAction Stop | Select-Object -First 40) } catch { Write-Host "  search failed: $_"; continue }
  $r | Select-Object -First 6 Title, Products, Classification, LastUpdated, Size | Format-Table -AutoSize | Out-String -Width 220 | Write-Host
  $pick = @($r | Where-Object { $_.Title -match 'print' -or $_.Classification -match 'print' } | Select-Object -First 2)
  foreach ($u in $pick) {
    $n++; $d = "C:\drv\$n"; New-Item -ItemType Directory -Force $d | Out-Null
    try { $u | Save-MSCatalogUpdate -Destination $d -ErrorAction Stop } catch { Write-Host "  download failed: $_"; continue }
    Get-ChildItem $d -Filter *.cab | ForEach-Object { New-Item -ItemType Directory -Force "$d\x" | Out-Null; expand.exe -F:* $_.FullName "$d\x" | Out-Null }
    Get-ChildItem $d -Recurse -Filter *.inf | ForEach-Object {
      $txt = Get-Content $_.FullName -Raw
      Write-Host "  inf $($_.Name) class $(if ($txt -match 'Class\s*=\s*(\S+)') { $Matches[1] })"
      pnputil /add-driver $_.FullName /install 2>&1 | Select-Object -Last 3 | Write-Host
      if ($txt -notmatch 'Class\s*=\s*Printer') { return }
      # Model names: "Name" = install, hwid  or  %Token% = install, hwid with Token = "Name" under [Strings].
      $str = @{}; [regex]::Matches($txt, '(?m)^\s*([^\s=;"%]+)\s*=\s*"([^"]*)"') | ForEach-Object { $str[$_.Groups[1].Value.ToLower()] = $_.Groups[2].Value }
      $names = @([regex]::Matches($txt, '(?m)^\s*(?:"([^"]+)"|%([^%]+)%)\s*=\s*[^,\r\n]+,') | ForEach-Object { if ($_.Groups[1].Success) { $_.Groups[1].Value } else { $str[$_.Groups[2].Value.ToLower()] } } | Where-Object { $_ } | Select-Object -Unique)
      Write-Host "  models: $($names -join ' | ')"
      $names | Select-Object -First 3 | ForEach-Object { Add-Content C:\drv\models.txt $_ }
    }
  }
}
$i = 0
foreach ($m in (Get-Content C:\drv\models.txt -ErrorAction SilentlyContinue | Select-Object -Unique)) {
  try { Add-PrinterDriver -Name $m -ErrorAction Stop } catch { continue }
  $i++; if ($i -gt 40) { break }
  $p = "R$i"; Add-PrinterPort -Name "C:\lab\$p.prn"; Add-Printer -Name $p -DriverName $m -PortName "C:\lab\$p.prn" -ErrorAction Continue
  Set-Printer -Name $p -KeepPrintedJobs $true
  $w = Get-WmiObject Win32_Printer | Where-Object Name -eq $p; $dv = Get-PrinterDriver -Name $m
  Write-Host "##### $p [$($m)] v$($dv.MajorVersion) processor $($w.PrintProcessor) datatype $($w.PrintJobDataType) attributes $($w.Attributes) caps $($w.CapabilityDescriptions -join ',')"
  foreach ($c in 'gdiplus', 'textout', 'bitmap') { $pr = Start-Process $lab -ArgumentList $c, $p -PassThru -NoNewWindow; if (-not $pr.WaitForExit(40000)) { $pr.Kill() } }
  Start-Sleep 1
  & $lab read $p "C:\lab\spl\$p" | Select-Object -First 9
  if ($w.Attributes -band 0x1000) {
    # "Enable advanced printing features" is off: the driver makes the printer's own bytes before the queue. Switch it on.
    $w.RawOnly = $false; try { $w.Put() | Out-Null } catch { Write-Host "rawonly: $_" }
    Get-PrintJob -PrinterName $p | Remove-PrintJob; & $lab gdiplus $p; Start-Sleep 1
    Write-Host "RAWONLY OFF $p attributes $((Get-WmiObject Win32_Printer | Where-Object Name -eq $p).Attributes)"; & $lab read $p "C:\lab\spl\$p-on" | Select-Object -First 9
  }
  $b = [IO.File]::ReadAllBytes("C:\lab\$p.prn"); Write-Host "device bytes $($b.Length): $(($b | Select-Object -First 48 | ForEach-Object { $_.ToString('X2') }) -join ' ')"
}
Write-Host "drivers tested: $i"
exit 0
