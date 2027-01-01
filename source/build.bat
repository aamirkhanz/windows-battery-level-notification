@echo off
rem Optional: rebuilds the app with the C# compiler included in Windows.
rem Exit the running app first (right-click its tray icon, Exit).
cd /d "%~dp0"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /win32icon:app.ico /out:BatteryLevelNotification.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll BatteryLevelNotification.cs
if errorlevel 1 (echo Build failed.) else (echo Done. Open BatteryLevelNotification.exe)
pause
