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
