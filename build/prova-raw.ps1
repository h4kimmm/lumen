# LUMEN con RAW veri: libreria, visualizzatore, ritocchi, esportazione.
param([string]$Exe, [string]$Foto, [string]$Out)
. "$PSScriptRoot\aiuti.ps1"
New-Item -ItemType Directory -Force $Out | Out-Null
$cartella = Join-Path $env:RUNNER_TEMP 'foto-raw'; CreaFoto $cartella 2; Copy-Item "$Foto\*" $cartella
$env:LUMEN_DATA = Join-Path $env:RUNNER_TEMP 'dati-raw'; $env:LUMEN_FOLDER = $cartella; $env:LUMEN_MISURE = Join-Path $Out 'misure.txt'
$prima = Get-ChildItem $cartella | Get-FileHash
$p = Start-Process $Exe -PassThru; Start-Sleep 15; $finestra = Finestra $p
function Cursore($nome, $valore) {
  $c = [Windows.Automation.AndCondition]::new([Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::NameProperty, $nome),
    [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::Slider))
  $finestra.FindFirst('Descendants', $c).GetCurrentPattern([Windows.Automation.RangeValuePattern]::Pattern).SetValue($valore)
}
function Aperture { @(Select-String '^apertura' $env:LUMEN_MISURE -ErrorAction SilentlyContinue).Count }
Passo 'raw-griglia' { $null = Trova $finestra 'Foto, 6 foto'; Start-Sleep 5 }
Passo 'raw-ricerca' { Tasti '^k'; Tasti 'sony'; Start-Sleep 2; "Sony: $(Conta)" }
Passo 'raw-info' { (Trova $finestra 'Griglia delle foto').SetFocus(); Tasti '{HOME}'; Start-Sleep 2; $null = Trova $finestra '4000 × 6000'; $null = Trova $finestra 'RAW ARW' }
Passo 'raw-aperta' { Tasti '{ENTER}'; Aspetta 20 { (Aperture) -ge 1 }; $null = Trova $finestra 'Torna alle foto (Esc)' }
Passo 'raw-ingrandita' { Cursore 'Zoom' 70; Start-Sleep 6 }
Passo 'raw-editor' { Tasti 'e'; Start-Sleep 4; Cursore 'Luminosità' 25; Start-Sleep 1 }
Passo 'raw-esporta' {
  Premi 'Esporta'; Scegli 'JPEG'; Tasti '{ENTER}'; Aspetta 40 { C_e 'Foto esportata' }
  $file = Get-ChildItem "$([Environment]::GetFolderPath('MyPictures'))\LUMEN" -Filter 'Sony*.jpg' | Select-Object -First 1
  $b = [Drawing.Image]::FromFile($file.FullName); "Esportata: $($file.Name), $($b.Width) × $($b.Height)"; $giusta = $b.Width -eq 4000 -and $b.Height -eq 6000; $b.Dispose()
  if (-not $giusta) { throw 'misure sbagliate' }; Tasti '{ESC}'
}
Passo 'raw-salvata' { Premi 'Salva'; Start-Sleep 4; Tasti '{ESC}'; Start-Sleep 2; $null = Trova $finestra 'Griglia delle foto' }
Passo 'raw-scrivi' { (Trova $finestra 'Griglia delle foto').SetFocus(); Tasti '{HOME}'; Start-Sleep 2; Premi 'Scrivi nel file'; $null = Trova $finestra 'LUMEN non scrive nei video e nei file HEIC e RAW'; Tasti '{ESC}' }
Passo 'raw-filtro' {
  Tasti '^k'; Tasti '^a'; Tasti '{DEL}'; Start-Sleep 2; Premi 'Filtra'; Tasti '{DOWN 2}'; Tasti '{RIGHT}'; Tasti '{DOWN 5}'; Scatta 'raw-menu'; Tasti '{ENTER}'; Start-Sleep 2
  if ((Conta) -notlike '4 foto*') { throw "RAW: $(Conta)" }
}
Passo 'raw-tutte' {
  (Trova $finestra 'Griglia delle foto').SetFocus(); Tasti '{HOME}'; $gia = Aperture; Tasti '{ENTER}'; Aspetta 20 { (Aperture) -gt $gia }
  foreach ($i in 1..3) { Tasti '{RIGHT}'; Aspetta 20 { (Aperture) -gt $gia + $i }; Scatta "raw-$i" }
  $p.Refresh(); "MISURA memoria con i RAW: $([math]::Round($p.PrivateMemorySize64 / 1MB)) MB privati"
}
Passo 'raw-fuori' {
  Tasti '{ESC}'; $q = Start-Process $Exe -ArgumentList "`"$((Get-ChildItem $Foto -Filter *.cr3)[0].FullName)`"" -PassThru; $null = $q.WaitForExit(15000); Start-Sleep 5
  $null = Trova $finestra 'Canon EOS R3.cr3'
}
Passo 'raw-chiusura' { Chiudi $p; $script:chiusa = $true }
Get-Content $env:LUMEN_MISURE | ForEach-Object { "MISURA $_" }
$dopo = Get-ChildItem $cartella | Get-FileHash
if (Compare-Object $prima $dopo -Property Path, Hash) { $errori.Add('un originale è cambiato') } else { 'Originali intatti' }
Registro "$env:LUMEN_DATA\lumen.log"
if ($errori.Count) { throw ($errori -join '; ') }
