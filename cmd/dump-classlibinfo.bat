@echo off
REM ══════════════════════════════════════════════════════════════════════
REM dump-classlibinfo.bat — Dump public+protected API surface of Paint.NET assemblies
REM
REM Uses ClassLibInfo.exe from ArtificialNecessity.CodeAnalyzers NuGet package.
REM Output goes to _EXTERNAL_APIS/ClassLibInfo/{AssemblyName}.api.txt
REM
REM Prerequisites: dotnet restore must have been run so the package is in cache.
REM ══════════════════════════════════════════════════════════════════════

cd /d "%~dp0.."

set OUTDIR=_EXTERNAL_APIS\ClassLibInfo
set PDNROOT=C:\Program Files\paint.net
set PKGROOT=.packages\artificialnecessity.codeanalyzers

REM Find the latest version of ClassLibInfo.exe in our local package cache
set TOOL=
for /f "delims=" %%d in ('dir /b /ad /o-n "%PKGROOT%" 2^>nul') do (
    if exist "%PKGROOT%\%%d\tools\net8.0\any\ClassLibInfo.exe" (
        if not defined TOOL set TOOL=%PKGROOT%\%%d\tools\net8.0\any\ClassLibInfo.exe
    )
)

if not defined TOOL (
    echo ERROR: ClassLibInfo.exe not found. Run 'dotnet restore' first.
    exit /b 1
)

echo Using: %TOOL%
if not exist "%OUTDIR%" mkdir "%OUTDIR%"

echo Dumping Paint.NET assemblies...
"%TOOL%" "%PDNROOT%\PaintDotNet.Effects.Core.dll" "%OUTDIR%\PaintDotNet.Effects.Core.api.hjson" --visibility all --format hjson
"%TOOL%" "%PDNROOT%\PaintDotNet.PropertySystem.dll" "%OUTDIR%\PaintDotNet.PropertySystem.api.hjson" --visibility all --format hjson
"%TOOL%" "%PDNROOT%\PaintDotNet.Primitives.dll" "%OUTDIR%\PaintDotNet.Primitives.api.hjson" --visibility all --format hjson
"%TOOL%" "%PDNROOT%\PaintDotNet.Core.dll" "%OUTDIR%\PaintDotNet.Core.api.hjson" --visibility all --format hjson
"%TOOL%" "%PDNROOT%\PaintDotNet.Base.dll" "%OUTDIR%\PaintDotNet.Base.api.hjson" --visibility all --format hjson
"%TOOL%" "%PDNROOT%\PaintDotNet.Fundamentals.dll" "%OUTDIR%\PaintDotNet.Fundamentals.api.hjson" --visibility all --format hjson

echo Done. API dumps written to %OUTDIR%\
dir /b "%OUTDIR%\*.api.hjson"