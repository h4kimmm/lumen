# LUMEN

Gestore fotografico nativo per Windows 10 (1809 o successivo) e Windows 11. Funziona offline e non modifica le foto originali senza un comando esplicito.

- `src/Lumen.Core`: libreria, scansione, layout e anteprime, senza interfaccia
- `src/Lumen.App`: finestra WinUI 3
- `tests`: `dotnet test Lumen.Tests.slnx` (anche su Linux)

L'app si compila solo su Windows: `dotnet build src/Lumen.App -p:Platform=x64`. I file con le dipendenze e l'installer escono dal flusso GitHub Actions "Windows".

Specifica: https://claude.ai/artifact/2PJN46XZTW5pmpN1A927iu
