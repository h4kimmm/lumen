# LUMEN, tappa 2: Visualizzare e organizzare — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task.

**Goal:** Aprire, ritrovare e ordinare le foto: visualizzatore, "Apri con", sottocartelle, copie identiche, album, tag, categorie, recenti, ricerca per testo e data.

**Architecture:** Il database distingue la *foto* (contenuto, con preferito, album e tag) dai *file* che la contengono. La scansione continua a ragionare per file; l'interfaccia vede foto. Le query passano da un solo `PhotoFilter`. Le parti con logica (ricerca, albero delle cartelle, selezione, zoom) stanno in `Lumen.Core`, provate su Linux.

**Spec:** https://claude.ai/artifact/2PJN46XZTW5pmpN1A927iu — valgono i Global Constraints della tappa 1, con una sola eccezione: "Elimina" manda un file nel Cestino, dopo conferma.

## Review Focus

1. Libreria 0.1.0 già piena: la migrazione conserva i preferiti e lascia una copia del vecchio database (Task 1).
2. Due copie, una ritoccata con un altro programma: diventano due foto, entrambe con album, tag e preferito (Task 1).
3. Cartella tolta e riaggiunta, anche tramite la cartella che la contiene o una sua sottocartella: tutto torna (Task 1).
4. Disco senza Cestino (rete, chiavetta): Windows avvisa prima di cancellare per sempre (Task 6).
5. Apri con mentre LUMEN è già aperta: la finestra esistente mostra la foto, nessun secondo processo sul database (Task 7).

---

### Task 1: Database, versione 2
**Files:** `Data/LibraryDatabase.cs`, `Data/Schema.cs`, `Data/Models.cs`; test `LibraryDatabaseTests.cs`, `CopiesTests.cs`, `OrganizeTests.cs`
**Produces:** tabelle `files`, `photos`, `albums`, `album_photos`, `tags`, `categories`, `photo_tags`; `folders.removed`.
`PhotoItem.Id` è la foto, `PhotoItem.Copies` il numero di file. `Photos(PhotoFilter)`; `Copies(long photoId)`; `SetFavorite(ids, bool)`; `Albums()`, `CreateAlbum(name)`, `RenameAlbum`, `DeleteAlbum`, `AddToAlbum(album, ids)`, `RemoveFromAlbum`; `Tags()`, `Categories()`, `CreateTag(name, color)`, `UpdateTag(tag)`, `DeleteTag`, `SetTag(tag, ids, bool)`, `TagsOf(ids)`, `CreateCategory`, `RenameCategory`, `DeleteCategory`.
- [ ] Test sui cinque casi del Review Focus che toccano i dati, più: unione di due foto diventate uguali, foto solo nel cloud mai unite, preferito valido per tutte le copie.
- [ ] Implementare, test verdi, commit.

### Task 2: Ricerca e cartelle
**Files:** `Search/SearchQuery.cs`, `Data/FolderTree.cs`; test relativi.
**Produces:** `SearchQuery.Parse(string, DateOnly today)`; `FolderTree.Build(folders, paths)`.
Tutte le parole devono comparire in nome, cartella, album, tag, categoria o fotocamera; maiuscole e accenti non contano. Date: `2025`, `agosto`, `agosto 2025`, `22 agosto 2025`, `22/08/2025`, `2025-08`, `oggi`, `ieri`.
- [ ] Test con 50.000 foto sotto 300 ms.

### Task 3: Visualizzatore
**Files:** `Layout/ZoomMath.cs`; app `Controls/ViewerView.cs`
Doppio clic o Invio apre; rotella e gesto ingrandiscono attorno al puntatore; doppio clic alterna adatta e 100%; frecce; F11; Esc torna alla griglia sulla foto guardata. Prima l'anteprima, poi l'originale.

### Task 4: Barra laterale
Tutte le foto, Preferiti, Recenti; Cartelle con sottocartelle; Album; Tag raggruppati per categoria.

### Task 5: Selezione e organizzazione
**Files:** `Layout/Selection.cs`. Ctrl, Maiusc, Ctrl+A; menu contestuale; trascinamento sugli album; segno "2 copie"; finestra dei tag.

### Task 6: Elimina
Conferma; se ci sono più copie si sceglie quale; Cestino di Windows, mai cancellazione diretta.

### Task 7: Apri con
Istanza unica; installer con voci "Apri con" per utente; foto fuori dalla libreria in sola visione.

### Task 8: Prova su Windows
`prova-avvio.ps1` percorre visualizzatore, album, ricerca ed eliminazione; poi installer 0.2.0.
