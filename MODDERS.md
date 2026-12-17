# Old Wounds for mod authors

Old Wounds has two interfaces for other mods: one reads the cause it recorded for a wound, and one tells it where a pawn is when the game can't say. Everything else in `OldWounds.dll` is internal to the mod and may change in any version. If you need something these two don't give, open an issue on [GitHub](https://github.com/githubcreaker/rimworld-old-wounds/issues).

## Supporting Old Wounds without requiring it

Reference `1.7/Assemblies/OldWounds.dll` from Old Wounds' folder, and don't ship a copy of it: the game would load it a second time. In your project file:

```xml
<Reference Include="OldWounds">
  <HintPath>path/to/Old Wounds/1.7/Assemblies/OldWounds.dll</HintPath>
  <Private>false</Private>
</Reference>
```

Then check that Old Wounds is active before you use it, and keep every use of its types in a method of its own, marked `[MethodImpl(MethodImplOptions.NoInlining)]`. .NET compiles a method only when it first runs, and only then looks up the types the method uses. A player without Old Wounds never runs that method, so the game never looks for `OldWounds.dll`. The attribute keeps the compiler from folding that method into its caller, which runs either way. The examples below do both.

Your mod needn't load after Old Wounds: the game loads every mod's assemblies before it creates any mod's class.

## Reading a wound's cause

```csharp
public static bool WoundCauses.TryGet(Hediff hediff, out WoundCause cause)
```

Old Wounds records a cause for injuries, for missing body parts that the health tab lists, and for porcupine quills (Odyssey). It's false for any other condition, and for:

- A missing part the health tab doesn't list, as a hand under a missing arm.
- One of those whose def the game doesn't count as bad (`HediffDef.isBad` is false), as an injury a mod puts on a part growing back.
- A wound from before Old Wounds was added to the game, until an injury merges into it.
- A null hediff.

A `WoundCause` is read only. Its `Evidence` says how the cause is known, and which other properties have a value:

| `Evidence` | Meaning | Values |
| --- | --- | --- |
| `Observed` | From the damage: who dealt it, and with what. Damage that names no one, which a mod deals the pawn while the game applies a hit to them that names its attacker, as extra damage from a damage worker, is that hit's. | `Tick`, `Place`, `Attacker`, `AttackerNamed`, `Unseen`, `WeaponDef` |
| `Contextual` | From what the pawn was going through: `Context` says what. | `Tick`, `Place`, `Context`; for an operation, `Operation`, `Doctor`, `DoctorNamed` and `Failed`; for a brain destroyed as a pawn was downed, who downed them, as for `Observed`; for a porcupine's defensive quill, the porcupine's race in `WeaponDef` |
| `PreExisting` | The pawn had it when the game made them, or when another mod gave it back from a copy that holds no record, as Character Editor's presets do. | none: when and where are unknown |
| `Unrecorded` | Added with nothing that says why. | `Tick`, `Place` |
| `Hidden` | The condition was hidden from the player when it was added. | none |
| `BeforeMod` | A wound from before Old Wounds was added, with injuries merged into it since. | `Merges`, `Last` |

The properties:

- `Tick`: the game tick the wound happened at, as `Find.TickManager.TicksGame` gives it, or -1 where it isn't known.
- `Place`: the name of the map's world object, the caravan, or the world object another mod's finder named; null where there was none.
- `Attacker`: a pawn's name, as "Vex", or what the attacker was, as "a warg", as text in the game's language then. `AttackerNamed` says which: a pawn's name, not what it was, nor the number the game gives a colony's animals and mechs, as "Warg 3".
- `Unseen`: the player couldn't see the attacker when it struck. Old Wounds then keeps nothing about it, not even the weapon: `Attacker` and `WeaponDef` are null.
- `WeaponDef`: the weapon's `defName`. The def may no longer be loaded, as after a mod is removed.
- `Context`: an operation, cold, heat, burning ground, vacuum, a metalhorror's emergence (Anomaly), a brain destroyed as the pawn was downed, or a porcupine's defense (Odyssey); `None` otherwise.
- `Operation`, `Doctor`, `DoctorNamed`, `Failed`: an operation as its bill named it, who did it, and whether it failed. For an emergence, the operation it happened during.
- `Merges` and `Last`: later injuries the game merged into this wound, as burns on one part merge, and the cause of the latest. The wound's own cause stays the first. Check `Last` for null.

Keep to what the player could see:

- **Show nothing for a `Hidden` cause.** Don't fall back to the game's own fields for that wound either, such as when the game added it: they could date a condition the player wasn't shown.
- **Say nothing about an `Unseen` attacker** beyond that it was unseen.

A cause belongs to the hediff object it was recorded for. `TryGet` gives the record of the hediff you pass, whether or not that hediff is still on a pawn: one your mod kept hold of after the game removed it may still give its cause, so a successful lookup doesn't mean the wound is still there. To know that, look in the pawn's `health.hediffSet`. A wound that becomes a scar is the same hediff, and keeps its cause. A wound the game removes, as when it heals, is gone from the health tab and from the next save, and its cause with it: if your mod needs the cause after that, copy what it needs while the wound is there. A cause is saved inside its wound's own save node. A game saved without Old Wounds drops it.

For example, who or what dealt a wound:

```csharp
using System.Runtime.CompilerServices;
using OldWounds;
using Verse;

namespace MyMod
{
    public static class WoundHistory
    {
        private static readonly bool oldWounds = ModLister.GetActiveModWithIdentifier("githubcreaker.OldWounds", ignorePostfix: true) != null;

        /// <summary>Who or what dealt a wound, as Old Wounds recorded it; null where it isn't loaded or doesn't know.</summary>
        public static string DealtBy(Hediff wound) => oldWounds ? Recorded(wound) : null;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string Recorded(Hediff wound)
        {
            if (!WoundCauses.TryGet(wound, out WoundCause cause))
            {
                return null;
            }
            switch (cause.Evidence)
            {
                case Evidence.Observed:
                    return cause.Unseen ? "an unseen attacker" : cause.Attacker;
                case Evidence.Contextual when cause.Context == WoundContext.Operation:
                    return cause.Doctor;
                default:
                    // Hidden, from before the pawn was first seen, not recorded, or from before Old Wounds: nothing to say.
                    return null;
            }
        }
    }
}
```

## Saying where a pawn is

```csharp
public static void Whereabouts.Register(Func<Pawn, WorldObject> finder)
```

A wound's place and date come from where the pawn is: the map it's on, or the caravan it's in, on a tile of the planet. Some mods keep pawns at a world object, as Vanilla Outposts Expanded does at its outposts, where the game places them on no map, in no caravan and on no tile. A wound dealt to one of them has no place and no date. Old Wounds itself finds the outposts of Vanilla Expanded Framework, on which Vanilla Outposts Expanded and other mods build theirs. For a world object of your own, register a finder: given a pawn, it gives the world object the pawn is at, or null. Old Wounds then records the object's `LabelCap` as the place, and its tile, for the date there.

- **Old Wounds asks for any pawn on no map and in no caravan.** A pawn your world object holds through the game's own `IThingHolder` has the object's tile from the game, as a pawn in transport pods in flight has theirs. Its wound gets that tile and its date in any case, and a finder gives it the place's name.
- **Register once,** as your mod loads, as from its constructor. Registering the same method again, as `Register(LodgeOf)` in the example below, does nothing.
- **To see that yours is registered,** start the game in developer mode. As it finishes starting, Old Wounds puts a summary in the log, which names the mod each registered finder is from, in the order they're asked. A finder registered from your mod's constructor or from a `[StaticConstructorOnStartup]` class is in it.
- **Give the object only if it holds the pawn now,** not because the pawn belongs to it, is on its way there or was there once. Otherwise give null.
- **The first usable answer wins,** in the order the finders were registered. Usable means in the world, not destroyed, and on a tile the world has, and, for a pawn the game gives a tile, on that tile. A finder that gives anything else is passed over for the next.
- **Leave the game as it is.** A finder runs while the game records a wound: change nothing, and don't use the game's random numbers. It runs only for a pawn the game places nowhere, which is rare, but keep it cheap.
- **If your finder throws,** Old Wounds reports it once in the log, naming the finder, and asks the next one. The wound is recorded all the same.

For example, a lodge of your mod's, which keeps the pawns staying there in a list of its own:

```csharp
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using RimWorld.Planet;
using Verse;

namespace MyMod
{
    public class Lodge : WorldObject
    {
        // The pawns staying here, off every map and out of every caravan.
        public List<Pawn> guests = new List<Pawn>();
    }

    public class MyMod : Mod
    {
        public MyMod(ModContentPack content) : base(content)
        {
            if (ModLister.GetActiveModWithIdentifier("githubcreaker.OldWounds", ignorePostfix: true) != null)
            {
                RegisterWithOldWounds();
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RegisterWithOldWounds() => OldWounds.Whereabouts.Register(LodgeOf);

        /// <summary>The lodge the pawn is staying at now, or null.</summary>
        private static WorldObject LodgeOf(Pawn pawn)
        {
            foreach (WorldObject worldObject in Find.WorldObjects.AllWorldObjects)
            {
                if (worldObject is Lodge lodge && lodge.guests.Contains(pawn))
                {
                    return lodge;
                }
            }
            return null;
        }
    }
}
```
