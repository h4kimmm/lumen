# Tappa 4: ricerca visiva

**Obiettivo:** trovare le foto descrivendole in italiano, per somiglianza e per colore, tutto sul PC.

**Specifica:** https://claude.ai/artifact/2PJN46XZTW5pmpN1A927iu, sezione "Ricerca". Modello e numeri: `docs/prova-ai.md`.

## Vincoli

- Nulla esce dal PC. Il modello è nell'installer e funziona offline dal primo avvio.
- Le foto presenti solo nel cloud non si scaricano mai per analizzarle.
- L'analisi gira in sottofondo, si mette in pausa e riprende dopo un riavvio. Finché non è finita, la ricerca dice a che punto è.
- Risultati di una ricerca in meno di 300 ms su 50.000 foto.
- Si analizza la foto come si vede in LUMEN, con ritocchi e quarti di giro.
- Se il modello manca o non parte, LUMEN resta com'era: la ricerca per testo e data continua a funzionare.

## Scelte

- **Motore:** ONNX Runtime 1.28, già dentro Windows App SDK. Core usa solo la parte gestita, così il peso non raddoppia.
- **Vettori:** 768 valori int8 per foto nella tabella `insights` (passo 7 dello schema), tenuti in memoria dopo la prima ricerca.
- **Ricerca:** prima le foto che contengono le parole (nome, tag, album, descrizione), poi quelle riconosciute dal contenuto, dalla più somigliante. La data scritta vale per entrambe.
- **Colori:** dodici colori con un nome. Una foto ha un colore se occupa una parte evidente dell'immagine. Vale nel pulsante Filtra, nelle regole degli album e scrivendo il nome del colore.
- **Foto simili:** dal menu di una foto e dal visualizzatore.
- **Pausa:** in Impostazioni, con il conto delle foto analizzate.

## Parti

1. `build/prepara-modello.py` scarica i file con impronta fissata e scrive `vista.onnx`, `testo.onnx`, `vocabolario.bin`, `parole.model`. In Actions il risultato resta in cache.
2. `Core/Vision/TextTokens.cs`: testo in 64 numeri, uguali a quelli del modello di riferimento.
3. `Core/Vision/VisualModel.cs`: `float[] Image(Pixels)`, `float[] Text(string)`.
4. `Core/Vision/VisualIndex.cs`: int8, prodotto scalare, soglia.
5. `Core/Vision/Palette.cs`: colori presenti in una foto.
6. `Core/Data`: tabella `insights`, foto da analizzare, conteggi, regola Colore.
7. `App/Services/PhotoAnalysis.cs`: il lavoro in sottofondo.
8. Interfaccia: risultati, stato, "Trova simili", Colore in Filtra e negli album, Impostazioni.

## Casi da provare

- Ricerca senza risultati pertinenti: nessuna foto a caso.
- Foto cambiata, ritoccata o girata dopo l'analisi: si rianalizza.
- File illeggibile: non si riprova all'infinito.
- Nome di file o tag esatto: resta al primo posto.
- Emoji, testo lunghissimo, accenti e apostrofi tipografici.
