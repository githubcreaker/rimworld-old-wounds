# Old Wounds for mod authors

Old Wounds has two interfaces for other mods: one reads the cause it recorded for a wound, and one tells it where a pawn is when the game can't say. Everything else in `OldWounds.dll` is internal to the mod and may change in any version. If you need something these two don't give, open an issue on [GitHub](https://github.com/githubcreaker/rimworld-old-wounds/issues).

Most mods need neither: Old Wounds records the wounds a mod deals from what the game itself holds, as it does the game's own.

## How Old Wounds records your mod's wounds

Old Wounds has no code for most mods. It records a wound's cause as the game adds it, from what the game holds then, and a mod's damage and conditions give it the same. What it goes by:

- **Which conditions get a cause.** Those of the game's classes of wound, or of a class of yours built on one, `Hediff_Injury`, `Hediff_MissingPart` or Odyssey's `Hediff_PorcupineQuill`, whose def the game counts as bad (`HediffDef.isBad`). A condition of any other class gets none, even one that shows on the body as a wound does: its tooltip has the game's own cause line, where the game wrote one and the condition can never be hidden. A wound whose def isn't bad, as the injury a mod puts on a part growing back, gets none either.
- **When.** As the condition is added through `HediffSet.AddDirect`, which `Pawn_HealthTracker.AddHediff` and the game's damage go through. One put straight into the pawn's `health.hediffSet.hediffs` gets none. One hidden from the player as it's added shows nothing, then or later, and a missing part the health tab doesn't list, as a hand lost with its arm, gets none. A hand lost before the arm keeps the record it had, on the new condition the game makes for it, or gets a `BeforeMod` one if it had none. If the old condition was of a kind that can be hidden and had no record, the new one gets an `Unrecorded` one with no time or place. The new condition also gets the old one's `combatLogText` and `tickAdded`, unless the old one was or may have been hidden from the player.
- **Who dealt it.** Damage whose `DamageInfo` names an `Instigator`, a `Weapon` or a `WeaponLinkedHediff` is theirs. To have yours credited, give its `DamageInfo` the attacker and, where there is one, the weapon, then deal it with `Thing.TakeDamage`, or pass it to `AddHediff` with the condition you add.
- **Damage that names no one, and a wound added with no damage,** take their cause from what is happening to the pawn:
  - Damage inside a hit on the same pawn that names its attacker, as extra damage a damage worker deals, is that hit's. A wound added there with no damage isn't.
  - In an operation from a medical bill, a recipe of yours included, either is the operation's, as is damage that names the doctor: its label, the doctor and whether it failed. So is either as a metalhorror emerges (Anomaly).
  - Damage while the game's own cold, heat, burning ground or vacuum hurts the pawn is theirs.
  - Some actions also check the target, part, damage type and timing. See the [injury source checklist](INJURY-SOURCES.md) for each rule. An identical anonymous hit inside the same action can match too. A delayed hit can miss the action entirely.
  - Otherwise the tooltip says "not recorded", with the damage's kind if there was damage. In developer mode, the log names the method that added it, once for each method: `[Old Wounds] No cause recorded for <def> on <pawn>, added by <Type.Method>.`
- **A pawn or map being made.** Wounds added during pawn generation or outside `ProgramState.Playing` are `PreExisting`. This includes map initialization during a running game. If you defer simulated injuries until play resumes, they can acquire the current date and a simulated attacker.
- **Merges and copies.** Injuries merge as `Hediff.TryMergeWith` decides, your class's override included: the wound keeps its first cause, and the one merged in becomes its latest. Old Wounds sees a merge in `Hediff.TryMergeWith` itself, so an override must call `base.TryMergeWith` when it merges, as the game's injuries do; a merge it makes without that call leaves the wound's cause as it was, and records nothing of the injury merged in. A copy made with `Hediff.CopyFrom`, as Anomaly's duplicates' wounds are, keeps its original's cause, if your class's override of it calls `base.CopyFrom`. A wound your mod gives back by making a new one, as from a saved copy of a pawn, is recorded as new, dated then. Old Wounds marks Character Editor's presets' wounds as ones the pawn arrived with; if your mod needs the same, open an issue.
- **Where.** From the map the pawn is on or the caravan they're in; for a place of your mod's that is neither, register a finder ([Saying where a pawn is](#saying-where-a-pawn-is)).

Old Wounds has code for another mod only where the game holds nothing to go by: Character Editor's presets, the outposts of Vanilla Expanded Framework, and Combat Extended's projectiles, explosions, armor, shield strikes, EMP pulsers, earlier shelling and internal burns. Each is used only when that mod is loaded, and if an update of it moves what Old Wounds needs, the log says so once. It also looks for "Who shot my leg off?", which shows part of the same tooltip, to leave that part to it. The in-game tests ([Tests/InGame/README.md](Tests/InGame/README.md)) check these rules against several mods' content, and fail, until the change is reviewed, when one of those mods adds or changes a condition that Old Wounds records or that shows as a wound.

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

- A missing part the health tab doesn't list, as a hand lost with its arm. One lost before the arm keeps its own record.
- One of those whose def the game doesn't count as bad (`HediffDef.isBad` is false), as an injury a mod puts on a part growing back.
- A wound from before Old Wounds was added to the game, until an injury merges into it. A part lost before then gets a record once the part above it is lost too, as the game then replaces its condition: `BeforeMod` with no merges or, where the old condition was of a kind that can be hidden, `Unrecorded` with no time or place.
- A null hediff.

A `WoundCause` is read only. Its `Evidence` says how the cause is known, and which other properties have a value:

| `Evidence` | Meaning | Values |
| --- | --- | --- |
| `Observed` | From the damage: who dealt it, and with what. Damage that names no one, which a mod deals the pawn while the game applies a hit to them that names its attacker, as extra damage from a damage worker, is that hit's. | `Tick`, `Place`, `Attacker`, `AttackerNamed`, `Unseen`, `WeaponDef`, `Exploded` |
| `Contextual` | An action matched the wound. | `Tick`, `Place` and `Context`. Operations add `Operation`, `Doctor`, `DoctorNamed` and `Failed`. Blinding and scarification can add `Performer` and `PerformerNamed`, and a psychic ritual `ContextDef`. A fishing accident and a falling object can add `ContextDef`. Bioferrite extraction, skull extraction and feeding on a corpse can add `Performer` and `PerformerNamed`. A brain destroyed during downing can have the same attacker fields as `Observed`. Defensive quills have the porcupine's race in `WeaponDef`, or `Unseen` where the player couldn't see it. |
| `PreExisting` | The pawn arrived with the wound, including one from earlier artillery fire at a site or a ritual scar acquired while away. | `Context` can be `FoundWounded`, `Quest`, `Scarification` or `EarlierShelling`. The time and place are unknown. |
| `Inferred` | A visible condition could have destroyed the part. Keep the uncertainty when displaying it. | `Tick`, `Place`, `Context` set to `Disease`, `ContextDef` |
| `Unrecorded` | Added with nothing that says why. Also a lost part whose condition the game has replaced, where the old one had no record and may have been hidden. | `Tick`, `Place`; neither for the lost part |
| `Hidden` | The condition was hidden from the player when it was added. | none |
| `BeforeMod` | A wound from before Old Wounds was added, with injuries merged into it since, or a part lost before then whose condition the game has replaced since. | `Merges`, `Last`, which is null with no merges |

The properties:

- `Tick`: the game tick the wound happened at, as `Find.TickManager.TicksGame` gives it, or -1 where it isn't known.
- `Place`: the name of the map's world object, the caravan, or the world object another mod's finder named, as it was entered; for one with no name, the game's label with a capital, as "Caravan"; null where there was none.
- `Attacker`: a pawn's name, as "Vex"; the number the game gives a colony's animals and mechs, as "Warg 3"; or, for one with neither, what it was, as "warg", with no article. A name or a number is as it was then. What it was is in the game's language now, from the def it was saved with; where that def is gone, as after a mod is removed, or another mod had worded the label, it is as it read then. Null where no attacker is known. `AttackerNamed` is true only for a pawn's name. In a game saved with a development build from before 1.0.0, what an attacker was can still have its article, "a warg", in the language of the time.
- `Unseen`: the player couldn't see the attacker when it struck. Old Wounds then keeps nothing about it, not even the weapon: `Attacker` and `WeaponDef` are null. `Exploded` can still have a value, as a trap doesn't say who set it off.
- `WeaponDef`: the weapon's `defName`. The def may no longer be loaded, as after a mod is removed. Null where no weapon is known, and for a natural attack or an implanted weapon, such as teeth or a power claw: the tooltip names those, but no property gives them.
- `Exploded`: the thing that exploded, such as "IED trap", where `Attacker` is whoever set it off, in the game's language now. The attacker may not have meant to: a raider who steps on a trap is one. `Attacker` is null, and `Unseen` false, where the game lost whoever it was before the blast landed, as when they died and the game was saved and loaded. Null for any other wound. When the game credits the explosive itself, as for an enemy IED a colonist sets off, `Attacker` names it and `Exploded` is null. If a save drops the destroyed explosive before the blast lands, `Exploded` names it on reload and `Attacker` is null. Old Wounds skips this backup for a pawn that explodes, as the pawn could be hidden.
- `Context` identifies the action or circumstances. Its default is `None`. `Operation`, `Emergence` (a metalhorror's), `Downed`, `PorcupineDefense`, `Blinding`, `Scarification` and `PsychicRitual` name what happened. `Cold`, `Heat`, `BurningGround` and `Vacuum` are exposure. `FoundWounded` says the pawn was found already hurt, `Quest` that a quest downed them, and `Disease` that a disease probably destroyed the part. The points below cover the rest, and [INJURY-SOURCES.md](INJURY-SOURCES.md) lists every source with its context.
- `BioferriteExtraction` and `Electroharvester` identify injuries to a captive entity. `OrganDecay` identifies confirmed organ loss in Core and Anomaly. Its `Tick` dates the loss. Decay in a heart kills the pawn. The ordinary form then leaves a `Decayed` injury on the body instead of a missing part. Anomaly's accelerated form leaves only the disease, with no wound and no record. Both forms use the same context and leave `ContextDef` empty to keep the origin of the disease private.
- `CasketDestroyed` identifies injuries from downing an occupant during cryptosleep casket destruction. The original map supplies the location when available. `Fishing` identifies an accident in the Odyssey fishing job.
- `Luciferium`, `DeathAcidifier`, `Ripscanner`, `PowerCellDepleted` and `VoidAwakening` identify specific injuries at death. `CorpseEaten`, `SkullExtraction` and `HarbingerTree` date the loss of a part after death. These are wound records. They do not establish what killed a pawn. The [checklist](INJURY-SOURCES.md#injuries-at-death-and-changes-to-corpses) gives the individual rules.
- `Regrowth` identifies the wound on a lost part that grew back in Anomaly, not what took the part. `UnnaturalDarkness` identifies an attack in Anomaly's event of that name and `Tutorial` the raider the game's tutorial downs.
- With Combat Extended, `EarlierShelling` marks undated injuries from artillery fire before arrival at a site, including EMP burns and lost parts. A live shell from another map can have a `WeaponDef` with unknown quality and a `Tick` at impact. For combined explosions, `Attacker`, `Exploded` and `WeaponDef` describe only what all the blasts shared. This also applies to their electrical burns. If a shared attacker cannot be found on the map after loading, the record omits the weapon. The same protection applies to a local round or arriving shell that lost its shooter before the first merge. A weapon supplied without any shooter from the outset can remain public. Different visible shooters can share a weapon type.
- A Combat Extended bullet with a known shooter but no original item can still name the weapon with unknown quality. Exploding fragments can pass the original `WeaponDef` and quality to their own blasts and fragments. Explosive fragments keep that source across saves, including while a fuse runs on the ground. If the shooter is lost, `Exploded` can still name the trap behind a bomblet, with no `Attacker`. Ordinary shrapnel can lose its origin on reload. A bullet's extra damage must hit the same pawn to inherit the weapon. A separate hit on that pawn by the same attacker with the same weapon definition can still match. An intercepted pod can have several injured passengers. An independent blunt hit during armor processing stays separate if it bypasses armor or comes from another direction. A shield riposte uses the shield involved in the blow. For an EMP pulser (Odyssey), any equipped weapon granting `EMPPulse` can qualify. The pawn must use that exact ability instance. A new ability definition with the same effect does not qualify.
- In an ordinary bullet impact, match the victim, shooter and weapon. A different hit with the same three values inside that impact can inherit the launch quality. An explosive round must create its blast during detonation. If a reload loses a known shooter, the cause omits `WeaponDef`. A round launched without a shooter can still name a supplied weapon. The base game's labels and battle sentences are independent of these fields.
- With Combat Extended, a direct detonation of stored ammunition can name the stack in `Attacker` while it is available. After a save drops it, `Exploded` can name the ammunition instead. The same applies when two blasts from one stack merge. If merged blasts came from different stacks of the same ammunition, only `Exploded` names it. A projectile definition alone cannot establish a detonation.
- For Odyssey's grenade and incendiary launchers, Old Wounds matches one explosive round fired during the equipped weapon's ability. Canceled launches cannot claim a previous round. Nested abilities are tracked separately. Combat Extended's underbarrel launchers use the weapon carried by their rounds.
- `Prometheum` marks an internal burn on a mechanoid. Its `Tick` dates the burn. Neither this record nor `EarlierShelling` identifies who ignited the fuel or fired the shell.
- `RoofCollapse` requires the roof action and matching damage in the same cell. `Lightning`, `ShortCircuit`, `BatteryExplosion`, `DeathExplosion` (the scenario part that makes characters explode on death) and `SkyfallerImpact` identify anonymous blasts. The game can apply the damage on a later tick. A named instigator or weapon takes precedence. See the [source checks](INJURY-SOURCES.md#roof-collapses-and-environmental-explosions) for matching rules.
- `ContextDef` gives the def name of a psychic ritual, a suspected disease, a fishing outcome or a recognized incoming object when known. An unfamiliar skyfaller gets the generic description "falling object" and a null `ContextDef`. A fishing outcome can also be null when two matching outcomes share a letter title.
- `Performer` gives the name, number or kind of the pawn who ate the part, extracted the skull or bioferrite, or performed blinding or scarification. It is null if unknown or hidden. For a corpse meal, the eater is the performer even when it is an animal. `PerformerNamed` says whether it is a pawn's name, and is false where `Performer` is null.
- `Operation`, `Doctor`, `DoctorNamed`, `Failed`: the operation, who did it and whether it failed. `Operation` returns the bill's label in the current language when the saved recipe and body part still match. Custom bills, missing defs and older saves keep the original label. `Doctor` is as `Attacker`: "Mara", "Paramedic 1" or "paramedic", or null where there was none or it isn't known, so check it for null first. `DoctorNamed` says whether it is a pawn's name, and is false where `Doctor` is null. For an emergence, `Operation` is the one it happened during, and there is no doctor.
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

        /// <summary>Who or what dealt a wound, "Vex" or "warg", as Old Wounds recorded it; null where it isn't loaded or doesn't know.</summary>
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
                case Evidence.Contextual:
                    // Who ate the part, extracted a skull or bioferrite, or blinded or scarified the pawn. Null for the other
                    // actions, as exposure to cold.
                    return cause.Performer;
                default:
                    // No one to name: a probable disease, a wound the pawn arrived with, one from before Old Wounds, or one
                    // not recorded. Or a hidden one, to say nothing about.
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

A wound's place and date come from where the pawn is: the map it's on, or the caravan it's in, on a tile of the planet. Some mods keep pawns at a world object, as Vanilla Outposts Expanded does at its outposts, where the game places them on no map, in no caravan and on no tile. Without a finder, a wound dealt to one of them has no place and no date. Old Wounds itself finds the outposts of Vanilla Expanded Framework, on which Vanilla Outposts Expanded and other mods build theirs. For a world object of your own, register a finder: given a pawn, it gives the world object the pawn is at, or null. Old Wounds then records the object's name as the place, and its tile, for the date there. The name is its `Label` as it is where its `HasName` is true, or where the label is the `Name` of an `INameableWorldObject`; otherwise it is its `LabelCap`.

- **Old Wounds asks for any pawn on no map and in no caravan.** A pawn your world object holds through the game's own `IThingHolder` has the object's tile from the game, as a pawn in transport pods in flight has theirs. Its wound gets that tile and its date in any case, and a finder gives it the place's name.
- **Register once,** as your mod loads, as from its constructor. Registering the same method again, as `Register(LodgeOf)` in the example below, does nothing.
- **To see that yours is registered,** start the game in developer mode. As it finishes starting, Old Wounds puts a summary in the log, which names the mod each registered finder is from, in the order they're asked. A finder registered from your mod's constructor or from a `[StaticConstructorOnStartup]` class is in it.
- **Give the object only if it holds the pawn now,** not because the pawn belongs to it, is on its way there or was there once. Otherwise give null.
- **The first usable answer wins,** in the order the finders were registered. Usable means in the world, not destroyed, and on a tile the world has, and, for a pawn the game gives a tile, on that tile. A finder that gives anything else is passed over for the next.
- **Leave the game as it is.** A finder runs while the game records a wound: change nothing, and don't use the game's random numbers. It runs only for a pawn on no map and in no caravan, which is rare, but keep it cheap.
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
