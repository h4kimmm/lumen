# Avvia LUMEN con foto generate e salva le schermate nei due temi. Fallisce se l'app si chiude o registra errori.
param([string]$Exe, [string]$Out)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing, System.Windows.Forms, UIAutomationClient, UIAutomationTypes
Add-Type -Name Mouse -Namespace Prova -MemberDefinition '[DllImport("user32.dll")] public static extern void mouse_event(uint f, int x, int y, int d, System.IntPtr e);'
function Scatta($nome) {
  $area = [Windows.Forms.Screen]::PrimaryScreen.Bounds
  $bmp = [Drawing.Bitmap]::new($area.Width, $area.Height); $g = [Drawing.Graphics]::FromImage($bmp)
  $g.CopyFromScreen($area.Location, [Drawing.Point]::Empty, $area.Size); $bmp.Save("$Out\$nome.png")
  # Copia ridotta nel registro, leggibile anche da dove gli allegati di GitHub non si scaricano.
  $ms = [IO.MemoryStream]::new(); $bmp.Save($ms, [Drawing.Imaging.ImageFormat]::Jpeg)
  "::group::schermata $nome"; "IMMAGINE $nome " + [Convert]::ToBase64String($ms.ToArray()); '::endgroup::'
  $g.Dispose(); $bmp.Dispose()
}
function Punta($x, $y) { [Windows.Forms.Cursor]::Position = [Drawing.Point]::new([int]$x, [int]$y); [Prova.Mouse]::mouse_event(1, 1, 0, 0, [IntPtr]::Zero); Start-Sleep -Milliseconds 700 }
function Trova($radice, $nome) {
  $c = [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::NameProperty, $nome)
  $e = $radice.FindFirst('Descendants', $c); if (-not $e) { throw "L'Assistente vocale non trova: $nome" }; $e
}
# Usa la Home come farebbe una persona: mouse, rotella, tastiera e Assistente vocale.
function Interagisci($p) {
  $p.Refresh(); $finestra = [Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
  $r = (Trova $finestra 'Foto').Current.BoundingRectangle
  Punta ($r.X + 120) ($r.Y + 180); Scatta 'cuore'
  $cuore = Trova $finestra 'Aggiungi ai preferiti (F)'
  $cuore.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 1
  $null = Trova $finestra 'Togli dai preferiti (F)'
  [Prova.Mouse]::mouse_event(0x800, 0, 0, -120 * 12, [IntPtr]::Zero); Start-Sleep 2; Scatta 'scorrimento'
  $linea = Trova $finestra 'Linea del tempo'
  $valore = $linea.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern)
  $linea.SetFocus(); [Windows.Forms.SendKeys]::SendWait('{HOME}'); Start-Sleep 1; $primo = $valore.Current.Value
  [Windows.Forms.SendKeys]::SendWait('{DOWN}'); Start-Sleep 1; $secondo = $valore.Current.Value
  "Linea del tempo: $primo, poi $secondo"; Scatta 'tastiera-linea'
  if ($primo -eq $secondo) { throw 'La linea del tempo non si muove con la tastiera' }
  [Windows.Forms.SendKeys]::SendWait('+{TAB}'); Start-Sleep 1; [Windows.Forms.SendKeys]::SendWait('{RIGHT}'); Start-Sleep 1; Scatta 'tastiera-griglia'
}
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
  (Get-Item $path).LastWriteTime = (Get-Date '2026-08-22').AddDays($(if ($_ -le 24) { -[math]::Floor($_ / 8) * 9 } else { -30 - [math]::Floor($_ / 2) }))
}
$prima = Get-ChildItem $foto -Recurse -File | Get-FileHash | ForEach-Object { "$($_.Path) $($_.Hash)" }
foreach ($tema in 'chiaro', 'scuro') {
  $luce = if ($tema -eq 'chiaro') { 1 } else { 0 }
  Set-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize' AppsUseLightTheme $luce -Type DWord -Force
  $env:LUMEN_DATA = Join-Path $env:RUNNER_TEMP "dati-$tema"; $env:LUMEN_FOLDER = $foto
  $p = Start-Process $Exe -PassThru
  Start-Sleep 14
  Scatta $tema
  $log = "$env:LUMEN_DATA\lumen.log"
  if ($p.HasExited) {
    if (Test-Path $log) { Get-Content $log }
    Get-WinEvent -FilterHashtable @{LogName='Application'; StartTime=(Get-Date).AddMinutes(-2)} -ErrorAction SilentlyContinue | Select-Object -First 5 | Format-List Message
    throw "LUMEN si è chiusa da sola (codice $($p.ExitCode))"
  }
  "$tema`: memoria $([math]::Round($p.WorkingSet64 / 1MB)) MB, anteprime $((Get-ChildItem "$env:LUMEN_DATA\Anteprime" -Recurse -File).Count)"
  if ($tema -eq 'chiaro') { Interagisci $p }
  $null = $p.CloseMainWindow(); if (-not $p.WaitForExit(8000)) { $p.Kill() }
  if (Test-Path $log) { Get-Content $log; throw 'LUMEN ha registrato errori' }
}
$dopo = Get-ChildItem $foto -Recurse -File | Get-FileHash | ForEach-Object { "$($_.Path) $($_.Hash)" }
if (Compare-Object $prima $dopo) { throw 'Gli originali sono cambiati' }
'Originali intatti'
