# Changelog

Changes for players, newest first. The latest release matches the version in `About/About.xml`. The [release guide](Tests/Release/README.md) explains how to check it.

## Unreleased

- Hits and explosions now keep the weapon's quality when another mod extends RimWorld's quality component. This applies to new wounds. Existing records stay as they were.

## 1.1.0

Old Wounds now names traps, other explosives, fire-spraying weapons and crashing shuttles, supports Combat Extended, gives the cause of a decayed heart, and no longer dates scars that returning pawns got while away. You can continue existing saves as usual. Wounds recorded before the update keep what they say.

- A bullet or explosive round keeps the original weapon's quality if the shooter changes or drops it before impact. If a save loses the shooter while the shot is in flight or the blast is spreading, Old Wounds leaves the weapon out of its own cause.
- RimWorld blames whoever set off your IED trap for the injuries, even their own. The tooltip now adds "Blast source: IED trap". Without the game's battle log sentence it reads "an IED trap, set off by Vex". The same goes for shells, chemfuel, turrets and anything else that explodes when someone damages it.
- Burns from the burner of a hellcat rifle or an incinerator (Anomaly), or of a unique weapon (Odyssey with Anomaly), now name the weapon, with its quality if it has one. Burns from a scorcher's mini-flameblaster (Biotech) name it too, and so do wounds from the grenade or incendiary launcher of a unique weapon (Odyssey).
- Old Wounds now supports Combat Extended. Wounds can name the firing weapon, the source of fragments, the weapon behind an armor bruise and the gun that intercepted a drop pod. A blast can name stored ammunition even if the stack is gone on reload. A shield strike can record the shield's quality. With Odyssey, an EMP pulser can name its unique weapon, and grenades and incendiary rounds keep the rifle's quality even if the shooter switches weapons. Merged blasts keep their shared details. Shells from another map can name the firing weapon. A thump cannon fragment can keep the original weapon even if you save after it lands and load before it explodes. A separate hit on another pawn keeps its own weapon quality. If a local round or incoming shell loses its shooter on reload, Old Wounds withholds the weapon even after a merge. Earlier artillery damage at a site has no date. Internal burns on mechanoids can name burning prometheum.
- When organ decay destroys a heart, the pawn dies. The decayed heart on the body used to say "not recorded". It now says "organ decay", with the date.
- When a shuttle crashes during a quest (Royalty or Biotech), injuries from the impact now say "crashing shuttle" instead of "falling object". For a mechanitor ship (Biotech) they say "crashing mechanitor ship".
- With Ideology, the game can add ritual scars to a pawn who left and comes back. They used to appear as made just now. They still say "ritual scarification", with no date, age or place.
- Some tooltips, injuries without an attacker and loading a save now use slightly less temporary memory. The savings are small, so don't expect to notice them in play.
- The description in the game's mod list now covers traps and other explosives, crashing shuttles, fire-spraying weapons, unique weapon launchers and Combat Extended. It says that Old Wounds replaces Tixiv's "Who shot my leg off?" and explains how the tooltips avoid spoiling what the game keeps hidden. It also gives the addresses of the source code and this changelog.
- The preview image in the mod list has a new background of stars and a shaded title.

## 1.0.0

First release for RimWorld 1.7. Requires Harmony. No DLC required.

- Hover over a wound, scar or missing body part on the Health tab to see what happened. The tooltip can show the cause, the weapon and its quality, the date and place of the injury and the pawn's age at the time.
- Combat injuries keep their battle log descriptions even after the fight leaves the log. Old Wounds also records operations and their outcomes, injuries from extreme cold, extreme heat, burning ground and vacuum, metalhorror emergence (Anomaly) and porcupine quills (Odyssey).
- When injuries merge, the tooltip keeps the first cause, counts later hits and shows the most recent one. Several pieces of the same blast hitting the wound at once count as one hit. Each porcupine quill counts separately.
- Wounds a pawn started with and injuries a refugee brings to a rescue site or crashed pod have no known date. Quest injuries distinguish guests found wounded from pawns downed during the quest.
- Destruction of an occupied cryptosleep casket leaves a dated cause on new wounds. Injuries on ancient pod occupants and corpses created with a map have no known date.
- Fishing accidents (Odyssey) include the game's letter title when it identifies the outcome.
- Old Wounds identifies roof collapses and explosions from lightning, electrical short circuits, batteries, falling objects and the scenario option that makes characters explode on death. A blast that hits after a save and reload keeps its source.
- Wounds on corpses can show who ate a body part, who extracted a skull (Ideology) or that a harbinger tree digested a part (Anomaly). Each loss has its own time.
- Old Wounds identifies injuries from an unmet luciferium need, a death acidifier, a subcore ripscanner (Biotech), a depleted power cell (Biotech or Odyssey) and Void Awakening (Anomaly).
- A lost body part that grows back (Anomaly) says so. Parts lost with it and still missing take its cause and date. Parts lost earlier keep their own.
- Ritual blinding and scarification (Ideology) name the performer when known. Psychic injuries from chronophagy, philophagy and psychophagy (Anomaly) name the ritual.
- Cuts from manual bioferrite extraction name the worker when known. Burns from an electroharvester name the device (Anomaly).
- When organ decay destroys an organ, the tooltip dates the loss and gives the cause as "organ decay". A disease that could have destroyed a missing part appears as a probable cause. Known causes such as operations and gunshots take priority.
- Old Wounds adds no cause or date for wounds hidden when they first appeared. Its own text calls a hidden attacker "an unseen attacker". The game's battle log sentences appear unchanged and may say more.
- In Options > Mod options > Old Wounds, choose how to show the date, time since the injury, age and place. You can highlight names and elapsed time.
- Translators can change the title in Mod options, the wording and punctuation of the cause line, and the word order, articles and forms of names.
- After a language change, operations recorded by this version show the translated procedure and body part when possible. Older records and custom bills keep their original wording.

**Existing saves.** You can add Old Wounds to a game in progress. For existing wounds, it can show the game's battle log sentence and how long the wound has been on record. It records further damage from then on. It can't recover a cause the game never saved.

**Removing the mod.** You can load a save without Old Wounds. Saving again without it removes the records it added. Reinstalling the mod can't restore them to that save.

**Compatibility.** Old Wounds replaces Tixiv's "Who shot my leg off?", so you don't need both. Like that mod, it keeps the battle log sentence after a fight leaves the log and shows how long ago the wound happened. It also covers many injuries the battle log never describes, such as those from operations, extreme cold, quests and rituals. If you'd like to keep both, Old Wounds works alongside the original or its 1.7 port. Subscribe to only one of those two versions. When the other mod shows a battle log sentence with the time since the injury, Old Wounds skips the duplicate text and can still add the date, age, place and later damage. A notice in Mod options and the startup log tells you when either version is active.
