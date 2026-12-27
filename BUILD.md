# Building Artillery Crew

These instructions are for contributors. Players can install the compiled DLL from the Windows x64 release ZIP. See the [player guide](README.md).

## Build requirements

| Component | Public Beta 4 reference build |
| --- | --- |
| Easy Red 2 | Windows x64, Steam build 27471949, game version 2.1.2 |
| Unity | 2022.3.62f3, IL2CPP |
| BepInEx | 6.0.0-be.794 for Unity IL2CPP, Windows x64 |
| Compiler | Visual Studio 2022 Build Tools, Roslyn `csc.exe` version `4.14.0-3.26424.7 (a528c90a)` |
| Shell | PowerShell 7 on Windows |

Use your own game installation. Launch it with BepInEx once and exit from the main menu. The build reads references from `dotnet`, `BepInEx\core` and `BepInEx\interop` in the game directory. Keep those dependencies out of the repository.

## Compile

1. Check out `v0.9.6-beta.4` in a separate folder. Open PowerShell there.
2. In Steam, open **Easy Red 2 → Manage → Browse local files**. Copy the full path to the folder that contains `Easy Red 2.exe`.
3. Review the build script and run the commands below. Paste the path without quotation marks when prompted.

```powershell
$game = Read-Host 'Game directory'
.\Build.ps1 -GameRoot $game
```

The script looks for the Roslyn compiler via Visual Studio Installer. To use a specific version, supply its full executable path.

```powershell
$csc = Read-Host 'Path to csc.exe'
.\Build.ps1 -GameRoot $game -Compiler $csc
```

The build embeds two original stereo clips from Audio (16-bit little-endian PCM, 24 kHz). Keep both files in the checkout. The game supplies its own explosion sounds during play.

The script compiles the 23 source files listed in `Build.ps1`. If you add a new source file under `src`, include it in that list. The script writes `bin\ER2Artillery.dll` and prints its SHA-256 hash. Installation is a separate step.

## Verify the public beta

The reference DLL reports product version `0.9.6-beta.4` and assembly version `0.9.6.0`. The in-game log calls this build **0.9.6 Public Beta 4**. The following check compares your build with the DLL inside the public beta ZIP.

```powershell
$expected = '434F691428A85B19594954588915F8BA4BF114058E085C5093B8C1861CA704E7'
(Get-FileHash -LiteralPath .\bin\ER2Artillery.dll -Algorithm SHA256).Hash -eq $expected
```

A clean build with the reference compiler and game libraries matched this hash using both automatic compiler detection and an explicit compiler path. A different compiler, updated game, regenerated interop assemblies or local edits may change the result. If compilation fails, check the error before using any DLL left from an earlier build.
