# TepeAda

TepeAda is a lightweight Windows desktop overlay inspired by the Dynamic Island concept.

## Features

- Compact top-screen overlay that expands on hover
- Media playback controls and album artwork
- Drag-and-drop temporary file tray
- Current weather card
- CPU, memory, and thermal-status display
- Minimal background activity for low resource usage

## Requirements

- Windows 10 version 19041 or later
- .NET 10 Desktop Runtime

## Run

Open `TepeAda.exe` from the build output folder.

## Build

```powershell
dotnet build -c Release
```

## Weather setup

Weather is optional and is not configured by default.

1. Copy `weather.local.example.json`.
2. Rename the copy to `weather.local.json`.
3. Place it in the same folder as `TepeAda.exe`.
4. Set a display name, latitude, and longitude:

```json
{
  "city": "London",
  "latitude": 51.5072,
  "longitude": -0.1276
}
```

`weather.local.json` is excluded from Git, so personal location settings are not uploaded to GitHub. The application does not use IP-based location detection. Weather data is requested only when the overlay is opened and is cached for a short period.

## License

See the included `LICENSE` file.
