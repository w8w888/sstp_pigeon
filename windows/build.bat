@echo off
rem Builds build\Pigeon.exe. Needs only what comes with Windows 10 or 11.
rem   build.bat         the app
rem   build.bat tests   the tests, which contact nothing outside this PC (see tests\check.bat)
rem   build.bat icon    makes app\pigeon.ico again from app\icon.svg
setlocal
pushd "%~dp0"
set "net=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319"
if not exist "%net%\csc.exe" set "net=%WINDIR%\Microsoft.NET\Framework\v4.0.30319"
if not exist "%net%\csc.exe" echo The C# compiler that comes with Windows wasn't found in %net%. & popd & exit /b 1
set csc="%net%\csc.exe" /nologo /codepage:65001 /optimize+ /warn:4 /platform:anycpu
set wpf=/lib:"%net%\WPF" /r:PresentationCore.dll /r:PresentationFramework.dll /r:WindowsBase.dll /r:UIAutomationTypes.dll /r:UIAutomationProvider.dll /r:System.Xaml.dll
set app=/r:System.Web.Extensions.dll /win32icon:app\pigeon.ico /win32manifest:app\app.manifest /resource:app\Theme.xaml,Theme.xaml /resource:app\pigeon.ico,pigeon.ico /resource:..\MANUAL.md,MANUAL.md
set code=build\Version%1.cs src\*.cs app\App.cs app\Manual.cs app\Theme.cs app\Views.cs app\Window.cs
if not exist build mkdir build
rem The Mac and Windows versions share one version number
set /p version=<..\VERSION
>build\Version%1.cs echo namespace Pigeon { static class Edition { public const string Version = "%version%"; } }
if "%1"=="icon" goto icon
if "%1"=="tests" goto tests
if not "%1"=="" echo Unknown: %1 & popd & exit /b 1

%csc% /target:winexe /main:Pigeon.App /out:build\Pigeon.exe %wpf% %app% %code% || goto failed
echo Built %~dp0build\Pigeon.exe
goto done
:tests
%csc% /out:build\CoreTests.exe /r:System.Web.Extensions.dll build\Version%1.cs src\*.cs tests\Pretend.cs tests\CoreTests.cs || goto failed
%csc% /main:Pigeon.CheckWindow /out:build\CheckWindow.exe %wpf% %app% %code% tests\Pretend.cs tests\CheckWindow.cs || goto failed
goto done
:icon
%csc% /out:build\icon.exe %wpf% /r:System.Xml.Linq.dll app\icon.cs || goto failed
build\icon.exe app\icon.svg app\pigeon.ico build\icon.png || goto failed
:done
popd
exit /b 0
:failed
popd
exit /b 1
