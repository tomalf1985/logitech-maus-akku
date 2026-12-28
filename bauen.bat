@echo off
cd /d "%~dp0"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /target:winexe /optimize+ /win32manifest:MausAkku.manifest /out:MausAkku.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll MausAkku.cs
if errorlevel 1 (echo Fehler beim Bauen. Laeuft MausAkku noch? Dann zuerst beenden.) else (echo MausAkku.exe ist fertig.)
if not "%1"=="/still" pause
