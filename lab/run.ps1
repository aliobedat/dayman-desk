$ErrorActionPreference = 'Continue'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
Write-Host (Get-CimInstance Win32_OperatingSystem).Caption (Get-CimInstance Win32_OperatingSystem).Version
Set-Service Spooler -StartupType Automatic; Start-Service Spooler
Get-PrinterDriver | Format-Table Name, MajorVersion, PrinterEnvironment -AutoSize | Out-String -Width 160 | Write-Host
New-Item -ItemType Directory -Force C:\lab | Out-Null
$lab = (Resolve-Path lab/out/SpoolLab.exe).Path
$want = @(
  @{ n = 'LAB V3'; d = @('MS Publisher Imagesetter', 'MS Publisher Color Printer') },
  @{ n = 'LAB TEXT'; d = @('Generic / Text Only') },
  @{ n = 'LAB PS'; d = @('Microsoft PS Class Driver') },
  @{ n = 'LAB PCL6'; d = @('Microsoft PCL6 Class Driver') },
  @{ n = 'LAB XPS'; d = @('Microsoft XPS Document Writer v4') }
)
foreach ($w in $want) {
  foreach ($d in $w.d) {
    try {
      Add-PrinterDriver -Name $d -ErrorAction Stop
      $port = "C:\lab\$($w.n -replace ' ','_').prn"
      Add-PrinterPort -Name $port -ErrorAction Stop
      Add-Printer -Name $w.n -DriverName $d -PortName $port -ErrorAction Stop
      Set-Printer -Name $w.n -KeepPrintedJobs $true
      Write-Host "OK  $($w.n) <- $d"
      break
    } catch { Write-Host "NO  $($w.n) <- $d : $($_.Exception.Message)" }
  }
}
foreach ($p in Get-Printer | Where-Object Name -like 'LAB*') {
  Write-Host "===== $($p.Name) [$($p.DriverName)] datatype $($p.Datatype) processor $($p.PrintProcessor)"
  foreach ($c in 'raw', 'gdiplus', 'gdiplus-ltr', 'textrenderer', 'textout', 'drawtext', 'bitmap', 'wpf') {
    $pr = Start-Process $lab -ArgumentList $c, "`"$($p.Name)`"" -PassThru -NoNewWindow -RedirectStandardError "C:\lab\err.txt"
    if (-not $pr.WaitForExit(60000)) { $pr.Kill(); Write-Host "  $c : timeout" }
    elseif ($pr.ExitCode -ne 0) { Write-Host "  $c : exit $($pr.ExitCode) $((Get-Content C:\lab\err.txt -Raw))".Substring(0, 400) }
  }
  Start-Sleep 3
  & $lab read $p.Name "C:\lab\spl\$($p.Name -replace ' ','_')"
}
exit 0
