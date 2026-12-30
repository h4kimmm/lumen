# Avvia LUMEN con foto generate e salva le schermate nei due temi. Fallisce se l'app si chiude o registra errori.
param([string]$Exe, [string]$Out)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing, System.Windows.Forms
New-Item -ItemType Directory -Force $Out | Out-Null
$foto = Join-Path $env:RUNNER_TEMP 'foto'; New-Item -ItemType Directory -Force "$foto\mare" | Out-Null
$rnd = [Random]::new(7)
$misure = @(@(1600,1200), @(1200,1600), @(1600,900), @(1200,1200))
1..60 | ForEach-Object {
  $m = $misure[$rnd.Next(4)]
  $bmp = [Drawing.Bitmap]::new($m[0], $m[1]); $g = [Drawing.Graphics]::FromImage($bmp)
  $a = [Drawing.Color]::FromArgb($rnd.Next(40,220), $rnd.Next(40,220), $rnd.Next(40,220)); $b = [Drawing.Color]::FromArgb($rnd.Next(40,220), $rnd.Next(40,220), $rnd.Next(40,220))
  $g.FillRectangle([Drawing.Drawing2D.LinearGradientBrush]::new([Drawing.Point]::new(0,0), [Drawing.Point]::new($m[0],$m[1]), $a, $b), 0, 0, $m[0], $m[1])
  $g.DrawString("$_", [Drawing.Font]::new('Segoe UI', 200), [Drawing.Brushes]::White, 80, 80)
  $dir = if ($_ % 3) { $foto } else { "$foto\mare" }
  $path = Join-Path $dir "foto$_.jpg"; $bmp.Save($path, [Drawing.Imaging.ImageFormat]::Jpeg); $g.Dispose(); $bmp.Dispose()
  (Get-Item $path).LastWriteTime = (Get-Date '2026-08-22').AddDays(-[math]::Floor($_ / 8) * 9)
}
$prima = Get-ChildItem $foto -Recurse -File | Get-FileHash | ForEach-Object { "$($_.Path) $($_.Hash)" }
foreach ($tema in 'chiaro', 'scuro') {
  $luce = if ($tema -eq 'chiaro') { 1 } else { 0 }
  Set-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize' AppsUseLightTheme $luce -Type DWord -Force
  $env:LUMEN_DATA = Join-Path $env:RUNNER_TEMP "dati-$tema"; $env:LUMEN_FOLDER = $foto
  $p = Start-Process $Exe -PassThru
  Start-Sleep 14
  $area = [Windows.Forms.Screen]::PrimaryScreen.Bounds
  $bmp = [Drawing.Bitmap]::new($area.Width, $area.Height); $g = [Drawing.Graphics]::FromImage($bmp)
  $g.CopyFromScreen($area.Location, [Drawing.Point]::Empty, $area.Size); $bmp.Save("$Out\$tema.png")
  # Copia ridotta nel registro, leggibile anche da dove gli allegati di GitHub non si scaricano.
  $ms = [IO.MemoryStream]::new(); $bmp.Save($ms, [Drawing.Imaging.ImageFormat]::Jpeg)
  "::group::schermata $tema"; "IMMAGINE $tema " + [Convert]::ToBase64String($ms.ToArray()); '::endgroup::'
  $g.Dispose(); $bmp.Dispose()
  $log = "$env:LUMEN_DATA\lumen.log"
  if ($p.HasExited) {
    if (Test-Path $log) { Get-Content $log }
    Get-WinEvent -FilterHashtable @{LogName='Application'; StartTime=(Get-Date).AddMinutes(-2)} -ErrorAction SilentlyContinue | Select-Object -First 5 | Format-List Message
    throw "LUMEN si è chiusa da sola (codice $($p.ExitCode))"
  }
  "$tema`: memoria $([math]::Round($p.WorkingSet64 / 1MB)) MB, anteprime $((Get-ChildItem "$env:LUMEN_DATA\Anteprime" -Recurse -File).Count)"
  $null = $p.CloseMainWindow(); if (-not $p.WaitForExit(8000)) { $p.Kill() }
  if (Test-Path $log) { Get-Content $log; throw 'LUMEN ha registrato errori' }
}
$dopo = Get-ChildItem $foto -Recurse -File | Get-FileHash | ForEach-Object { "$($_.Path) $($_.Hash)" }
if (Compare-Object $prima $dopo) { throw 'Gli originali sono cambiati' }
'Originali intatti'
