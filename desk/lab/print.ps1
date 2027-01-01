# Installs one unpacked maker's driver on this throw-away machine and prints invented receipts to a file through it. ASCII only: Arabic is built from code points.
param([string]$Dir, [string]$Match, [string]$Tag, [switch]$Ready)
$ErrorActionPreference = 'Continue'
Get-ChildItem $Dir -Recurse -Include *.cat | ForEach-Object { $s = Get-AuthenticodeSignature $_.FullName; "SIG $($s.Status) | $($_.FullName.Replace($Dir,'')) | $($s.SignerCertificate.Subject)"
  if ($s.Status -eq 'Valid') { $st = New-Object Security.Cryptography.X509Certificates.X509Store 'TrustedPublisher','LocalMachine'; $st.Open('ReadWrite'); $st.Add($s.SignerCertificate); $st.Close() } }
$names = @()
foreach ($i in Get-ChildItem $Dir -Recurse -Filter *.inf) {
  $t = Get-Content $i.FullName -Raw; if ($t -notmatch '(?im)^\s*Class\s*=\s*"?Printer') { continue }
  if ($i.FullName -match '(?i)arm64|win32|x86|i386') { continue }
  "INF $($i.FullName.Replace($Dir,''))"; pnputil /add-driver $i.FullName /install | Select-Object -Last 4
  $str = @{}; [regex]::Matches($t, '(?m)^\s*([\w.\-]+)\s*=\s*"([^"]*)"') | ForEach-Object { $str[$_.Groups[1].Value] = $_.Groups[2].Value }
  [regex]::Matches($t, '(?m)^\s*(?:"([^"]+)"|%([^%]+)%)\s*=\s*[^,\r\n]+,') | ForEach-Object { if ($_.Groups[1].Success) { $names += $_.Groups[1].Value } else { $names += $str[$_.Groups[2].Value] } }
}
if ($Ready) { $names = Get-PrinterDriver | ForEach-Object Name }
$names = $names | Sort-Object -Unique; "NAMES $($names -join ' ; ')"
Add-Type -AssemblyName System.Drawing
function U($h) { -join ($h -split ' ' | ForEach-Object { if ($_ -eq '_') { ' ' } else { [char][Convert]::ToInt32($_, 16) } }) }
$shop = U '645 637 639 645 _ 627 644 64A 627 633 645 64A 646'; $inv = U '631 642 645 _ 627 644 641 627 62A 648 631 629'; $date = U '627 644 62A 627 631 64A 62E'
$total = U '627 644 625 62C 645 627 644 64A'; $sub = U '627 644 645 62C 645 648 639'; $disc = U '627 644 62E 635 645'; $thanks = U '634 643 631 627 _ 644 632 64A 627 631 62A 643 645'
$dish = (U '634 627 648 631 645 627 _ 62F 62C 627 62C'), (U '628 637 627 637 627 _ 645 642 644 64A 629'), (U '639 635 64A 631 _ 628 631 62A 642 627 644'), (U '62D 645 635 _ 628 627 644 637 62D 64A 646 629')
New-Item -ItemType Directory -Force C:\out | Out-Null
$n = 0
foreach ($d in ($names | Where-Object { $_ -match $Match } | Select-Object -First 3)) {
  Add-PrinterDriver -Name $d; if (!$?) { "NODRIVER $d"; continue }
  # A language monitor asks the printer how it is and waits for ever without one: this machine has none.
  $r = Get-ChildItem 'HKLM:\SYSTEM\CurrentControlSet\Control\Print\Environments\Windows x64\Drivers' -Recurse | Where-Object PSChildName -eq $d
  if ($r -and $r.GetValue('Monitor')) { "MONITOR $($r.GetValue('Monitor'))"; Set-ItemProperty $r.PSPath Monitor ''; Restart-Service Spooler -Force; Start-Sleep 3 }
  foreach ($k in 1..4) {
    $n++; $file = "C:\out\$Tag-$n.prn"; Add-PrinterPort -Name $file; Add-Printer -Name "P$n" -DriverName $d -PortName $file
    $no = 4800 + 37 * $n; $q = 2.25, 1.5, 3.75, 0.85; $sum = ($q[0..($k - 1)] | Measure-Object -Sum).Sum; $off = if ($k -ge 3) { 0.5 } else { 0 }; $pay = $sum - $off
    $doc = New-Object Drawing.Printing.PrintDocument; $doc.PrinterSettings.PrinterName = "P$n"; $doc.PrintController = New-Object Drawing.Printing.StandardPrintController; $doc.DocumentName = "Receipt $no"
    $doc.DefaultPageSettings.Margins = New-Object Drawing.Printing.Margins 0,0,0,0
    $doc.add_PrintPage({ param($o, $e)
      $g = $e.Graphics; $w = [Math]::Min(283, $e.PageSettings.PrintableArea.Width) - 6
      $draw = { param($g, $w)
        $f = New-Object Drawing.Font 'Tahoma', 10; $b = New-Object Drawing.Font 'Tahoma', 13, ([Drawing.FontStyle]::Bold); $y = 4
        $rtl = New-Object Drawing.StringFormat; $rtl.FormatFlags = 'DirectionRightToLeft'; $mid = New-Object Drawing.StringFormat; $mid.Alignment = 'Center'; $black = [Drawing.Brushes]::Black
        $row = { param($a, $v, $ft) $g.DrawString($a, $ft, $black, (New-Object Drawing.RectangleF 0, $script:y, $w, 30), $rtl); $g.DrawString($v, $ft, $black, 2, $script:y) }
        $script:y = 4; $g.DrawString($shop, $b, $black, (New-Object Drawing.RectangleF 0, $script:y, $w, 30), $mid); $script:y += 30
        & $row $inv "$no" $f; $script:y += 20; & $row $date '2027/01/01 18:2' $f; $script:y += 24
        $g.DrawLine([Drawing.Pens]::Black, 0, $script:y, $w, $script:y); $script:y += 6
        foreach ($i in 0..($k - 1)) { & $row $dish[$i] $q[$i].ToString('0.000') $f; $script:y += 20 }
        $g.DrawLine([Drawing.Pens]::Black, 0, $script:y, $w, $script:y); $script:y += 6
        if ($off) { & $row $sub $sum.ToString('0.000') $f; $script:y += 20; & $row $disc $off.ToString('0.000') $f; $script:y += 20 }
        & $row $total $pay.ToString('0.000') $b; $script:y += 32; $g.DrawString($thanks, $f, $black, (New-Object Drawing.RectangleF 0, $script:y, $w, 30), $mid) }
      if ($k -eq 2) { # a till that sends its receipt as one picture
        $bmp = New-Object Drawing.Bitmap ([int]($w * 2.03)), 800; $bmp.SetResolution(100, 100); $h = [Drawing.Graphics]::FromImage($bmp); $h.Clear([Drawing.Color]::White); $h.ScaleTransform(2.03, 2.03)
        & $draw $h $w; $g.DrawImage($bmp, 0, 0, [int]$w, 394) } else { & $draw $g $w }
      $e.HasMorePages = $false })
    "PAPER $d | $($doc.DefaultPageSettings.PaperSize) | $($doc.DefaultPageSettings.PrintableArea) | $($doc.DefaultPageSettings.PrinterResolution)"
    try { $doc.Print() } catch { "FAIL $($_.Exception.Message)" }
    foreach ($t in 1..20) { Start-Sleep 1; if (!(Get-PrintJob -PrinterName "P$n") -and (Test-Path $file) -and (Get-Item $file).Length) { break } }
    Get-PrintJob -PrinterName "P$n" | ForEach-Object { "STUCK $($_.JobStatus) $($_.Size)" }
    if ((Test-Path $file) -and (Get-Item $file).Length) { $fs = [IO.File]::Open($file, 'Open', 'Read', 'ReadWrite'); $bytes = New-Object byte[] $fs.Length; [void]$fs.Read($bytes, 0, $bytes.Length); $fs.Close(); $m = New-Object IO.MemoryStream; $z = New-Object IO.Compression.GZipStream $m, ([IO.Compression.CompressionLevel]::Optimal); $z.Write($bytes, 0, $bytes.Length); $z.Close()
      "BYTES $Tag-$n | $d | $no | $($pay.ToString('0.000')) | $($bytes.Length)"; $s = [Convert]::ToBase64String($m.ToArray()); for ($j = 0; $j -lt $s.Length; $j += 4000) { "B64 $Tag-$n $($s.Substring($j, [Math]::Min(4000, $s.Length - $j)))" } } else { "NOFILE $file" }
  }
}
