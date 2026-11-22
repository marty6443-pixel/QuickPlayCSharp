# GamePowerCenter (GPC) – Benutzerhandbuch

## Softwareübersicht

GamePowerCenter (GPC) ist eine von QuickPlay inspirierte Plattform zum Sammeln und Verwalten von Spielen. Sie hilft dabei, Windows-Spiele und Spiele verschiedener Emulatoren zu organisieren und zu jedem Spiel Textinformationen und Bilder zu speichern. GPC ist für die Unterstützung der meisten Windows- und Emulator-Spiele ausgelegt. Urheberrechtlich geschützte Spiele, Emulatoren oder andere Software sind nicht enthalten und müssen vom Benutzer selbst beschafft werden.

---

# 1. Benutzeroberfläche

Das Hauptfenster besteht aus der oberen Befehlsleiste, dem mittleren Inhaltsbereich und der unteren Statusleiste.

## 1.1 Obere Befehlsleiste

- **Spiel starten:** Spiel auswählen und links klicken, um es mit dem Standardemulator zu starten. Rechtsklick zeigt alle verfügbaren Emulatoren.
- **ROMs scannen:** Nach der Plattformkonfiguration die Spieldateien durchsuchen.
- **Stichwortsuche:** Suchbegriff eingeben und einen von fünf Suchbereichen auswählen.
- **Bearbeitungsmodus:** Vor Änderungen an Textdaten aktivieren. **Daten sperren** speichert; **Verwerfen** macht die aktuellen Änderungen rückgängig.
- **Leeren:** Alle Daten der ausgewählten Plattform löschen. Nach Bestätigung nicht wiederherstellbar – vorher sichern.
- **Systemeinstellungen und Verwaltung:** Einstellungen und Verwaltungsfunktionen von GPC.
- **Modus wechseln:** Standardmäßig **Datenmodus**, alternativ **Kartenmodus**.
- **Hilfe:** Funktionsbeschreibungen, Einstellungsinformationen und Sammlungsstatistiken.

## 1.2 Mittlerer Inhaltsbereich

Links befindet sich der Plattformbaum, in der Mitte die Spielinformationstabelle und rechts der Bildbereich mit verschiedenen Registerkarten. Im **Kartenmodus** werden Spiele mit Kurztext und Vorschaubild als Karten dargestellt; mittlerer und rechter Bereich werden zusammengeführt. Bei Full HD (FHD) sind pro Seite bis zu 18 Karten in einem Raster von 6 × 3 möglich.

### Standardstruktur des Plattformbaums

- **Favoriten:** Häufig gespielte oder bevorzugte Spiele für den schnellen Zugriff speichern.
- **Alle Spiele:** Spiele aus Arcade, Heimkonsole, Handheld und PC gemeinsam durchsuchen.
- **Arcade:** Vor allem für MAME und MAME Softlist. Ältere Arcade-Emulatoren wie Zinc, FinalBurn und Raine sollten besser unter **Heimkonsole** abgelegt werden.
- **Heimkonsole:** Spiele von Systemen wie NES und Super Nintendo verwalten.
- **Handheld:** Spiele wie Game-Boy-Titel verwalten.
- **PC:** DOS-Emulator- und Windows-Spiele verwalten. Verknüpfungen werden unterstützt, sodass auch Steam- und Epic-Spiele hinzugefügt werden können.
- **Serien:** Eigene Reihen wie Final Fantasy, Dragon Quest oder Castlevania erstellen. Ein Spiel kann nur einer Serie angehören.

## 1.3 Untere Statusleiste

Bei Auswahl einer Plattform werden grundlegende Informationen wie die Anzahl der Spiele angezeigt. Während anderer Vorgänge erscheinen entsprechende Statusmeldungen.

---

# 2. Erste Schritte

## 2.1 Plattform hinzufügen

Eine der Kategorien **Arcade**, **Heimkonsole**, **Handheld** oder **PC** rechts anklicken und **Plattform hinzufügen** wählen. Plattformname, Standard-Scanordner und Dateiendung (z. B. `.zip`) eingeben.

Eigene Symbole in `icons\platforms` im GPC-Verzeichnis ablegen. Nach **Aktualisieren** können sie in der Symbolliste ausgewählt werden. **Plattformname für Online-Bildersuche** wird für die Suche nach Plattformbildern über LaunchBox verwendet. Danach **Speichern** wählen.

## 2.2 Emulator hinzufügen

Plattform rechts anklicken, **Emulatoren konfigurieren** und **Emulator hinzufügen** wählen. Emulatorname, Pfad zur ausführbaren Datei und Standardstartparameter eingeben und speichern. Mehrere Emulatoren können sortiert werden.

## 2.3 Bild- und Handbuchordner festlegen (empfohlen, optional)

Über das Kontextmenü **Bild- und Handbuchspeicherorte konfigurieren** öffnen. Ordner für die einzelnen Bildtypen und Handbücher festlegen. Zusätzlich sind ein Plattformbild und eine Beschreibung möglich. Ohne ausgewähltes Spiel werden diese rechts angezeigt.

## 2.4 ROMs scannen

Nach der Plattform- und Emulatorkonfiguration **ROMs scannen** anklicken und automatische oder manuelle Suche wählen. Nicht bereits gelistete Spiele werden anschließend hinzugefügt.

## 2.5 Spieldaten bearbeiten

Mit **Daten bearbeiten** den Bearbeitungsmodus öffnen. Es empfiehlt sich, zuvor unter **Systemeinstellungen und Verwaltung** die Bereiche **Spieltypverwaltung** und **Sprachverwaltung** zu ergänzen. Danach **Daten sperren** wählen.

## 2.6 Bilder hinzufügen

1. **Manuell:** Bilddatei wie die Spieldatei benennen und in den konfigurierten Bildordner legen.
2. **Drag-and-drop:** Bild in den rechten Bildbereich ziehen.
3. **Online-Suche:** Die Online-Bildersuche von GPC verwenden.

Pro Spiel und Bildkategorie kann nur ein Bild angezeigt werden.

## 2.7 Handbücher hinzufügen

Das PDF-Handbuch des Spiels direkt in den rechten Bildbereich ziehen. GPC erstellt automatisch ein Bild der Titelseite.

---

# 3. Wichtige Hinweise

- **MAME und Softlist:** Einrichtung und Standardbildtypen unterscheiden sich von anderen Plattformen. Bitte die jeweiligen Verfahren verwenden.
- **MAME-Datenbank:** Vor dem ROM-Scan **MAME.xml analysieren** ausführen. Eine vom MAME-Programm erzeugte XML-Datei auswählen oder die Datenbank direkt über MAME erstellen lassen. Die zwei weiteren Quellen können leer bleiben, falls sie fehlen; dann stehen Spieltyp und Sprache nicht zur Verfügung.
- **Externe MAME-Informationen:** `mameinfo.dat`, `history.xml` und `command.dat` können eingerichtet werden. Vorhandene Informationen zum ausgewählten Spiel erscheinen rechts.
- **Softlist:** Die erste Ebene erstellt nur eine Spielkategorie. Innerhalb dieser Kategorie muss vor dem Scan eine Plattform erstellt werden. Die zugehörige XML-Datei vorher in den Ordner `hash` des MAME-Verzeichnisses legen.
- **Disc-Images und externe Tools:** In den Emulatoreinstellungen lassen sich Disc-Images laden, beim Beenden aushängen und Programme zur Joystick-zu-Tastatur-Zuordnung festlegen.
- **Stapelbearbeitung:** Mehrere Spiele markieren und rechts klicken, um Typ, Sprache, Firma, 18+, Emulator, Medientyp, Durchgespielt-Status und klassische Serie gemeinsam zu ändern.
- **QuickPlay-Daten importieren:** Von QuickPlay exportierte INI-Dateien importieren und vorhandene Textdaten weiterverwenden.
- **Plattform umbenennen:** Plattform als ZIP exportieren, im Standardbaum per Rechtsklick das ZIP auswählen und den neuen Namen eingeben. Erst nach Prüfung der neuen Plattform die alte löschen.
- **Datenfelder verwalten:** Unter **Systemeinstellungen und Verwaltung → Datenmodus-Elementverwaltung** Felder ein- oder ausblenden und sortieren.
- **Sichern und Wiederherstellen:** Regelmäßige Sicherungen schützen die Sammlung vor Datenfehlern und unerwarteten Ereignissen.

---

# 4. Besondere Funktionen

## 4.1 Mehrsprachigkeit

GPC unterstützt traditionelles und vereinfachtes Chinesisch, Englisch, Japanisch, Koreanisch, Französisch, Deutsch, Spanisch, Portugiesisch und Italienisch. Unter **Systemeinstellungen und Verwaltung → Oberflächensprache** ändern und GPC neu starten.

## 4.2 Gruppen

Im Datenmodus mindestens zwei Spiele auswählen, um sie zu gruppieren. Dies eignet sich für mehrere Dateien oder Sprachversionen desselben Spiels. MAME und Softlist können Gruppen nach dem Scan automatisch erstellen. Standardmäßig wird nur der Gruppencontainer angezeigt; **Gruppe erweitern** zeigt die einzelnen Spiele.

## 4.3 Text schnell kopieren

Ohne Bearbeitungsmodus `Alt` gedrückt halten und einen Text in der Datenliste rechts anklicken. Bei Dateipfaden wird nur der Dateiname, nicht der vollständige Pfad kopiert.

## 4.4 Spielname und Übersetzung tauschen

Englische Titel erleichtern meist die Suche nach Online-Informationen und Bildern. Andere Namen können im Feld **Übersetzung** gespeichert werden.

1. **Automatisch nach Spiels Sprache:** Weicht die Spiels Sprache von der Zielsprache unter **Spielnamenverwaltung und KI-Einstellungen** ab, werden Titel und Übersetzung automatisch vertauscht.
2. **Erzwungener Tausch:** Titel und Übersetzung unabhängig von der Spiels Sprache tauschen.

## 4.5 KI-Übersetzung von Spieletiteln

GPC kann Titel automatisch übersetzen. Weicht die Spiels Sprache von der eingestellten Zielsprache ab, per Rechtsklick **Übersetzung suchen** wählen. Zuvor Modell und API-Schlüssel für Gemini, Groq oder OpenRouter konfigurieren; ein Dienst genügt. Die Zielsprache richtet sich nach der Spiels Sprache in der Liste. API-Schlüssel werden mit Windows DPAPI verschlüsselt und nicht im Klartext gespeichert.

## 4.6 Spiel-Screenshot

Während des Spiels `Ctrl + Alt + C` drücken. GPC öffnet das Bild mit dem unter **Einstellungen für Bild- und Handbuchprogramme** festgelegten Bildbetrachter. Screenshots können auch direkt im Title- oder Screenshot-Ordner des Spiels gespeichert werden; ZIP-Bildarchive werden dabei nicht unterstützt.

## 4.7 Screenshot-Übersetzung

Mit `Ctrl + Alt + T` den Spielbildschirm aufnehmen und Text übersetzen. Die Spiels Sprache muss von der Zielsprache abweichen; außerdem müssen ein Gemini-Modell und API-Schlüssel eingerichtet sein. Im unteren Bereich der Plattformkonfiguration lässt sich die Referenzgröße des übersetzten Textes einstellen.

## 4.8 Spielzeit

Von GPC gestartete Spiele werden automatisch zeitlich erfasst. Die Zeit eines Gruppencontainers ist die Summe der Spielzeiten aller enthaltenen Spiele.

## 4.9 Spiele mit mehreren Startprozessen verfolgen

Manche Emulatoren und Windows-Spiele starten zunächst einen Launcher statt des eigentlichen Spielprozesses oder -fensters. Dadurch können Nachverfolgung, Screenshots und Spielzeitmessung beeinträchtigt werden. Im Windows-Task-Manager den tatsächlichen Spielfensternamen ermitteln und einen eindeutigen Teil notieren.

**Emulatorspiele:** In den Emulatoreinstellungen **Emulator-Programm ist Launcher** aktivieren, den Namen unter **Tatsächlicher Emulatorfenstername** eintragen und speichern.

**Windows-Spiele:** In den Spielnotizen `WndName="{Fenstername}"` eintragen.

## 4.10 Benutzeroberfläche erzwingen

Bei fehlerhaften Tracking-Einstellungen oder Systemproblemen erscheint das GPC-Hauptfenster nach Spielende möglicherweise nicht automatisch. Im Windows-Infobereich das GPC-Symbol rechts anklicken und **UI erzwingen** wählen. Wird dies während des Spiels verwendet, kann GPC für dieses Spiel keine Screenshots, Screenshot-Übersetzungen oder Spielzeitmessungen mehr durchführen.

## 4.11 Plattform-Basisdaten erstellen

MAME und Softlist enthalten bereits grundlegende Spieldaten, andere Plattformen nicht. Nach der Bearbeitung **Plattform-Basisdaten erstellen** verwenden. Nach dem Leeren der Plattform können die Daten beim erneuten Scan einschließlich Gruppeneinstellungen wiederhergestellt werden.

## 4.12 Integritätsprüfung der Spieldaten

Beim Hinzufügen, Bearbeiten oder Löschen können Datenfehler entstehen. Diese Funktion prüft die Integrität und versucht, einige erkennbare Fehler zu reparieren.

## 4.13 Plattformübergreifend ähnliche Spiele suchen

Spiel rechts anklicken und **Plattformübergreifend ähnliche Spiele suchen** wählen. GPC wechselt zu **Alle Spiele** und sucht mit den Stichwörtern des ursprünglichen Spiels.

## 4.14 Zur ursprünglichen Plattform zurückkehren

Unter **Alle Spiele** ein Spiel rechts anklicken und **Zur Plattform XX zurückkehren** wählen.

## 4.15 Statistiken

Die Statistiken umfassen **Gesamtübersicht**, **Statistiken zu Bildern und Handbüchern** sowie **Spielzeit Top 10**.

## 4.16 Bild-Vollständigkeitsanzeige

Sind alle benötigten Bildtypen vorhanden, kann hinter dem Dateinamen ein grüner Kreis erscheinen. Aktivieren unter **Einstellungen für Bild- und Handbuchprogramme**. Nicht gewünschte Typen wie 3D-Verpackungsbilder oder Werbebilder können von der Vollständigkeitsberechnung ausgeschlossen werden.

## 4.17 Spielmedientyp

Das Feld **Spielmedientyp** bietet zusätzlich zur Standardoption vier weitere Auswahlmöglichkeiten. Wählen Sie den tatsächlichen Medientyp Ihrer Sammlung. Die Einstellung beeinflusst die rechts im Datenmodus angezeigten Bildtypen, die Vollständigkeitsanzeige und zugehörige Statistiken.

---

# 5. Feedback und Support

Bei Problemen oder Vorschlägen **Hilfe → Feedback und Support** öffnen und den passenden Punkt auswählen. GPC wird derzeit hauptsächlich von einer Einzelperson entwickelt und gepflegt; Antworten und Umsetzungen können daher Zeit benötigen. Erfahrene Benutzer sind herzlich eingeladen, an Diskussionen teilzunehmen und anderen zu helfen.

Vielen Dank für Ihre Unterstützung und Ihr Feedback zu GamePowerCenter!
