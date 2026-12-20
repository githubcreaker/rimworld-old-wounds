# Changelog

What each version of Old Wounds changes for players. The newest version comes first, and its heading is the version in `About/About.xml`; [Tests/Release/README.md](Tests/Release/README.md) says how a release is checked against it.

## 0.1.0

The first release, for RimWorld 1.7. Requires Harmony.

- Each wound, scar and missing body part shows how it came about in its tooltip on the health tab: who or what caused it, with which weapon and its quality, when, where and at what age. Combat, operations (and whether they failed), extreme cold and heat, burning ground and vacuum are recorded, as are a metalhorror's emergence (Anomaly) and a porcupine's quills (Odyssey).
- A wound that later injuries merged into, as burns on one part merge, shows its first cause and how many times it was made worse since, with the latest.
- Hidden things stay hidden: a condition the game hides gets no cause, and an attacker the player couldn't see is "an unseen attacker".
- Translations can change the title in Mod options and the label and punctuation on the mod's cause line. Translators can choose the word order, articles and forms of names in a wound's cause.
- After a language change, operations recorded by this version show the translated procedure and body part when possible. Older records and custom bills keep the original wording.
- In Options > Mod options > Old Wounds, choose how the line saying when and where reads, and which names and times it highlights.

**Existing saves.** Old Wounds can be added to a game in progress. Wounds from before then show what the game still keeps, such as the battle log's sentence and how long the pawn has had the wound; Old Wounds can't recover a cause the game never recorded. Damage merged into such a wound from then on is recorded.

**Removing it.** A save loads without Old Wounds with no error, but saving it then drops every cause Old Wounds recorded, and adding the mod back doesn't bring them back.

**Works alongside** Tixiv's "Who shot my leg off?" and its 1.7 port. Where that mod shows the battle log's cause with how long ago, Old Wounds leaves out its own cause and time since, and adds when and where. With either loaded, Old Wounds' settings page says so at the top, and the log says so as the game starts.
