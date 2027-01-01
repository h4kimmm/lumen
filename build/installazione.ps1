# Installa la versione precedente, la usa, aggiorna a quella nuova, disinstalla. Le foto non devono cambiare mai.
param([string]$Nuovo, [string]$Vecchio, [string]$Out)
. "$PSScriptRoot\aiuti.ps1"
New-Item -ItemType Directory -Force $Out | Out-Null
$foto = Join-Path $env:RUNNER_TEMP 'foto-installazione'; CreaFoto $foto 12; $prima = Get-ChildItem $foto | Get-FileHash | ForEach-Object Hash
$env:LUMEN_FOLDER = $foto; $exe = "$env:LOCALAPPDATA\Programs\Lumen\Lumen.exe"; $dati = "$env:LOCALAPPDATA\Lumen"
"Windows: $((Get-CimInstance Win32_OperatingSystem).Caption) $([Environment]::OSVersion.Version) $env:PROCESSOR_ARCHITECTURE"
function Installa($file) { $i = Start-Process $file '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' -PassThru -Wait; if ($i.ExitCode) { throw "installer: codice $($i.ExitCode)" }; "installata $((Get-Item $exe).VersionInfo.ProductVersion) da $(Split-Path $file -Leaf)" }
function Avvia { $script:p = Start-Process $exe -PassThru; Start-Sleep 14; if ($p.HasExited) { Registro "$dati\lumen.log"; throw 'si chiude da sola' }; $script:finestra = Finestra $p }
if ($Vecchio) {
  Passo 'prima-versione' { Installa $Vecchio; Avvia; $null = Trova $finestra 'Foto, 12 foto' }
  Passo 'uso-prima-versione' {
    # Su Windows 11 di GitHub la schermata di benvenuto sta davanti a tutto e si prende la tastiera.
    $script:tastiera = [Prova.Mouse]::GetForegroundWindow() -eq $p.MainWindowHandle; "Tastiera disponibile: $tastiera"
    if ($tastiera) { (Trova $finestra 'Griglia delle foto').SetFocus(); Tasti '{HOME}'; Tasti 'f'; $null = Trova $finestra 'Preferiti, 1 foto' }
    Premi 'Nuovo album'; Testo 'Nome dell''album' 'Vacanze'; Premi 'Crea'; Start-Sleep 1; $null = Trova $finestra 'Vacanze, 0 foto'
  }
  # Con LUMEN ancora aperto, come capita davvero.
  Passo 'aggiornamento' { Installa $Nuovo; if (-not $p.HasExited) { throw 'la versione vecchia è ancora aperta' }; $script:chiusa = $true }
} else { Passo 'installazione' { Installa $Nuovo } }
$script:chiusa = $false
Passo 'dopo' {
  if (Test-Path "$dati\lumen.log") { Get-Content "$dati\lumen.log"; Remove-Item "$dati\lumen.log" }
  Avvia; $null = Trova $finestra 'Foto, 12 foto'
  if ($Vecchio) { if ($tastiera) { $null = Trova $finestra 'Preferiti, 1 foto' }; $null = Trova $finestra 'Vacanze, 0 foto' }
}
Passo 'contenuto' { Premi 'Impostazioni'; Aspetta 90 { C_e 'Tutte le foto sono analizzate.' }; $null = Trova $finestra 'Licenze dei componenti' }
Passo 'apri-con' {
  $comando = (Get-ItemProperty 'HKCU:\Software\Classes\LUMEN.Foto\shell\open\command').'(default)'; "Apri con: $comando"
  if ($comando -ne "`"$exe`" `"%1`"") { throw 'comando sbagliato' }
  Start-Process $exe "`"$foto\foto3.jpg`""; Start-Sleep 5; $null = Trova $finestra 'Torna alle foto (Esc)'; $null = Trova $finestra 'foto3.jpg'
}
Passo 'voci-di-windows' {
  if (-not (Test-Path "$env:APPDATA\Microsoft\Windows\Start Menu\Programs\LUMEN.lnk")) { throw 'manca nel menu Start' }
  $voce = Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\*' | Where-Object DisplayName -like 'LUMEN*'
  if (@($voce).Count -ne 1) { throw "voci in App installate: $(@($voce).Count)" }; "App installate: $($voce.DisplayName) $($voce.DisplayVersion)"
}
Passo 'disinstallazione' {
  # Chiusa con una foto aperta, come capita a molti.
  Chiudi $p; Registro "$dati\lumen.log"; $script:chiusa = $true
  $d = Start-Process "$env:LOCALAPPDATA\Programs\Lumen\unins000.exe" '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' -PassThru -Wait; Start-Sleep 5
  if (Test-Path $exe) { throw 'il programma è ancora lì' }; if (Test-Path 'HKCU:\Software\Classes\LUMEN.Foto') { throw 'resta in Apri con' }
  if (-not (Test-Path "$dati\lumen.db")) { throw 'la disinstallazione ha tolto preferiti e album' }
}
if (Compare-Object $prima (Get-ChildItem $foto | Get-FileHash | ForEach-Object Hash)) { throw 'Gli originali sono cambiati' }
'Originali intatti'
if ($errori.Count) { throw ($errori -join '; ') }
