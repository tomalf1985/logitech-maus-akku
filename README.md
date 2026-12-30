# Logitech Maus-Akku

Zeigt unter Windows 11 den Akkustand einer kabellosen Logitech-Maus links in der Taskleiste an.

- Der Wert wird jede Minute direkt von der Maus gelesen, G HUB ist nicht nötig.
- Ein Klick auf die Anzeige öffnet das Menü mit der Farbauswahl: Schwarz, Rot, Gelb, Blau oder Pink.
- Beim Laden leuchtet die Anzeige hell und daneben pulsiert ein Blitz in Regenbogenfarben. Sonst ist sie abgedunkelt.
- Ab 20 % wird sie rot und ist dann immer hell.
- Bei Vollbild (Spiele, Videos) blendet sie sich aus.
- Schläft die Maus, bleibt der letzte Wert stehen. Der Hinweistext zeigt dann, von wann er ist.

Getestet mit der **G502 X PLUS**. Andere Logitech-Mäuse mit HID++ 2.0 können funktionieren, sind aber nicht getestet.

## Einrichten

1. `bauen.bat` ausführen. Das erzeugt `MausAkku.exe` mit dem Compiler, der in Windows schon enthalten ist.
2. `MausAkku.exe` starten.
3. Auf die Anzeige klicken und **Mit Windows starten** wählen.

Wird der Ordner später verschoben, Schritt 2 und 3 wiederholen.

`MausAkku.exe --test | more` gibt den Akkustand einmal als Text aus.

## Dateien

| Datei | Aufgabe |
|---|---|
| `MausAkku.cs` | das ganze Programm |
| `MausAkku.manifest` | Windows-Kennung, damit das Feld in der Taskleiste angezeigt wird |
| `bauen.bat` | erzeugt `MausAkku.exe` |
| `maus-farbe.txt` | gewählte Farbe, wird automatisch angelegt |

## Zusammen mit der A50-Anzeige

Die Anzeige lässt links Platz für den Akkustand aus [a50-ladestation](https://github.com/tomalf1985/a50-ladestation). Solange keine eigene Farbe gewählt ist, übernimmt sie deren Farbe, wenn das Projekt unter `Dokumente\A50astro` liegt.

## Entfernen

Im Menü den Haken bei **Mit Windows starten** entfernen, **Beenden** wählen und den Ordner löschen.

## Hinweise

Inoffizielles Projekt, nicht mit Logitech verbunden.
