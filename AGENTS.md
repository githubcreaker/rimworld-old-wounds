# Instructions for AI agents

Instructions for AI coding agents working in this repository. Claude Code reads them through `CLAUDE.md`, which imports this file; other agents read this file directly.

## Injury coverage

When changing how a wound is acquired, recorded, merged, copied, saved or shown, update the affected rows in [INJURY-SOURCES.md](INJURY-SOURCES.md) in the same change. Include the entry point, expected behavior, limits for other mods and the regression check or review status. Run `python3 -IB -m unittest discover -s Tests/Runner` and the relevant game scenarios. Review changes to existing methods by hand as well, since the automated checks compare names and lists.

## Text players see

Before changing text players see, the code that shows it or a test that depends on the language, read [Changing the mod's text](TRANSLATING.md#changing-the-mods-text).

## RimWorld's own code

To see how the game does something, read the local decompile in `~/Developer/rimworld-decompiled`. Don't decompile the game again. It holds the whole game, decompiled with `ilspycmd`, one git commit and tag per game version.

### Check the version first

Check both the game version and the Steam build ID. Steam can update the build without changing the version. Each pair of commands prints the value from `MANIFEST.md` first and the installed value second.

```bash
manifest="$HOME/Developer/rimworld-decompiled/MANIFEST.md"
steamapps="$HOME/Library/Application Support/Steam/steamapps"

sed -n 's/^- Game: //p' "$manifest"
head -n 1 "$steamapps/common/RimWorld/RimWorld.app/Version.txt" | tr -d '\r'

sed -n 's/^- Steam build: //p' "$manifest"
awk -F '"' '$2 == "buildid" { print $4; exit }' "$steamapps/appmanifest_294100.acf"
```

If either pair differs, a value is missing or the decompile folder is missing, tell the user, who updates the decompile from a session in that folder. Until then, decompile only the types you need with `ilspycmd -t <Type>` into a scratch folder and say which game version and Steam build you read.

### What's where

- `src/Assembly-CSharp/<Namespace>/<Type>.cs`: the game. Namespaces are folders with dotted names, such as `src/Assembly-CSharp/Verse/HediffSet.cs`, `src/Assembly-CSharp/RimWorld/HealthCardUtility.cs` and `src/Assembly-CSharp/Verse.AI/Pawn_JobTracker.cs`.
- `src/RimWorld`, `src/Waylith*` and `src/UnityStubs`: the engine. RimWorld 1.7 runs on its own engine, Waylith, on .NET 10; `UnityStubs` implements the `UnityEngine` API that the game and mods still use.
- `data/<pack>/Defs`, `data/<pack>/Patches` and `data/<pack>/Languages/English`: the XML and English text of Core and each DLC, as shipped. For example, the injuries' Defs, `Burn` and `Cut` among them, are in `data/Core/Defs/HediffDefs/Hediffs_Local_Injuries.xml`, and what a failed operation does is in `data/Core/Defs/RecipeDefs/SurgeryOutcomeEffectDefs.xml`.
- `names/<Assembly>.txt`: the compiler-generated methods and types (lambdas, local functions, iterators), which the decompiled C# folds back into the method that declares them. Methods use the `Type:Method` form that Harmony's `AccessTools.Method` takes, such as `RimWorld.HealthCardUtility+<>c:<DrawHediffRow>b__32_0`, a lambda of the health tab's rows. Types use their full .NET names, with `+` separating nested types, as in `Verse.HediffSet+<>c`.
- `MANIFEST.md`: the game version, Steam build, tool versions and the SHA-256 of each DLL.

The game code this mod works with most, and why, in [DESIGN.md](DESIGN.md): sections 2 and 3 for how the game records a cause, 4.4 for capture and 4.5 for the tooltip:

- Adding and merging wounds: `HediffSet.AddDirect`, which every normal addition passes through, `DamageWorker_AddInjury`, which adds a hit's injuries, and `Hediff.TryMergeWith` with `Hediff_Injury.TryMergeWith`, the game's rule for which injuries merge. When predicting an outcome, `Pawn_HealthTracker.CheckPredicateAfterAddingHediff` temporarily adds hediffs directly to the list, bypassing `AddDirect`.
- The actions a wound happens during: `Bill_Medical.Notify_IterationCompleted`, `SurgeryOutcome.ApplyDamage` and `Recipe_Surgery.CheckSurgeryFail` for operations; `HediffGiver_Hypothermia`, `HediffGiver_Heat`, `HediffGiver_Terrain` and `HediffGiver_VacuumBurn` for exposure; `Hediff_MetalhorrorImplant.Emerge`; `Pawn_HealthTracker.CheckForStateChange`; and `CompPorcupine.PostPostApplyDamage`.
- Saving and copying: `Hediff.ExposeData`, and `Hediff.CopyFrom` with `GameComponent_PawnDuplicator.CopyHediffs` for Anomaly's duplication.
- The tooltip: `Hediff.GetTooltip`, `HealthCardUtility.GetCombatLogInfo`, which decides when the game shows its own cause line, and `GrammarResolverSimple`, which fills a translation's placeholders.

[INJURY-SOURCES.md](INJURY-SOURCES.md) has the full list: every game method the mod patches, by the kind of injury.

### Searching it

Search with `rg`, giving the path:

```bash
rg -n 'void AddDirect\(' ~/Developer/rimworld-decompiled/src
rg -F 'RimWorld.HealthCardUtility' ~/Developer/rimworld-decompiled/names/Assembly-CSharp.txt
rg -l '<defName>Burn</defName>' ~/Developer/rimworld-decompiled/data
```

- To read a lambda's body, decompile its type to IL from the DLL archived for that version, `dlls/<tag>/`, as the decompiled C# doesn't show it under its own name. This takes the newest version's:

  ```bash
  ~/.dotnet/tools/ilspycmd --disable-updatecheck -il -t RimWorld.HealthCardUtility \
    -r ~/Library/Application\ Support/Steam/steamapps/common/RimWorld/RimWorld.app/Contents/MacOS \
    ~/Developer/rimworld-decompiled/dlls/"$(git -C ~/Developer/rimworld-decompiled describe --tags --abbrev=0)"/Assembly-CSharp.dll
  ```

- To see what a game update changed, list the versions with `git -C ~/Developer/rimworld-decompiled tag`, then diff two of them, such as `git -C ~/Developer/rimworld-decompiled diff <old tag> <new tag> -- names/` for renamed lambdas, or `-- src/Assembly-CSharp/Verse/HediffSet.cs` for one file.

### Limits

- Decompiled code is close to the original, not the original: there are no comments, and local variable names are made up.
- The XML is as shipped. The game changes Defs as it loads (patches, implied Defs, DLC content added to Core's Defs), so a Def in game can differ from its XML there.
- It holds only the game. For another mod's code, such as Quality Colors, which the in-game tests can load with `--with-mod`, decompile that mod's DLL from its Workshop folder into a scratch folder.

### Rules

- Treat the decompile as read only. Don't edit, commit or push anything there from this repository; its own `CLAUDE.md` says how it's kept up to date.
- Never copy the game's code or XML into this mod, its tests or its docs, or anywhere public (commits, issues, pull requests, the Steam page). Ludeon's EULA allows decompiling the game as a reference for mods, not passing its code around. Write this mod's code from scratch. To explain the game's behavior, name the type and method (such as `HediffSet.AddDirect`) and describe what it does.
- In this mod's docs (the READMEs, `About.xml`, DESIGN.md and the Steam page), describe another mod by what a player sees and what its own public pages say, not by how it works inside. "Who shot my leg off?" is credited as the inspiration, and Old Wounds as written from scratch with none of its code, as the README's credits say.
