# Prova del modello AI

Modello: SigLIP 2 base patch16-224 (Apache 2.0), file ONNX di onnx-community. Prova del 30 dicembre 2026 su un server Linux a 4 core, solo CPU: i tempi su un PC reale saranno diversi.

Campione: 122 foto di Open Images e 66 ricerche in italiano (`prova-ai-ricerche.json`). È piccolo: serve a confrontare le versioni tra loro, non a promettere una percentuale.

| Immagini | Testo | File | Giusta al primo posto | Giusta tra le prime 5 |
| --- | --- | --- | --- | --- |
| completo | completo | 1.501 MB | 57 di 66 | 64 di 66 |
| int8 | int8 | 378 MB | 38 di 66 | 48 di 66 |
| q4 | int8 | 347 MB | 44 di 66 | 54 di 66 |
| **q4** | **q4 + vocabolario int8 per riga** | **316 MB** | **59 di 66** | **64 di 66** |

## Decisione

Si usa l'ultima riga. La versione int8 già pronta rovina l'italiano, quindi non va usata.

- Immagini: `vision_model_q4.onnx`, 63 MB, circa 150 ms per foto con 2 thread e 126 MB di memoria.
- Testo: `text_model_q4.onnx` senza la tabella del vocabolario (56 MB), circa 30 ms per ricerca con 4 thread e 140 MB di memoria.
- Vocabolario: 256.000 righe da 768 valori int8 con una scala per riga (197 MB). Si mappa da disco e si leggono solo le righe delle parole cercate.

`build/prepara-modello.py` crea i due file del testo. Testo in minuscolo, fine frase = 1, riempimento = 0 fino a 64.

Le foto simili danno in media 4 risultati su 5 uguali al modello completo.
