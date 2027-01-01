# LUMEN con le regole di Accessibility Insights, solo da tastiera, con il contrasto elevato e con il testo grande.
param([string]$Exe, [string]$Out)
. "$PSScriptRoot\aiuti.ps1"
Add-Type -Name Contrasto -Namespace Prova -MemberDefinition @'
[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] public struct HC { public int size; public int flags; public string scheme; }
[DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool SystemParametersInfo(int a, int p, ref HC h, int w);
public static void Set(bool on) { var h = new HC { flags = on ? 1 : 0, scheme = "" }; h.size = Marshal.SizeOf(h); SystemParametersInfo(0x43, h.size, ref h, 3); }
'@
New-Item -ItemType Directory -Force $Out | Out-Null
dotnet build "$PSScriptRoot\accessibilita" -c Release -o "$env:RUNNER_TEMP\axe" | Select-Object -Last 3; if ($LASTEXITCODE) { exit $LASTEXITCODE }
$foto = Join-Path $env:RUNNER_TEMP 'foto-accesso'; CreaFoto $foto 24; 'non è una foto' | Set-Content "$env:RUNNER_TEMP\finta.heic"
$env:LUMEN_DATA = Join-Path $env:RUNNER_TEMP 'dati-accesso'; $env:LUMEN_FOLDER = $foto
function Avvia { $script:p = Start-Process $Exe -PassThru; Start-Sleep 14; $script:finestra = Finestra $p }
function Esamina($nome) { Scatta $nome; & "$env:RUNNER_TEMP\axe\Accessibilita.exe" $p.Id $nome; if ($LASTEXITCODE) { $errori.Add("${nome}: $LASTEXITCODE problemi di accessibilità") } }
# Dove va il focus con Tab: ogni fermata deve avere un nome, e dopo un giro si deve tornare all'inizio.
function GiroDiTab($nome, $volte) {
  $fermate = foreach ($i in 1..$volte) { Tasti '{TAB}'; $f = [Windows.Automation.AutomationElement]::FocusedElement.Current; if ($f.Name) { $f.Name } else { "SENZA NOME $($f.ClassName) $($f.ControlType.ProgrammaticName)" } }
  "TAB ${nome}: $($fermate -join ' > ')"; if ($fermate -match '^SENZA NOME') { throw 'una fermata non ha nome' }
}
Avvia
Passo 'home' { Esamina 'accesso-home'; GiroDiTab 'home' 26 }
Passo 'menu' { foreach ($m in 'Filtra', 'Ordina: Più recenti prima', 'Aggiungi foto') { Premi $m; Esamina "accesso-menu-$($m.Substring(0, 3))"; Tasti '{ESC}' } }
Passo 'info' { (Trova $finestra 'Griglia delle foto').SetFocus(); Tasti '{HOME}'; $null = Trova $finestra 'Scattata il'; Esamina 'accesso-info'; GiroDiTab 'info' 30 }
Passo 'dati' { Premi 'Modifica dati'; Esamina 'accesso-dati'; Tasti '{ESC}' }
Passo 'esporta' { (Trova $finestra 'Griglia delle foto').SetFocus(); Tasti '+{F10}'; Esamina 'accesso-menu-foto'; Tasti '{UP 3}'; Tasti '{ENTER}'; Start-Sleep 1; Esamina 'accesso-esporta'; Tasti '{ESC}' }
Passo 'album' { Premi 'Nuovo album'; Scegli 'Intelligente'; Esamina 'accesso-album'; Tasti '{ESC}' }
Passo 'pagine' { foreach ($v in 'Tag', 'Cestino', 'Impostazioni') { Premi $v; Esamina "accesso-$v" }; GiroDiTab 'impostazioni' 20; Premi 'Foto, 24 foto' }
Passo 'foto' {
  (Trova $finestra 'Griglia delle foto').SetFocus(); Tasti '{HOME}'; Tasti '{ENTER}'; Start-Sleep 2; $null = Trova $finestra 'Torna alle foto (Esc)'
  Esamina 'accesso-foto'; GiroDiTab 'foto' 16; Tasti 'i'; Esamina 'accesso-foto-info'; Tasti 'i'
}
Passo 'editor' {
  (Trova $finestra 'Torna alle foto (Esc)').SetFocus(); Tasti 'e'; Start-Sleep 2; $null = Trova $finestra 'Salva'; Esamina 'accesso-editor'; GiroDiTab 'editor' 24
  foreach ($s in 'Filtri', 'Ritaglia') { Scegli $s; Esamina "accesso-$s" }; Tasti '{ESC}'; Start-Sleep 1
}
Passo 'confronto' { Tasti 'c'; Start-Sleep 2; Esamina 'accesso-confronto'; GiroDiTab 'confronto' 14; Tasti '{ESC}'; Tasti '{ESC}' }
Passo 'heic' {
  $q = Start-Process $Exe -ArgumentList "`"$env:RUNNER_TEMP\finta.heic`"" -PassThru; $null = $q.WaitForExit(15000); Start-Sleep 2
  $null = Trova $finestra 'Estensioni per immagini HEIF'; Esamina 'accesso-heic'; Tasti '{ESC}'
}
Chiudi $p
foreach ($prova in 'contrasto', 'testo') {
  if ($prova -eq 'contrasto') { [Prova.Contrasto]::Set($true) } else {
    [Prova.Contrasto]::Set($false); $null = New-Item -Force 'HKCU:\Software\Microsoft\Accessibility'; Set-ItemProperty 'HKCU:\Software\Microsoft\Accessibility' TextScaleFactor 200 -Type DWord }
  Start-Sleep 3; Avvia
  Passo "$prova-home" { (Trova $finestra 'Griglia delle foto').SetFocus(); Tasti '{HOME}' }
  Passo "$prova-impostazioni" { Premi 'Impostazioni' }
  Passo "$prova-foto" { Premi 'Foto, 24 foto'; (Trova $finestra 'Griglia delle foto').SetFocus(); Tasti '{HOME}'; Tasti '{ENTER}'; Start-Sleep 2 }
  Passo "$prova-editor" { Tasti 'e'; Start-Sleep 2 }
  Passo "$prova-album" { Tasti '{ESC}'; Tasti '{ESC}'; Start-Sleep 1; Premi 'Nuovo album'; Scegli 'Intelligente'; Scatta "$prova-album"; Tasti '{ESC}' }
  Chiudi $p
}
Registro "$env:LUMEN_DATA\lumen.log"
if ($errori.Count) { throw ($errori -join '; ') }
