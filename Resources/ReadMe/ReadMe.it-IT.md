# Manuale utente di GamePowerCenter (GPC)

## Introduzione

GamePowerCenter (GPC), sviluppato sulla base dei concetti di QuickPlay, è una piattaforma per raccogliere e gestire giochi. Consente di organizzare giochi Windows e giochi di vari emulatori, conservando informazioni testuali e immagini per ogni titolo. È progettato per supportare la maggior parte dei giochi Windows ed emulati. GPC non include giochi, emulatori o altri software protetti da copyright: i relativi file devono essere procurati dall’utente.

---

# 1. Interfaccia utente

La finestra principale comprende la barra dei comandi superiore, l’area centrale dei contenuti e la barra di stato inferiore.

## 1.1 Barra dei comandi superiore

- **Avvia gioco:** selezionare un gioco e fare clic con il tasto sinistro per avviarlo con l’emulatore predefinito. Il tasto destro mostra tutti gli emulatori disponibili.
- **Scansione ROM:** analizza i file di gioco dopo la configurazione della piattaforma.
- **Ricerca per parole chiave:** inserire le parole e scegliere uno dei cinque ambiti di ricerca.
- **Modalità modifica:** attivarla prima di modificare i dati testuali. **Blocca dati** salva le modifiche; **Annulla** le scarta.
- **Svuota:** elimina tutti i dati della piattaforma selezionata. Dopo la conferma l’operazione non è reversibile; eseguire prima un backup.
- **Impostazioni e gestione del sistema:** apre le impostazioni e le funzioni di gestione di GPC.
- **Cambia modalità:** la modalità predefinita è **Modalità dati**; è disponibile anche **Modalità schede**.
- **Guida:** descrizioni delle funzioni, informazioni sulle impostazioni e statistiche della raccolta.

## 1.2 Area centrale dei contenuti

A sinistra si trova l’albero delle piattaforme, al centro la tabella delle informazioni dei giochi e a destra l’area immagini organizzata in schede. La **Modalità schede** mostra schede con testo sintetico e miniature, unendo le aree centrale e destra. In Full HD (FHD) è possibile visualizzare fino a 18 schede per pagina, in una griglia 6 × 3.

### Struttura predefinita dell’albero

- **Preferiti:** aggiungere i giochi preferiti o più utilizzati per trovarli e avviarli rapidamente.
- **Tutti i giochi:** raccoglie i giochi Arcade, console domestiche, portatili e PC per la ricerca multipiattaforma.
- **Arcade:** destinato soprattutto a MAME e MAME Softlist. È consigliabile collocare emulatori arcade meno recenti come Zinc, FinalBurn e Raine in **Console domestica**.
- **Console domestica:** organizza giochi di sistemi come NES e Super Nintendo.
- **Console portatile:** organizza giochi come Game Boy.
- **PC:** organizza giochi DOS emulati e giochi Windows. Sono supportati i collegamenti, quindi è possibile aggiungere anche giochi Steam ed Epic.
- **Serie:** creare serie personalizzate come Final Fantasy, Dragon Quest o Castlevania. Ogni gioco può appartenere a una sola serie.

## 1.3 Barra di stato inferiore

Quando si seleziona una piattaforma vengono mostrate informazioni di base, come il numero di giochi. Durante le operazioni vengono visualizzati anche i relativi messaggi di stato.

---

# 2. Per iniziare

## 2.1 Aggiungere una piattaforma

Fare clic con il tasto destro su **Arcade**, **Console domestica**, **Console portatile** o **PC** e scegliere **Aggiungi piattaforma**. Inserire il nome, la cartella di scansione predefinita e l’estensione predefinita (ad esempio `.zip`).

Inserire le icone personalizzate in `icons\platforms` nella cartella GPC. Premere **Aggiorna** per renderle disponibili nell’elenco. **Nome piattaforma per la ricerca immagini online** viene utilizzato per cercare immagini delle piattaforme tramite LaunchBox. Al termine premere **Salva**.

## 2.2 Aggiungere un emulatore

Fare clic destro sulla piattaforma, scegliere **Configura emulatori** e premere **Aggiungi emulatore**. Inserire nome, percorso dell’eseguibile e parametri di avvio predefiniti, quindi salvare. Se sono presenti più emulatori, è possibile modificarne l’ordine.

## 2.3 Impostare le cartelle di immagini e manuali (consigliato, facoltativo)

Dal menu contestuale della piattaforma scegliere **Configura percorsi immagini e manuali**. Impostare le cartelle per ciascun tipo di immagine e per i manuali. È possibile aggiungere un’immagine rappresentativa e una descrizione della piattaforma, mostrate a destra quando non è selezionato alcun gioco.

## 2.4 Scansione ROM

Dopo aver configurato piattaforma ed emulatore, premere **Scansione ROM** e scegliere la modalità automatica o manuale. Al termine vengono aggiunti i giochi non ancora presenti nell’elenco.

## 2.5 Modificare i dati dei giochi

Premere **Modifica dati** per entrare in modalità modifica. È consigliabile aggiungere prima le voci necessarie in **Gestione tipi di gioco** e **Gestione lingue dei giochi**, nella sezione **Impostazioni e gestione del sistema**. Al termine premere **Blocca dati**.

## 2.6 Aggiungere immagini

1. **Manualmente:** rinominare l’immagine con lo stesso nome del file del gioco e inserirla nella cartella configurata.
2. **Trascinamento:** trascinare l’immagine nell’area immagini a destra.
3. **Ricerca online:** utilizzare la ricerca immagini online di GPC.

Per ogni gioco e categoria di immagini può essere visualizzata una sola immagine.

## 2.7 Aggiungere manuali

Trascinare il manuale PDF del gioco nell’area immagini a destra. GPC crea automaticamente un’immagine della copertina del manuale.

---

# 3. Note importanti

- **Differenze di configurazione tra MAME, Raine, FBNeo e Softlist:** La creazione e la configurazione di questi moduli differiscono da quelle delle altre piattaforme. Anche i tipi di immagini predefiniti possono essere diversi. Seguire la procedura specifica di ciascun modulo.
- **Creazione dei database di MAME, Raine e FBNeo:** Prima di eseguire la scansione delle ROM, avviare **Analizza dati di base** per creare il database. Configurare l'eseguibile principale e utilizzare il file XML generato da tale eseguibile per creare il database. Durante l'analisi di MAME, due origini dati possono essere lasciate vuote se non vengono trovate; in tal caso non saranno disponibili le informazioni sul genere e sulla lingua dei giochi. Infine, è possibile aggiungere un file LST contenente titoli alternativi per ottenere i nomi tradotti.
- **Informazioni esterne per MAME, Raine e FBNeo:** È possibile configurare `mameinfo.dat` (solo MAME), `history.xml` e `command.dat`. Se uno di questi file contiene informazioni sul gioco selezionato, il contenuto viene visualizzato nell'area immagini a destra.
- **Configurazione di Softlist:** Il primo livello di Softlist crea solo categorie di giochi. Aprire una categoria e creare una piattaforma prima di eseguire la scansione dei giochi. Prima di configurare la piattaforma, inserire i file XML corrispondenti nella cartella `hash` della directory MAME. Softlist supporta anche l'analisi automatica, la creazione della struttura delle piattaforme e la scansione di tutte le ROM. Aprire **Analizza e scansiona Softlist** e seguire i passaggi **Analizza → Crea struttura piattaforma → Scansione automatica ROM**.
- **Immagini disco e strumenti esterni:** Se un gioco richiede un'immagine disco, configurarne il caricamento nelle impostazioni dell'emulatore. GPC offre anche opzioni per smontare l'immagine alla chiusura del gioco e per scegliere se utilizzare un software che associa il joystick alla tastiera.
- **Modifica in blocco dei dati dei giochi:** Selezionare più giochi e fare clic con il pulsante destro per modificare in blocco genere, lingua, azienda, 18+, emulatore di esecuzione, tipo di supporto, stato completato e serie classica.
- **Importazione dei dati QuickPlay:** Importare i file INI esportati da QuickPlay per riutilizzare i dati testuali esistenti senza inserirli nuovamente.
- **Modifica del nome di una piattaforma:** Esportare prima la piattaforma in un file ZIP. Nell'albero delle piattaforme predefinito, fare clic con il pulsante destro e selezionare lo ZIP, quindi inserire il nuovo nome per creare una nuova piattaforma con gli stessi contenuti. Verificare che la nuova piattaforma funzioni correttamente prima di eliminare quella originale.
- **Gestione dei campi dei dati di gioco:** In **Impostazioni e gestione del sistema → Gestione elementi della modalità Dati** è possibile configurare la visualizzazione, la visibilità e l'ordine dei campi.
- **Dati di base della piattaforma:** GPC attribuisce importanza ai dati personalizzati dall'utente. Eseguire regolarmente **Crea dati di base della piattaforma** oppure accettare la creazione dei dati di base durante il backup. In questo modo i dati personalizzati potranno essere ripristinati automaticamente quando si crea la struttura della piattaforma Softlist o si esegue la scansione delle ROM.
- **Backup e ripristino:** GPC offre funzioni di backup e ripristino. Eseguire backup regolari per evitare di perdere la raccolta a causa di errori dei dati o eventi imprevisti.

---

# 4. Funzioni speciali

## 4.1 Multilingua

GPC supporta cinese tradizionale e semplificato, inglese, giapponese, coreano, francese, tedesco, spagnolo, portoghese e italiano. Cambiare lingua in **Impostazioni e gestione del sistema → Lingua interfaccia** e riavviare GPC.

## 4.2 Gruppi

In Modalità dati selezionare almeno due giochi per raggrupparli. È utile quando un gioco ha più file o versioni linguistiche. MAME e Softlist possono creare automaticamente gruppi al termine della scansione. Per impostazione predefinita viene mostrato solo il contenitore; **Espandi gruppo** mostra i singoli giochi.

## 4.3 Copia rapida del testo

Senza entrare in modalità modifica, tenere premuto `Alt` e fare clic destro sul testo nell’elenco della Modalità dati. Se si copia un percorso, viene copiato solo il nome del file e non il percorso completo.

## 4.4 Scambiare titolo e traduzione

Si consiglia di usare l’inglese come titolo per facilitare la ricerca online di informazioni e immagini. Gli altri nomi possono essere inseriti nel campo **Traduzione**.

1. **Scambio automatico in base alla lingua del gioco:** scambia la visualizzazione quando la lingua del gioco differisce dalla lingua di destinazione indicata in **Gestione nomi giochi e impostazioni IA**.
2. **Scambio forzato:** scambia titolo e traduzione indipendentemente dalla lingua del gioco.

## 4.5 Traduzione dei titoli con IA

GPC può tradurre automaticamente i titoli. Se la lingua del gioco differisce dalla lingua di destinazione, fare clic destro sul gioco e scegliere **Cerca traduzione**. Configurare un modello e una chiave API di Gemini, Groq o OpenRouter; è sufficiente un servizio. La lingua di destinazione dipende dalla lingua del gioco nell’elenco. Le chiavi API vengono cifrate con Windows DPAPI e non sono salvate in testo normale.

## 4.6 Screenshot del gioco

Durante il gioco premere `Ctrl + Alt + C`. GPC apre l’immagine con il visualizzatore indicato in **Impostazioni programmi immagini e manuali**. È anche possibile salvarla direttamente nella cartella Title o Screenshot del gioco; questa funzione non supporta archivi ZIP di immagini.

## 4.7 Traduzione degli screenshot

Premere `Ctrl + Alt + T` per acquisire la schermata e tradurre il testo. La lingua del gioco deve essere diversa da quella di destinazione e devono essere configurati un modello Gemini e una chiave API. Nella parte inferiore delle impostazioni della piattaforma è possibile definire la dimensione di riferimento del testo tradotto.

## 4.8 Tempo di gioco

I giochi avviati tramite GPC vengono cronometrati e registrati automaticamente. Il tempo del contenitore di un gruppo è la somma dei tempi di tutti i giochi inclusi.

## 4.9 Tracciamento dei giochi avviati tramite più processi

Alcuni emulatori e giochi Windows avviano inizialmente un programma diverso dal processo o dalla finestra che esegue realmente il gioco. Ciò può influire sul tracciamento, sugli screenshot e sulle statistiche del tempo. In Gestione attività di Windows individuare la finestra effettiva del gioco e annotarne una parte distintiva del nome.

**Giochi emulati:** nelle impostazioni dell’emulatore attivare **L’eseguibile dell’emulatore è un launcher** e inserire il nome in **Nome effettivo finestra emulatore**.

**Giochi Windows:** aggiungere `WndName="{nome finestra}"` nelle note del gioco.

## 4.10 Forzare la visualizzazione dell’interfaccia

Se le impostazioni di tracciamento sono errate o si verifica un problema di sistema, la finestra principale potrebbe non riapparire dopo la chiusura del gioco. Fare clic destro sull’icona GPC nell’area di notifica di Windows e scegliere **Forza visualizzazione UI**. Se usata mentre il gioco è ancora in esecuzione, GPC non potrà più acquisire o tradurre screenshot né registrare il tempo di quel gioco.

## 4.11 Creare i dati di base della piattaforma

MAME e Softlist includono già dati di base, mentre le altre piattaforme no. Dopo aver modificato i dati dei giochi, usare **Crea dati di base piattaforma** per salvarli. Anche se la piattaforma viene svuotata in seguito, una nuova scansione può ripristinare i dati originali, comprese le impostazioni dei gruppi.

## 4.12 Diagnosi dell’integrità dei dati

Durante l’aggiunta, la modifica o l’eliminazione dei dati possono accumularsi errori. Questa funzione controlla l’integrità e tenta di correggere alcuni errori riconoscibili.

## 4.13 Ricerca di giochi simili tra piattaforme

Fare clic destro su un gioco e scegliere **Cerca giochi simili tra piattaforme**. GPC passa a **Tutti i giochi** e cerca usando le parole chiave del gioco originale.

## 4.14 Tornare alla piattaforma originale

In **Tutti i giochi**, fare clic destro su un gioco e scegliere **Torna alla piattaforma XX** per tornare alla piattaforma di appartenenza originale.

## 4.15 Statistiche

Le statistiche comprendono **Totale**, **Statistiche immagini e manuali** e **Top 10 tempo di gioco**.

## 4.16 Indicatore di completezza delle immagini

Quando sono stati raccolti tutti i tipi di immagini richiesti, GPC può mostrare un cerchio verde dopo il nome del file. Attivare la funzione in **Impostazioni programmi immagini e manuali**. I tipi che non si desidera raccogliere, come immagini 3D della confezione o immagini promozionali, possono essere esclusi dal calcolo.

## 4.17 Tipo di supporto del gioco

Il campo **Tipo di supporto del gioco** offre quattro opzioni aggiuntive oltre a quella predefinita. Scegliere in base ai supporti effettivamente collezionati. L’impostazione influisce sui tipi di immagini mostrati a destra in Modalità dati, sull’indicatore di completezza e sulle statistiche correlate.

---

## 4.18 Trascinamento

Quando si trascina un'immagine di gioco nell'area immagini, GPC la rinomina automaticamente in base al tipo di immagine dell'area di destinazione e la copia nella cartella corretta. Quando si trascina un manuale PDF, GPC rinomina il file e lo copia nella cartella corretta; inoltre copia la prima pagina per visualizzarla come immagine di copertina. Se non è selezionato alcun gioco, un'immagine trascinata nell'area viene trattata come immagine della piattaforma o della serie e inserita nella finestra delle impostazioni per la conferma.

## 4.19 Creare descrizioni delle piattaforme con l'IA

Quando non è selezionato alcun gioco, fare clic con il pulsante destro nell'area immagini e scegliere **Cerca descrizione piattaforma (serie)** per creare con l'IA una descrizione della piattaforma o della serie.

# 5. Feedback e supporto

In caso di problemi o suggerimenti per nuove funzioni e miglioramenti, aprire **Guida → Feedback e supporto** e scegliere la voce appropriata. GPC è sviluppato e mantenuto principalmente da una sola persona, quindi risposte e interventi potrebbero richiedere tempo. Gli utenti esperti sono invitati a partecipare alle discussioni e ad aiutare la comunità.

Grazie per il supporto e per i feedback su GamePowerCenter!
