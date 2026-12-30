# Avvia LUMEN con foto generate e salva le schermate nei due temi. Fallisce se l'app si chiude o registra errori.
param([string]$Exe, [string]$Out)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing, System.Windows.Forms, UIAutomationClient, UIAutomationTypes, WindowsBase
Add-Type -Name Mouse -Namespace Prova -MemberDefinition '[DllImport("user32.dll")] public static extern void mouse_event(uint f, int x, int y, int d, System.IntPtr e); [DllImport("user32.dll")] public static extern bool SetForegroundWindow(System.IntPtr h);'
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
# Usa la Home come farebbe una persona: mouse, rotella, tastiera e Assistente vocale.
function Interagisci($p) {
  $p.Refresh(); $finestra = [Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
  $griglia = Trova $finestra 'Griglia delle foto'; $r = $griglia.Current.BoundingRectangle; "Griglia: $r"
  $null = [Prova.Mouse]::SetForegroundWindow($p.MainWindowHandle)
  Passo 'cuore' { Punta ($r.X + 120) ($r.Y + 180); $null = Trova $finestra 'Aggiungi ai preferiti (F)' }
  Passo 'preferita' {
    (Trova $finestra 'Aggiungi ai preferiti (F)').GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 1
    $null = Trova $finestra 'Togli dai preferiti (F)'
  }
  Passo 'scorrimento' { [Prova.Mouse]::mouse_event(0x800, 0, 0, -120 * 12, [IntPtr]::Zero); Start-Sleep 2 }
  Passo 'tastiera-linea' {
    $linea = Trova $finestra 'Linea del tempo'
    $valore = $linea.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern)
    $linea.SetFocus(); Tasti '{HOME}'; $primo = $valore.Current.Value
    Tasti '{DOWN}'; $secondo = $valore.Current.Value
    "Linea del tempo: $primo, poi $secondo"
    if ($primo -eq $secondo) { throw 'non si muove con la tastiera' }
  }
  Passo 'tastiera-griglia' { Tasti '+{TAB}'; Tasti '{RIGHT}'; "Focus su: $([Windows.Automation.AutomationElement]::FocusedElement.Current.Name)"; $null = Trova $finestra 'Scattata il' }
  Passo 'cartelle' {
    (Trova $finestra 'Chiudi foto').GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 1
    (Trova $finestra 'Apri foto').GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 1
    (Trova $finestra 'mare, 20 foto').GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 2
    $null = Trova $finestra '20 foto'
  }
  Passo 'nuovo-album' {
    Tasti '+{F10}'; Tasti '{ESC}'
    (Trova $finestra 'Nuovo album').GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 1
    Tasti 'Prova'; Tasti '{ENTER}'; Start-Sleep 1
    $null = Trova $finestra 'Prova, 0 foto'
  }
  Passo 'menu-foto' {
    (Trova $finestra 'Foto, 60 foto').GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 2
    $g = (Trova $finestra 'Griglia delle foto').Current.BoundingRectangle; Punta ($g.X + 80) ($g.Y + 200)
    [Prova.Mouse]::mouse_event(8, 0, 0, 0, [IntPtr]::Zero); [Prova.Mouse]::mouse_event(16, 0, 0, 0, [IntPtr]::Zero); Start-Sleep 1
    Tasti '{DOWN 4}'; Tasti '{RIGHT}'
  }
  Passo 'album-con-foto' { Tasti '{ENTER}'; Start-Sleep 1; $null = Trova $finestra 'Prova, 1 foto' }
  Passo 'ricerca' {
    # Un clic vero: la barra del titolo non deve prenderselo.
    $c = (Trova $finestra 'Cerca').Current.BoundingRectangle; Punta ($c.X + 60) ($c.Y + $c.Height / 2)
    [Prova.Mouse]::mouse_event(2, 0, 0, 0, [IntPtr]::Zero); [Prova.Mouse]::mouse_event(4, 0, 0, 0, [IntPtr]::Zero); Start-Sleep 1
    Tasti 'mare agosto 2026'; Start-Sleep 1
    $null = Trova $finestra 'Risultati'; $n = Conta; "Ricerca: $n"; if ($n -notmatch '^(7 foto$|\d+ foto, \d+ dal contenuto$)') { throw "trovate $n" }
  }
  Passo 'ricerca-vuota' { Tasti '{ESC}'; Tasti '^k'; Tasti 'zzz9'; $null = Trova $finestra 'Nessuna foto trovata'; Tasti '{ESC}' }
  Passo 'visualizzatore' {
    (Trova $finestra 'Foto, 60 foto').GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 2
    $g = (Trova $finestra 'Griglia delle foto').Current.BoundingRectangle; Punta ($g.X + 80) ($g.Y + 200)
    1..2 | ForEach-Object { [Prova.Mouse]::mouse_event(2, 0, 0, 0, [IntPtr]::Zero); [Prova.Mouse]::mouse_event(4, 0, 0, 0, [IntPtr]::Zero); Start-Sleep -Milliseconds 150 }
    Start-Sleep 2; $null = Trova $finestra 'Torna alle foto (Esc)'; Tasti '{RIGHT}'
  }
  Passo 'ingrandita' { Punta 600 400; [Prova.Mouse]::mouse_event(0x800, 0, 0, 120 * 8, [IntPtr]::Zero); Start-Sleep 2 }
  Passo 'girata' { Tasti '0'; Tasti 'r'; Tasti 'i'; $null = Trova $finestra 'Nascondi informazioni' }
  Passo 'comandi-nascosti' { Tasti 'i'; Tasti 'r'; Tasti 'r'; Tasti 'r'; Start-Sleep 4 }
  Passo 'schermo-intero' { Tasti '0'; Tasti '{F11}'; Start-Sleep 1 }
  Passo 'ritorno' {
    Tasti '{ESC}'; $b = (Trova $finestra 'Torna alle foto (Esc)').Current.BoundingRectangle
    Punta ($b.X + 20) ($b.Y + 20); [Prova.Mouse]::mouse_event(2, 0, 0, 0, [IntPtr]::Zero); [Prova.Mouse]::mouse_event(4, 0, 0, 0, [IntPtr]::Zero); Start-Sleep 1
    $null = Trova $finestra 'Griglia delle foto'
  }
  function Premi($nome) { (Trova $finestra $nome).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 2 }
  Passo 'selezione' { Tasti '{HOME}'; Tasti '+{RIGHT}'; $null = Trova $finestra '2 scelte' }
  Passo 'nuovo-tag' { Tasti '+{F10}'; Tasti '{DOWN 4}'; Tasti '{RIGHT}'; Tasti '{ENTER}'; Tasti 'Vacanza' }
  Passo 'pagina-tag' { Tasti '{ENTER}'; Premi 'Tag'; $null = Trova $finestra 'Vacanza, 2 foto' }
  Passo 'foto-del-tag' { Premi 'Vacanza, 2 foto'; $null = Trova $finestra '2 foto' }
  Passo 'tutti-gli-album' { Premi 'Tutti gli album'; $null = Trova $finestra 'Prova, 1 foto' }
  Passo 'album-intelligente' {
    Premi 'Nuovo album'; Tasti 'Quadrate'; (Trova $finestra 'Intelligente').GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep 2
  }
  Passo 'album-intelligente-creato' { Premi 'Crea'; $null = Trova $finestra 'Quadrate, 2 foto' }
  Passo 'foto-grandi' { Premi 'Foto, 60 foto'; (Trova $finestra 'Grandezza delle foto').GetCurrentPattern([Windows.Automation.RangeValuePattern]::Pattern).SetValue(3); Start-Sleep 2 }
  Passo 'trascinata' {
    (Trova $finestra 'Grandezza delle foto').GetCurrentPattern([Windows.Automation.RangeValuePattern]::Pattern).SetValue(0); Start-Sleep 2
    $a = (Trova $finestra 'Prova, 1 foto').Current.BoundingRectangle; Punta ($r.X + 300) ($r.Y + 130)
    [Prova.Mouse]::mouse_event(2, 0, 0, 0, [IntPtr]::Zero); Punta ($r.X + 200) ($r.Y + 60); Punta ($a.X + 90) ($a.Y + 16); [Prova.Mouse]::mouse_event(4, 0, 0, 0, [IntPtr]::Zero); Start-Sleep 2
    $null = Trova $finestra 'Prova, 2 foto'
  }
  Passo 'elimina' { Premi 'Foto, 60 foto'; (Trova $finestra 'Griglia delle foto').SetFocus(); Tasti '{END}'; Tasti '{DELETE}'; $null = Trova $finestra 'Sposta nel Cestino' }
  Passo 'eliminata' { Premi 'Sposta nel Cestino'; Start-Sleep 2; $null = Trova $finestra 'Foto, 59 foto' }
  Passo 'cestino' {
    Premi 'Cestino'; $null = Trova $finestra '1 foto nel Cestino'
    Punta ($r.X + 100) ($r.Y + 80); [Prova.Mouse]::mouse_event(2, 0, 0, 0, [IntPtr]::Zero); [Prova.Mouse]::mouse_event(4, 0, 0, 0, [IntPtr]::Zero); Start-Sleep 1
  }
  Passo 'ripristinata' { Premi 'Ripristina'; $null = Trova $finestra 'Foto, 60 foto' }
  Passo 'impostazioni' { Premi 'Impostazioni'; $null = Trova $finestra 'Come Windows'; Premi 'Foto, 60 foto'; Premi 'Impostazioni' }
  Passo 'di-nuovo-foto' { Premi 'Foto, 60 foto'; (Trova $finestra 'Griglia delle foto').SetFocus(); Tasti '{HOME}' }
  Passo 'pannello-chiuso' {
    (Trova $finestra 'Nascondi informazioni').GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 1
    $null = Trova $finestra 'Mostra informazioni'
  }
  Passo 'apri-con' {
    # Una seconda copia di LUMEN deve passare la foto alla finestra aperta e chiudersi.
    $altrove = Join-Path $env:RUNNER_TEMP 'altrove'; New-Item -ItemType Directory -Force $altrove | Out-Null
    Copy-Item "$foto\foto1.jpg" "$altrove\esterna 1.jpg"; Copy-Item "$foto\foto2.jpg" "$altrove\esterna 2.jpg"
    $q = Start-Process $Exe -ArgumentList "`"$altrove\esterna 2.jpg`"" -PassThru
    if (-not $q.WaitForExit(15000)) { $q.Kill(); throw 'la seconda copia resta aperta' }
    Start-Sleep 2; $null = Trova $finestra 'esterna 2.jpg'; $null = Trova $finestra '2 di 2'
  }
  Passo 'apri-con-libreria' {
    $q = Start-Process $Exe -ArgumentList "`"$foto\mare\foto3.jpg`"" -PassThru; $null = $q.WaitForExit(15000)
    Start-Sleep 2; $null = Trova $finestra 'foto3.jpg'; $null = Trova $finestra 'Ruota'; Tasti '{ESC}'
  }
  Passo 'aggiungi-foto' { Premi 'Aggiungi foto'; $null = Trova $finestra 'Aggiungi una cartella' }
  Passo 'foto-singola' {
    # Un byte in più dopo la fine dell'immagine: per LUMEN è un'altra foto, non una copia di foto1.
    $unica = Join-Path $env:RUNNER_TEMP 'altrove\unica.jpg'
    [IO.File]::WriteAllBytes($unica, [IO.File]::ReadAllBytes("$foto\foto1.jpg") + [byte]7)
    Premi 'Aggiungi singole foto'; Start-Sleep 3; Tasti $unica; Scatta 'scelta-file'; Tasti '{ENTER}'; Start-Sleep 5
    $null = Trova $finestra 'Foto, 61 foto'; $null = Trova $finestra 'altrove, 1 foto'
  }
  # Un'unità finta con la cartella DCIM, come la scheda di una fotocamera: una foto già in LUMEN e due nuove.
  $scheda = Join-Path $env:RUNNER_TEMP 'scheda'; New-Item -ItemType Directory -Force "$scheda\DCIM\100" | Out-Null
  Copy-Item "$foto\foto1.jpg" "$scheda\DCIM\100\IMG_1.jpg"
  foreach ($n in 2, 4) { [IO.File]::WriteAllBytes("$scheda\DCIM\100\IMG_$n.jpg", [IO.File]::ReadAllBytes("$foto\foto$n.jpg") + [byte]$n) }
  subst X: $scheda
  Passo 'importa' {
    Premi 'Aggiungi foto'; Premi 'Importa da scheda o telefono'; Start-Sleep 6
    $null = Trova $finestra '2 selezionate su 3, 1 già in LUMEN'; $null = Trova $finestra 'IMG_1.jpg, Già in LUMEN'
  }
  Passo 'importate' {
    Premi 'Importa 2 foto'; Start-Sleep 6; $null = Trova $finestra 'Foto, 63 foto'
    if ((Get-ChildItem "$scheda\DCIM\100").Count -ne 3) { throw 'la copia ha toccato la scheda' }
    if (Get-ChildItem ([Environment]::GetFolderPath('MyPictures')) -Recurse -Force -Filter '*.lumen*') { throw 'sono rimasti file provvisori' }
  }
  Passo 'importa-sposta' {
    Premi 'Aggiungi foto'; Premi 'Importa da scheda o telefono'; Start-Sleep 6
    (Trova $finestra 'Sposta').GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select(); Premi 'Seleziona tutte'
    Scatta 'sposta-tutte'; Premi 'Importa 3 foto'; Start-Sleep 5
    # Due c'erano già: restano sulla scheda. Quella nuova per la cartella viene spostata.
    $null = Trova $finestra '3 foto importate'
    if ((Get-ChildItem "$scheda\DCIM\100").Count -ne 2) { throw "sulla scheda restano $((Get-ChildItem "$scheda\DCIM\100").Count) foto" }
    Tasti '{ENTER}'
  }
  subst X: /d
  Passo 'elenco' {
    (Trova $finestra 'Vista a elenco').GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Toggle(); Start-Sleep 2
    (Trova $finestra 'Griglia delle foto').SetFocus(); Tasti '{HOME}'; Tasti '{DOWN}'; Tasti '+{DOWN}'; $null = Trova $finestra '2 scelte'
  }
  Passo 'ordina' { Premi 'Ordina: Più recenti prima'; Scatta 'menu-ordina'; Tasti '{DOWN 2}'; Tasti '{ENTER}'; Start-Sleep 1; $null = Trova $finestra 'Ordina: Nome' }
  Passo 'filtra' { Premi 'Filtra'; Scatta 'menu-filtra'; Tasti '{ENTER}'; Start-Sleep 1; $null = Trova $finestra 'Filtra, filtri attivi'; $null = Trova $finestra '1 foto con i filtri attivi' }
  Passo 'griglia-nome' {
    (Trova $finestra 'Vista a griglia').GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Toggle()
    Premi 'Preferiti, 1 foto'; Premi 'Foto, 63 foto'; $null = Trova $finestra 'Filtra'
  }
  function Scegli($nome) { (Trova $finestra $nome).GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep 1 }
  # L'etichetta e il cursore hanno lo stesso nome: serve quello che si può muovere.
  function TrovaCursore($nome) {
    $c = [Windows.Automation.AndCondition]::new([Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::NameProperty, $nome),
      [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::IsRangeValuePatternAvailableProperty, $true))
    $e = $finestra.FindFirst('Descendants', $c); if (-not $e) { throw "nessun cursore: $nome" }; $e
  }
  function Cursore($nome, $valore) { (TrovaCursore $nome).GetCurrentPattern([Windows.Automation.RangeValuePattern]::Pattern).SetValue($valore); Start-Sleep -Milliseconds 600 }
  function Leggi($nome) { (TrovaCursore $nome).GetCurrentPattern([Windows.Automation.RangeValuePattern]::Pattern).Current.Value }
  Passo 'modifica' {
    (Trova $finestra 'Griglia delle foto').SetFocus(); Tasti '{HOME}'; Tasti '{ENTER}'; Start-Sleep 2; Tasti 'e'; Start-Sleep 3
    $null = Trova $finestra 'Torna alla foto (Esc)'; Cursore 'Esposizione' 35; Cursore 'Contrasto' 40; Cursore 'Saturazione' 30
  }
  Passo 'modifica-annulla' {
    Tasti '^z'; if ((Leggi 'Saturazione') -ne 0) { throw 'Annulla non riporta indietro' }
    if ((Leggi 'Contrasto') -ne 40) { throw 'Annulla torna troppo indietro' }
    Tasti '^y'; if ((Leggi 'Saturazione') -ne 30) { throw 'Ripeti non rifà' }
  }
  Passo 'filtri' { Scegli 'Filtri'; Start-Sleep 2; Scegli 'Pellicola'; Cursore 'Intensità' 80 }
  Passo 'ritaglia' { Scegli 'Ritaglia'; Scegli '4:3'; Cursore 'Raddrizza' 4 }
  Passo 'ritaglia-trascinato' {
    $f = (Trova $finestra 'Riquadro di ritaglio').Current.BoundingRectangle; "Riquadro: $f"
    Punta ($f.X + $f.Width / 2) ($f.Y + $f.Height / 2); Scegli 'Libero'; Scegli '1:1'
    Premi 'Ruota'; (Trova $finestra 'Riquadro di ritaglio').SetFocus(); Tasti '+{LEFT 20}'; Tasti '{UP 5}'
  }
  $uscita = Join-Path ([Environment]::GetFolderPath('MyPictures')) 'LUMEN'
  Add-Type -AssemblyName PresentationCore
  foreach ($formato in 'JPEG', 'PNG', 'WebP', 'TIFF') {
    Passo "esporta-$formato" {
      Premi 'Esporta'; Scegli $formato; Scatta "esporta-scelta-$formato"; Tasti '{ENTER}'; Start-Sleep 5; $null = Trova $finestra 'Foto esportata'
      $file = Get-ChildItem $uscita | Sort-Object LastWriteTime | Select-Object -Last 1
      if ($formato -eq 'WebP') {
        # Questo Windows non legge i WebP: le misure si prendono dall'intestazione estesa.
        $b = [IO.File]::ReadAllBytes($file.FullName); if ([Text.Encoding]::ASCII.GetString($b, 8, 8) -ne 'WEBPVP8X') { throw 'intestazione WebP inattesa' }
        $immagine = [pscustomobject]@{ PixelWidth = 1 + $b[24] + 256 * $b[25]; PixelHeight = 1 + $b[27] + 256 * $b[28]; Format = 'WebP' }
      } else {
        $flusso = $file.OpenRead(); $immagine = [Windows.Media.Imaging.BitmapFrame]::Create($flusso, 'None', 'OnLoad'); $flusso.Dispose()
      }
      "ESPORTATA $($file.Name): $($immagine.PixelWidth) x $($immagine.PixelHeight), $([math]::Round($file.Length / 1KB)) KB, $($immagine.Format)"
      if ($immagine.PixelWidth -ne $immagine.PixelHeight) { throw 'il ritaglio quadrato non è quadrato' }
      Premi 'Chiudi'
    }
  }
  Passo 'modifica-salvata' { Premi 'Salva'; Start-Sleep 1; $null = Trova $finestra 'Torna alle foto (Esc)' }
  Passo 'modifica-in-griglia' { Tasti '{ESC}'; Start-Sleep 1 }
  Passo 'modifica-lasciata' {
    Tasti '{ENTER}'; Start-Sleep 2; Tasti 'e'; Start-Sleep 3; Cursore 'Tonalità' 50; Tasti '{ESC}'; $null = Trova $finestra 'Salvare le modifiche?'
  }
  Passo 'originale' { Premi 'Non salvare'; $null = Trova $finestra 'Torna alle foto (Esc)'; Tasti 'e'; Start-Sleep 3; (Trova $finestra 'Originale').GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Toggle(); Start-Sleep 1 }
  Passo 'ripristinata-com-era' { Premi 'Ripristina'; Premi 'Salva'; $null = Trova $finestra 'Torna alle foto (Esc)' }
  Passo 'confronta' { Tasti 'c'; Start-Sleep 2; $null = Trova $finestra 'Esci dal confronto (Esc)' }
  Passo 'confronta-vicino' { Punta 400 400; [Prova.Mouse]::mouse_event(0x800, 0, 0, 120 * 6, [IntPtr]::Zero); Start-Sleep 1; Tasti '{RIGHT}'; Start-Sleep 1 }
  Passo 'fine-confronto' { Tasti '{ESC}'; $null = Trova $finestra 'Torna alle foto (Esc)'; Tasti '{ESC}'; $null = Trova $finestra 'Griglia delle foto' }
  function Testo($nome, $testo) { (Trova $finestra $nome).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue($testo); Start-Sleep -Milliseconds 500 }
  Passo 'dati' {
    (Trova $finestra 'Griglia delle foto').SetFocus(); Tasti '{HOME}'; Premi 'Mostra informazioni'; Premi 'Modifica dati'
    Testo 'Luogo (latitudine, longitudine)' 'Milano'; $null = Trova $finestra 'Non sembrano coordinate. Un esempio: 45.4642, 9.1900'
    Testo 'Luogo (latitudine, longitudine)' '45,4642 9,1900'; Testo 'Descrizione' 'Tramonto dal molo'; Testo 'Autore' 'Prova Autore'
  }
  Passo 'dati-salvati' {
    Premi 'Salva'; foreach ($t in '45.4642, 9.19', 'Tramonto dal molo', 'Prova Autore') { $null = Trova $finestra $t }
    if (Compare-Object $prima (Impronte)) { throw 'il file è cambiato senza comando' }
  }
  Passo 'scrivi' { Premi 'Scrivi nel file'; $null = Trova $finestra 'Scrivi' }
  Passo 'scritto' {
    Premi 'Scrivi'; Start-Sleep 3; $null = Trova $finestra 'Dati scritti nel file'
    $nuovi = @(Compare-Object $prima (Impronte) | Where-Object SideIndicator -eq '=>'); if ($nuovi.Count -ne 1) { throw "file cambiati: $($nuovi.Count)" }
    $script:scritto = $nuovi[0].InputObject -replace ' [0-9A-F]{64}$', ''
    $copia = Get-ChildItem "$env:LUMEN_DATA\Originali" -Recurse -File | Get-FileHash
    if (@($copia | Where-Object { $prima -contains "$scritto $($_.Hash)" }).Count -eq 0) { throw 'la copia di sicurezza non è uguale all''originale' }
    # Rilettura con il lettore di Windows, non con quello di LUMEN.
    $flusso = [IO.File]::OpenRead($scritto); $dati = [Windows.Media.Imaging.BitmapFrame]::Create($flusso, 'None', 'OnLoad').Metadata
    "SCRITTO $scritto, Windows legge: '$($dati.Title)', '$($dati.Author)', latitudine $($dati.GetQuery('System.GPS.Latitude'))"; $flusso.Dispose()
    if ($dati.Title -ne 'Tramonto dal molo' -or "$($dati.Author)" -ne 'Prova Autore') { throw 'Windows non rilegge i dati' }
  }
  Passo 'dopo-la-scrittura' { Tasti '{ENTER}'; Start-Sleep 4; $null = Trova $finestra '22 ago 2026, 00:00'; $null = Trova $finestra 'Tramonto dal molo'; $null = Trova $finestra 'Griglia delle foto' }
  # Le stesse azioni di fila, senza aspettare che finiscano: una chiusura rara deve saltare fuori qui.
  Passo 'resistenza' {
    function Tocca($nome) { (Trova $finestra $nome).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke() }
    foreach ($giro in 1..30) {
      Tocca 'Impostazioni'; Start-Sleep -Milliseconds (40 * ($giro % 8)); Tocca 'Foto, 63 foto'; Start-Sleep -Milliseconds (60 * ($giro % 6))
      if ($giro % 3 -eq 0) {
        Start-Sleep 1; (Trova $finestra 'Griglia delle foto').SetFocus(); Tasti '{END}'; Tasti '{DELETE}'; Tocca 'Sposta nel Cestino'; Start-Sleep 2
        Tocca 'Cestino'; Start-Sleep 1; Punta ($r.X + 100) ($r.Y + 80); [Prova.Mouse]::mouse_event(2, 0, 0, 0, [IntPtr]::Zero); [Prova.Mouse]::mouse_event(4, 0, 0, 0, [IntPtr]::Zero); Start-Sleep 1
        Tocca 'Ripristina'; Start-Sleep -Milliseconds (300 * ($giro % 5)); Tocca 'Impostazioni'; Start-Sleep 1
      }
      if ($p.HasExited) { throw "chiusa al giro $giro" }
    }
    Start-Sleep 2; $null = Trova $finestra 'Foto, 63 foto'
  }
  # Foto vere, prese da Open Images: compaiono da sole nella libreria e si trovano per ciò che mostrano.
  $vere = [ordered]@{ auto='89f74cc9cc598274'; leone='0a1a999ef52a93f2'; carlino='5a59f862b23f55f2'; corgi='78ff6bce63837be6'; margherite='563a28dd0a35fb9d'; orca='9c8d9c6829726e99'
    falco='4cb9fa0ab70c535c'; pallavolo='10caf855fa87aeb7'; jet='7f49bf99c7ccb96e'; navetta='8ecb4ddc3cec0b73'; petali='186bf63918c8fdb8'; ibisco='b855a5821377c6f1' }
  function Cerca($testo) { Tasti '^k'; Tasti '^a'; Tasti $testo; Start-Sleep 1; "Cerca '$testo': $(Conta)" }
  # Le foto trovate, nell'ordine in cui si vedono, dal nome del file nel pannello.
  function Prima($nomi) {
    (Trova $finestra 'Griglia delle foto').SetFocus(); Tasti '{HOME}'; Start-Sleep 1
    foreach ($nome in $nomi) { $c = [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::NameProperty, "$nome-vera.jpg"); if ($finestra.FindFirst('Descendants', $c)) { "Prima: $nome"; return } }
    throw "la prima non è: $nomi"
  }
  Passo 'foto-vere' {
    foreach ($n in $vere.Keys) { Invoke-WebRequest "https://open-images-dataset.s3.amazonaws.com/validation/$($vere[$n]).jpg" -OutFile "$env:RUNNER_TEMP\$n-vera.jpg"; Move-Item "$env:RUNNER_TEMP\$n-vera.jpg" $foto }
    $script:prima += Get-ChildItem $foto -Filter '*-vera.jpg' | Get-FileHash | ForEach-Object { "$($_.Path) $($_.Hash)" }
    $inizio = Get-Date; Premi 'Impostazioni'
    while (((Get-Date) - $inizio).TotalSeconds -lt 60) { try { $null = Trova $finestra 'Foto, 75 foto'; Start-Sleep 2; $null = Trova $finestra 'Tutte le foto sono analizzate.'; break } catch { } }
    $null = Trova $finestra 'Tutte le foto sono analizzate.'; "Analizzate dopo $([int]((Get-Date) - $inizio).TotalSeconds) s"
  }
  Passo 'descrizione' { Cerca 'leone nella savana'; Prima 'leone' }
  Passo 'descrizione-cane' { Cerca 'un cane sul prato'; Prima 'corgi', 'carlino' }
  Passo 'descrizione-aereo' { Cerca 'aereo in volo'; Prima 'jet', 'navetta' }
  Passo 'descrizione-auto' { Cerca 'macchina sportiva gialla'; Prima 'auto' }
  Passo 'colore-scritto' { Cerca 'rosa'; if ((Conta) -notmatch 'dal contenuto$') { throw "trovate $(Conta)" } }  # la prima può essere una sfumatura rosa generata
  Passo 'simili' { Cerca 'fiore'; Prima 'petali', 'ibisco', 'margherite'; Tasti '{ENTER}'; Start-Sleep 2; Tasti 's'; Start-Sleep 2; "Simili: $(Conta)"; Prima 'petali', 'ibisco', 'margherite' }
  Passo 'colore-filtro' { Premi 'Foto, 75 foto'; Premi 'Filtra'; Tasti '{DOWN 4}'; Tasti '{RIGHT}'; Scatta 'menu-colore'; Tasti '{DOWN 4}'; Tasti '{ENTER}'; Start-Sleep 1; "Verdi: $(Conta)"; $null = Trova $finestra 'Filtra, filtri attivi' }
  Passo 'analisi-pausa' {
    Premi 'Impostazioni'
    foreach ($i in 1..40) { $b = [Drawing.Bitmap]::new(900, 600); $b.SetPixel($i, 1, [Drawing.Color]::Red); $b.Save("$env:RUNNER_TEMP\pausa$i.png"); $b.Dispose() }
    Move-Item "$env:RUNNER_TEMP\pausa*.png" $foto
    foreach ($volta in 1..60) { $c = [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::NameProperty, 'Metti in pausa'); if ($finestra.FindFirst('Descendants', $c)) { break }; Start-Sleep -Milliseconds 200 }
    Premi 'Metti in pausa'; Start-Sleep 1; $null = Trova $finestra 'Riprendi'; Scatta 'analisi-ferma'; Premi 'Riprendi'; Cerca 'cane'; Scatta 'ricerca-parziale'; Premi 'Impostazioni'
    foreach ($volta in 1..15) { try { $null = Trova $finestra 'Tutte le foto sono analizzate.'; break } catch { if ($volta -eq 15) { throw } } }
    Remove-Item "$foto\pausa*.png"; Start-Sleep 5; $null = Trova $finestra 'Foto, 75 foto'
  }
}
New-Item -ItemType Directory -Force $Out | Out-Null
$dumps = Join-Path $env:RUNNER_TEMP 'dump'; New-Item -ItemType Directory -Force $dumps | Out-Null
$wer = 'HKLM:\SOFTWARE\Microsoft\Windows\Windows Error Reporting\LocalDumps\Lumen.exe'
New-Item -Force $wer | Out-Null; Set-ItemProperty $wer DumpFolder $dumps; Set-ItemProperty $wer DumpType 2 -Type DWord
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
# Una copia identica: deve contare come una foto sola.
Copy-Item "$foto\mare\foto6.jpg" "$foto\foto6 (2).jpg"
function Impronte { Get-ChildItem $foto -Recurse -File | Get-FileHash | ForEach-Object { "$($_.Path) $($_.Hash)" } }
$prima = Impronte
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
    Rapporto
    throw "LUMEN si è chiusa da sola (codice $($p.ExitCode))"
  }
  "$tema`: memoria $([math]::Round($p.WorkingSet64 / 1MB)) MB, anteprime $((Get-ChildItem "$env:LUMEN_DATA\Anteprime" -Recurse -File).Count)"
  if ($tema -eq 'chiaro') { Interagisci $p }
  $null = $p.CloseMainWindow(); if (-not $p.WaitForExit(8000)) { $p.Kill() }
  if (Test-Path $log) { Get-Content $log; throw 'LUMEN ha registrato errori' }
}
# Cambia solo il file per cui si è scelto "Scrivi nel file".
if (Compare-Object $prima (Impronte) | Where-Object { -not $scritto -or -not $_.InputObject.StartsWith("$scritto ") }) { throw 'Gli originali sono cambiati' }
'Originali intatti'
if ($errori.Count) { throw ($errori -join '; ') }
