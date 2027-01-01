# Raccoglie in una cartella le licenze dei componenti, nelle versioni usate davvero da questa compilazione.
param([string]$Out)
$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Force $Out | Out-Null
Copy-Item "$PSScriptRoot\..\licenze\*" $Out
$pacchetti = (dotnet nuget locals global-packages --list) -replace '^global-packages: ', ''
$usati = (Get-Content "$PSScriptRoot\..\src\Lumen.App\obj\project.assets.json" -Raw | ConvertFrom-Json -AsHashtable).libraries.Keys
function Prendi($pacchetto, $file, $nome) {
  $chiave = $usati | Where-Object { $_ -like "$pacchetto/*" } | Select-Object -First 1
  # Il runtime di .NET non è tra le dipendenze del progetto: vale la versione scaricata.
  $dir = if ($chiave) { Join-Path $pacchetti $chiave.ToLowerInvariant() } else { (Get-ChildItem (Join-Path $pacchetti $pacchetto.ToLowerInvariant()) | Sort-Object { [version]$_.Name } | Select-Object -Last 1).FullName }
  Copy-Item (Join-Path $dir $file) (Join-Path $Out $nome)
}
Prendi 'Microsoft.NETCore.App.Runtime.win-x64' 'LICENSE.TXT' 'dotnet.txt'
Prendi 'Microsoft.NETCore.App.Runtime.win-x64' 'THIRD-PARTY-NOTICES.TXT' 'dotnet-terze-parti.txt'
Prendi 'Microsoft.ML.Tokenizers' 'LICENSE' 'tokenizers.txt'
Prendi 'Microsoft.ML.Tokenizers' 'THIRD-PARTY-NOTICES.TXT' 'tokenizers-terze-parti.txt'
Prendi 'Microsoft.WindowsAppSDK' 'license.txt' 'windows-app-sdk.txt'
Prendi 'Microsoft.WindowsAppSDK.WinUI' 'NOTICE.txt' 'winui-terze-parti.txt'
Prendi 'Microsoft.Windows.AI.MachineLearning' 'license.txt' 'windows-ml.txt'
Prendi 'Microsoft.Windows.AI.MachineLearning' 'ThirdPartyNotices.txt' 'windows-ml-terze-parti.txt'
Prendi 'Microsoft.ML.OnnxRuntime.Managed' 'LICENSE.txt' 'onnxruntime.txt'
Prendi 'Microsoft.ML.OnnxRuntime.Managed' 'ThirdPartyNotices.txt' 'onnxruntime-terze-parti.txt'
Prendi 'SkiaSharp' 'LICENSE.txt' 'skiasharp.txt'
Prendi 'SkiaSharp.NativeAssets.Win32' 'THIRD-PARTY-NOTICES.txt' 'skiasharp-terze-parti.txt'
# Ogni file nominato nel riepilogo deve esserci.
$mancanti = [regex]::Matches((Get-Content "$Out\LEGGIMI.txt" -Raw), '[\w.-]+\.txt') | ForEach-Object Value | Where-Object { -not (Test-Path "$Out\$_") }
if ($mancanti) { throw "Mancano: $mancanti" }
"Licenze: $((Get-ChildItem $Out).Count) file"
