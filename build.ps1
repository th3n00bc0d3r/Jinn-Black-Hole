# Builds one portable program into dist\. Needs the .NET 10 SDK.
param([string]$Version = '1.0.0')
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
if (Test-Path publish) { Remove-Item publish -Recurse -Force }
dotnet publish src -c Release -r win-x64 --self-contained true -p:Version=$Version -p:DebugType=none -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o publish
if ($LASTEXITCODE -ne 0) { throw "Failed with exit code $LASTEXITCODE" }
New-Item dist -ItemType Directory -Force | Out-Null
Compress-Archive publish\JinnBlackHole.exe, LICENSE, README.md "dist\JinnBlackHole-$Version.zip" -Force
Get-ChildItem dist
