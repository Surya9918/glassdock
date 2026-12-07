# GlassDock

A Windows desktop utility with media controls, a clipboard shelf, widgets, capture tools, and an optional local phone remote. This repository contains the Windows on ARM64 development preview.

## Build and run

Install the .NET 8 SDK on Windows. The optional web drawer uses the Microsoft Edge WebView2 Runtime.

    dotnet build src/GlassDock/GlassDock.csproj
    dotnet run --project src/GlassDock/GlassDock.csproj

## Build the ARM64 installer

From the repository root, run the following PowerShell commands.

    dotnet publish src/GlassDock/GlassDock.csproj -c Release -r win-arm64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o artifacts/app
    New-Item -ItemType Directory -Force artifacts/payload
    Copy-Item artifacts/app/GlassDock.exe artifacts/payload/
    Copy-Item docs/preview.md artifacts/payload/Readme.md
    Copy-Item docs/QRCoder-LICENSE.txt artifacts/payload/ThirdPartyNotices.txt
    Compress-Archive -Path artifacts/payload/* -DestinationPath src/Installer/payload.zip -Force
    dotnet publish src/Installer/Installer.csproj -c Release -r win-arm64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o artifacts/installer

See [the preview guide](docs/preview.md) for feature coverage, setup details, and known limitations.
