# Magnus Circle Mods

A Windows manager for mods of The Magus Circle. Import a zip, then check the mod to copy it into the game. Uncheck it to take those files back out.

## Download

[MagnusCircleMods-1.0.0-win-x64.zip](https://github.com/Malaki1453/MagnusCircleMod/releases/download/v1.0.0/MagnusCircleMods-1.0.0-win-x64.zip)

Unzip it and run `MagnusCircleMod.exe`. The .NET runtime is included.

The game folder is picked up from Steam. Checked mods are copied into `BepInEx\plugins`. The game loads them after [BepInEx 6 for Unity Mono, Windows x64](https://builds.bepinex.dev/projects/bepinex_be) is installed in that folder. This download does not include BepInEx.

A Thunderstore zip (`manifest.json` plus the plugin files) and a plain zip with a `.dll` both import.

## Build

```
dotnet test
dotnet publish MagnusCircleMod/MagnusCircleMod.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true
```
