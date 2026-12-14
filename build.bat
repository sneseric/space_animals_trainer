@echo off
rem Builds bin\space_animals_trainer.exe with the C# compiler built into Windows. No SDK needed.
set "CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" (echo csc.exe not found at %CSC% & exit /b 1)
if not exist "%~dp0bin" mkdir "%~dp0bin"
"%CSC%" /nologo /target:winexe /platform:x64 /optimize+ /out:"%~dp0bin\space_animals_trainer.exe" /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll "%~dp0space_animals_trainer.cs"
if errorlevel 1 (echo BUILD FAILED & exit /b 1)
echo Built %~dp0bin\space_animals_trainer.exe
