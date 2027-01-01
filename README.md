# LUMEN

Gestore fotografico nativo per Windows 10 (1809 o successivo) e Windows 11. Funziona offline e non modifica le foto originali senza un comando esplicito.

- `src/Lumen.Core`: libreria, scansione, layout e anteprime, senza interfaccia
- `src/Lumen.App`: finestra WinUI 3
- `tests`: `dotnet test Lumen.Tests.slnx` (anche su Linux)

L'app si compila solo su Windows: `dotnet build src/Lumen.App -p:Platform=x64`. I file con le dipendenze e l'installer escono dal flusso GitHub Actions "Windows".

La ricerca per contenuto usa SigLIP 2 (Google, licenza Apache 2.0). I file del modello non stanno nel deposito: `python build/prepara-modello.py modello` li scarica, ne controlla l'impronta e li prepara. L'app li cerca nella sua cartella `Modello`; senza, la ricerca resta quella per parole. Per provarli: `LUMEN_MODELLO=<cartella> dotnet test Lumen.Tests.slnx`.

I RAW si leggono con LibRaw 0.22.3, più un piccolo ponte in `native/lumen-raw`. `build/prepara-raw.ps1` crea `raw/lumen-raw.dll` su Windows; su Linux, per le prove, `native/lumen-raw/costruisci.sh <LibRaw> raw`. Finché basta si mostra l'anteprima della fotocamera; oltre, LUMEN sviluppa il RAW e ne porta i toni su quelli dell'anteprima.

I video si riproducono con i componenti di Windows, quindi con gli stessi formati: per l'HEVC serve l'estensione di Microsoft Store. Data, durata, misure e luogo li legge LUMEN dal file (`VideoFile`), e chiede a Windows solo ciò che manca. Una Live Photo dell'iPhone è una foto sola: il suo `.MOV` si nasconde finché la foto gli sta accanto. I video in `tests/video` sono generati con ffmpeg.

Misure e prove: `docs/prestazioni.md`.

Specifica: https://claude.ai/artifact/2PJN46XZTW5pmpN1A927iu
