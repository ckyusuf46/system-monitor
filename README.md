# SystemMonitor

A Windows system monitor with a sensor dashboard, tray controls, and an FPS overlay.

## Requirements

- Windows x64
- .NET 10 SDK

## Build and run

From this directory, restore dependencies and build a Release executable:

```powershell
dotnet restore .\SystemMonitor.csproj
dotnet publish .\SystemMonitor.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
.\bin\Release\net10.0-windows\win-x64\publish\SystemMonitor.exe
```

The project embeds the required Resources files in the published app. The PawnIO installer runs only when the user chooses to install or update that driver.
