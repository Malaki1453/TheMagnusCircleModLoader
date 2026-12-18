# The Magnus Circle Mod Loader

A Windows manager for mods of The Magus Circle. Import a zip, turn mods on or off, and start the game with the mod loader. The Online tab searches a shared catalog, downloads a mod into the same library, and uploads a zip as a GitHub pull request. A mod stays out of search until that request is merged.

## Download

[MagnusCircleMods-1.1.0-win-x64.zip](https://github.com/Malaki1453/the-magnus-circle-mod-loader/releases/download/v1.1.0/MagnusCircleMods-1.1.0-win-x64.zip)

Unzip it and run `MagnusCircleMod.exe`. The .NET runtime is included.

The game folder is picked up from Steam. If BepInEx is missing, the manager downloads BepInEx 6 for Unity Mono, Windows x64, and installs it. Play stays off while the mod loader is missing or turned off in `doorstop_config.ini`. Checked mods are copied into `BepInEx\plugins`.

A Thunderstore zip (`manifest.json` plus the plugin files) and a plain zip with a `.dll` both import.

## Online catalog

Search and download read [Malaki1453/MagnusCircleMods](https://github.com/Malaki1453/MagnusCircleMods). Uploads open a pull request on that repo. Merging the pull request publishes the mod.

GitHub sign-in uses a device code. No password is stored. The app keeps the access token in `%LocalAppData%\MagnusCircleModManager\github-auth.json`.

## Build

```
dotnet test
dotnet publish MagnusCircleMod/MagnusCircleMod.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true
```
