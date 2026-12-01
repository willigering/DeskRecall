# Desk Control

Manager für virtuelle Desktops unter Windows 11. Wechsle zwischen deinen Arbeitsflächen, verschiebe Fenster von Hand oder verteile alle offenen Fenster mit einem Klick nach deinem Profil.

[Projektseite auf GeringDigital](https://geringdigital.de/deskcontrol/) · [Aktuelle Version herunterladen](https://github.com/willigering/DeskRecall/releases/latest)

![Desk Control](assets/DeskControl-256.png)

## Fenster verteilen

1. Öffne deine Programme und ordne ihre Fenster auf den gewünschten Desktops an. Du kannst die Fenster im Widget zwischen den Desktop-Karten ziehen.
2. Wähle **Profil speichern** und gib der Anordnung einen Namen, etwa „Arbeit“.
3. Öffne deine Programme bei Bedarf. Wähle im Widget das Profil und klicke auf **Fenster verteilen**. Bereits geöffnete Fenster werden den passenden Desktops zugeordnet. Desk Control öffnet und schließt dabei keine Programme.

Unter **Einstellungen → Fensterverteilung** gibt es eine Vorschau. Sind die Fenster desselben Programms im Profil auf mehrere Desktops verteilt, helfen Fenstertitel beim Zuordnen. Bei Bedarf kannst du unter **Programmregeln** einen Ziel-Desktop für ein Programm oder einen bestimmten Fenstertitel vorgeben. Diese Regeln haben Vorrang vor dem Profil.

## Neue Fenster automatisch zuordnen

Aktiviere unter **Einstellungen → Fensterverteilung** die Option **Neue Fenster nach aktivem Profil zuordnen** und wähle ein benanntes Profil. Solange Desk Control läuft, kann Windows ein selbst geöffnetes Fenster kurz auf dem aktuellen Desktop anzeigen, bevor Desk Control es verschiebt.

Für einzelne Programme lässt sich dieselbe Zuordnung unabhängig vom aktiven Profil als Regel konfigurieren. Über **Programm zuordnen …** im Kontextmenü einer Desktop-Karte kannst du diese Regel direkt anlegen.

## Download und vorhandene Profile

- Wenn du DeskRecall bereits nutzt, findest du das Update unter **Einstellungen → Allgemein → Jetzt suchen**. Die App installiert es nach deiner Bestätigung.
- Das portable Archiv enthält die .NET-Laufzeit. Entpacke es und starte `DeskRecall.exe`.
- Das kleinere ZIP benötigt die [.NET 10 Desktop Runtime x64](https://dotnet.microsoft.com/download/dotnet/10.0).
- Der EXE- und Datenordnername bleiben mit DeskRecall kompatibel. Desk Control liest bestehende Profile und Einstellungen. Die regulären Daten liegen unter `%LOCALAPPDATA%\DeskRecall`. Mit `portable.flag` liegen sie im Unterordner `Daten` neben der EXE.
- Desk Control startet mit Windows (Einstellungen → Allgemein → „Mit Windows starten“). Der Eintrag liegt unter `HKCU\…\Run`, braucht keine Administratorrechte und passt sich bei verschobener EXE automatisch an.

Desk Control benötigt keine Administratorrechte. Wenn die virtuelle Desktop-Schnittstelle nach einem Windows-Update eingeschränkt ist, meldet die App das unter **Einstellungen → Diagnose**. Dort siehst du auch, welche Fenster zuletzt verteilt werden konnten.

Die Daten bleiben lokal. Die optionale Update-Suche nutzt die öffentlichen GitHub-Releases. Lizenz und Hinweise zu Komponenten von Dritten stehen in `LICENSE` und `THIRD-PARTY-NOTICES.md`.

© 2026 Willi Gering, Gering Digital
