# SkyControl AI

Eigenständige Windows-x64-Anwendung auf Basis von .NET 8 und Windows Forms.

## Build und Tests

Mit .NET SDK 8.0.420 im Projektordner PowerShell öffnen und `./Build.ps1` ausführen.
Die Anwendung liegt unter `Desktop/bin/Release/net8.0-windows/SkyControlAI.exe`.
Für diese Entwicklungsfassung ist die .NET 8 Desktop Runtime erforderlich. Für
Simulatorbetrieb die x64-SimConnect.dll aus dem MSFS-2024-SDK in den Ordner
der EXE kopieren und in MSFS 2024 einen Flug laden.

## Entwicklungsstand

Manuelle Flugplaneingabe, SimBrief-Abruf per Navigraph-Alias, Anzeige der Windows-
Audiogerätezahl und native SimConnect-Anbindung für Position und Höhe. Der
Simulator-Client versucht nach Verbindungsverlust erneut zu verbinden.

Die automatisierten Tests prüfen Flugplanvalidierung, SimBrief-XML und die
Dekodierung von SimConnect-Paketen. Für SimBrief ist außerdem ein erfolgreicher
Abruf eines echten OFP zu prüfen. Für SimConnect sind echte Live-Daten und ein
Wiederverbindungstest erforderlich. Der Mikrofontest bietet eine Auswahl für Aufnahme- und Wiedergabegerät und hält die Aufnahme nur im
Arbeitsspeicher. Zum Prüfen die Sprechtaste halten, loslassen und die Aufnahme anhören. Der Installer und die übrigen ATC-Funktionen stehen aus.

## Simulator-PTT und lokale Spracherkennung

In SkyControl **Taste zuweisen** oder **Joystick zuweisen** auswählen und die gewünschte Eingabe drücken. Mit **PTT in MSFS** reagiert die App auf beide belegten Eingaben, solange MSFS 2024 im Vordergrund ist. Die Erkennung startet beim Loslassen. Die Belegung steht in ptt-settings.json neben der EXE. Der Joystick-Eingang unterstützt die ersten 32 über Windows sichtbaren Tasten pro Gerät. Für den Mikrofontest steht **Lokal transkribieren** zur Verfügung.

Für einen Build aus einer neuen Projektkopie das mehrsprachige Whisper-Tiny-Modell
aus dem Repository ggerganov/whisper.cpp nach `models/ggml-tiny.bin` legen.
Der erwartete SHA-256-Wert ist
`BE07E048E1E599AD46341C8D2A135645097A538221678B7ACDD1B1919C6E1B21`.
Der Build kopiert das vorhandene Modell in den Ausgabeordner.

## Gestaltungs- und Realismusziel

SkyControl verwendet eine eigenständige Science-Fiction-Cockpitgestaltung.
Navigation und Funk zeigen echte Simulatordaten und verfügbare Aktionen.
Das lokale Kernsystem bleibt kostenlos. Konkurrenzprodukte dienen zur Recherche
von Arbeitsabläufen. Texte, Gestaltung und Implementierung bleiben eigenständig.
Für Funkqualität zählen Aussprache, Timing, richtige Funkstelle und passende
Freigaben. Modell und Funkfilter lassen sich im Menü vergleichen.

## Kabine und Crew
Die Seite **Kabine und Crew** startet das Boarding (nur im Stand am Abflughafen mit geladenem Flugplan)
und lässt Purserin und Erster Offizier selbstständig ansagen: Türen, Begrüßung, Sicherheit, Start,
Reiseflug mit Restdistanz und Flugzeit, Anflug, Callouts bei 10 000, 1 000 und 500 Fuß sowie die Ankunft.
Sprache (Deutsch oder English), Passagierzahl und Boarding-Dauer sind einstellbar. Die Ansagen nutzen die
vorhandenen lokalen Stimmen und die Ausgabe unter Audio und PTT. Die Logik liegt in `Core/CabinCrew.cs` und ist getestet.
V1, Rotate und Positive Rate fehlen noch, weil dafür weitere SimConnect-Daten nötig sind.
Das Aussehen der Oberfläche (Neon-Cockpit-Gestaltung) ist in `DeskTheme.cs`, `CockpitGraphics.cs` und `HoloControls.cs` gebündelt.

## ATC-Initiative und Copilot-Automatik
**ATC meldet sich selbst** (Einstellungen, Standard: an). Der ATC wartet kurz, ob Pilot oder Copilot selbst rufen, und gibt sonst von sich aus
Informationen und Anweisungen: Wind und Piste am Stand, Pushback, Rollanweisung zur Piste, Rollhalt, Radarkontakt nach dem Start,
Sinkflugfreigabe, Anflugkontakt, erwartete Piste, Landefreigabe (auch nach einem Durchstart erneut) und Pistenverlassen.
Er nennt nur Daten, die der Simulator liefert (Wind, Piste, Höhe, Distanz), und erfindet keine Frequenzen.
Ausgeschaltet bleibt das bisherige Verhalten: Der ATC fordert den Piloten nur zum Rufen auf.

**Copilot erledigt Funk und Lichter selbst** (Einstellungen, Standard: an). Der Copilot ruft zur passenden Zeit, mit Reaktionszeit und Abstand
zwischen den Rufen: Abflugwetter, IFR-Freigabe samt Readback (oder VFR-Abflug mit Richtung), Pushback erst nach dem Boarding, Rollen,
Erstkontakt, Zielwetter, Sinkflug, Anflug, Final und Pistenverlassen. Dazu schaltet er bei Phasenwechseln
Navigations-, Beacon-, Roll-, Strobe- und Landelicht (Landelicht unter 10 000 ft). Manuelle Änderungen dazwischen bleiben stehen.
Die Logik liegt in `Core/CopilotAutomation.cs`, `Core/CopilotLights.cs` und `FlightOperations.TakeInitiative` und ist getestet (`Tests/AtcInitiativeTests.cs`).
Noch nicht enthalten: automatisches Abstimmen der COM-Frequenzen (dafür fehlen Frequenzdaten), Verkehrshinweise und Multiplayer.

## Aktuelle Vorschau

Unter **Einstellungen** lassen sich Kabinencrew, Ansagensprache und automatischer
Streckenfunk einstellen. Auf der Flugkarte zoomt das Mausrad und die linke
Maustaste verschiebt die Ansicht. Der simulierte Lotse gibt auch ohne
eingehenden Funkspruch phasenabhängige Hinweise. COM1, COM2 und ausgewählte
Außenlichter zeigen die Rückmeldung aus dem Simulator.

Für die vollständige Testsuite werden die lokalen Dateien
`Data/airports.csv` und `Data/runways.csv` benötigt. Für die Karte kommen die
Natural-Earth-GeoJSON-Dateien in denselben Ordner. Modelle, Kartendaten,
SimConnect.dll, Build-Ausgaben und lokale Profile werden separat bereitgestellt.

Rollhalt und Startbereitschaft bestätigt der Pilot in der Funkzentrale. Die Startfreigabe folgt erst nach der Startbereitschaftsmeldung nahe der zugewiesenen Piste im Stand.

## ATIS und Stationsfrequenzen

Die Funkzentrale liest aus dem METAR eine simulierte ATIS-Ansage vor und
zeigt das Original daneben im Funkverlauf. Der Info-Buchstabe ist lokal
synthetisiert. Die Ansage gibt keine offizielle Flughafen-ATIS wieder.

Für Stationsfrequenzen `airport-frequencies.csv` von
https://ourairports.com/data/ in `Data/` ablegen. Die Funkgeräte-Seite zeigt
Stationen am Abflugplatz und Ziel. Nach bestätigtem IFR-Readback nennt
Delivery eine eindeutige Ground-Frequenz. Bei aktivem Copilot wird diese auf
COM1 Standby vorbereitet, sofern Funkdaten verfügbar sind. Den Wechsel
auf aktiv bestätigt der Pilot am Funkgerät.

## Checklisten, Callouts und Logbuch

Die Seite **Checklisten** liest allgemeine Simulations-Checklisten vor.
Ein Klick auf **Checked** bestätigt den aktuellen Punkt. V1 und VR werden
für den aktuellen Flug manuell aus den Flugzeugdaten übernommen. Der
Copilot nutzt die angezeigte Fluggeschwindigkeit und die bestätigte
Startfreigabe für diese beiden Rufe. Positive Rate und der Hinweis auf
hohe Sinkrate basieren auf den SimConnect-Flugdaten.

Die Landerate im Logbuch ist der zuletzt vor dem Bodenkontakt gemessene
Wert der Vertikalgeschwindigkeit in ft/min. Ohne frischen Messwert bleibt
das Feld leer. Ältere Einträge bleiben lesbar.

## Installation und manuelle Updates

Ein Self-contained-Windows-Build lässt sich mit
`Install-SkyControl.ps1 -Source <Publish-Ordner> -Destination "D:\SkyControl AI"`
installieren. Für ein Update das Skript mit dem neuen Publish-Ordner und
demselben Ziel ausführen. Programmversionen werden getrennt kopiert. Nach
erfolgreicher Prüfung zeigt die Startdatei auf die neue Kopie. `-ImportProfile`
übernimmt bei Bedarf vorhandene Einstellungen, PTT und Logbuch, solange
die entsprechenden Dateien im Ziel noch fehlen.

## Verkehr und Bodenservice

MSFS-Verkehrshinweise sind unter Einstellungen schaltbar und verwenden
nur die von SimConnect gelieferten Flugzeuge. Entfernung, relative Höhe
und Uhrzeigerposition beruhen auf der aktuellen Live-Position.

Catering, Betankung und Gepäck lassen sich am Abflugplatz unter
**Kabine und Crew** als zeitgesteuerte Simulationsabläufe starten. Während
ein Bodenservice oder Boarding läuft, warten ATC- und Copilot-Automatik
mit dem Pushback. Der Bodenservice verändert Simulatorbeladung und
Tankinhalt nicht.

## Flugkarte

Die Flugübersicht zeichnet die SimBrief-Strecke und GPS-Spur auf einer
lokalen Natural-Earth-Karte. Flughäfen und Pisten sowie Ortsnamen
lassen sich einzeln einblenden. Die Pisten erscheinen beim Hineinzoomen.
Ein Klick auf einen Flughafen lädt dessen METAR. Die Taste **Flugzeug**
zentriert die Karte auf die Live-Position.

Optionale Dateien unter `Data/` aus Natural Earth Vector v5.1.2 (Ordner
`geojson/`): `ne_50m_land.geojson`,
`ne_50m_admin_0_boundary_lines_land.geojson`, `ne_50m_lakes.geojson`
und `ne_50m_populated_places_simple.geojson`. Ohne die detailreicheren
Land- und Grenzdateien verwendet die Karte die vorhandenen 1:110m-Dateien.

Die aktuelle SimConnect-Abfrage liefert keine verlässliche Spieleridentität. Die Karte zeigt diesen Status und blendet gemischte Simulatorziele aus. Die separat schaltbaren Funkhinweise verwenden weiterhin die MSFS-Verkehrsdaten.


Mit **Vorfeldkarte** zoomt die Flugübersicht zum gewählten Flughafen oder
zum nächstgelegenen größeren Flughafen. Bei einer Live-Position am
Flughafen wird der Nahbereich um das Flugzeug geladen. Beschriftungen und
Standplatzpunkte erscheinen abhängig vom Zoom. Ein Klick auf einen
Standplatz zeigt Kennung und Koordinaten. Mit **Streckenkarte** geht es zurück.
Die Vorfeldgeometrie wird bei Bedarf aus OpenStreetMap geladen.


Die 2D-Grundkarte lädt sichtbare OpenStreetMap-Straßenkacheln und
zeichnet Flugroute und Vorfeld darüber. Beim Zoomen bleiben geladene
Kacheln sichtbar, während die nächste Auflösung lädt. Die Kacheln werden lokal im Programmordner
zwischengespeichert. Natural Earth bleibt als 2D-Grundlage verfügbar,
wenn Online-Kacheln fehlen.


Mit **Kartenfenster** lässt sich die Live-Karte neben dem Simulator
öffnen. **Im Vordergrund** hält das separate Fenster sichtbar.
**Flugzeug folgen** hält die Live-Position in der Mitte. Manuelles
Verschieben löst die Zentrierung. Beim Andocken bleiben Kartenausschnitt
und Ebenen erhalten.


In der **Vorfeldkarte** lässt sich ein Standplatz oder ein Ziel nahe einer
Piste wählen. **Rollweg anzeigen** berechnet einen Vorschlag über die
verbundenen OpenStreetMap-Rollwege im geladenen Ausschnitt. Dieser Pfad
ist keine Roll- oder Pistenfreigabe. Bei einer Datenlücke erscheint eine
Meldung anstelle einer geratenen Verbindung. **VATSIM-Piloten** zeigt
Rufzeichen und Höhen aus dem öffentlichen VATSIM-Feed in einer eigenen,
standardmäßig ausgeschalteten Ebene.

## Zweiter Bildschirm, Anflug-Überwachung und Landenote

**Zweiter Bildschirm** (Einstellungen, Standard: aus). Ein kleiner, schreibgeschützter Webserver zeigt auf einem zweiten Monitor am selben PC
Rufzeichen, Strecke, Flugphase, Höhe, Geschwindigkeit, Kurs, Steigrate, Boarding-Status und den Funkverkehr. Die Einstellungen zeigen den Link mit
einem zufälligen Zugriffs-Token; ohne Token antwortet der Server mit 403. Standardmäßig ist er nur auf diesem PC erreichbar (127.0.0.1).
Der Server erlaubt nur GET, nimmt keine Eingaben an und zeigt Funktext ausschließlich als Text an. Die Logik liegt in `Core/CompanionServer.cs`.

**Anflug-Überwachung.** Der Copilot meldet auffällige gemessene Sinkraten ab 1000 ft/min beim Durchfliegen von 1000 oder 450 ft über Grund. Fehlende Messwerte lösen keine Ansage aus.

**Landenote.** Das Logbuch bewertet die Landerate: bis 120 ft/min butterweich, bis 240 sanft, bis 360 fest, bis 600 hart, darüber sehr hart (`Core/LandingGrade.cs`).

Noch nicht enthalten: Funk auf Deutsch, Sprachqualität per Gehörtest, Multiplayer mit Sprache zwischen Spielern und freie Gespräche über ein Sprachmodell.
