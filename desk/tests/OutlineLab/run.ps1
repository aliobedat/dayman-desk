# Lab only: receipts printed by real browsers through the real Windows queue, read back from their outlines and compared.
param([int]$Count = 110, [int]$CountLow = 90, [switch]$Dump, [int]$Seed = 1)
$ErrorActionPreference = 'Continue'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
[Net.ServicePointManager]::SecurityProtocol = 'Tls12'
Set-Service Spooler -StartupType Automatic; Start-Service Spooler
$lab = (Resolve-Path desk/tests/OutlineLab/out/OutlineLab.exe).Path
$w = 'C:\olab'; New-Item -ItemType Directory -Force $w, "$w\fonts", "$w\keep", "$w\drv" | Out-Null

# Web fonts, fetched here and thrown away with the runner.
foreach ($f in 'cairo', 'tajawal', 'almarai', 'roboto', 'inter', 'open-sans', 'ibm-plex-sans-arabic') {
  foreach ($s in 'latin', 'arabic') { foreach ($b in 400, 700) {
    $n = "$f-$s-$b-normal.woff2"
    try { Invoke-WebRequest -UseBasicParsing "https://cdn.jsdelivr.net/npm/@fontsource/$f@5/files/$n" -OutFile "$w\fonts\$n" -ErrorAction Stop } catch { Remove-Item "$w\fonts\$n" -ErrorAction SilentlyContinue }
  } }
}
Write-Host "web font files: $((Get-ChildItem "$w\fonts").Count)"

if ($Dump) { & $lab record all }

function Add-LabPrinter($name, $driver) {
  Add-PrinterDriver -Name $driver -ErrorAction SilentlyContinue
  Add-PrinterPort -Name "$w\$name.prn" -ErrorAction SilentlyContinue
  Add-Printer -Name $name -DriverName $driver -PortName "$w\$name.prn"
  Set-Printer -Name $name -KeepPrintedJobs $true
}
Add-LabPrinter 'OLAB600' 'MS Publisher Imagesetter'

# A real receipt printer's driver (203 dots an inch) from the Microsoft catalog.
$low = $null
try {
  Install-PackageProvider NuGet -Force -ErrorAction SilentlyContinue | Out-Null
  Install-Module MSCatalogLTS -Force -Scope CurrentUser -AllowClobber; Import-Module MSCatalogLTS
  $n = 0
  foreach ($q in 'Star SM-T400i', 'Xprinter') {
    if ($low) { break }
    foreach ($u in @(Get-MSCatalogUpdate -Search $q -ErrorAction Stop | Select-Object -First 3)) {
      $n++; $d = "$w\drv\$n"; New-Item -ItemType Directory -Force "$d\x" | Out-Null
      $u | Save-MSCatalogUpdate -Destination $d -ErrorAction Stop
      Get-ChildItem $d -Filter *.cab | ForEach-Object { expand.exe -F:* $_.FullName "$d\x" | Out-Null }
      foreach ($inf in Get-ChildItem $d -Recurse -Filter *.inf) {
        $txt = Get-Content $inf.FullName -Raw
        if ($txt -notmatch 'Class\s*=\s*Printer') { continue }
        pnputil /add-driver $inf.FullName /install 2>&1 | Select-Object -Last 1 | Write-Host
        $str = @{}; [regex]::Matches($txt, '(?m)^\s*([^\s=;"%]+)\s*=\s*"([^"]*)"') | ForEach-Object { $str[$_.Groups[1].Value.ToLower()] = $_.Groups[2].Value }
        $names = @([regex]::Matches($txt, '(?m)^\s*(?:"([^"]+)"|%([^%]+)%)\s*=\s*[^,\r\n]+,') | ForEach-Object { if ($_.Groups[1].Success) { $_.Groups[1].Value } else { $str[$_.Groups[2].Value.ToLower()] } } | Where-Object { $_ } | Select-Object -Unique)
        foreach ($m in $names) { try { Add-PrinterDriver -Name $m -ErrorAction Stop; $low = $m; break } catch { } }
        if ($low) { break }
      }
      if ($low) { break }
    }
  }
} catch { Write-Host "catalog: $_" }
Write-Host "receipt printer driver: $low"
if ($low) { Add-LabPrinter 'OLAB203' $low }

function Print-All($browser, $name, $printer, $count, $seed) {
  $dir = "$w\$name"; New-Item -ItemType Directory -Force $dir | Out-Null
  & $lab gen $dir $count "$w\fonts" $seed
  Get-PrintJob -PrinterName $printer | Remove-PrintJob
  (New-Object -ComObject WScript.Network).SetDefaultPrinter($printer)
  $t = [Diagnostics.Stopwatch]::StartNew()
  $p = Start-Process $browser -PassThru -ArgumentList '--kiosk-printing', '--no-first-run', '--no-default-browser-check', '--disable-features=msEdgeWelcomePage', "--user-data-dir=$w\u-$name", "file:///C:/olab/$name/o0000.html"
  $last = 0; $still = 0
  while ($t.Elapsed.TotalSeconds -lt 600) {
    Start-Sleep 3
    $n = [int](& $lab count $printer)
    if ($n -ge $count) { break }
    if ($n -eq $last) { $still++ } else { $still = 0; $last = $n }
    if ($still -gt 12) { break }
  }
  Start-Sleep 2
  Write-Host "===== $name on ${printer}: $n of $count printed in $([int]$t.Elapsed.TotalSeconds) s"
  Get-Process chrome, msedge -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
  & $lab read $printer "$dir\truth.tsv" $name "$w\keep"
  # Every job in the log, to study the reader on a machine without Windows.
  if ($Dump) { Get-Content "$dir\truth.tsv" -Encoding UTF8 | ForEach-Object { Write-Host "TRUTH $name-$_" }; & $lab dump $printer $name }
  Get-PrintJob -PrinterName $printer | Remove-PrintJob
}
$chrome = "$env:ProgramFiles\Google\Chrome\Application\chrome.exe"; $edge = "${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe"
Print-All $chrome 'chrome' 'OLAB600' $Count (3 * $Seed)
Print-All $edge 'edge' 'OLAB600' $Count (3 * $Seed + 1)
if ($low) { Print-All $chrome 'chrome203' 'OLAB203' $CountLow (3 * $Seed + 2) }
exit 0
