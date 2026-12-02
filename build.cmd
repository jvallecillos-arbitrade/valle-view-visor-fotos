@echo off
rem Compila ValleView.exe con el compilador de .NET Framework que ya trae Windows
setlocal
cd /d "%~dp0"
set FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
if not exist bin mkdir bin
if not exist app.ico (
  "%FW%\csc.exe" /nologo /out:bin\MakeIcon.exe /r:System.Drawing.dll tools\MakeIcon.cs || exit /b 1
  bin\MakeIcon.exe app.ico || exit /b 1
)
"%FW%\csc.exe" /nologo /target:winexe /optimize+ /codepage:65001 /nowarn:1690 ^
  /out:bin\ValleView.exe /win32icon:app.ico /win32manifest:app.manifest ^
  /resource:app.ico,VisorFotos.app.ico ^
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll ^
  /r:Microsoft.VisualBasic.dll /r:System.Xaml.dll ^
  /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /r:System.Web.Extensions.dll /r:System.Xml.dll /r:System.Xml.Linq.dll ^
  /r:"%FW%\WPF\PresentationCore.dll" /r:"%FW%\WPF\WindowsBase.dll" ^
  src\*.cs || exit /b 1
echo OK: bin\ValleView.exe
