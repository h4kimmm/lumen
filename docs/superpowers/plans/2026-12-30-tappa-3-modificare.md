# LUMEN, tappa 3: Modificare, esportare, confrontare — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task.

**Goal:** Ritoccare una foto senza toccare l'originale, esportarla in un nuovo file e confrontarne due.

**Architecture:** Un ritocco è un elenco di valori (`PhotoEdit`) salvato in JSON accanto alla foto, nelle coordinate del file prima dei quarti di giro. Un solo motore in `Lumen.Core`, provato su Linux, disegna editor, visualizzatore, anteprime ed esportazione: ciò che si vede è ciò che si esporta. Il colore passa da una tabella 3D, così il costo non dipende dal numero di regolazioni.

**Spec:** https://claude.ai/artifact/2PJN46XZTW5pmpN1A927iu e tavola EditorSchede di https://claude.ai/artifact/JayAfUPEUbHDe4KFifZve2. Valgono i Global Constraints della tappa 1.

**Scelte diverse dalla spec:** niente Win2D. Il calcolo sul processore basta per l'anteprima, dà gli stessi pixel all'esportazione e si prova senza Windows. SkiaSharp (MIT) scrive JPEG, PNG e WebP, perché Windows non sa scrivere WebP; il TIFF lo scrive LUMEN.

## Review Focus

1. Foto girata in LUMEN e poi ritagliata, o viceversa: il ritaglio resta sulla stessa parte (Task 1, 2).
2. Libreria 0.3.0: la migrazione conserva tutto (Task 1).
3. File cambiato da un altro programma, o copia che si separa: il ritocco resta (Task 1).
4. Esportare con un nome già usato, o sopra l'originale: mai sovrascrivere (Task 3).
5. Disco pieno o file illeggibile a metà di un'esportazione multipla: le altre foto proseguono, nessun file a metà, LUMEN dice quali mancano (Task 3).
6. Uscire dall'editor con modifiche non salvate: LUMEN chiede (Task 2).

---

### Task 1: Motore e database
**Files:** `Editing/{PhotoEdit,Pixels,ColorLook,Renderer}.cs`, `Data/Schema.cs` (passo 5: `photos.edit TEXT`), `LibraryDatabase*.cs`, `Thumbnails/ThumbnailStore.cs`; test `EditingTests.cs`, `OrganizeTests.cs`
**Produces:** `PhotoEdit` (Brightness, Exposure, Contrast, Shadows, Highlights, Saturation, Temperature, Tint da −100 a 100; Filter, Strength 0–100; Straighten −10..10; Crop normalizzato), `ToJson/FromJson`, `Key`, `OutputSize(w, h)`; `ColorLook.For(edit)`; `Renderer.{Frame, Recolor, Turn, Render}`; `SetEdit(photo, edit, rotation)`; `PhotoItem.Edit`, `PhotoItem.Picture` (nome dell'anteprima); `ThumbnailStore.GetAsync(picture, source, edit, ct)`.
- [ ] Neutro = pixel identici; grigi monotoni e bianco/nero fermi per ogni cursore; filtro a intensità 0 = nessun filtro; bianco e nero senza colore; ritaglio e raddrizzamento con misure attese e senza angoli vuoti; giro + ritaglio coerenti.

### Task 2: Editor
**Files:** `Controls/{EditorView,CropFrame}.cs`, `MainWindow.Editor.cs`, `ViewerView.cs`; `Editing/{EditHistory,CropMath}.cs` con test
Schede Regola, Filtri, Ritaglia; Annulla (Ctrl+Z), Ripeti (Ctrl+Y), Originale, Ripristina, Salva (Ctrl+S). Mosse consecutive dello stesso cursore = un passo.

### Task 3: Esportazione
**Files:** `Exporting/{PhotoExporter,ExifBlock,TiffWriter}.cs`, `Controls/ExportDialog.cs`; test `ExportTests.cs`
Formato, qualità (JPEG, WebP), dimensione, "Includi data, luogo e dati di scatto". Una o più foto. File scritto con nome provvisorio e poi rinominato; "nome (2).jpg" se occupato.

### Task 4: Confronto
**Files:** `Controls/CompareView.cs`. Due foto affiancate, zoom e spostamento insieme, frecce per cambiare quella attiva, preferito ed elimina su ciascuna.

### Task 5: Prova su Windows, installer 0.4.0

### Task 6: Dati della foto (0.5.0)
Data, luogo, descrizione e autore modificabili in LUMEN; "Scrivi nel file" con copia di sicurezza, file provvisorio verificato e sostituzione in un passaggio.
