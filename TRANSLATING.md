# Translating Old Wounds

Every text of Old Wounds' own is in one file, [`Old Wounds/Languages/English/Keyed/OldWounds.xml`](Old%20Wounds/Languages/English/Keyed/OldWounds.xml): the cause lines, the time line and the settings page, including its title (`OldWounds.Settings.Title`). There are no `DefInjected` entries to translate. A comment above each text says where it shows and what its placeholders hold. Names of weapons, animals, body parts, damage and dates come from the game or the mod that adds them, in that one's own translation.

## Making the file

1. In `Old Wounds/Languages`, make a folder with the name the game gives the language in its own `Data/Core/Languages` (most are `.tar` files there), without the part in brackets: `French` for `French (Français)`, `PortugueseBrazilian` for `PortugueseBrazilian (Português Brasileiro)`. The full name works too. Match the spelling and capitals, because the game treats any other name as a separate language. Keep all files for a language in the same folder. If the mod has both `French` and `French (Français)`, the game reads only the full name.
2. Copy the English file into a `Keyed` folder there, under the same name: `Old Wounds/Languages/French/Keyed/OldWounds.xml`.
3. Translate what is between the tags, and keep the tags and the file's encoding, UTF-8, as they are. Leave out any text you haven't translated, including its tags. Most missing texts appear in English. Developer mode adds accents to help you spot them.

`OldWounds.CauseLine` controls the label, punctuation and order of the mod's cause line in the tooltip and settings preview. Keep `{CAUSE}` for the entire description or battle log sentence. You can put it first or leave out the label. If you omit this key, Old Wounds uses the game's translated label for the cause, followed by a colon and a space. RimWorld's own cause line stays as it is.

Old Wounds inserts `{CAUSE}` after the game has applied its grammar rules. It skips a second pass over the finished sentence. Choose wording around `{CAUSE}` that needs no automatic corrections, such as a label separated from the cause by punctuation.

Choose a name for `OldWounds.Settings.SampleAttacker` that fits the female forms and pronouns used in the preview.

In XML, write `&amp;` for `&` and `&lt;` for `<`. The game reads a text of plain spaces alone as empty, so `OldWounds.Separator` needs another character too; the spaces around that one stay.

## Placeholders

A word in braces, such as `{DOCTOR}`, is filled in by the mod. Keep each one the English text has, with its name as it is. You can:

- **Put them in any order,** and use one more than once: `{OPERATION}: {DOCTOR}`.
- **Ask for another form** than English does: `{TERRAIN_definite}` or `{TERRAIN_indefinite}` for the language's article, where English has `{TERRAIN}`, or `{DOCTOR}` with no article where English has `{DOCTOR_indefinite}`.
- **Choose words by one:** `{COUNT_multiple ? times : time}`, or by the language's own plural forms, `{COUNT_numCase ? … : … : …}`, which also writes the number. The game supports `_numCase` in Russian only. In any other language it logs an error and leaves the word out. Another placeholder can go inside the choices. A colon in the choices' own words would end a choice, as in the game's texts, but one in what a placeholder holds doesn't.
- **Use the language's functions:** `{lookup: {WEAPON}; Case; 1}` takes another form of a word from the game's word lists for the language, and `{replace: {WEAPON}; "old"-"new"}` changes part of one.

An escape starts with `{{` and ends at the first `}`. For example, `{{X}` displays `{X`. This works inside choices and functions too.

The colors for names and times are put on after all of that, so leave them out of the text.

### What each one holds

| Placeholder | What it holds | What it can be asked |
| --- | --- | --- |
| `{PAWN}` | The wounded pawn: a name, or what it is, "muffalo". | Everything the game's texts can ask of a pawn: `{PAWN_definite}`, `{PAWN_gender ? … : …}`, `{PAWN_humanlike ? … : …}`, `{PAWN_kind}` and so on. |
| `{NAME}`, `{DOCTOR}`, `{PERFORMER}`, `{ANIMAL}` | A name, "Mara"; a name with a number, "Warg 3"; or what it was, "warg", with no article. `{PERFORMER}` can include the animal that ate a part or the worker who extracted a skull. The pawn may be long gone. `{ANIMAL}` is always what it was. | `_definite`, `_indefinite`, `_gender`, `_pronoun`, `_possessive` and `_objective`, which go by the one named, and for what it was by the word. |
| `{KIND}`, `{FACTION}`, `{SOURCE}`, `{WEAPON}` in `OldWounds.WeaponQuality`, `{QUALITY}`, `{TERRAIN}`, `{DAMAGE}`, `{PART}`, `{DISEASE}`, `{RITUAL}` | One word or name, as the game has it, with no article. | What the game's texts can ask of a word: the six above, by the word's gender, and `_plural`. |
| `{CAUSE}`, `{ATTACKER}`, `{DETAILS}`, `{WEAPON}` in `OldWounds.AttackerWithWeapon` | Mostly a whole phrase made from the other texts, with its own articles, commas and brackets: "Vex (pirate gunner, Red Fang Band), with revolver (good)". | Nothing that depends on one word: change the text that makes the phrase instead. `{WEAPON}` can still go through `{lookup: …}` where the language's lookup finds a word with more after it, as Russian's does. |
| `{OPERATION}` | The operation as the bill named it, often with a part in brackets: "remove part (left arm)". | As a whole phrase. |
| `{OUTCOME}` | The game's translated fishing letter title, such as "Flying frostfish". | Use the whole title in `OldWounds.FishingNamed`. Give `OldWounds.Fishing` a complete phrase for accidents with no known title. |
| `{DATE}`, `{SINCE}`, `{PERIOD}`, `{EXAMPLE}`, `{AGE}`, `{PLACE}`, `{MOD}` | A date, a time, an age or a name, ready to show. | As a whole phrase. |
| `{COUNT}` | A whole number, 2 or more. | `_multiple`, and `_numCase` in Russian. |

Which text makes which phrase is in the comments: `{ATTACKER}`, for one, is `OldWounds.Attacker` or `OldWounds.AttackerDetails`, and `{DETAILS}` in the latter is `OldWounds.KindAndFaction`, or the kind or the faction alone where only one is known.

`OldWounds.BlastSource` follows the game's battle sentence. Its `{CAUSE}` is the event that set off an explosion, "lightning strike"; the thing that exploded, "IED trap"; or the weapon the fire came from, "hellcat rifle (good)". An event's short phrase can also stand on its own after the cause label or explain what made an older wound worse. Without the battle sentence, `OldWounds.SetOffBy` names the thing that exploded, in `{SOURCE}`, and who set it off. Where the attacker is lost, `OldWounds.Attacker` names the thing alone. Keep `OldWounds.FallingObject` generic and avoid identifying an obelisk's subtype.

## What changes with the language

The settings and wound tooltips follow the game's language. Old Wounds looks up labels for weapons, pawn kinds, diseases and psychic rituals again when you change languages. RimWorld supplies the dates, units of time and its own cause lines.

Keep the uncertainty in `OldWounds.ProbableDisease`. The disease could have destroyed the part, but Old Wounds cannot confirm that it did. `OldWounds.OrganDecay` is a confirmed cause. It gives no clue to the origin of the disease. In `OldWounds.FoundWounded` and `OldWounds.QuestWounded`, the injury happened at an unknown time before the pawn was found.

Combat Extended adds two causes. `OldWounds.EarlierShelling` describes artillery fire before the player arrived at the site, including electrical burns from EMP shells. Keep the time and the shooter unspecified. A shell arriving during play uses the ordinary attack wording. In `OldWounds.Prometheum`, use the fuel name from Combat Extended's translation. This is an internal burn on a mechanoid. The record gives the time of the burn without saying who started the fire.

A save keeps names and places as recorded. A battle log sentence, a tool label or a label from a missing mod may still be in the language used at the time. For operations, Old Wounds uses the current language when it can reconstruct the original bill from the recipe and body part. Older saves and custom bills keep the original wording when that information is unavailable.

The mod's diagnostic messages in `Player.log` stay in English so players and mod authors can compare reports. The Mods screen reads the name and description from `About/About.xml` and shows a fixed preview image. Language files do not change them.

## Checking it

With Git and Python 3.14 or newer, from the repository's root, without the game:

```bash
python3 -I Tests/run.py xml
```

It finds XML the game can't read, a key English doesn't have, and a placeholder that is missing or has another name. It doesn't know every form the game does: `{PAWN_bogus}` passes, and the game then shows nothing for it and logs an error. So look at the texts in the game too, with developer mode on: the settings page has an example of most of the time line and of a cause, and the health tab has the rest.

Check the title in Options, too. The [in-game tests](Tests/InGame/README.md) include `python3 -I Tests/run.py game --config core german language`. The game starts in German in `german` and switches from English at the menu in `language`. Both use test files in `Tests/InGame/Languages` to check translations and English fallback. Leave those files for the tests and check your wording in the game yourself.

## Sending it in

Open a pull request on [GitHub](https://github.com/githubcreaker/rimworld-old-wounds/pulls), or attach the file to an [issue](https://github.com/githubcreaker/rimworld-old-wounds/issues). Translations must be written by someone fluent in the target language. Please do not submit machine-generated translations.

A pull request also adds the file to `files` under `[mod]` in [`Tests/Release/release.toml`](Tests/Release/release.toml), as the release check stops at a file that isn't listed there, so that nothing ships unseen:

```toml
    "Languages/French/Keyed/OldWounds.xml",
```

You can also publish a separate translation mod with the same `Languages` directory layout and load it after Old Wounds.

When a later version changes an English text, its translation stays as it was until someone changes it, and a new text shows in English.

## Changing the mod's text

This part is for anyone who changes Old Wounds' own texts, the code that shows them or the tests. Most of these rules come from mistakes that reviews found in Same Room Lovin'. Old Wounds already follows them.

### Texts and code

- **Give every text players see a key.** This includes the title in Options. The game names the settings file after the mod's folder and class, so a translated title leaves saved settings alone.
- **Use the game's own words where it has them,** as for weapons, diseases, dates and units of time. Players then see those words in their language even if Old Wounds has no translation. If the game's text has a placeholder, check what it would name where you show it.
- **Look up a text when you show it.** A change of language loads every def again but doesn't run startup code again. A text copied at startup, or a def kept from before, stays in the old language. Save a def's name, as `SavedLabel` does, and drop cached texts when the language changes, as `CauseText.CacheLanguage` does.
- **Keep a sentence in one text.** Pieces joined in the code force English word order on every language.
- **Pass a number as a number.** `{COUNT_multiple ? … : …}` fails if the code has already turned the number into text. Many languages need a different word after 2 than after 5, but the game's `_numCase` works in Russian only. Choose English wording that lets a translator keep the count apart from the word, as in "Days: {COUNT}".
- **Fill cause texts with `CauseText.Fill`.** The game's `Translate` capitalizes the letter after a colon, a period or a line break in a text it fills in.
- **Leave room for longer words.** A translation can take half as much space again as English. The settings page widens its labels and buttons to fit and scrolls when it must, so size new controls the same way. Some of the game's controls, such as `Listing_Standard.RadioButton`, allow one line for a label of any length.
- **Write `\n` for a line break.** If you break the line in the XML file instead, the game also shows the spaces that indent it.
- **Explain each new text in a comment above it.** Say where it shows and what its placeholders hold. Name the words that should match the game's translation and those that must stay as they are, such as a file name. Avoid words that a translator could read in two ways.
- **Add each new key to the [list the game tests use](Tests/InGame/Harness/Translations/TranslationKeys.cs).** The tests compare it with the English file in both directions.

### Tests

- **Never count on a text staying untranslated.** A real German translation would then fail the tests. `GermanChecks` first sets aside any German text that isn't the tests' own. Run new checks after that step.
- **Check the game's language first.** If the game can't find the language it was asked for, it uses English and logs no error. A test that accepts whichever language loaded would still pass.
- **Keep rules for English away from translations.** The shared Vale check skips the files that match `TRANSLATION` in `rimworld-common`'s [`prose.py`](https://github.com/githubcreaker/rimworld-common/blob/main/Tests/Release/prose.py), and `.vale.ini` turns the rules off for plain `vale`. Give any new spelling or wording check the same exception. The XML check still covers every language.
