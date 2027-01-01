# Strumenti comuni alle prove: muovono mouse e tastiera e leggono ciò che legge l'Assistente vocale.
$ErrorActionPreference = 'Stop'; $dumps = Join-Path $env:RUNNER_TEMP 'dump'
Add-Type -AssemblyName System.Drawing, System.Windows.Forms, UIAutomationClient, UIAutomationTypes, WindowsBase
Add-Type -Name Mouse -Namespace Prova -MemberDefinition '[DllImport("user32.dll")] public static extern void mouse_event(uint f, int x, int y, int d, System.IntPtr e); [DllImport("user32.dll")] public static extern bool SetForegroundWindow(System.IntPtr h); [DllImport("user32.dll")] public static extern System.IntPtr GetForegroundWindow();'
function Scatta($nome) {
  $area = [Windows.Forms.Screen]::PrimaryScreen.Bounds
  $bmp = [Drawing.Bitmap]::new($area.Width, $area.Height); $g = [Drawing.Graphics]::FromImage($bmp)
  $g.CopyFromScreen($area.Location, [Drawing.Point]::Empty, $area.Size); $bmp.Save("$Out\$nome.png")
  # Copia ridotta nel registro, leggibile anche da dove gli allegati di GitHub non si scaricano.
  $ms = [IO.MemoryStream]::new(); $bmp.Save($ms, [Drawing.Imaging.ImageFormat]::Jpeg)
  "::group::schermata $nome"; "IMMAGINE $nome " + [Convert]::ToBase64String($ms.ToArray()); '::endgroup::'
  $g.Dispose(); $bmp.Dispose()
}
# Spostamento vero (assoluto, 0-65535), non solo del puntatore: la finestra deve ricevere l'evento.
function Punta($x, $y) {
  $area = [Windows.Forms.Screen]::PrimaryScreen.Bounds
  foreach ($d in 12, 6, 0) {
    [Prova.Mouse]::mouse_event(0x8001, [int](($x + $d) * 65535 / $area.Width), [int](($y + $d) * 65535 / $area.Height), 0, [IntPtr]::Zero); Start-Sleep -Milliseconds 120
  }
  Start-Sleep -Milliseconds 600
  $sotto = [Windows.Automation.AutomationElement]::FromPoint([Windows.Point]::new($x, $y)).Current
  "Puntatore $([Windows.Forms.Cursor]::Position), sotto c'è: $($sotto.Name) [$($sotto.ClassName)]"
}
function Trova($radice, $nome) {
  $c = [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::NameProperty, $nome)
  # Un elenco che si sta aggiornando può non esserci per un istante.
  foreach ($volta in 1..5) { $e = $radice.FindFirst('Descendants', $c); if ($e) { return $e }; Start-Sleep -Milliseconds 400 }
  throw "L'Assistente vocale non trova: $nome"
}
# Il numero di foto sotto il titolo della pagina.
function Conta {
  $c = [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty, 'Count')
  $finestra.FindFirst('Descendants', $c).Current.Name
}
function Tasti($tasti) { [Windows.Forms.SendKeys]::SendWait($tasti); Start-Sleep 1 }
# Ogni passo si prova anche se il precedente fallisce: un solo giro mostra tutti i problemi.
$errori = [Collections.Generic.List[string]]::new()
function Passo($nome, [scriptblock]$azione) {
  try { . $azione } catch { $errori.Add("${nome}: $_"); "NON RIUSCITO ${nome}: $_" }
  if ($p.HasExited -and -not $script:chiusa) {
    $script:chiusa = $true; $errori.Add("LUMEN si è chiusa durante: $nome")
    "CHIUSA durante $nome, codice 0x$('{0:X8}' -f $p.ExitCode)"; Start-Sleep 5; Rapporto
  }
  Scatta $nome
}
# Cosa sa Windows di una chiusura improvvisa: modulo, codice e, se c'è, la catena delle chiamate.
function Rapporto {
  Get-WinEvent -FilterHashtable @{LogName='Application'; StartTime=(Get-Date).AddMinutes(-3)} -ErrorAction SilentlyContinue |
    Where-Object ProviderName -in 'Application Error', '.NET Runtime', 'Windows Error Reporting' | Select-Object -First 6 | ForEach-Object { "RAPPORTO $($_.ProviderName):"; $_.Message }
  $cdb = "${env:ProgramFiles(x86)}\Windows Kits\10\Debuggers\x64\cdb.exe"; $dump = Get-ChildItem $dumps -Filter *.dmp -ErrorAction SilentlyContinue | Select-Object -First 1
  "RAPPORTO dump: $dump, cdb presente: $(Test-Path $cdb)"
  if ($dump -and (Test-Path $cdb)) { & $cdb -z $dump.FullName -c '!analyze -v; .ecxr; k 60; ~*k 12; q' 2>&1 | Select-Object -First 400 | ForEach-Object { "CDB $_" } }
}
function Premi($nome) { (Trova $finestra $nome).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 2 }
function Scegli($nome) { (Trova $finestra $nome).GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep 1 }
function Testo($nome, $testo) { (Trova $finestra $nome).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue($testo); Start-Sleep -Milliseconds 500 }
function Finestra($p) { $p.Refresh(); $null = [Prova.Mouse]::SetForegroundWindow($p.MainWindowHandle); [Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle) }
function C_e($nome) { $null -ne $finestra.FindFirst('Descendants', [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::NameProperty, $nome)) }
function Aspetta($secondi, [scriptblock]$quando) { $fine = (Get-Date).AddSeconds($secondi); while (-not (& $quando)) { if ((Get-Date) -gt $fine) { throw "non succede entro $secondi s: $quando" }; Start-Sleep -Milliseconds 300 } }
# Foto colorate con un numero, di misure diverse.
function CreaFoto($dove, $quante) {
  New-Item -ItemType Directory -Force $dove | Out-Null; $rnd = [Random]::new(7)
  foreach ($i in 1..$quante) {
    $m = @(@(1600,1200), @(1200,1600), @(1600,900), @(1200,1200))[$rnd.Next(4)]
    $bmp = [Drawing.Bitmap]::new($m[0], $m[1]); $g = [Drawing.Graphics]::FromImage($bmp)
    $c = 1..2 | ForEach-Object { [Drawing.Color]::FromArgb($rnd.Next(40,220), $rnd.Next(40,220), $rnd.Next(40,220)) }
    $g.FillRectangle([Drawing.Drawing2D.LinearGradientBrush]::new([Drawing.Point]::new(0,0), [Drawing.Point]::new($m[0],$m[1]), $c[0], $c[1]), 0, 0, $m[0], $m[1])
    $g.DrawString("$i", [Drawing.Font]::new('Segoe UI', 200), [Drawing.Brushes]::White, 80, 80)
    $bmp.Save("$dove\foto$i.jpg", [Drawing.Imaging.ImageFormat]::Jpeg); $g.Dispose(); $bmp.Dispose()
    (Get-Item "$dove\foto$i.jpg").LastWriteTime = (Get-Date '2026-08-22').AddDays(-$i * 2)
  }
}
function Chiudi($p) { $null = $p.CloseMainWindow(); if (-not $p.WaitForExit(8000)) { $p.Kill(); throw 'LUMEN non si chiude' } }
function Registro($log) { if (Test-Path $log) { Get-Content $log; throw 'LUMEN ha registrato errori' } }
