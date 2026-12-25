@echo off
cd /d "%~dp0"
if not exist bin mkdir bin
rem Google login: client ID and secret of the registered app, embedded at build time
set GOOGLE=
if defined GOOGLE_CLIENT_ID (
  >bin\google.txt echo %GOOGLE_CLIENT_ID%
  >>bin\google.txt echo %GOOGLE_CLIENT_SECRET%
  set GOOGLE=/resource:bin\google.txt,google.txt
)
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /optimize /target:winexe /win32manifest:src\app.manifest /win32icon:src\app.ico /out:bin\WatchApp.exe /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Xml.dll /r:System.Web.Extensions.dll /r:System.Security.dll %GOOGLE% src\*.cs
set RESULT=%ERRORLEVEL%
if "%RESULT%"=="0" (echo BUILD OK: bin\WatchApp.exe) else (echo BUILD FAILED)
if not "%1"=="ci" pause
exit /b %RESULT%
