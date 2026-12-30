# Compila il modulo di contatto come farebbe una persona e controlla l'email passata a un finto programma di posta.
param([string]$Exe, [string]$Out)
$ErrorActionPreference = 'Stop'
if (-not $env:GITHUB_ACTIONS) { throw 'Questa prova cambia il programma di posta di Windows: va eseguita solo su GitHub Actions' }
Add-Type -AssemblyName System.Drawing, System.Windows.Forms, UIAutomationClient, UIAutomationTypes
New-Item -ItemType Directory -Force $Out | Out-Null
$A = [Windows.Automation.AutomationElement]
$posta = Join-Path $env:RUNNER_TEMP 'posta.txt'
$finta = Join-Path $env:RUNNER_TEMP 'posta.ps1'
"[IO.File]::WriteAllText('$posta', `$args[0])" | Set-Content $finta
$chiave = 'HKCU:\Software\Classes\mailto'
New-Item "$chiave\shell\open\command" -Force | Out-Null
Set-ItemProperty $chiave 'URL Protocol' ''
Set-ItemProperty "$chiave\shell\open\command" '(default)' "`"$((Get-Command pwsh).Source)`" -NoProfile -File `"$finta`" `"%1`""
# Senza altri programmi registrati, Windows non chiede quale usare.
foreach ($r in 'HKLM:\SOFTWARE\RegisteredApplications', 'HKLM:\SOFTWARE\WOW6432Node\RegisteredApplications', 'HKCU:\SOFTWARE\RegisteredApplications') {
  if (Test-Path $r) { (Get-Item $r).Property | ForEach-Object { Remove-ItemProperty $r $_ -ErrorAction SilentlyContinue } }
}

function Trova($radice, $proprieta, $valore) {
  $condizione = [Windows.Automation.PropertyCondition]::new($proprieta, $valore)
  foreach ($i in 1..40) {
    $e = $radice.FindFirst([Windows.Automation.TreeScope]::Descendants, $condizione)
    if ($e) { return $e }
    Start-Sleep -Milliseconds 250
  }
  throw "Non trovo: $valore"
}
function Premi($e) { $e.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 1 }
function Scrivi($id, $testo) { (Trova $finestra $A::AutomationIdProperty $id).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue($testo) }
function Schermata($nome) {
  $area = [Windows.Forms.Screen]::PrimaryScreen.Bounds
  $bmp = [Drawing.Bitmap]::new($area.Width, $area.Height); $g = [Drawing.Graphics]::FromImage($bmp)
  $g.CopyFromScreen($area.Location, [Drawing.Point]::Empty, $area.Size); $bmp.Save("$Out\$nome.png")
  $ms = [IO.MemoryStream]::new(); $bmp.Save($ms, [Drawing.Imaging.ImageFormat]::Jpeg)
  "::group::schermata $nome"; "IMMAGINE $nome " + [Convert]::ToBase64String($ms.ToArray()); '::endgroup::'
  $g.Dispose(); $bmp.Dispose()
}

foreach ($tema in 'chiaro', 'scuro') {
  Set-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize' AppsUseLightTheme ([int]($tema -eq 'chiaro')) -Type DWord -Force
  $env:LUMEN_DATA = Join-Path $env:RUNNER_TEMP "contatto-$tema"; $env:LUMEN_FOLDER = ''
  Remove-Item $posta -ErrorAction SilentlyContinue
  $p = Start-Process $Exe -PassThru
  try {
    $finestra = Trova $A::RootElement $A::ProcessIdProperty $p.Id
    Premi (Trova $finestra $A::NameProperty 'Impostazioni')
    Premi (Trova $finestra $A::NameProperty 'Scrivi a LUMEN')
    $apri = Trova $finestra $A::AutomationIdProperty 'PrimaryButton'
    Premi $apri
    $null = Trova $finestra $A::NameProperty 'Scrivi il messaggio prima di continuare.'
    if (Test-Path $posta) { throw 'Un messaggio vuoto è arrivato alla posta' }
    Schermata "contatto-vuoto-$tema"
    Scrivi 'Message' 'Perché 100% & così? È una prova.'
    Scrivi 'Sender' 'Ada'
    Premi (Trova $finestra $A::AutomationIdProperty 'SecondaryButton')
    $atteso = "*Perché 100% & così? È una prova.`r`n`r`nAda`r`n`r`nLUMEN 0.1.0, Windows 10.*"
    $copiato = Get-Clipboard -Raw
    if ($copiato -notlike $atteso) { throw "Copia sbagliata: $copiato" }
    Schermata "contatto-copiato-$tema"
    Premi $apri
    foreach ($i in 1..60) { if (Test-Path $posta) { break }; Start-Sleep -Milliseconds 250 }
    Schermata "contatto-aperto-$tema"
    $link = Get-Content $posta -Raw
    $testo = [Uri]::UnescapeDataString($link)
    if ($link -notlike 'mailto:*@*?subject=LUMEN%3A%20Domanda&body=*' -or $testo -notlike $atteso) { throw "Email sbagliata: $testo" }
    "$tema`: copia ed email corrette"
  } catch {
    Schermata "contatto-errore-$tema"
    throw
  } finally {
    if (-not $p.HasExited) { $p.Kill() }
    if (Test-Path "$env:LUMEN_DATA\lumen.log") { Get-Content "$env:LUMEN_DATA\lumen.log" }
  }
}
