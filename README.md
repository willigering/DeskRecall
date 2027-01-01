# Desk Control

Manager für virtuelle Desktops unter Windows 11. Wechsle zwischen deinen Arbeitsflächen, verschiebe Fenster von Hand oder verteile alle offenen Fenster mit einem Klick nach deinem Profil.

[Projektseite auf GeringDigital](https://geringdigital.de/deskcontrol/) · [Aktuelle Version herunterladen](https://github.com/willigering/DeskRecall/releases/latest)

![Desk Control](assets/DeskControl-256.png)

## Fenster verteilen

1. Öffne deine Programme und ordne ihre Fenster auf den gewünschten Desktops an. Du kannst die Fenster im Widget zwischen den Desktop-Karten ziehen.
2. Wähle **Profil speichern** und gib der Anordnung einen Namen, etwa „Arbeit“.
3. Öffne deine Programme bei Bedarf. Wähle im Widget das Profil und klicke auf **Fenster verteilen**. Bereits geöffnete Fenster werden den passenden Desktops zugeordnet. Desk Control öffnet und schließt dabei keine Programme.

Unter **Einstellungen → Fensterverteilung** gibt es eine Vorschau. Sind die Fenster desselben Programms im Profil auf mehrere Desktops verteilt, helfen Fenstertitel beim Zuordnen. Bei Bedarf kannst du unter **Programmregeln** einen Ziel-Desktop für ein Programm oder einen bestimmten Fenstertitel vorgeben. Diese Regeln haben Vorrang vor dem Profil.

## Programme per + starten (neu in 2.4, erweitert in 2.4.1 und 2.4.2)

Jede Desktop-Karte hat oben ein **+**. Der frühere Link „+ Programm hinzufügen“ ist darin aufgegangen.

Ein Klick auf **+** öffnet **Programme für …** mit dem Bereich **Häufig geöffnet**: bis zu sechs Programme, die auf diesem Desktop am häufigsten neu geöffnet wurden. Solange noch wenig gezählt wurde, füllt Desk Control die Liste auf: mit Programmen aus dem aktiven Profil und den Programmregeln, dann mit häufig geöffneten Programmen der anderen Desktops, gerade offenen Programmen und dem lokalen Windows-Startverlauf (nur gelesen). Beim Profil „Standard“ zählt die zuletzt gespeicherte Sitzung. Ist gar nichts davon vorhanden, stehen dort direkt installierte Programme.

- Ein Klick auf ein Programm startet es und legt sein neues Fenster auf diesen Desktop. Andere offene Fenster bleiben, wo sie sind.
- Ist es dort schon offen, steht **offen** daneben, und der Klick wechselt zum Fenster.
- **Alle starten** öffnet nur die fehlenden Programme aus Profil und Regeln dieses Desktops und erscheint nur, wenn dort noch etwas fehlt.
- **Weitere Programme** zeigt die übrigen Programme aus Profil und Regeln sowie die installierten Programme, mit Suchfeld. **Zuordnen** heftet ein Programm an diesen Desktop, so wie früher „+ Programm hinzufügen“. **Durchsuchen und zuordnen …** wählt eine .exe- oder .lnk-Datei. **Zurück** führt zur kurzen Liste.

Gezählt wird nur lokal im Datenordner von Desk Control: Programmkennung, Desktop, Anzahl und letzte Nutzung, keine Fenstertitel. Von allein startet nichts. Manche Programme erlauben nur ein Fenster. Läuft so ein Programm schon auf einem anderen Desktop, bleibt es dort, und die Liste zeigt einen Hinweis.

## Neue Fenster automatisch zuordnen

Aktiviere unter **Einstellungen → Fensterverteilung** die Option **Neue Fenster nach aktivem Profil zuordnen** und wähle ein benanntes Profil. Solange Desk Control läuft, kann Windows ein selbst geöffnetes Fenster kurz auf dem aktuellen Desktop anzeigen, bevor Desk Control es verschiebt.

Für einzelne Programme lässt sich dieselbe Zuordnung unabhängig vom aktiven Profil als Regel konfigurieren. Über **Programm zuordnen …** im Kontextmenü einer Desktop-Karte kannst du diese Regel direkt anlegen.

## Dateien umwandeln (neu in 2.1, Mittelklick seit 2.4.3)

Die Umwandlung aus dem früheren Programm **Convy** ist jetzt in Desk Control eingebaut. Du brauchst also nur noch ein Programm im Hintergrund und ein Symbol im Infobereich.

1. Halte die linke Maustaste etwa eine halbe Sekunde auf einer Datei im Explorer oder auf dem Desktop gedrückt. Ein kurzer Klick und das normale Ziehen funktionieren weiter wie gewohnt. Alternativ öffnet ein Mittelklick (Klick mit dem Mausrad) auf eine Datei im Explorer oder auf dem Desktop dasselbe Menü. Liegt keine umwandelbare Datei unter dem Zeiger, bleibt der Mittelklick normal, und in anderen Programmen wie dem Browser ändert sich nichts.
2. Rund um die Datei erscheinen Kacheln im Desk-Control-Design: **Video**, **Audio** und **Bild** – aber nur die, die zur Datei passen. Bei einem Video kannst du zum Beispiel das Video umwandeln, die Tonspur speichern oder ein Einzelbild exportieren (mit Bildvorschau zum Auswählen der Stelle).
3. Fahre mit der Maus über eine Kachel. Die Formate (z. B. MP3, WAV, FLAC, MP4, MP4 H.265, WebM, GIF, PNG, JPG, WebP) und die Profile wie „Hohe Qualität“, „Kleine Datei“ oder „Sehr klein“ klappen aus. Jedes Profil zeigt die geschätzte Größe und – falls reduziert – Auflösung oder Bitrate.
4. Ein Klick auf ein Profil startet die Umwandlung. Das Original bleibt immer erhalten. Bei längeren Umwandlungen zeigt eine kleine Karte unten rechts den Fortschritt mit **Abbrechen**. Am Ende kommt nur ein kurzer Ton, keine Windows-Benachrichtigung.

Esc oder ein Klick daneben schließt das Menü. Alternativ gibt es im Explorer den Rechtsklick-Eintrag **Mit Desk Control umwandeln** (unter Windows 11 unter „Weitere Optionen anzeigen“) und im Menü des Infobereich-Symbols **Datei umwandeln …** sowie **Umwandeln pausieren**.

Unter **Einstellungen → Umwandeln** stellst du Haltezeit, Speicherort („Neben dem Original“, „Jedes Mal fragen (Speichern als …)“ oder ein fester Ordner), Dateinamen-Vermerk, Fortschrittskarte, Ton, den Rechtsklick-Eintrag und den Mittelklick ein. Der Mittelklick ist standardmäßig eingeschaltet. Waren Einstellungen aus Convy vorhanden, übernimmt Desk Control sie beim ersten Start einmalig.

- **Bilder** werden direkt umgewandelt, ohne Zusatzprogramm.
- **Video und Audio** brauchen FFmpeg. Desk Control lädt es nur auf deinen Wunsch von [BtbN/FFmpeg-Builds](https://github.com/BtbN/FFmpeg-Builds) (ca. 150 MB) in den Datenordner. Ein vorhandenes FFmpeg (selbst gewählt, neben der EXE, aus Convy, im PATH oder in bekannten Ordnern) wird automatisch benutzt, aber nur, wenn es sich als echtes FFmpeg ausweist. Unter Einstellungen → Umwandeln zeigen „FFmpeg herunterladen“, „ffmpeg.exe auswählen“ und „Zurücksetzen“ den Zustand und lassen FFmpeg einrichten. FFmpeg ist nicht im Download enthalten. Fehlt dem gefundenen FFmpeg ein Encoder, etwa libx264, weicht Desk Control auf einen vorhandenen Encoder aus. Wenn das nicht geht, nennt die Fehlermeldung Version und Pfad des gefundenen FFmpeg.
- **PDF ist noch nicht enthalten.** PDF-Dateien öffnen kein Umwandeln-Menü.
- Wenn du Convy bisher zusätzlich laufen hattest, kannst du es beenden und aus dem Autostart nehmen.

![Umwandeln-Menü](docs/screenshots/01-umwandeln-audio.png)

## Widget und Taskleiste

Standardmäßig sitzt Desk Control **in der Taskleiste**: links neben dem Infobereich zeigt eine kleine Leiste die Desktops als Nummern (1 2 3 4 …), der aktive ist hervorgehoben. Ein Klick auf eine Nummer wechselt den Desktop, der Pfeil am Ende zeigt oder versteckt das Widget. Das Symbol im Infobereich bleibt. Wer das Widget lieber dauerhaft am Rand haben möchte, stellt unter **Einstellungen → Allgemein → Platz von Desk Control** auf **Widget am Rand** um.

Das Widget hat drei Größen:

- **Logo:** Ein Klick auf das Logo springt direkt zwischen nur Logo und aufgeklappt, ohne Zwischenschritt.
- **Leiste:** Der Pfeil im Kopf und ein Doppelklick auf die Titelleiste wechseln zwischen aufgeklappt und Leiste.

## Download und vorhandene Profile

- Wenn du DeskRecall bereits nutzt, findest du das Update unter **Einstellungen → Allgemein → Jetzt suchen**. Die App installiert es nach deiner Bestätigung.
- Das portable Archiv enthält die .NET-Laufzeit. Entpacke es und starte `DeskRecall.exe`.
- Das kleinere ZIP benötigt die [.NET 10 Desktop Runtime x64](https://dotnet.microsoft.com/download/dotnet/10.0).
- Der EXE- und Datenordnername bleiben mit DeskRecall kompatibel. Desk Control liest bestehende Profile und Einstellungen. Die regulären Daten liegen unter `%LOCALAPPDATA%\DeskRecall`. Mit `portable.flag` liegen sie im Unterordner `Daten` neben der EXE.
- Desk Control startet mit Windows (Einstellungen → Allgemein → „Mit Windows starten“). Der Eintrag liegt unter `HKCU\…\Run`, braucht keine Administratorrechte und passt sich bei verschobener EXE automatisch an.

Desk Control benötigt keine Administratorrechte. Wenn die virtuelle Desktop-Schnittstelle nach einem Windows-Update eingeschränkt ist, meldet die App das unter **Einstellungen → Diagnose**. Dort siehst du auch, welche Fenster zuletzt verteilt werden konnten.

Die Daten bleiben lokal. Die optionale Update-Suche nutzt die öffentlichen GitHub-Releases. Netzwerkzugriff für das Umwandeln gibt es nur, wenn du FFmpeg herunterladen lässt. Lizenz und Hinweise zu Komponenten von Dritten stehen in `LICENSE` und `THIRD-PARTY-NOTICES.md`.

© 2026 Willi Gering, Gering Digital
