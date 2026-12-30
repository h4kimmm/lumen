# LUMEN, tappa 1: Fondamenta — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task.

**Goal:** Una versione di LUMEN che indicizza cartelle reali e le mostra nella Home del bozzetto, chiara e scura.

**Architecture:** `Lumen.Core` (net10.0, senza UI) contiene database, scansione, impronte, anteprime e layout: si prova anche su Linux. `Lumen.App` (WinUI 3) disegna soltanto. La UI legge istantanee immutabili dal database, mai il disco.

**Tech Stack:** .NET 10, WinUI 3 (Windows App SDK 2.7.2), Microsoft.Data.Sqlite, MetadataExtractor, xUnit. Le anteprime passano da `IImageDecoder`: WIC nell'app (copre HEIC), finto nei test.

**Spec:** https://claude.ai/artifact/2PJN46XZTW5pmpN1A927iu — bozzetto: https://claude.ai/artifact/E7vznbXKmZcocaKPjCj6x9

## Global Constraints

- Windows 10 versione 1809 (10.0.17763) o successiva; offline; nessun dato inviato in rete.
- Originali aperti in sola lettura, `FileShare.ReadWrite | FileShare.Delete`. Nella tappa 1 nessun codice scrive nelle cartelle dell'utente.
- Formati: .jpg .jpeg .png .webp .heic .heif
- File OneDrive solo nel cloud: elencati, mai aperti durante la scansione.
- Colori e misure dal bozzetto; Segoe UI Variable, ripiego Segoe UI; animazioni ≤ 200 ms.
- Testi dell'interfaccia in italiano, in `Strings/it-IT/Resources.resw`.
- Dati in `%LOCALAPPDATA%\Lumen`. Backup giornaliero del database, ultimi 7.

## Review Focus

1. Disco scollegato: le foto restano, segnate offline; mai cancellate (Task 3).
2. Due copie identiche dello stesso file: due voci, nessuna "ruba" l'identità dell'altra (Task 3).
3. File corrotto o vuoto: la scansione prosegue (Task 2, 3).
4. File OneDrive solo cloud: nessuna lettura (Task 3).
5. Foto senza EXIF o con data assurda: si usa la data del file (Task 2).

---

### Task 1: Database
**Files:** `src/Lumen.Core/Data/LibraryDatabase.cs`, `Data/Models.cs`; test `tests/Lumen.Core.Tests/LibraryDatabaseTests.cs`
**Produces:** `LibraryDatabase.Open(string path)`; `AddFolder(string) -> long`; `RemoveFolder(long)`; `Folders()`; `Apply(ScanChanges)`; `Timeline() -> IReadOnlyList<PhotoItem>` ordinata per data decrescente; `SetFavorite(long,bool)`; `Backup(string dir, DateOnly today, int keep = 7)`.
- [ ] Test: apertura doppia conserva i dati; ordine; preferito sopravvive a un aggiornamento; backup: 9 giorni lasciano 7 file, due volte nello stesso giorno ne fa uno solo.
- [ ] Implementare (WAL, `user_version` per le migrazioni), test verdi, commit.

### Task 2: Metadati e impronta
**Files:** `src/Lumen.Core/Imaging/PhotoMetadata.cs`, `Imaging/Fingerprint.cs`; test relativi.
**Produces:** `MetadataReader.Read(Stream, DateTime fallback) -> PhotoMetadata(TakenAt, Width, Height, Orientation, CameraMake, CameraModel)`, larghezza e altezza già orientate; `Fingerprint.Compute(Stream) -> string` SHA-256 di lunghezza e tre campioni da 64 KB (inizio, centro, fine), così la prima scansione non legge interi gigabyte.
- [ ] Test: EXIF letto; orientamento 6 scambia i lati; file corrotto restituisce il ripiego; data prima del 1826 o oltre un giorno nel futuro ignorata.
- [ ] Implementare, test verdi, commit.

### Task 3: Scansione
**Files:** `src/Lumen.Core/Scanning/LibraryScanner.cs`, `Scanning/IFileSource.cs`; test `LibraryScannerTests.cs`
**Produces:** `LibraryScanner(IFileSource).Scan(folders, known, onChanges, ct) -> ScanResult(OfflineFolders, Unreadable, Seen)`; le modifiche arrivano a blocchi, così la griglia si riempie durante la lettura.
- [ ] Test: nuova, invariata (non riletta), modificata, spostata, rinominata, copia, mancante, cartella assente, file bloccato, solo cloud, spostata tra due cartelle della libreria.
- [ ] Implementare, test verdi, commit.

### Task 4: Layout della griglia e linea del tempo
**Files:** `src/Lumen.Core/Layout/JustifiedLayout.cs`, `Layout/TimelineScale.cs`; test relativi.
**Produces:** `JustifiedLayout.Build(photos, width, targetHeight, gap) -> GalleryLayout` con intestazioni di mese e giorno, righe e `Visible(top, bottom)`; `TimelineScale.Build(photos)`.
- [ ] Test: righe larghe esattamente `width`; ultima riga non stirata; panorami estremi limitati; 50.000 foto sotto 100 ms; ricerca visibili corretta ai bordi.
- [ ] Implementare, test verdi, commit.

### Task 5: Anteprime
**Files:** `src/Lumen.Core/Thumbnails/ThumbnailStore.cs`; test relativo.
**Produces:** `ThumbnailStore(dir, IImageDecoder)`; `GetAsync(PhotoItem, ct) -> string?`. Chiave = impronta, lato 512.
- [ ] Test: una sola decodifica per richieste contemporanee; file temporaneo mai visibile; decodifica fallita restituisce null; annullamento.
- [ ] Implementare, test verdi, commit.

### Task 6: Finestra
**Files:** `src/Lumen.App/*`: tema, `MainWindow`, barra laterale, `GalleryView` virtualizzata, `TimelineRail`, `WicImageDecoder`, `LibraryService` (scansione e `FileSystemWatcher`).
- [ ] Primo avvio con scelta cartelle; foto che appaiono durante la lettura; tema di Windows; avviso disco scollegato.
- [ ] Compila su Windows, avvio di prova con schermate chiara e scura, commit.

### Task 7: Prova AI
- [ ] Misurare SigLIP 2 base compresso: memoria, ms per foto, qualità in italiano rispetto al completo. Esito in `docs/prova-ai.md`.

### Task 8: Installer
- [ ] Pacchetto autonomo per utente, senza diritti di amministratore, prodotto in automatico su Windows.
