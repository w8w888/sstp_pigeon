@echo off
rem Builds and runs every test, against a pretend Bottle on this PC. Pictures of the window go in build\pictures.
setlocal
pushd "%~dp0.."
call build.bat tests || goto failed
if not exist build\pictures mkdir build\pictures
build\CoreTests.exe || goto failed
build\CheckWindow.exe build\pictures || goto failed
popd
exit /b 0
:failed
popd
exit /b 1
