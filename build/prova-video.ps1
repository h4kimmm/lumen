# LUMEN con i video: libreria, riproduzione, Live Photo, Cestino.
param([string]$Exe, [string]$Out)
. "$PSScriptRoot\aiuti.ps1"
New-Item -ItemType Directory -Force $Out | Out-Null
$cartella = Join-Path $env:RUNNER_TEMP 'foto-video'; CreaFoto $cartella 2; Copy-Item "$PSScriptRoot\..\tests\video\*" $cartella
Copy-Item "$cartella\foto2.jpg" "$cartella\IMG_0042.JPG"; [IO.File]::AppendAllText("$cartella\IMG_0042.JPG", 'x')
# Un video vero di iPhone in HEVC: su questi computer manca il codec.
$da = 'https://raw.githubusercontent.com/drewnoakes/metadata-extractor-images/HEAD'
foreach ($f in 'mov/with-gps.mov', 'mov/apple-livephoto-quicktime.mov', 'mts/Sony%20ILCE-7M3%20(A7M3).mts') { Invoke-WebRequest "$da/$f" -OutFile "$cartella\$([uri]::UnescapeDataString((Split-Path $f -Leaf)))" -MaximumRetryCount 4 -RetryIntervalSec 5 }
$env:LUMEN_DATA = Join-Path $env:RUNNER_TEMP 'dati-video'; $env:LUMEN_FOLDER = $cartella; $env:LUMEN_MISURE = Join-Path $Out 'misure.txt'
$prima = Get-ChildItem $cartella | Get-FileHash
"Componenti multimediali: $((Get-WindowsFeature Server-Media-Foundation -ErrorAction SilentlyContinue).InstallState)"
# Su Windows Server Esplora file mostra solo icone; su un PC mostra le anteprime. Si provano tutte e due le strade.
if ($env:ANTEPRIME) { $chiave = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced'; "IconsOnly era: $((Get-ItemProperty $chiave).IconsOnly)"; Set-ItemProperty $chiave IconsOnly 0 -Type DWord; Stop-Process -Name explorer -Force; Start-Sleep 5 }
$p = Start-Process $Exe -PassThru; Start-Sleep 18; $finestra = Finestra $p
function Cursore($nome) {
  $c = [Windows.Automation.AndCondition]::new([Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::NameProperty, $nome),
    [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::Slider))
  $finestra.FindFirst('Descendants', $c).GetCurrentPattern([Windows.Automation.RangeValuePattern]::Pattern)
}
function Posizione { (Cursore 'Posizione nel video').Current.Value }
function Apri($nome) { Tasti '^k'; Tasti '^a'; Tasti $nome; Start-Sleep 3; (Trova $finestra 'Griglia delle foto').SetFocus(); Tasti '{HOME}'; Tasti '{ENTER}'; Start-Sleep 2; $null = Trova $finestra 'Torna alle foto (Esc)' }
function Pulisci { Tasti '^k'; Tasti '^a'; Tasti '{DEL}'; Start-Sleep 2 }
Passo 'video-griglia' {
  Aspetta 30 { (Conta) -eq '3 foto e 9 video' }; $null = Trova $finestra 'Foto, 12 elementi'; Start-Sleep 5
  $nomi = foreach ($tasto in '{HOME}', '{PGDN}', '{PGDN}', '{PGDN}', '{PGDN}', '{END}') { (Trova $finestra 'Griglia delle foto').SetFocus(); Tasti $tasto; Start-Sleep 2
    $finestra.FindAll('Descendants', [Windows.Automation.Condition]::TrueCondition) | ForEach-Object { $_.Current.Name } | Where-Object { $_ -match '\.(mp4|mov|avi|wmv|mkv|jpg),' } }
  $nomi | Select-Object -Unique
  foreach ($atteso in 'spiaggia.mp4*video di 0:08', 'vecchio.wmv*video di 0:03', 'vecchio.avi*video di 0:03', 'schermo.mkv*video di 0:03') { if (-not ($nomi -like $atteso)) { throw "manca $atteso" } }
}
Passo 'video-anteprime' {
  function Pronte { @(Get-ChildItem "$env:LUMEN_DATA\Anteprime" -Recurse -Filter *.jpg).Count }
  # Tre foto e otto video: a quello in HEVC manca il codec. Con le sole icone di Esplora file manca anche l'AVCHD (.mts): Windows non ne dà un fotogramma in tempo.
  $attese = if ($env:ANTEPRIME) { 11 } else { 10 }
  # Ciò che esce dallo schermo smette di essere preparato, quindi si ripassa.
  foreach ($giro in 1..4) { foreach ($t in '{HOME}', '{PGDN}', '{PGDN}', '{PGDN}', '{END}') { if ((Pronte) -lt $attese) { Tasti $t; Start-Sleep 2 } } }
  "Anteprime pronte: $(Pronte)"; Tasti '{HOME}'; Start-Sleep 1; if ((Pronte) -lt $attese) { throw 'mancano le anteprime dei video' }
}
Passo 'video-info' { Tasti '^k'; Tasti 'iphone'; Start-Sleep 3; (Trova $finestra 'Griglia delle foto').SetFocus(); Tasti '{HOME}'; Start-Sleep 2; $null = Trova $finestra 'Apple iPhone 15 Pro'; $null = Trova $finestra '11 ago 2026, 21:15'; $null = Trova $finestra '0:02' }
Passo 'video-aperto' { Apri 'spiaggia'; $null = Trova $finestra 'Pausa (Spazio)'; $a = Posizione; Start-Sleep 1; Scatta 'video-in-corso'; $b = Posizione; "Posizione $a, poi $b"; if ($b -le $a) { throw 'il video non avanza' } }
Passo 'video-fermo' { Tasti ' '; $null = Trova $finestra 'Riproduci (Spazio)'; $a = Posizione; Start-Sleep 2; if ((Posizione) -ne $a) { throw 'il video non si ferma' }; foreach ($n in 'Modifica (E)', 'Confronta (C)', 'Scrivi nel file') { if (C_e $n) { throw "$n non vale per i video" } } }
Passo 'video-posizione' { (Cursore 'Posizione nel video').SetValue(2); Start-Sleep 1; "Posizione: $(Posizione)"; Scatta 'video-a-2'; (Cursore 'Posizione nel video').SetValue(6); Start-Sleep 1; if ([math]::Abs((Posizione) - 6) -gt 0.3) { throw "posizione $(Posizione)" } }
Passo 'video-fine' { Tasti ' '; Aspetta 10 { C_e 'Riproduci (Spazio)' }; "Alla fine: $(Posizione)"; Tasti ' '; Start-Sleep 1; if ((Posizione) -gt 4) { throw 'non riparte da capo' } }
Passo 'video-audio' { Tasti 'm'; $null = Trova $finestra "Rimetti l'audio (M)"; Tasti 'm'; $null = Trova $finestra "Togli l'audio (M)" }
Passo 'video-girato' { Tasti ' '; Tasti 'r'; Start-Sleep 2; Scatta 'video-girato-90'; foreach ($i in 1..3) { Tasti 'r' } }
Passo 'video-intero' { Tasti '{F11}'; Start-Sleep 2; Scatta 'video-schermo-intero'; Tasti '{ESC}'; Start-Sleep 1; Tasti '{ESC}' }
Passo 'video-verticale' { Apri 'verticale'; Tasti ' '; Start-Sleep 1; Scatta 'video-verticale-aperto'; Tasti '{ESC}' }
Passo 'video-tutti' { foreach ($n in 'vecchio.avi', 'vecchio.wmv', 'schermo', 'with-gps', 'Sony') { Apri $n; Start-Sleep 1; "${n}: $(Posizione), illeggibile: $(C_e 'Windows non riesce a riprodurre questo video')"; Scatta "video-$n"; Tasti '{ESC}' } }
Passo 'video-hevc' { Apri 'livephoto'; Start-Sleep 2; "Senza codec: $(C_e 'Windows non riesce a riprodurre questo video')"; Tasti '{ESC}' }
Passo 'video-frecce' { Pulisci; (Trova $finestra 'Griglia delle foto').SetFocus(); Tasti '{HOME}'; Tasti '{ENTER}'; foreach ($i in 1..11) { Tasti '{RIGHT}'; if (C_e 'Pausa (Spazio)') { throw 'un video è partito da solo' } }; Tasti '{ESC}' }
Passo 'video-filtro' {
  Premi 'Filtra'; Tasti '{DOWN 2}'; Tasti '{RIGHT}'; Tasti '{DOWN 6}'; Scatta 'video-menu'; Tasti '{ENTER}'; Start-Sleep 2; if ((Conta) -notlike '9 video*') { throw "filtro: $(Conta)" }
  (Trova $finestra 'Griglia delle foto').SetFocus(); Tasti '{HOME}'; Tasti '+{F10}'; Scatta 'video-menu-comandi'; if (C_e 'Esporta…') { throw 'un video non si esporta' }; Tasti '{ESC}'; Premi 'Filtra, filtri attivi'; Tasti '{UP}'; Tasti '{ENTER}'; Start-Sleep 1
}
Passo 'video-cestino' {
  Apri 'spiaggia'; Tasti '{DEL}'; Start-Sleep 1; Premi 'Sposta nel Cestino'; Start-Sleep 4; if (Test-Path "$cartella\spiaggia.mp4") { throw 'il video aperto non va nel Cestino' }
  Pulisci; Tasti '^k'; Tasti '0042'; Start-Sleep 3; (Trova $finestra 'Griglia delle foto').SetFocus(); Tasti '{HOME}'; Tasti '{DEL}'; Start-Sleep 1; Premi 'Sposta nel Cestino'; Start-Sleep 4
  if (Test-Path "$cartella\IMG_0042.*") { throw 'la Live Photo non va nel Cestino intera' }
  Pulisci; Premi 'Cestino'; Start-Sleep 2; $null = Trova $finestra '1 foto e 1 video nel Cestino'; Scatta 'video-nel-cestino'
  (Trova $finestra 'Cestino').SetFocus(); $c = [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::ListItem)
  foreach ($e in $finestra.FindAll('Descendants', $c)) { if ($e.Current.Name -match 'IMG_0042|spiaggia') { $e.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).AddToSelection() } }
  Premi 'Ripristina'; Start-Sleep 4; foreach ($f in 'spiaggia.mp4', 'IMG_0042.JPG', 'IMG_0042.MOV') { if (-not (Test-Path "$cartella\$f")) { throw "$f non è tornato" } }
}
Passo 'video-fuori' { $q = Start-Process $Exe -ArgumentList "`"$((Resolve-Path "$PSScriptRoot\..\tests\video\spiaggia.mp4").Path)`"" -PassThru; $null = $q.WaitForExit(15000); Start-Sleep 4; $null = Trova $finestra 'Fuori dalla libreria, solo da guardare'; $null = Trova $finestra 'spiaggia.mp4' }
Passo 'video-chiusura' { Chiudi $p; $script:chiusa = $true }
Get-Content $env:LUMEN_MISURE -ErrorAction SilentlyContinue | ForEach-Object { "MISURA $_" }
$dopo = Get-ChildItem $cartella | Get-FileHash
if (Compare-Object $prima $dopo -Property Path, Hash) { $errori.Add('un originale è cambiato') } else { 'Originali intatti' }
Registro "$env:LUMEN_DATA\lumen.log"
if ($errori.Count) { throw ($errori -join '; ') }
