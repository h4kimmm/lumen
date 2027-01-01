# Misura LUMEN con una libreria grande. Le macchine di GitHub non hanno una scheda grafica: su un PC vero va meglio.
param([string]$Exe, [string]$Out, [int]$Quante = 50000)
. "$PSScriptRoot\aiuti.ps1"
New-Item -ItemType Directory -Force $Out | Out-Null
$foto = Join-Path $env:RUNNER_TEMP 'molte'; $env:LUMEN_DATA = Join-Path $env:RUNNER_TEMP 'dati-molte'; $env:LUMEN_MISURE = Join-Path $Out 'misure.txt'
dotnet run --project "$PSScriptRoot\prestazioni" -c Release -- $foto $env:LUMEN_DATA $Quante; if ($LASTEXITCODE) { exit $LASTEXITCODE }
'{"AnalysisPaused":true}' | Set-Content "$env:LUMEN_DATA\impostazioni.json"
function Nota($testo) { Add-Content $env:LUMEN_MISURE $testo }
foreach ($volta in 1..3) {
  $p = Start-Process $Exe -PassThru
  Aspetta 60 { (Test-Path $env:LUMEN_MISURE) -and @(Select-String '^avvio' $env:LUMEN_MISURE).Count -ge $volta }
  Start-Sleep 6; if ($volta -lt 3) { Chiudi $p }
}
$finestra = Finestra $p; Scatta 'molte'
$r = (Trova $finestra 'Griglia delle foto').Current.BoundingRectangle; Punta ($r.X + 200) ($r.Y + 200)
foreach ($giro in 'foto mai viste', 'foto già viste') {
  Nota "-- $giro"; $verso = if ($giro -eq 'foto mai viste') { -1 } else { 1 }
  foreach ($i in 1..120) { [Prova.Mouse]::mouse_event(0x800, 0, 0, $verso * 240, [IntPtr]::Zero); Start-Sleep -Milliseconds 60 }
  Start-Sleep 2
}
(Trova $finestra 'Linea del tempo').SetFocus(); Nota '-- linea del tempo'; foreach ($i in 1..25) { [Windows.Forms.SendKeys]::SendWait('{DOWN}'); Start-Sleep -Milliseconds 150 }; Start-Sleep 2; Scatta 'molte-linea'
$p.Refresh(); Nota "memoria dopo lo scorrimento: $([math]::Round($p.PrivateMemorySize64 / 1MB)) MB privati, $([math]::Round($p.WorkingSet64 / 1MB)) MB in uso"
foreach ($testo in 'tramonto al mare', 'tramonto al mare agosto 2022', 'IMG_123', 'grande') { Nota "-- $testo"; Tasti '^k'; Tasti '^a'; Tasti $testo; Start-Sleep 3; Nota (Conta) }
Scatta 'molte-ricerca'
Nota '-- foto da 12 megapixel'; (Trova $finestra 'Griglia delle foto').SetFocus(); Tasti '{HOME}'; Tasti '{ENTER}'; Start-Sleep 3
# Subito la successiva, poi una dopo l'altra con il tempo di prepararla.
foreach ($i in 1..8) { Tasti '{RIGHT}'; Start-Sleep 1 }; Scatta 'molte-aperta'
$p.Refresh(); Nota "memoria dopo le foto grandi: $([math]::Round($p.PrivateMemorySize64 / 1MB)) MB privati, $([math]::Round($p.WorkingSet64 / 1MB)) MB in uso"
Tasti '{ESC}'; Chiudi $p
Get-Content $env:LUMEN_MISURE | ForEach-Object { "MISURA $_" }
Registro "$env:LUMEN_DATA\lumen.log"
