# RAW veri di marche diverse, dalla raccolta di prova di MetadataExtractor. Non stanno nel deposito.
param([string]$Dove)
$ErrorActionPreference = 'Stop'; $ProgressPreference = 'SilentlyContinue'
New-Item -ItemType Directory -Force $Dove | Out-Null
$da = 'https://raw.githubusercontent.com/drewnoakes/metadata-extractor-images/81a6ae65f61d432f76da859566f71ecb78b2bc45'
foreach ($f in 'cr2/Canon EOS 600D.CR2', 'cr3/Canon EOS R3.cr3', 'arw/Sony ILCE-7M3 (A7M3).arw', 'orf/OM System TG-7.ORF') {
  $file = Join-Path $Dove (Split-Path $f -Leaf)
  Invoke-WebRequest "$da/$([uri]::EscapeDataString($f).Replace('%2F', '/'))" -OutFile $file -MaximumRetryCount 4 -RetryIntervalSec 5
  "$((Get-Item $file).Length) $f"
}
