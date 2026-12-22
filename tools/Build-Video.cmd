@echo off
setlocal
if "%~1"=="" exit /b 2
if not exist "%~1" mkdir "%~1"
call "%ProgramFiles%\Microsoft Visual Studio\2022\Community\VC\Auxiliary\Build\vcvars64.bat" >nul
if errorlevel 1 exit /b 1
pushd "%~1"
cl /nologo /MT /O2 /guard:cf /EHsc /LD "%~dp0..\src\PeerDesk.Windows\VideoCodec.cpp" /link /out:PeerDesk.Video.dll /guard:cf mfplat.lib mfuuid.lib wmcodecdspuuid.lib ole32.lib oleaut32.lib strmiids.lib
set "rc=%errorlevel%"
popd
exit /b %rc%
