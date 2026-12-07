@echo off
setlocal
REM ============================================================
REM  Capture2AI - Windows single-file exe build & run
REM  Run on Windows (.NET 10 SDK + MAUI workload required):
REM      dotnet workload install maui
REM  1) Mirrors source to local NTFS (%LOCALAPPDATA%\capture2ai_win_build)
REM     to avoid WSL2/UNC 9P & %TEMP% Defender locks during GenerateBundle
REM  2) Publishes self-contained single-file exe to release\windows\
REM  3) Creates a Desktop shortcut and launches the app
REM ============================================================

set "REPO_RAW=%~dp0"
pushd "%REPO_RAW%"
if not "%errorlevel%"=="0" (
    echo [ERROR] Failed to enter project directory: %REPO_RAW%
    pause
    exit /b 1
)

where dotnet >nul 2>nul
if not "%errorlevel%"=="0" (
    echo [ERROR] .NET SDK not found.
    echo Install .NET 10 SDK from https://dotnet.microsoft.com/download
    echo then run:  dotnet workload install maui
    popd
    pause
    exit /b 1
)

tasklist /fi "imagename eq Capture2AI.exe" 2>nul | find /i "Capture2AI.exe" >nul
if "%errorlevel%"=="0" (
    echo Stopping running Capture2AI.exe...
    taskkill /im Capture2AI.exe /f >nul 2>nul
    timeout /t 1 /nobreak >nul
)

dotnet build-server shutdown >nul 2>nul

set "BUILD_ROOT=%LOCALAPPDATA%\capture2ai_win_build"
set "STAGEDIR=%BUILD_ROOT%\src"
if not exist "%STAGEDIR%" mkdir "%STAGEDIR%"

echo Staging sources to local NTFS (%STAGEDIR%)...
if exist "global.json" copy /y "global.json" "%STAGEDIR%\global.json" >nul
for %%D in (Capture2AI Capture2AI.Shared Capture2AI.Editor.Core) do (
    robocopy "%%D" "%STAGEDIR%\%%D" /MIR /XD bin obj /NFL /NDL /NJH /NJS /NC /NS /NP >nul
    if errorlevel 8 (
        echo [ERROR] Failed to stage %%D to local NTFS: %STAGEDIR%\%%D
        popd
        pause
        exit /b 1
    )
)

echo Cleaning intermediate output (obj/bin)...
for %%D in (Capture2AI Capture2AI.Shared Capture2AI.Editor.Core) do (
    if exist "%STAGEDIR%\%%D\obj" rmdir /s /q "%STAGEDIR%\%%D\obj"
    if exist "%STAGEDIR%\%%D\bin" rmdir /s /q "%STAGEDIR%\%%D\bin"
)

pushd "%STAGEDIR%"

set "PUB_TRIES=0"
:retry_publish
set /a PUB_TRIES+=1
set "PUBDIR=%BUILD_ROOT%\pub_%RANDOM%_%PUB_TRIES%"
if exist "%PUBDIR%" rmdir /s /q "%PUBDIR%"

if %PUB_TRIES% EQU 1 (
    echo Building single-file exe on local NTFS... this may take a minute.
    set "RESTORE_ARG="
    set "TRACE_ARG="
) else (
    echo.
    echo [WARN] Single-file bundling failed on attempt 1. Retrying publish ^(attempt %PUB_TRIES%/2^)...
    timeout /t 2 /nobreak >nul
    set "RESTORE_ARG=--no-restore"
    set "TRACE_ARG=-p:TraceSingleFileBundler=true"
)

dotnet publish Capture2AI\Capture2AI.csproj ^
  -c Release ^
  -f net10.0-windows10.0.19041.0 ^
  %RESTORE_ARG% ^
  %TRACE_ARG% ^
  -p:RuntimeIdentifierOverride=win-x64 ^
  -p:WindowsPackageType=None ^
  --self-contained true ^
  -p:WindowsAppSDKSelfContained=true ^
  -p:SelfContained=true ^
  -p:EnableMsixTooling=true ^
  -p:IncludeAllContentForSelfExtract=true ^
  -p:PublishSingleFile=true ^
  -p:WindowsAppSdkUndockedRegFreeWinRTInitialize=true ^
  -p:PublishTrimmed=false ^
  -p:AllowMissingPrunePackageData=true ^
  -o "%PUBDIR%"

set "BUILD_ERR=%errorlevel%"
if not "%BUILD_ERR%"=="0" (
    if exist "%PUBDIR%" rmdir /s /q "%PUBDIR%"
    if %PUB_TRIES% LSS 2 goto retry_publish
    echo.
    echo [ERROR] Build failed with exit code %BUILD_ERR%. See messages above.
    popd
    popd
    pause
    exit /b 1
)

popd

set "SRCEXE=%PUBDIR%\Capture2AI.exe"
if not exist "%SRCEXE%" (
    echo.
    echo [ERROR] exe not found: %SRCEXE%
    if exist "%PUBDIR%" rmdir /s /q "%PUBDIR%"
    popd
    pause
    exit /b 1
)

if not exist "release\windows" mkdir "release\windows"

set "COPY_TRIES=0"
:retry_copy
set /a COPY_TRIES+=1
copy /y "%SRCEXE%" "release\windows\Capture2AI.exe" >nul 2>nul
set "COPY_ERR=%errorlevel%"
if not "%COPY_ERR%"=="0" (
    if %COPY_TRIES% LSS 5 (
        timeout /t 1 /nobreak >nul
        goto retry_copy
    )
)

if "%COPY_ERR%"=="0" (
    rmdir /s /q "%PUBDIR%"
    if exist "release\windows\Capture2AI" rmdir /s /q "release\windows\Capture2AI"
)

popd

if not "%COPY_ERR%"=="0" (
    echo.
    echo [ERROR] Failed to copy exe to release\windows\Capture2AI.exe
    echo The target file is locked by another process. Close Capture2AI (including system tray) and re-run.
    echo Built exe is still available at: %SRCEXE%
    pause
    exit /b 1
)

set "EXE=%REPO_RAW%release\windows\Capture2AI.exe"
if not exist "%EXE%" (
    echo.
    echo [ERROR] Failed to place exe at: %EXE%
    pause
    exit /b 1
)

echo.
echo Done (single file): %EXE%

powershell -NoProfile -Command ^
  "$s=(New-Object -ComObject WScript.Shell).CreateShortcut([IO.Path]::Combine([Environment]::GetFolderPath('Desktop'),'Capture2AI.lnk')); $s.TargetPath=$env:EXE; $s.WorkingDirectory=[IO.Path]::GetDirectoryName($env:EXE); $s.IconLocation=$env:EXE+',0'; $s.Description='Capture2AI'; $s.Save()" 2>nul

explorer /select,"%EXE%"
start "" "%EXE%"

echo A desktop shortcut was created. You can launch it from there next time.
echo To distribute: copy ONLY this single file -^> %EXE%
endlocal
