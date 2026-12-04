# CLAUDE.md

This file provides guidance to Claude Code when working with code in this repository.

Read About/About.xml to get a description of the mod.

DO NOT GUESS, ASK IF UNSURE

## Project Overview

**The Empire strikes back** (StrongerEmpire) is a RimWorld 1.7 mod by KahirDragoon.
Package ID: `kahirDragoon.strongerempire`
Def prefix: `SE_` for new defs. Older defs use `Empire_` (e.g. `Empire_MilitaryTraining`); never rename existing defNames, it breaks saves.

1.6 is still listed in `supportedVersions`: the 1.6 DLLs (`1.6/Assemblies`, `Mods/*/1.6/Assemblies`) are frozen builds from the last 1.6 source and are no longer rebuilt. XML in `/`, `Defs/`, `Patches/` and `Mods/<ModName>/` is shared by both versions, so it must stay valid on 1.6 as well.

## Build & Development

**Build**: `dotnet build -c Release` from `Source/` (builds `StrongerEmpire.sln`, all three projects)

| Project | Output DLL |
|---|---|
| `Source/StrongerEmpire` | `1.7/Assemblies/StrongerEmpire.dll` |
| `Source/StrongerEmpire_Biotech` | `Mods/Biotech/1.7/Assemblies/StrongerEmpire_Biotech.dll` |
| `Source/StrongerEmpire_VREHussar` | `Mods/VRE-Hussar/1.7/Assemblies/StrongerEmpire_VREHussar.dll` |

The sub-projects reference `StrongerEmpire` with `Private=false`, so its DLL is not copied next to theirs (it would load twice). The built DLLs are committed to git.

There are no automated tests — verification is done by loading the mod in-game.
Register debug actions in a `DebugActions_SE.cs` file; they appear in the dev mode menu.

Always check if something can be done with vanilla mechanics before writing custom C# code. Prefer XML-only solutions when possible.

Performance is important. Cache when it makes sense. Be very careful with everything that executes per tick.

BUILD the DLL at the end of every task to verify there are no compile errors.

## Source Lookup Paths

- RimWorld decompiled source: `d:\Rimworld Modding\Rimworld Source` (`1.6` and `1.7` subfolders)
- Steam workshop mods: `e:\SteamLibrary\steamapps\workshop\content\294100\`

## XML Conventions

- New mod-specific def names use the `SE_` prefix (e.g. `SE_MyThing`).
- Patches go in `Patches/`; use `<mods>` guards for optional mod compatibility.
- Conditional content goes in `Mods/<ModName>/` folders loaded via `LoadFolders.xml`. Add new folders to both the `v1.6` and `v1.7` sections.

## C# Conventions

- Use C# latest features (`LangVersion latest` is set in the .csproj files).
- Target framework is `net10.0` — RimWorld 1.7 runs on the Waylith engine with CoreCLR (.NET 10), not Unity/Mono. Unity types (`Rect`, `Color`, `Vector3`, …) come from `UnityStubs.dll`, which the game redirects `UnityEngine*` references to.
- References come from `Krafs.Rimworld.Ref` `1.7.5028`; bump it in all three .csproj files to match `Version.txt` in the game folder after game updates.
- Harmony is compiled against `Lib.Harmony` `3.0.0-rc.7` with runtime assets excluded; at runtime the Harmony mod (`brrainz.harmony`) provides it. Keep the version in step with what that mod ships.
- `ImplicitUsings` and `Nullable` are disabled because the existing code was written without them.
- Static def references go in `EmpireDefOf.cs` using the `[DefOf]` attribute.
