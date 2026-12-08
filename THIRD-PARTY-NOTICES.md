# Hinweise zu Komponenten Dritter

## VirtualDesktop (Markus Scholtes) – MIT-Lizenz

Die COM-Schnittstellendefinitionen für die internen virtuellen Desktops von Windows 11 (GUIDs und Methodenreihenfolge in `src/DeskRecall.Platform/VirtualDesktops/ComInterfaces.cs`) basieren auf https://github.com/MScholtes/VirtualDesktop.

```
MIT License

Copyright (c) 2017 Markus Scholtes

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## Microsoft.Extensions.DependencyInjection – MIT-Lizenz, © .NET Foundation and Contributors

## xUnit.net (nur Tests) – Apache-2.0, © .NET Foundation and Contributors

## SixLabors.ImageSharp 3.1 – Six Labors Split License 1.0 (für Open-Source-Projekte unter Apache-2.0), © Six Labors

Wird für die Bildumwandlung (Umwandeln → Bild) verwendet. Lizenztext: https://github.com/SixLabors/ImageSharp/blob/v3.1.12/LICENSE

## FFmpeg – nicht enthalten

Desk Control enthält kein FFmpeg. Für Video- und Audio-Umwandlungen lädt die App FFmpeg nur auf ausdrücklichen Wunsch von https://github.com/BtbN/FFmpeg-Builds herunter (GPL-Build) oder nutzt ein bereits vorhandenes ffmpeg.exe. FFmpeg ist ein Projekt von https://ffmpeg.org und steht unter LGPL/GPL.

## Convy (Willi Gering) – MIT-Lizenz

Die Umwandlungsfunktion stammt aus Convy 0.6.1 (https://github.com/willigering/Convy), © 2026 Willi Gering.
