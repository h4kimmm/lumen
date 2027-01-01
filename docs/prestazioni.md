# Prestazioni e prove della versione 0.6.0

Misure del 1 gennaio 2027 con 50.012 foto, tutte già analizzate, su una macchina di GitHub (Windows Server 2025, 4 processori virtuali, nessuna scheda grafica). Un PC vero può dare numeri diversi: qui il disegno della finestra è tutto a carico del processore.

| | Obiettivo | Misurato |
| --- | --- | --- |
| Dall'avvio alla griglia visibile | meno di 2 s | 1,9 s la prima volta, poi 1,1-1,2 s |
| Scorrimento della griglia | 60 fotogrammi al secondo | 16 ms in media, 95 su 100 entro 19 ms |
| Apertura di una foto da 12 megapixel | meno di 200 ms | 97 ms la prima, poi 22-45 ms |
| Risultati della ricerca | meno di 300 ms | 118-291 ms |
| Memoria durante lo scorrimento | meno di 500 MB | 329 MB |

Saltando da un anno all'altro con la linea del tempo c'è stata una pausa di 0,43 s, una volta sola nella prova. Dopo aver aperto molte foto grandi la memoria in uso sale a 555 MB.

`build/prestazioni.ps1` ripete le misure a ogni modifica.

## Dove è provata

- Tutte le funzioni: Windows Server 2022, il più vicino a Windows 10 fra quelli disponibili, e Windows Server 2025, che ha la stessa base di Windows 11 24H2.
- Installazione, aggiornamento dalla 0.4.0 con LUMEN aperto, "Apri con" e disinstallazione: gli stessi due, più Windows 11 su processore ARM.
- Regole di Accessibility Insights su ogni pagina, giro completo con Tab, contrasto elevato, testo al 200%.

## Non ancora provato

Windows 10 vero e proprio, un PC con scheda grafica, foto HEIC reali, l'importazione da un telefono, l'ascolto con l'Assistente vocale.
