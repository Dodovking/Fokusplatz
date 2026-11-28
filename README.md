# Fokusplatz

Windows-Programm, das Arbeitsumgebungen als **Arbeitsplätze** speichert: Programme, Dateien, Ordner, Webseiten und die Position ihrer Fenster. Ein Klick (oder ein Tastenkürzel) öffnet alles wieder und legt die Fenster dorthin, wo sie hingehören.

- Arbeitsplätze anlegen, benennen, mit Farbe/Symbol versehen, bearbeiten, duplizieren, löschen, sortieren
- Elemente: Programme (inkl. Store-Apps aus einer Liste), Dateien, Ordner, Webseiten (mehrere Adressen = Tabs in einem Fenster, Standard- oder bestimmter Browser)
- „Aus offenen Fenstern erstellen“: übernimmt die gerade offenen Fenster samt Position
- Fensteranordnung per Ziehen in einer Bildschirm-Skizze, Vorlagen (zwei nebeneinander, Haupt + Seite, drei Spalten, Raster, maximiert), mehrere Bildschirme mit Rückfall auf den Hauptbildschirm
- Positionen werden relativ zum Bildschirm gespeichert (übersteht Auflösungswechsel)
- Bereits offene Fenster werden wiederverwendet statt doppelt geöffnet
- Vorschau vor dem Start, Live-Status, verständliche Meldungen bei fehlenden Elementen mit Lösungen (automatisch suchen, neu wählen, überspringen, optional machen, entfernen); fehlende Elemente stoppen den Rest nicht
- Infobereich-Symbol mit Schnellstart, globale Tastenkürzel (z. B. `Strg+Alt+1`), Desktop-Verknüpfung pro Arbeitsplatz (`--starten "Name"`), Autostart
- Aktivitätsverlauf, Export/Import (JSON), hell/dunkel, Update-Knopf (GitHub-Releases, SHA-256 + Selbsttest)

## Installieren
PowerShell öffnen und einfügen:
```
irm https://raw.githubusercontent.com/Dodovking/Fokusplatz/main/install.ps1 | iex
```
Installiert nach `%LOCALAPPDATA%\Fokusplatz`, legt Verknüpfungen auf Desktop und im Startmenü an und startet das Programm. Derselbe Befehl aktualisiert auch.

Alternativ: https://github.com/Dodovking/Fokusplatz/releases/latest – `Fokusplatz.exe` herunterladen.

## Datenschutz
Gespeichert werden nur Namen, Pfade, Webadressen, Fensterpositionen und Einstellungen – lokal in `%APPDATA%\Fokusplatz` (`daten.json`, `aktivitaet.json`). Dateiinhalte werden nie gelesen. Einzige Internetverbindung: Update-Prüfung bei GitHub (abschaltbar).

## Aufbau
- `src/Fokusplatz.Core` – Modelle, Speicher, Layouts, Fensterzuordnung, Prüfungen (plattformunabhängig, getestet)
- `src/Fokusplatz.Gui` – WinForms-Oberfläche + Win32 (Startargumente: `--minimiert`, `--daten <ordner>`, `--design hell|dunkel`, `--starten <Name>`)
- `tests/Fokusplatz.Tests` – xUnit

## Bauen / Veröffentlichen
Neue Version: `<Version>` in `src/Fokusplatz.Gui/Fokusplatz.Gui.csproj` erhöhen, dann `tools/release.sh "Was ist neu"`.

```
dotnet test
dotnet publish src/Fokusplatz.Gui -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o artifacts/publish
```
