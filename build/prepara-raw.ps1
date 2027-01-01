# Costruisce raw\lumen-raw.dll: LibRaw, senza modifiche, più il ponte in native\lumen-raw.
$ErrorActionPreference = 'Stop'; $PSNativeCommandUseErrorActionPreference = $true
$versione = '0.22.3'; $impronta = 'cf02d66eb5c19d4e46df7aee0582e47a4918509a'
$qui = Split-Path $PSScriptRoot; $lavoro = Join-Path ([IO.Path]::GetTempPath()) "libraw-$([guid]::NewGuid().ToString('N'))"
git -c advice.detachedHead=false clone -q --depth 1 --branch $versione https://github.com/LibRaw/LibRaw.git $lavoro
if ((git -C $lavoro rev-parse HEAD) -ne $impronta) { throw 'I sorgenti di LibRaw non sono quelli attesi' }
$vs = & "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
New-Item -ItemType Directory -Force "$qui\raw", "$lavoro\obj" | Out-Null
$sorgenti = Get-ChildItem "$lavoro\src" -Recurse -Filter *.cpp | Where-Object Name -notlike '*_ph.cpp' | ForEach-Object { "`"$($_.FullName.Replace('\', '/'))`"" }
# /MT: la libreria non ha bisogno dei componenti di Visual C++ sul PC di chi installa LUMEN.
@('/nologo /O2 /MT /MP /EHsc /W0 /guard:cf /DWIN32 /DNOMINMAX /DLIBRAW_NODLL /DUSE_X3FTOOLS', "/I`"$($lavoro.Replace('\', '/'))`"", "`"$($qui.Replace('\', '/'))/native/lumen-raw/lumen_raw.cpp`"") + $sorgenti | Set-Content "$lavoro\cl.rsp"
"@call `"$vs\VC\Auxiliary\Build\vcvars64.bat`" >nul`r`n@cd /d `"$lavoro\obj`"`r`n@cl @..\cl.rsp /LD /link /guard:cf /out:`"$qui\raw\lumen-raw.dll`" ws2_32.lib || exit /b 1`r`n@dumpbin /nologo /dependents `"$qui\raw\lumen-raw.dll`"" | Set-Content "$lavoro\costruisci.cmd"
$esito = cmd /c "$lavoro\costruisci.cmd"; $esito | Select-Object -Last 15
if ($esito -match 'VCRUNTIME|MSVCP') { throw 'lumen-raw.dll dipende da Visual C++' }
