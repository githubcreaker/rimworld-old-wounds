#!/usr/bin/env bash
# Runs Old Wounds' in-game tests: builds the mod and the two test mods, installs them and Harmony in RimWorld's Mods
# folder, and starts RimWorld once per scenario in each expansion configuration. macOS only. See Tests/InGame/README.md.
#   Tests/InGame/run.sh [--window | --headless] [--with-mod DIR ...] [--mod-config FILE ...] [--config NAME ...]
#   Tests/InGame/run.sh --package DIR --inventory FILE [--work DIR] [--with-mod DIR ...] [--config NAME ...]
#   Tests/InGame/run.sh --perf N [--with-mod DIR ...] [--config NAME]
#   Tests/InGame/run.sh --check-mods [--with-mod DIR ...]
set -euo pipefail

ROOT=$(cd "$(dirname "$0")/../.." && pwd)
RIMWORLD_DIR=${RIMWORLD_DIR:-"$HOME/Library/Application Support/Steam/steamapps/common/RimWorld"}
LOG_DIR=${LOG_DIR:-"$HOME/Library/Application Support/Ludeon Studios/RimWorld by Ludeon Studios/Logs"}
WORK=${OW_TEST_DIR:-"${TMPDIR:-/tmp}/oldwounds-ingame-tests"}
TIMEOUT=${OW_TEST_TIMEOUT:-300}
# How long a launch may take to start the test mod before it is stopped as one that never will.
START_TIMEOUT=${OW_TEST_START_TIMEOUT:-120}
# Path $1 made absolute, as the build would read a relative path from each project's folder and the game may not run in
# this one, and tidied, as the runner finds Steam's records from the folders' names and matches paths against ones the
# game gives. An existing folder goes through cd and pwd, which drop ./, ../ and repeated and trailing slashes but keep
# any link in the path; one that doesn't exist only loses its trailing slashes.
absolute() {
  local path=$1
  case "$path" in /*) ;; *) path="$PWD/$path" ;; esac
  # One slash first, as pwd would keep two there.
  path="/${path#"${path%%[!/]*}"}"
  if [ -d "$path" ] && (cd "$path" 2>/dev/null && pwd); then
    return
  fi
  while [ "$path" != / ] && [ "${path%/}" != "$path" ]; do
    path=${path%/}
  done
  printf '%s' "$path"
}
RIMWORLD_DIR=$(absolute "$RIMWORLD_DIR")
LOG_DIR=$(absolute "$LOG_DIR")
# Steam's records of the game and of the Workshop items, and the Workshop's folder of RimWorld's items, in the Steam
# library that holds the game, or in Steam's own folder for a game installed elsewhere.
GAME_ACF=
case "$RIMWORLD_DIR" in
  */steamapps/common/RimWorld)
    STEAMAPPS=${RIMWORLD_DIR%/common/RimWorld}
    GAME_ACF="$STEAMAPPS/appmanifest_294100.acf"
    ;;
  *) STEAMAPPS="$HOME/Library/Application Support/Steam/steamapps" ;;
esac
WORKSHOP_DIR=${WORKSHOP_DIR:-"$STEAMAPPS/workshop/content/294100"}
WORKSHOP_DIR=$(absolute "$WORKSHOP_DIR")
WORKSHOP_ACF="${WORKSHOP_DIR%/content/294100}/appworkshop_294100.acf"
HARMONY_DIR=$(absolute "${HARMONY_DIR:-"$WORKSHOP_DIR/2009463077"}")

# From 1.7.5031 the game keeps its Data folder and the local Mods folder inside RimWorld.app, as 1.6 did.
APP="$RIMWORLD_DIR/RimWorld.app"
MANAGED_DIR="$APP/Contents/MacOS"
GAME="$MANAGED_DIR/RimWorld"
DATA="$APP/Data"
MODS="$APP/Mods"
MOD_COPY="$MODS/OWTest_OldWounds"
HARNESS_COPY="$MODS/OWTest_Harness"
PLAIN_COPY="$MODS/OWTest_Plain"
HARMONY_COPY="$MODS/OWTest_Harmony"
COPIES=("$MOD_COPY" "$HARNESS_COPY" "$PLAIN_COPY" "$HARMONY_COPY")
HARMONY_DLL="$HARMONY_DIR/1.7/Assemblies/0Harmony.dll"

# The official expansions, by their folder in the game's Data folder; their package IDs are ludeon.rimworld.<name in
# lower case>.
DLCS="Royalty Ideology Biotech Anomaly Odyssey"
# The configurations (DESIGN.md, section 6): no expansion, all of them, and each alone.
ALL_CONFIGS="core all $DLCS"
# main wounds test pawns and saves the colony; load loads it with the mod; remove loads it without the mod and saves it
# again; reinstall loads that with the mod.
SCENARIOS=(main load remove reinstall)

builds_on() {
  case "$1" in
    load | remove) echo main ;;
    reinstall) echo remove ;;
    perf-on-* | perf-off-* | perf-probe | perf-load-*) echo perf-setup ;;
  esac
}

die() {
  echo "run.sh: $*" >&2
  exit 2
}

# The inventory of the files in folder $1, as Tests/Release/release.py writes one: a line for each file, in path order,
# with its SHA-256, its size in bytes and its path in the folder. Fails on anything there but files and folders, such
# as a link.
inventory() {
  local f
  [ -d "$1" ] && [ -z "$(cd "$1" && find . ! -type f ! -type d -print)" ] || return 1
  (cd "$1" && find . -type f | LC_ALL=C sort | while IFS= read -r f; do
    f=${f#./}
    printf '%s %s %s\n' "$(shasum -a 256 <"$f" | cut -d ' ' -f 1)" "$(stat -f %z "$f")" "$f"
  done)
}

# Whether folder $1 holds the files the inventory lists, and only those; if not, says how it differs.
matches_inventory() {
  local found
  found=$(inventory "$1") || { echo "$1 holds something other than files and folders, such as a link"; return 1; }
  [ "$found" = "$(cat "$inventory_file")" ] && return 0
  diff <(printf '%s\n' "$found") "$inventory_file" | sed -n 's/^</  found:   /p; s/^>/  listed:  /p'
  return 1
}

usage() {
  cat <<EOF
usage: Tests/InGame/run.sh [--window | --headless] [--shots DIR] [--with-mod DIR ...] [--mod-config FILE ...]
                          [--config NAME ...] [--record-mods]
       Tests/InGame/run.sh --preview DIR [--window] [--mouse X,Y] [--grouped] [--with-mod DIR ...]
                          [--mod-config FILE ...] [--config NAME]
       Tests/InGame/run.sh --package DIR --inventory FILE [--work DIR] [--with-mod DIR ...] [--mod-config FILE ...]
                          [--config NAME ...] [--record-mods]
       Tests/InGame/run.sh --perf N [--with-mod DIR ...] [--config NAME]
       Tests/InGame/run.sh --check-mods [--with-mod DIR ...]
  By default the game draws offscreen, with no window, so it never comes to the front or takes the keyboard or mouse.
  --window       show the game in a window, to watch it; the window comes to the front at each launch
  --headless     start the game with nothing drawn: main skips the settings page, and no screenshot is taken
  --shots DIR    save screenshots of the settings page, from each configuration's main scenario, in DIR/<config>/
  --with-mod DIR also load the mod in folder DIR, such as a Workshop item, in every scenario; give it again for more.
                 It is copied into Mods for the run and loads after Harmony, before Old Wounds. remove then loads
                 Harmony too, as the saved colony holds the mod's own data
  --mod-config FILE
                 put FILE in the game's Config folder before each launch, for a --with-mod mod's settings; give it again
                 for more. Name it as the game names that mod's settings file, Mod_OWTest_Extra<N>_<class>.xml: N is
                 the mod's place among the --with-mod ones, from 1, and <class> its Mod class's name
  --preview DIR  instead of the tests, stage the scene for the Workshop preview and save a screenshot of it in
                 DIR/<config>/ (core unless --config names another); with --mouse, a second one with the mouse at X,Y
                 (in the first one's pixels, from its top left), to show a tooltip
  --grouped      with --preview: two more cut scars on the colonist's head, from later fights, with one label, so the
                 health tab lists the three in one row
  --perf N       instead of the tests, the benchmark: one large battle, saved once, then played N times with Old Wounds
                 and N times without, in turn; then the colony saved after it loaded N times each way, for the load and
                 the tooltips. Without the window, in core unless --config names another. The battle's size comes from
                 OW_PERF_COLONISTS (40), OW_PERF_RAIDERS (80) and OW_PERF_TICKS (5000)
  --config NAME  run only this configuration; give it again for more. NAME is core (no expansion), all, or one of:
                 $DLCS (that expansion alone). By default all seven run.
  --package DIR  test the mod in DIR, a release's download as Tests/Release/release.py extracts it, instead of this
                 checkout's Old Wounds folder. The test mods are still built here, and the DLL that builds must be the
                 one in DIR. With --inventory FILE, the inventory release.py wrote for it: the files in DIR, and in the
                 copy the game loads, before each launch and after the last, must be those it lists
  --work DIR     keep the run's work folder, with its results, in DIR instead of OW_TEST_DIR or the default
  --record-mods  once the tests have passed, record the game and the mods from Steam that their launches loaded as the
                 versions last tested, in Tests/InGame/tested-mods.tsv
  --check-mods   instead of a run, only list the game, Harmony and the --with-mod mods against the versions last tested,
                 or without --with-mod, every release group's mods from Tests/Release/release.toml. It changes nothing,
                 and exits with 0 when each is the version last tested, with 1 if not
EOF
}

lower() { printf '%s' "$1" | tr '[:upper:]' '[:lower:]'; }

display=
screen_width=1280 screen_height=800
shots_dir=
preview=0
mouse=
grouped=0
configs=()
package=
inventory_file=
extra_dirs=()
mod_configs=()
perf_pairs=
check_mods=0
record_mods=0
# The options given besides --with-mod, which --check-mods doesn't take.
not_with_check=
while [ $# -gt 0 ]; do
  case "$1" in
    --check-mods | --with-mod | -h | --help) ;;
    *) not_with_check="${not_with_check:+$not_with_check, }$1" ;;
  esac
  case "$1" in
    --check-mods) check_mods=1 ;;
    --record-mods) record_mods=1 ;;
    --window | --headless)
      [ -z "$display" ] || [ "$display" = "${1#--}" ] || { usage >&2; die "give --window or --headless, not both"; }
      display=${1#--}
      ;;
    --shots | --preview)
      [ -n "${2:-}" ] || { usage >&2; die "$1 needs a folder"; }
      if [ "$1" = --preview ]; then
        preview=1
      fi
      shots_dir=$2
      shift
      ;;
    --perf)
      case "${2:-}" in [1-9] | [1-9][0-9]) ;; *) usage >&2; die "--perf needs how many times to play the battle each way, 1 to 99" ;; esac
      perf_pairs=$2
      shift
      ;;
    --with-mod)
      [ -f "${2:-}/About/About.xml" ] || { usage >&2; die "--with-mod needs a mod's folder, with About/About.xml in it"; }
      extra_dirs+=("$(cd "$2" && pwd)")
      shift
      ;;
    --mod-config)
      case "$(basename "${2:-}")" in Mod_?*.xml) ;; *) usage >&2; die "--mod-config needs a mod's settings file, named Mod_<folder>_<class>.xml" ;; esac
      [ -f "$2" ] || die "--mod-config: there's no file $2"
      mod_configs+=("$(cd "$(dirname "$2")" && pwd)/$(basename "$2")")
      shift
      ;;
    --mouse)
      case "${2:-}" in [0-9]*,[0-9]*) ;; *) usage >&2; die "--mouse needs X,Y" ;; esac
      mouse=$2
      shift
      ;;
    --grouped)
      grouped=1
      ;;
    --package | --inventory)
      [ -n "${2:-}" ] || { usage >&2; die "$1 needs a path"; }
      if [ "$1" = --package ]; then
        [ -f "$2/About/About.xml" ] || die "--package needs a mod's folder, with About/About.xml in it"
        package=$(cd "$2" && pwd)
      else
        [ -f "$2" ] || die "--inventory: there's no file $2"
        inventory_file="$(cd "$(dirname "$2")" && pwd)/$(basename "$2")"
      fi
      shift
      ;;
    --work)
      [ -n "${2:-}" ] || { usage >&2; die "--work needs a folder"; }
      WORK=$2
      shift
      ;;
    --config)
      case " $ALL_CONFIGS " in *" ${2:-} "*) ;; *) usage >&2; die "--config needs one of: $ALL_CONFIGS" ;; esac
      configs+=("$2")
      shift
      ;;
    -h | --help)
      usage
      exit 0
      ;;
    *) usage >&2; die "unknown option $1" ;;
  esac
  shift
done
if [ "$check_mods" = 1 ]; then
  [ "$record_mods" = 0 ] || die "--check-mods runs nothing, and --record-mods records what a run tested: give one"
  [ -z "$not_with_check" ] || die "--check-mods takes only --with-mod, not $not_with_check"
fi
if [ "$record_mods" = 1 ] && { [ "$preview" = 1 ] || [ -n "$perf_pairs" ]; }; then
  die "--record-mods records what the tests passed with, and --preview and --perf run none"
fi
case "$WORK" in /*) ;; *) WORK="$PWD/$WORK" ;; esac
BACKUP="$WORK/log-backup"
PARKED="$WORK/parked-mods"
RESULTS="$WORK/results"
SAVEDATA="$WORK/savedata"
# Marks the save-data folder as the tests' own: a run deletes and remakes it for each configuration, and won't delete one
# without this file, as one a --work or OW_TEST_DIR naming a folder in use could already hold.
SAVEDATA_MARK="$SAVEDATA/.owtest-savedata"
if [ "$preview" = 1 ]; then
  [ "$display" != headless ] || die "--preview needs the game drawn: leave out --headless"
  [ ${#configs[@]} -le 1 ] || die "--preview takes one configuration"
  [ ${#configs[@]} -eq 1 ] || configs=(core)
  SCENARIOS=(preview)
  # Room for the tests' layout, 1280 x 800, drawn half as large again, at the scale the harness sets, so the tooltip
  # reads in the preview image.
  screen_width=1920 screen_height=1200
elif [ -n "$mouse" ]; then
  die "--mouse goes with --preview"
elif [ "$grouped" = 1 ]; then
  die "--grouped goes with --preview"
fi
if [ -n "$perf_pairs" ]; then
  [ "$preview" = 0 ] || die "--perf and --preview are separate runs"
  [ -z "$shots_dir" ] || die "--perf draws nothing: leave out --shots"
  [ ${#configs[@]} -le 1 ] || die "--perf takes one configuration"
  [ ${#configs[@]} -eq 1 ] || configs=(core)
  # Nothing drawn: the battle is played within one frame, and drawing would only load the machine.
  [ "$display" != window ] || die "--perf draws nothing: leave out --window"
  display=headless
  # The battle is saved once, then played with Old Wounds and without in turn, starting with each in alternate pairs,
  # so that a machine getting busier or quieter weighs on both alike. Then the colony saved after it with Old Wounds,
  # and the one saved after the same battle without it, are loaded in turn, for the load and the tooltips. Last, each
  # once more with Old Wounds' own code timed.
  SCENARIOS=(perf-setup)
  for kind in "" load-; do
    for ((i = 1; i <= perf_pairs; i++)); do
      if [ $((i % 2)) = 1 ]; then
        SCENARIOS+=("perf-${kind}on-$i" "perf-${kind}off-$i")
      else
        SCENARIOS+=("perf-${kind}off-$i" "perf-${kind}on-$i")
      fi
    done
  done
  SCENARIOS+=(perf-probe perf-load-probe)
  perf_saves=()
  perf_saves_picked=
  [ -n "${OW_TEST_TIMEOUT:-}" ] || TIMEOUT=900
  perf_args=()
  for v in COLONISTS RAIDERS TICKS; do
    n=$(printenv "OW_PERF_$v" || true)
    if [ -n "$n" ]; then
      case "$n" in *[!0-9]* | 0*) die "OW_PERF_$v must be a positive number" ;; esac
      perf_args+=("-owperf$(lower "$v")=$n")
    fi
  done
fi
if [ -n "$package$inventory_file" ]; then
  [ -n "$package" ] && [ -n "$inventory_file" ] || die "--package and --inventory go together"
  [ "$preview" = 0 ] && [ -z "$perf_pairs" ] || die "--package is for the tests, not --preview or --perf"
  # The copy the game loads must be this folder's files, and only those: checked here, and before each launch.
  matches_inventory "$package" >&2 || die "$package isn't the package its inventory, $inventory_file, lists"
fi
if [ ${#configs[@]} -eq 0 ]; then
  read -r -a configs <<<"$ALL_CONFIGS"
fi

# How the game shows itself: offscreen unless --window or --headless. On macOS the game makes itself the front app when
# its window appears, even launched in the background, so typing or clicking then can reach it. The variables are read
# by the game's engine, Waylith, not documented by RimWorld, and only tried on macOS: an update could change them.
# WAYLITH_BACKEND=offscreen overrides the window system the game asks for with the engine's offscreen one: the game
# draws as usual, with no window, and the Mac's keyboard and mouse never reach it, while the harness's own input and
# screenshots still work. It would override -Headless too, so it is set only for offscreen, and -u keeps one set in the
# caller's shell from reaching the game. WAYLITH_FATAL_ERROR_DIALOG=0 makes an engine error that ends the game print to
# its output, instead of waiting in a dialog that comes to the front, as -NoCrashDialog does for a crash.
display=${display:-offscreen}
game_env=(-u WAYLITH_BACKEND WAYLITH_FATAL_ERROR_DIALOG=0)
window_arg=()
case "$display" in
  offscreen) game_env+=(WAYLITH_BACKEND=offscreen) ;;
  headless) window_arg=(-Headless) ;;
esac

# The mods given with --with-mod: each one's packageId, read from its About.xml, and the copy it gets in Mods. Any other
# copy in Mods with the same packageId is moved aside for the run, as for Old Wounds and Harmony below.
extra_ids=()
park_ids=" githubcreaker.oldwounds brrainz.harmony "
for i in ${extra_dirs[@]+"${!extra_dirs[@]}"}; do
  id=$(xmllint --xpath 'string(/ModMetaData/packageId)' "${extra_dirs[$i]}/About/About.xml" 2>/dev/null) ||
    die "couldn't read the packageId in ${extra_dirs[$i]}/About/About.xml"
  case "$(lower "$id")" in
    "" | *[!a-z0-9._]*) die "${extra_dirs[$i]}/About/About.xml has no packageId the game would take: \"$id\"" ;;
    githubcreaker.oldwounds | brrainz.harmony | owtest.*) die "--with-mod ${extra_dirs[$i]}: the tests already load $id" ;;
  esac
  case " $(lower "${extra_ids[*]-}") " in *" $(lower "$id") "*) die "--with-mod: $id is given twice" ;; esac
  extra_ids+=("$id")
  park_ids="$park_ids$(lower "$id") "
  COPIES+=("$MODS/OWTest_Extra$((i + 1))")
done

# The versions of the game and of the mods a run loads besides Old Wounds and its test mods: Harmony and the --with-mod
# mods. Steam updates the game and each Workshop item whenever a new version comes out, so a run that passes doesn't
# say by itself which versions it tested. Before anything else, the run lists them as installed now, compares each with
# TESTED_MODS, the versions last tested, and warns about any that differ; then it goes on. A line of the list has the
# fields of MOD_HEADER, separated by tabs:
#   package_id     the package ID, ludeon.rimworld for the game
#   source         "steam 294100" for the game; "workshop <item>" for a mod whose folder, its links followed, is
#                  directly in WORKSHOP_DIR; else "folder <path>", which is listed but never compared or recorded
#   version        the first line of the game's Version.txt, or the mod's modVersion, empty when it gives none
#   updated        in UTC, when Steam installed the game's build, or when the item's maker published its version
#   steam_version  the game's build ID, or the item's content manifest ID
#   sha256         of the game's Assembly-CSharp.dll, or of the mod's files (folder_sum)
# A mod that isn't installed has only the first two. TESTED_MODS has the same header and fields, the game's line first,
# then the mods' in the order of their package IDs, case ignored, and sources. A mod's line there is found by its package
# ID, case ignored, and its source: two Workshop items can share a package ID, as a mod and another maker's port of it
# do, and each has a line of its own.
TESTED_MODS_NAME=Tests/InGame/tested-mods.tsv
TESTED_MODS="$ROOT/$TESTED_MODS_NAME"
MOD_HEADER=$'package_id\tsource\tversion\tupdated\tsteam_version\tsha256'
GAME_ID=ludeon.rimworld

# Folder $1's path with every link followed; nothing when there's no such folder.
real_path() { (cd "$1" 2>/dev/null && pwd -P) || true; }
WORKSHOP_REAL=$(real_path "$WORKSHOP_DIR")

# The SHA-256 of mod folder $1: of a list of its files, each with its own SHA-256, in the order of their paths. Links
# are followed, as the copies in Mods follow them. About/PublishedFileId.txt, which the copies leave out, and the
# .DS_Store files Finder adds don't count. Same Room Lovin' (Continued) computes it the same way, so the two projects'
# lists agree.
folder_sum() {
  (cd "$1" && find -L . -type f ! -name .DS_Store ! -path ./About/PublishedFileId.txt -print0 | LC_ALL=C sort -z |
    xargs -0 shasum -a 256 | shasum -a 256 | cut -d ' ' -f 1)
}

# A time in seconds since 1970, in UTC as YYYY-MM-DD HH:MM; nothing for anything else.
utc_time() {
  case "$1" in '' | *[!0-9]*) ;; *) date -u -r "$1" '+%Y-%m-%d %H:%M' ;; esac
}

# Field or fields $1 of the tab-separated line $2: cut, as read would merge empty fields.
field() { cut -f "$1" <<<"$2"; }

# Lines of tab-separated fields in the order of their first field, case ignored.
by_first_field() { awk -F '\t' '{ print tolower($1) "\t" $0 }' | LC_ALL=C sort -t $'\t' -k 1,1 | cut -f 2-; }

# What Steam's record of the Workshop items says of item $1: the installed version's manifest ID and when it was
# published, then the newest version's manifest ID, which differs from the first while Steam has an update it hasn't
# downloaded yet, as it downloads them only while the game isn't running. "-" for each the record doesn't give.
steam_item() {
  if [ ! -f "$WORKSHOP_ACF" ]; then
    echo "- - -"
    return
  fi
  # A block's name is alone on its line, before a line with its "{"; a key shares its line with its value. Only the keys
  # directly in the item's own block count, in each of the record's two sections, whatever else a block may hold.
  awk -F '"' -v id="$1" '
    NF == 3 { name = $2; next }
    /^[ \t]*{/ { path[++depth] = name; name = ""; next }
    /^[ \t]*}/ { if (depth > 0) depth--; next }
    NF == 5 && depth == 3 && path[1] == "AppWorkshop" && path[3] == id {
      if (path[2] == "WorkshopItemsInstalled" && $2 == "manifest") manifest = $4
      if (path[2] == "WorkshopItemsInstalled" && $2 == "timeupdated") published = $4
      if (path[2] == "WorkshopItemDetails" && $2 == "latest_manifest") latest = $4
    }
    END {
      print (manifest == "" ? "-" : manifest), (published == "" ? "-" : published), (latest == "" ? "-" : latest)
    }' "$WORKSHOP_ACF"
}

# The list's line for the game, with an empty seventh field.
game_line() {
  local version="" build="" updated="" sum=""
  if [ -f "$APP/Version.txt" ]; then
    version=$(head -n 1 "$APP/Version.txt" | tr -d '\r\t')
  fi
  if [ -n "$GAME_ACF" ] && [ -f "$GAME_ACF" ]; then
    build=$(awk -F '"' '$2 == "buildid" { print $4; exit }' "$GAME_ACF")
    updated=$(utc_time "$(awk -F '"' '$2 == "LastUpdated" { print $4; exit }' "$GAME_ACF")")
  fi
  if [ -f "$MANAGED_DIR/Assembly-CSharp.dll" ]; then
    sum=$(shasum -a 256 <"$MANAGED_DIR/Assembly-CSharp.dll" | cut -d ' ' -f 1)
  fi
  printf '%s\tsteam 294100\t%s\t%s\t%s\t%s\t\n' "$GAME_ID" "$version" "$updated" "$build" "$sum"
}

# The list's line for mod $1 in folder $2, with "pending" as a seventh field when Steam has a newer version of the
# Workshop item than the one installed.
mod_line() {
  local id=$1 dir=$2 real origin item="" version="" updated="" steam="" sum="" pending="" manifest published latest
  real=$(real_path "$dir")
  if [ -n "$real" ]; then
    if [ -n "$WORKSHOP_REAL" ]; then
      case "$real" in "$WORKSHOP_REAL"/*/*) ;; "$WORKSHOP_REAL"/*) item=${real##*/} ;; esac
    fi
    version=$(xmllint --xpath 'string(/ModMetaData/modVersion)' "$dir/About/About.xml" 2>/dev/null | tr -d '\t\r\n') ||
      version=""
    sum=$(folder_sum "$dir")
  else
    case "$dir" in "$WORKSHOP_DIR"/*/*) ;; "$WORKSHOP_DIR"/*) item=${dir##*/} ;; esac
  fi
  origin="folder $dir"
  if [ -n "$item" ]; then
    origin="workshop $item"
    if [ -n "$sum" ]; then
      read -r manifest published latest <<<"$(steam_item "$item")"
      [ "$manifest" = - ] || steam=$manifest
      updated=$(utc_time "$published")
      if [ "$latest" != - ] && [ "$latest" != "$manifest" ]; then
        pending=pending
      fi
    fi
  fi
  printf '%s\t%s\t%s\t%s\t%s\t%s\t%s\n' "$id" "$origin" "$version" "$updated" "$steam" "$sum" "$pending"
}

# TESTED_MODS's line for package ID $1 from source $2; nothing when it has none.
tested_line() {
  if [ -f "$TESTED_MODS" ]; then
    awk -F '\t' -v id="$(lower "$1")" -v source="$2" 'NR > 1 && tolower($1) == id && $2 == source { print; exit }' "$TESTED_MODS"
  fi
}

# How line $1 of the list compares with the version last tested: "as tested", or what differs.
mod_status() {
  local line=$1 id sum tested status details="" was now when="published on Steam"
  id=$(lower "$(field 1 "$line")")
  sum=$(field 6 "$line")
  tested=$(tested_line "$id" "$(field 2 "$line")")
  case "$(field 2 "$line")" in
    "folder "*)
      echo "not compared, as it isn't from Steam"
      return
      ;;
  esac
  if [ -z "$sum" ]; then
    status="not installed"
  elif [ -z "$tested" ]; then
    status="new: not in $TESTED_MODS_NAME"
  elif [ "$sum" = "$(field 6 "$tested")" ] && { [ "$id" != "$GAME_ID" ] || [ "$(field 5 "$line")" = "$(field 5 "$tested")" ]; }; then
    status="as tested"
    # Only when Steam's record gives a manifest ID now and gave one then: one missing tells nothing.
    if [ -n "$(field 5 "$line")" ] && [ -n "$(field 5 "$tested")" ] && [ "$(field 5 "$line")" != "$(field 5 "$tested")" ]; then
      status="as tested (Steam republished it with the same files)"
    fi
  else
    if [ "$id" = "$GAME_ID" ]; then
      when="installed by Steam"
      was=$(field 5 "$tested") now=$(field 5 "$line")
      [ "$now" = "$was" ] || details="$details; build ${was:-unknown} when tested, ${now:-unknown} now"
      [ "$sum" = "$(field 6 "$tested")" ] || details="$details; its Assembly-CSharp.dll differs"
    else
      details="; its files differ"
    fi
    was=$(field 3 "$tested") now=$(field 3 "$line")
    [ "$now" = "$was" ] || details="$details; version ${was:-none} when tested, ${now:-none} now"
    was=$(field 4 "$tested") now=$(field 4 "$line")
    [ "$now" = "$was" ] || details="$details; $when ${now:-at an unknown time}, the tested one ${was:-at an unknown time}"
    status="changed since tested: ${details#; }"
  fi
  if [ "$(field 7 "$line")" = pending ]; then
    status="$status; Steam has a newer version it hasn't downloaded yet"
  fi
  echo "$status"
}

# Whether a status from mod_status calls for a warning: all do but "as tested" and "not compared", and any with an
# update Steam hasn't downloaded yet.
mod_warns() {
  case "$1" in
    *"hasn't downloaded yet") return 0 ;;
    "as tested"* | "not compared"*) return 1 ;;
  esac
  return 0
}

# The mods to list, a line each with the package ID and the folder, a tab between: Harmony and the --with-mod mods.
# --check-mods without --with-mod lists every release group's mods instead, from Tests/Release/release.toml, so that one
# command shows what Steam has changed for any group.
mod_entries=$(printf 'brrainz.harmony\t%s' "$HARMONY_DIR")
for i in ${extra_dirs[@]+"${!extra_dirs[@]}"}; do
  mod_entries="$mod_entries"$'\n'"${extra_ids[$i]}"$'\t'"${extra_dirs[$i]}"
done
if [ "$check_mods" = 1 ] && [ ${#extra_dirs[@]} -eq 0 ]; then
  group_mods=$(python3 -I -c '
import sys
if sys.version_info < (3, 11):
    sys.exit("run.sh: --check-mods needs Python 3.11 or later to read the release groups, and python3 is "
             + sys.version.split()[0] + "; give it the mods with --with-mod instead")
import tomllib
with open(sys.argv[1], "rb") as f:
    groups = tomllib.load(f).get("tests", {}).get("groups", [])
for group in groups:
    for mod in group.get("mods", []):
        print(mod["package_id"], mod["workshop_id"], sep="\t")
' "$ROOT/Tests/Release/release.toml") || die "couldn't read the release groups' mods from Tests/Release/release.toml"
  while IFS=$'\t' read -r id item; do
    if [ -n "$id" ]; then
      mod_entries="$mod_entries"$'\n'"$id"$'\t'"$WORKSHOP_DIR/$item"
    fi
  done <<<"$group_mods"
fi
# Once each, by package ID and folder: two groups can test two Workshop items with one package ID.
mod_entries=$(printf '%s\n' "$mod_entries" | awk -F '\t' '!seen[tolower($1) "\t" $2]++' | by_first_field)

# The list, as installed now: the game, then the mods in the order of their package IDs, each line with its status as
# a seventh field. mods_differ names those that call for a warning.
mod_lines=$(game_line)
while IFS=$'\t' read -r id dir; do
  mod_lines="$mod_lines"$'\n'"$(mod_line "$id" "$dir")"
done <<<"$mod_entries"
mod_list=
mods_differ=
if [ -f "$TESTED_MODS" ]; then
  echo "The game and the mods, against the versions last tested, which $TESTED_MODS_NAME lists:"
else
  echo "The game and the mods ($TESTED_MODS_NAME, which lists the versions last tested, isn't there yet: --record-mods writes it):"
fi
while IFS= read -r line; do
  status=$(mod_status "$line")
  mod_list="$mod_list$(field 1-6 "$line")"$'\t'"$status"$'\n'
  origin=$(field 2 "$line") steam=$(field 5 "$line") day=$(field 4 "$line" | cut -c 1-10) version=$(field 3 "$line")
  case "$origin" in
    "steam "*) where="Steam${steam:+ build $steam}${day:+, installed $day}" ;;
    "workshop "*) where="Workshop item ${origin#workshop }${day:+, published $day}" ;;
    *) where=${origin#folder } ;;
  esac
  echo "  $(field 1 "$line") ${version:-(no version)}, $where: $status"
  if mod_warns "$status"; then
    mods_differ="${mods_differ:+$mods_differ, }$(field 1 "$line")"
  fi
done <<<"$mod_lines"
if [ "$check_mods" = 1 ]; then
  if [ -z "$mods_differ" ]; then
    exit 0
  fi
  echo "These differ from the versions last tested: $mods_differ."
  exit 1
fi
if [ -n "$mods_differ" ]; then
  echo "WARNING: these differ from the versions last tested: $mods_differ. The run goes on with them; once it passes, --record-mods records them as tested."
fi

# The game ignores -savedatafolder=<folder> when the folder's path has a "=" in it, and would then use the player's own
# save data.
case "$WORK" in
  *=*) die "the path of the tests' folder, $WORK, has a \"=\" in it, which the game can't take; give --work or set OW_TEST_DIR to another folder." ;;
esac
if [ -n "$shots_dir" ]; then
  mkdir -p "$shots_dir" || die "can't make the screenshots' folder, $shots_dir"
  shots_dir=$(cd "$shots_dir" && pwd)
  case "$shots_dir" in *=*) die "the screenshots' folder, $shots_dir, has a \"=\" in it, which the game can't take" ;; esac
fi

[ -x "$GAME" ] || die "RimWorld 1.7 was not found at $GAME; set RIMWORLD_DIR."
[ -d "$DATA/Core" ] || die "RimWorld's Data folder was not found at $DATA; run.sh needs RimWorld 1.7.5031 or later, which keeps it in RimWorld.app."
[ -d "$MODS" ] || die "RimWorld's Mods folder was not found at $MODS; start the game once, which makes it."
[ -d "$LOG_DIR" ] || die "RimWorld's log folder was not found at $LOG_DIR; set LOG_DIR."
[ -f "$HARMONY_DIR/About/About.xml" ] || die "Harmony was not found at $HARMONY_DIR; subscribe to it on the Steam Workshop, or set HARMONY_DIR."
[ -f "$HARMONY_DLL" ] || die "Harmony's DLL for RimWorld 1.7 was not found at $HARMONY_DLL."
case "$START_TIMEOUT" in '' | *[!0-9]* | 0*) die "OW_TEST_START_TIMEOUT is $START_TIMEOUT, not a number of seconds" ;; esac
TIMEOUT_BIN=$(command -v timeout || command -v gtimeout) ||
  die "timeout was not found. Recent macOS has its own; on older versions, install GNU's: brew install coreutils"

# One run at a time for this install, this log folder and this tests' folder. Each lock is a folder, which mkdir makes
# only if it isn't there, holding the run's process ID; the run removes it as it ends.
mkdir -p "$WORK" || die "couldn't make the tests' folder, $WORK; give --work or set OW_TEST_DIR to another folder."
LOCKS=("$RIMWORLD_DIR/.owtest-lock" "$LOG_DIR/.owtest-lock" "$WORK/.owtest-lock")
held_locks=()
# Invoked by the EXIT trap below and by cleanup, which shellcheck doesn't see.
# shellcheck disable=SC2329
release_locks() {
  local lock
  for lock in ${held_locks[@]+"${held_locks[@]}"}; do
    rm -f "$lock/pid"
    rmdir "$lock" || echo "run.sh: couldn't remove the lock $lock; delete it" >&2
  done
  held_locks=()
}
trap release_locks EXIT
trap 'exit 130' INT TERM
for lock in "${LOCKS[@]}"; do
  if ! mkdir "$lock" 2>/dev/null; then
    pid=$(cat "$lock/pid" 2>/dev/null || true)
    if [ -n "$pid" ] && kill -0 "$pid" 2>/dev/null; then
      die "another run of the tests (process $pid) is using this install, its log folder or the tests' folder, $WORK; wait for it to end."
    fi
    die "$lock is there: a run that didn't finish left it${pid:+ (process $pid, no longer running)}, or one is starting. Make sure no run is going, then delete it."
  fi
  held_locks+=("$lock")
  echo "$$" >"$lock/pid"
done

pgrep_status=0
pgrep -x RimWorld >/dev/null || pgrep_status=$?
case "$pgrep_status" in
  0) die "RimWorld is running; quit it first." ;;
  1) ;;
  *) die "couldn't check whether RimWorld is running (pgrep exited with $pgrep_status)." ;;
esac
# A link counts too, even one that leads nowhere.
for f in "${COPIES[@]}"; do
  if [ -e "$f" ] || [ -L "$f" ]; then
    die "$f is there, where the tests put a copy of a mod: a run that didn't finish may have left it. Make sure no run is going, then move or delete it."
  fi
done
[ ! -e "$BACKUP" ] || die "$BACKUP holds RimWorld's logs from a run that didn't finish. Copy them back to $LOG_DIR, then delete it."
[ ! -e "$PARKED" ] || die "$PARKED holds mods moved out of $MODS by a run that didn't finish. Move them back to $MODS, then delete it."
if { [ -e "$SAVEDATA" ] || [ -L "$SAVEDATA" ]; } && [ ! -f "$SAVEDATA_MARK" ]; then
  die "$SAVEDATA isn't a save-data folder these tests made, which they delete for each configuration. Move it, or give --work or set OW_TEST_DIR to another folder."
fi

# Any other copy of the mod, of Harmony or of a --with-mod mod in Mods, such as the one the build's DeployToRimWorld
# option makes, has a test copy's packageId: the game would load only one of the two. Those are moved aside for the run.
# Only a mod's own packageId counts, not one it names as a dependency. A Workshop copy can stay: the game adds _steam to
# its packageId when a local copy has the same one.
to_park=()
for about in "$MODS"/*/About/About.xml; do
  [ -f "$about" ] || continue
  dir=${about%/About/About.xml}
  id=$(xmllint --xpath 'string(/ModMetaData/packageId)' "$about" 2>/dev/null) || continue
  id=$(lower "$(printf '%s' "$id" | tr -d '[:space:]')")
  case "$park_ids" in *" $id "*) [ -n "$id" ] && to_park+=("${dir##*/}") ;; esac
done

echo "Building the mod and the test mods"
# The harness references the mod's project, so this builds both, and the properties reach both: against this game and
# the Harmony the tests load.
dotnet build "$ROOT/Tests/InGame/Harness" -c Release --disable-build-servers -nologo -v quiet "-p:RimWorldManagedDir=$MANAGED_DIR/" \
  "-p:HarmonyAssembly=$HARMONY_DLL"
dotnet build "$ROOT/Tests/InGame/Plain" -c Release --disable-build-servers -nologo -v quiet "-p:RimWorldManagedDir=$MANAGED_DIR/"
# The harness reads the mod's internals, so it must be built against the DLL the package holds.
if [ -n "$package" ]; then
  built=$(shasum -a 256 <"$ROOT/Old Wounds/1.7/Assemblies/OldWounds.dll" | cut -d ' ' -f 1)
  listed=$(awk '{ path = $0; sub(/^[^ ]+ [^ ]+ /, "", path); if (path == "1.7/Assemblies/OldWounds.dll") print $1 }' "$inventory_file")
  [ "$built" = "$listed" ] ||
    die "the DLL built here, $built, isn't the package's (${listed:-none in its inventory}): build the package from this commit"
fi

# The entries of Mods moved aside so far, by name, each listed before it is moved.
parked=()
# The process watching the launch under way, if any; see watch_launch.
watcher=
# The copies this run has made in Mods, each listed before it is made: the only ones the run deletes.
made=()

saved_logs=()
logs_saved=0

# Invoked by the EXIT trap below, which shellcheck doesn't see. Undoes everything the run changed, then releases the
# locks.
# shellcheck disable=SC2329
cleanup() {
  local status=$? restored=1 parked_back=1 f
  if [ -n "$watcher" ]; then
    kill "$watcher" 2>/dev/null || true
  fi
  for f in ${made[@]+"${made[@]}"}; do
    rm -rf "$f"
  done
  # Each entry moved aside goes back as it was moved, a symbolic link too, even one whose target can't be found from
  # the parking folder, as a relative one can't.
  for f in ${parked[@]+"${parked[@]}"}; do
    [ -e "$PARKED/$f" ] || [ -L "$PARKED/$f" ] || continue
    if [ -e "$MODS/$f" ] || [ -L "$MODS/$f" ] || ! mv "$PARKED/$f" "$MODS/"; then
      parked_back=0
    fi
  done
  if [ -d "$PARKED" ]; then
    rm -f "$PARKED/.DS_Store"
    rmdir "$PARKED" 2>/dev/null || parked_back=0
  fi
  if [ "$parked_back" = 0 ]; then
    echo "run.sh: couldn't move every mod back to $MODS; the rest are in $PARKED. Move them back, then delete it." >&2
    status=1
  fi
  if [ "$logs_saved" = 1 ]; then
    for f in Player.log Player-prev.log; do
      case " ${saved_logs[*]-} " in
        *" $f "*) cp -p "$BACKUP/$f" "$LOG_DIR/$f" || restored=0 ;;
        *) rm -f "$LOG_DIR/$f" ;;
      esac
    done
  fi
  if [ "$restored" = 1 ]; then
    rm -rf "$BACKUP"
  else
    echo "run.sh: couldn't put RimWorld's logs back; they are in $BACKUP" >&2
    status=1
  fi
  release_locks
  exit "$status"
}
trap cleanup EXIT

mkdir -p "$BACKUP" "$RESULTS"
# The run's list of the game and the mods, kept with its results.
{
  printf '%s\tstatus\n' "$MOD_HEADER"
  printf '%s' "$mod_list"
} >"$RESULTS/mods.tsv"
for f in Player.log Player-prev.log; do
  if [ -e "$LOG_DIR/$f" ]; then
    cp -p "$LOG_DIR/$f" "$BACKUP/$f"
    saved_logs+=("$f")
  fi
done
logs_saved=1

# Copies a mod given from outside the project, as Harmony or a --with-mod one, into Mods. Every symbolic link in it is
# followed, so the copy holds only files of its own and nothing done to it reaches the original, as deleting a file
# through a linked About folder would. Its PublishedFileId.txt is left out, so the game takes the copy for a local mod.
copy_mod() {
  made+=("$2")
  rsync -aL --exclude .DS_Store --exclude /About/PublishedFileId.txt "$1/" "$2/" ||
    die "couldn't copy $1 to $2; a symbolic link in it may lead nowhere."
}

# The mods whose copy in Mods doesn't have the files the run's list gave them, as when Steam updated one after the list
# was made, and the game if it changed during the run, separated by commas: the launches loaded another version than
# mods.tsv lists, so --record-mods leaves them out.
changed_in_run=
# Checks the copy in folder $2 of mod $1 against the run's list, and warns at once when it differs.
check_copy() {
  local listed
  listed=$(awk -F '\t' -v id="$(lower "$1")" 'tolower($1) == id { print $6; exit }' <<<"$mod_list")
  if [ "$(folder_sum "$2")" != "$listed" ]; then
    echo "WARNING: $1 changed after the run listed it, as when Steam updates it: its copy in Mods isn't the version mods.tsv lists"
    changed_in_run="${changed_in_run:+$changed_in_run, }$1"
  fi
}
# The game runs from its own folder, not from a copy, so Steam could update it between two launches. Checks its version,
# build and Assembly-CSharp.dll against the run's list once the launches are done, and warns when they differ.
check_game() {
  local listed
  listed=$(awk -F '\t' -v id="$GAME_ID" 'tolower($1) == id { print; exit }' <<<"$mod_list")
  if [ "$(field 3,5,6 "$(game_line)")" != "$(field 3,5,6 "$listed")" ]; then
    echo "WARNING: $GAME_ID changed during the run, as when Steam updates it: not every launch ran the version mods.tsv lists"
    changed_in_run="${changed_in_run:+$changed_in_run, }$GAME_ID"
  fi
}

# The game loads local mods from its Mods folder, so all four go there, and any --with-mod ones. They are copied before any
# mod is moved aside, as Harmony's folder or a --with-mod one can be one of those.
made+=("$MOD_COPY" "$HARNESS_COPY" "$PLAIN_COPY")
if [ -n "$package" ]; then
  rsync -a "$package/" "$MOD_COPY/"
else
  rsync -a --exclude .DS_Store "$ROOT/Old Wounds/" "$MOD_COPY/"
fi
mkdir -p "$HARNESS_COPY/Assemblies" "$PLAIN_COPY/Assemblies"
rsync -a --exclude .DS_Store "$ROOT/Tests/InGame/Harness/About/" "$HARNESS_COPY/About/"
cp "$ROOT/Tests/InGame/Harness/bin/OWTestHarness.dll" "$HARNESS_COPY/Assemblies/"
rsync -a --exclude .DS_Store "$ROOT/Tests/InGame/Plain/About/" "$PLAIN_COPY/About/"
cp "$ROOT/Tests/InGame/Plain/bin/OWTestPlain.dll" "$PLAIN_COPY/Assemblies/"
copy_mod "$HARMONY_DIR" "$HARMONY_COPY"
check_copy brrainz.harmony "$HARMONY_COPY"
for i in ${extra_dirs[@]+"${!extra_dirs[@]}"}; do
  echo "Loading ${extra_ids[$i]} from ${extra_dirs[$i]} in every scenario"
  copy_mod "${extra_dirs[$i]}" "$MODS/OWTest_Extra$((i + 1))"
  check_copy "${extra_ids[$i]}" "$MODS/OWTest_Extra$((i + 1))"
done
extras=$(IFS=,; printf '%s' "${extra_ids[*]-}")

if [ ${#to_park[@]} -gt 0 ]; then
  mkdir -p "$PARKED"
  for f in "${to_park[@]}"; do
    echo "Moving Mods/$f aside for the run; it goes back afterwards"
    parked+=("$f")
    mv "$MODS/$f" "$PARKED/"
  done
fi

# Before each launch: a screen of 1280 x 800 (1920 x 1200 for --preview), the window's size with --window and what
# offscreen drawing and screenshots use, muted, still running when it isn't the front window, no learning helper, and
# dev mode, as Less Rebuff's tests set them.
write_prefs() {
  mkdir -p "$SAVEDATA/Config"
  touch "$SAVEDATA_MARK"
  for file in ${mod_configs[@]+"${mod_configs[@]}"}; do
    cp "$file" "$SAVEDATA/Config/" || die "couldn't copy $file into $SAVEDATA/Config"
  done
  cat >"$SAVEDATA/Config/Prefs.xml" <<EOF
<?xml version="1.0" encoding="utf-8"?>
<PrefsData>
  <volumeMaster>0</volumeMaster>
  <screenWidth>$screen_width</screenWidth>
  <screenHeight>$screen_height</screenHeight>
  <uiScale>1</uiScale>
  <ignoreSystemScaling>True</ignoreSystemScaling>
  <adaptiveTrainingEnabled>False</adaptiveTrainingEnabled>
  <fullscreen>False</fullscreen>
  <runInBackground>True</runInBackground>
  <pauseOnLoad>False</pauseOnLoad>
  <automaticPauseMode>Never</automaticPauseMode>
  <pauseOnError>False</pauseOnError>
  <openLogOnWarnings>False</openLogOnWarnings>
  <devMode>True</devMode>
  <langFolderName>English</langFolderName>
  <disableQuickStartCryptoSickness>True</disableQuickStartCryptoSickness>
</PrefsData>
EOF
}

# The mod list, with the configuration's expansions. Written to the throwaway ModsConfig.xml rather than given with
# -mod=, which always adds every installed expansion. Every expansion is listed as known, so the game doesn't add one
# that is left out as new.
write_mods_config() {
  local dlcs=$1 mods=$2 dlc id
  {
    echo '<?xml version="1.0" encoding="utf-8"?>'
    echo '<ModsConfigData>'
    echo '  <version>1.7</version>'
    echo '  <activeMods>'
    echo '    <li>ludeon.rimworld</li>'
    for dlc in $dlcs; do echo "    <li>ludeon.rimworld.$(lower "$dlc")</li>"; done
    for id in ${mods//,/ }; do echo "    <li>$(lower "$id")</li>"; done
    echo '  </activeMods>'
    echo '  <knownExpansions>'
    for dlc in $DLCS; do echo "    <li>ludeon.rimworld.$(lower "$dlc")</li>"; done
    echo '  </knownExpansions>'
    echo '</ModsConfigData>'
  } >"$SAVEDATA/Config/ModsConfig.xml"
}

# A comma-separated list in lower case, sorted, one comma between each.
sorted_list() { printf '%s' "$1" | tr '[:upper:]' '[:lower:]' | tr ',' '\n' | LC_ALL=C sort | paste -s -d , -; }
# A list of mods without the game and its expansions, in its own order and in lower case: the order the mods load in.
other_mods() { lower "$1" | awk -v RS=, '!/^ludeon\./ { printf "%s%s", sep, $0; sep = "," }'; }

# The game's own list of the mods it runs, from the last such list in log $1, in lower case and comma-separated. The
# game logs it as it starts a new game or loads a saved one, a package ID a line; nothing until a whole list is there.
game_mod_list() {
  LC_ALL=C awk '
    / with mods:/ { listing = 1; n = 0; next }
    listing && /^  - / {
      id = substr($0, 5); sub(/\r$/, "", id); sub(/ \(incompatible version\)$/, "", id); ids[++n] = tolower(id); next
    }
    listing { listing = 0; found = ""; for (i = 1; i <= n; i++) found = found (i > 1 ? "," : "") ids[i] }
    END { if (found != "") print found }' "$1" 2>/dev/null || true
}

# Stops launch $1's game: TERM to the game and to the timeout running it, which kills it if it hasn't ended in 10 s.
stop_launch() { pkill -TERM -f "owtestrun=$1" 2>/dev/null || true; }

# Watches launch $2's log while its game runs, and stops the game early when the launch can't pass: when the game's own
# list of the mods it runs lacks one of $3 (comma-separated, in lower case), or when the test mod hasn't started within
# START_TIMEOUT seconds. Otherwise such a launch waits out TIMEOUT, and when the setup is wrong, as with a Mods folder
# the game doesn't read, so does every launch after it. Before stopping the game, it writes in file $1 why, and on a
# second line how many lines the launch's log had then, as the game logs errors as it is stopped, which aren't counted.
watch_launch() {
  trap - EXIT INT TERM
  local why=$1 run_id=$2 asked=$3 log="$LOG_DIR/Player.log" waited=0 listed id missing lines=
  while [ "$waited" -lt "$START_TIMEOUT" ]; do
    sleep 2
    waited=$((waited + 2))
    # The log is this launch's once it holds the game's command line, which has the launch's ID.
    LC_ALL=C grep -a -q -F -e "owtestrun=$run_id" "$log" 2>/dev/null || continue
    lines=$(wc -l <"$log")
    if LC_ALL=C grep -a -q -E "\[OWTEST\] start scenario=[^ ]* run=$run_id( |\$)" "$log" 2>/dev/null; then
      return 0
    fi
    listed=$(game_mod_list "$log")
    [ -n "$listed" ] || continue
    missing=
    for id in ${asked//,/ }; do
      case ",$listed," in
        *",$id,"*) ;;
        *) missing="$missing${missing:+, }$id" ;;
      esac
    done
    if [ -n "$missing" ]; then
      printf 'the game loaded %s, without %s\n%s\n' "${listed//,/, }" "$missing" "$lines" >"$why"
      stop_launch "$run_id"
      return 0
    fi
  done
  printf "the test mod didn't start within %s s\n%s\n" "$START_TIMEOUT" "$lines" >"$why"
  stop_launch "$run_id"
}

# The package IDs a launch must find active, as sorted_list gives them: the game's, its expansions' and the mods'.
expected_active() {
  local dlc ids=ludeon.rimworld
  for dlc in $1; do ids="$ids,ludeon.rimworld.$dlc"; done
  sorted_list "$ids,$2"
}

# The expansions of a configuration.
config_dlcs() {
  case "$1" in
    core) echo "" ;;
    all) echo "$DLCS" ;;
    *) echo "$1" ;;
  esac
}

# For the load runs: the colonies saved by two battle runs, one with Old Wounds and one without, that played the same
# battle, into perf_saves; none if no two did.
perf_battle() {
  LC_ALL=C grep -a -o -E '\[OWTEST\] PERF .* battle=[^ ]+' "$RESULTS/$1-$2.log" 2>/dev/null | tail -n 1 | sed -E 's/.* battle=//' || true
}
perf_pick_saves() {
  local config=$1 i j on
  perf_saves=()
  for ((i = 1; i <= perf_pairs; i++)); do
    on=$(perf_battle "$config" "perf-on-$i")
    [ -n "$on" ] || continue
    for ((j = 1; j <= perf_pairs; j++)); do
      if [ "$on" = "$(perf_battle "$config" "perf-off-$j")" ]; then
        perf_saves=("OWPerf_After_perf-on-$i" "OWPerf_After_perf-off-$j")
        return
      fi
    done
  done
}

# The load runs' results: each one's LOAD line as a table, the median of each measure with Old Wounds and without, and
# the probe run's timing of Old Wounds' own code in the load and the tooltips.
perf_load_report() {
  local config=$1 scenario
  {
    for scenario in "${SCENARIOS[@]}"; do
      case "$scenario" in perf-load-*) ;; *) continue ;; esac
      LC_ALL=C grep -a -o -E '\[OWTEST\] (LOAD|LOADPROBE) .*' "$RESULTS/$config-$scenario.log" 2>/dev/null || true
    done
    # The game's start in every run of the benchmark, battle runs included.
    for scenario in "${SCENARIOS[@]}"; do
      case "$scenario" in perf-on-* | perf-off-*) ;; *) continue ;; esac
      LC_ALL=C grep -a -o -E '\[OWTEST\] PERF .*' "$RESULTS/$config-$scenario.log" 2>/dev/null | tail -n 1 || true
    done
  } | LC_ALL=C awk -v config="$config" '
    function median(list,   n, a, i, j, t) {
      n = split(list, a, " "); if (n == 0) { lo = hi = 0; return 0 }
      for (i = 1; i <= n; i++) for (j = i + 1; j <= n; j++) if (a[j] + 0 < a[i] + 0) { t = a[i]; a[i] = a[j]; a[j] = t }
      lo = a[1]; hi = a[n]
      return n % 2 ? a[(n + 1) / 2] : (a[n / 2] + a[n / 2 + 1]) / 2
    }
    # A measure with Old Wounds and without: the medians, the difference and the ranges.
    function compare(name, on, off,   a, z, ra, rz, share) {
      a = median(on); ra = sprintf("%.1f to %.1f", lo, hi); z = median(off); rz = sprintf("%.1f to %.1f", lo, hi)
      share = ""; if (z != 0) share = sprintf(" (%+.1f%%)", 100 * (a - z) / z)
      printf "  %-22s %12.2f %12.2f %+12.2f%-9s  %-20s %s\n", name, a, z, a - z, share, ra, rz
    }
    { sub(/^.*\[OWTEST\] /, ""); delete f; for (i = 2; i <= NF; i++) { k = index($i, "="); if (k) f[substr($i, 1, k - 1)] = substr($i, k + 1) } }
    $1 == "PERF" { if (f["startup_ms"] != "") startup[f["oldwounds"]] = startup[f["oldwounds"]] " " f["startup_ms"]; next }
    $1 == "LOADPROBE" && $2 == "total" { for (k in f) total[k] = f[k]; next }
    $1 == "LOADPROBE" { probes[++np] = sprintf("    %-56s %8s calls %9.2f ms", f["method"], f["calls"], f["ms"]); next }
    $1 == "LOAD" {
      n++; for (k in f) run[n, k] = f[k]
      mode = f["oldwounds"]
      if (mode == "probe") next
      startup[mode] = startup[mode] " " f["startup_ms"]
      for (k in f) values[mode, k] = values[mode, k] " " f[k]
      states[f["state"]]++; saves[mode] = f["save"] " (" f["save_kb"] " KB)"
    }
    END {
      if (!n) { print "\n  (no load results)"; exit }
      printf "\nLoading and tooltips (%s): %s with Old Wounds, %s without\n", config, saves["on"], saves["off"]
      printf "  %-12s %-5s %10s %8s %9s %8s %7s %7s %6s %9s %8s %7s %6s %9s %8s %8s %9s\n", "run", "OW", "startup ms", "load ms", "loaded MB",
        "heap MB", "hediffs", "causes", "chars", "first us", "first B", "tip us", "tip B", "frame us", "kept us", "held KB", "cached KB"
      for (i = 1; i <= n; i++)
        printf "  %-12s %-5s %10s %8s %9s %8s %7s %7s %6s %9s %8s %7s %6s %9s %8s %8s %9s\n", substr(run[i, "scenario"], 6), run[i, "oldwounds"],
          run[i, "startup_ms"], run[i, "load_ms"], run[i, "heap_at_load_mb"], run[i, "heap_mb"], run[i, "hediffs"], run[i, "causes"], run[i, "tip_chars"],
          run[i, "tip_first_us"], run[i, "tip_first_b"], run[i, "tip_us"], run[i, "tip_b"], run[i, "tip_frame_us"], run[i, "tip_kept_us"], run[i, "causes_kb"],
          run[i, "cached_kb"]
      s = 0; for (b in states) s++
      if (s > 1) print "\n  The colonies loaded with Old Wounds and without differ: compare with care."
      printf "\n  Medians:%17s %12s %12s %21s  %-20s %s\n", "", "with OW", "without", "difference", "range with OW", "range without"
      compare("startup_ms (all runs)", startup["on"], startup["off"])
      nk = split("load_ms heap_at_load_mb heap_mb tip_chars tip_first_us tip_first_b tip_us tip_b tip_frame_us tip_frame_b tip_kept_us tip_kept_b", keys, " ")
      for (k = 1; k <= nk; k++) compare(keys[k], values["on", keys[k]], values["off", keys[k]])
      printf "\n  After every tooltip was shown, the %s causes held %.1f KB, %.1f KB of it the texts they cache once shown.\n",
        median(values["on", "all_causes"]), median(values["on", "causes_kb"]), median(values["on", "cached_kb"])
      if ("load_ms" in total) {
        for (i = 1; i <= n; i++) if (run[i, "oldwounds"] == "probe") {
          pl = run[i, "load_ms"]; pw = run[i, "hediffs"]; pc = run[i, "tip_calls"]; pt = run[i, "tip_us"]; pf = run[i, "tip_frame_us"]
        }
        ps = pc ? 1000 * total["single_tooltips_ms"] / pc : 0; pp = pc ? 1000 * total["frame_tooltips_ms"] / pc : 0
        printf "\n  Old Wounds\047 own code, timed in the probe run: %s ms of the load\047s %s ms (%.2f%%); %s ms in the %s first tooltips;\n",
          total["load_ms"], pl, pl ? 100 * total["load_ms"] / pl : 0, total["first_tooltips_ms"], pw
        printf "  %.2f us of each later tooltip\047s %s us (%.0f%%), and %.2f us of each frame\047s %s us (%.0f%%), %s us a call of it the timers\047 own.\n",
          ps, pt, pt ? 100 * ps / pt : 0, pp, pf, pf ? 100 * pp / pf : 0, total["timer_us"]
        print "  By patch method:"
        for (i = 1; i <= np; i++) print probes[i]
      }
    }'
}

# The benchmark's results: each run's PERF line, with the game's peak memory from /usr/bin/time, as a table; the median
# of each measure with Old Wounds and without, over the runs that played the same battle; and the probe run's timing of
# Old Wounds' own code.
perf_report() {
  local config=$1 scenario log rss
  {
    for scenario in "${SCENARIOS[@]}"; do
      case "$scenario" in perf-on-* | perf-off-* | perf-probe) ;; *) continue ;; esac
      log="$RESULTS/$config-$scenario.log"
      rss=$(LC_ALL=C awk '/maximum resident set size/ { print $1 }' "$RESULTS/stdout-$config-$scenario.txt" 2>/dev/null | tail -n 1)
      LC_ALL=C grep -a -o -E '\[OWTEST\] PERF .*' "$log" 2>/dev/null | tail -n 1 | sed -E "s/\$/ peak_rss_mb=$(LC_ALL=C awk -v b="${rss:-0}" 'BEGIN { printf "%.1f", b / 1048576 }')/"
      LC_ALL=C grep -a -o -E '\[OWTEST\] PROBE .*' "$log" 2>/dev/null || true
    done
  } | LC_ALL=C awk -v config="$config" '
    # The median of a list of numbers; lo and hi get the smallest and the largest.
    function median(list,   n, a, i, j, t) {
      n = split(list, a, " "); if (n == 0) { lo = hi = 0; return 0 }
      for (i = 1; i <= n; i++) for (j = i + 1; j <= n; j++) if (a[j] + 0 < a[i] + 0) { t = a[i]; a[i] = a[j]; a[j] = t }
      lo = a[1]; hi = a[n]
      return n % 2 ? a[(n + 1) / 2] : (a[n / 2] + a[n / 2 + 1]) / 2
    }
    function range(from, to) { return sprintf("%.1f to %.1f", from, to) }
    { sub(/^.*\[OWTEST\] /, ""); delete f; for (i = 2; i <= NF; i++) { k = index($i, "="); if (k) f[substr($i, 1, k - 1)] = substr($i, k + 1) } }
    $1 == "PROBE" && $2 == "total" { for (k in f) total[k] = f[k]; next }
    $1 == "PROBE" { probes[++np] = sprintf("    %-56s %8s calls %9.2f ms", f["method"], f["calls"], f["ms"]); next }
    $1 == "PERF" {
      n++; for (k in f) run[n, k] = f[k]
      if (f["oldwounds"] != "probe") { b = f["battle"]; if (f["oldwounds"] == "on") on[b]++; else off[b]++ }
    }
    END {
      if (!n) { print "\n  (no benchmark results)"; exit }
      parts = split(run[1, "chunks_ms"], chunks, ","); chunk = parts ? run[1, "ticks"] / parts : 0
      # The battle to compare on: the one played most often both ways.
      for (b in on) if (b in off) { s = (on[b] < off[b] ? on[b] : off[b]) * 1000 + on[b] + off[b]; if (s > best) { best = s; chosen = b } }
      for (i = 1; i <= n; i++) if (run[i, "battle"] == chosen) { split(run[i, "trace"], chosenTrace, ","); break }
      split("wall_ms cpu_ms alloc_mb heap_start_mb heap_growth_mb heap_end_mb working_set_start_mb peak_rss_mb save_kb save_ms", keys, " ")
      printf "\nBenchmark (%s): %s fighters, %s ticks\n", config, run[1, "fighters"], run[1, "ticks"]
      printf "  %-10s %-5s %8s %8s %9s %8s %9s %8s %8s %8s %7s  %s\n", "run", "OW", "wall ms", "cpu ms", "alloc MB", "heap MB", "start MB", "peak MB", "causes", "held KB", "save KB", "battle"
      for (i = 1; i <= n; i++) {
        mode = run[i, "oldwounds"]; same = run[i, "battle"] == chosen; note = ""
        if (!same && chosen != "") {
          m = split(run[i, "trace"], trace, ","); for (j = 1; j <= m && trace[j] == chosenTrace[j]; j++) {}
          note = j == 1 ? "  (another battle from the start)" : sprintf("  (another battle from tick %d to %d)", (j - 2) * chunk, (j - 1) * chunk)
        }
        printf "  %-10s %-5s %8s %8s %9s %8s %9s %8s %8s %8s %7s  %s%s\n", substr(run[i, "scenario"], 6), mode, run[i, "wall_ms"], run[i, "cpu_ms"],
          run[i, "alloc_mb"], run[i, "heap_end_mb"], run[i, "working_set_start_mb"], run[i, "peak_rss_mb"], run[i, "causes"], run[i, "causes_kb"],
          run[i, "save_kb"], run[i, "battle"], note
        if (!same || mode == "probe") { if (mode != "probe") left++; continue }
        for (k = 1; k <= 10; k++) values[mode, keys[k]] = values[mode, keys[k]] " " run[i, keys[k]]
        count[mode]++
        if (mode == "on") { causes = run[i, "causes"]; held = run[i, "causes_kb"]; insave = run[i, "save_causes_kb"] }
      }
      if (chosen == "") print "\n  No battle was played both with Old Wounds and without: nothing to compare."
      else {
      printf "\n  Medians of the %d runs with Old Wounds and %d without that played the same battle", count["on"], count["off"]
      print left ? " (" left " that played another are left out):" : ":"
      printf "  %-22s %12s %12s %21s  %-22s %s\n", "", "with OW", "without", "difference", "range with OW", "range without"
      for (k = 1; k <= 10; k++) {
        a = median(values["on", keys[k]]); ra = range(lo, hi); z = median(values["off", keys[k]]); rz = range(lo, hi)
        share = ""; if (z != 0) share = sprintf(" (%+.1f%%)", 100 * (a - z) / z)
        printf "  %-22s %12.1f %12.1f %+12.1f%-9s  %-22s %s\n", keys[k], a, z, a - z, share, ra, rz
      }
      printf "\n  Old Wounds kept %s causes, holding %s KB of memory and %s KB of the save.\n", causes, held, insave
      }
      if ("ticks_ms" in total) {
        for (i = 1; i <= n; i++) if (run[i, "oldwounds"] == "probe") { pw = run[i, "wall_ms"]; ps = run[i, "save_ms"] }
        printf "\n  Old Wounds\047 own code, timed in the probe run: %s ms of the battle\047s %s ms (%.2f%%), in %s calls,\n", total["ticks_ms"], pw,
          pw ? 100 * total["ticks_ms"] / pw : 0, total["calls"]
        printf "  about %s ms of it the timers\047 own; and %s ms of the save\047s %s ms. By patch method:\n", total["timer_cost_ms"], total["save_ms"], ps
        for (i = 1; i <= np; i++) print probes[i]
      }
    }'
}

failed=0
summary=()
# The package IDs of the mods that launches which passed loaded, in lower case, each after a comma.
tested_ids=
# Whether a launch of this run has started the test mod, which shows that the game loads the mods from MODS.
test_mod_started=0
ran=0
# Each scenario's outcome, a line each, for Tests/Release/release.py: the configuration, the scenario, PASSED, FAILED or
# NOT RUN, how many checks ran, the engine's errors before the game started, the active mods in load order as the test
# mod logged them, and what went wrong.
OUTCOMES="$RESULTS/outcomes.tsv"
printf 'config\tscenario\toutcome\tchecks\tearly_errors\tmods\tskipped\tproblems\n' >"$OUTCOMES"
for config in "${configs[@]}"; do
  dlcs=$(config_dlcs "$config")
  missing=""
  for dlc in $dlcs; do
    [ -d "$DATA/$dlc" ] || missing="$missing $dlc"
  done
  # A configuration asked for but not run fails the run, which then tests less than it says: choose those that can
  # run with --config.
  if [ -n "$missing" ]; then
    echo
    echo "=== $config: not run, as these expansions aren't installed:$missing"
    summary+=("  $config: NOT RUN (not installed:$missing)")
    printf '%s\t*\tNOT RUN\t\t\t\t\tnot installed:%s\n' "$config" "$missing" >>"$OUTCOMES"
    failed=1
    continue
  fi
  ran=$((ran + 1))
  echo
  echo "=== $config (expansions: ${dlcs:-none})"
  # Each configuration starts with no save data: its colony is saved in main and loaded in the scenarios after it.
  if { [ -e "$SAVEDATA" ] || [ -L "$SAVEDATA" ]; } && [ ! -f "$SAVEDATA_MARK" ]; then
    die "$SAVEDATA isn't a save-data folder these tests made; it was left as it is."
  fi
  rm -rf "$SAVEDATA"
  outcomes=" "
  for scenario in "${SCENARIOS[@]}"; do
    run_id="$config-$scenario-$$-$RANDOM"
    started=$(date +%s)
    log_copy="$RESULTS/$config-$scenario.log"
    echo
    echo "== $config: $scenario"
    write_prefs
    case "$scenario" in
      # The colony main saved also holds the --with-mod mods' own data, which needs them and Harmony to load.
      remove) mods="${extras:+brrainz.harmony,$extras,}owtest.plain" ;;
      # The benchmark: the same mods each way but Old Wounds, Harmony included.
      perf-setup | perf-off-* | perf-load-off-*) mods="brrainz.harmony${extras:+,$extras},owtest.plain" ;;
      perf-on-* | perf-probe | perf-load-on-* | perf-load-probe) mods="brrainz.harmony${extras:+,$extras},githubcreaker.OldWounds,owtest.plain" ;;
      *) mods="brrainz.harmony${extras:+,$extras},githubcreaker.OldWounds,owtest.harness" ;;
    esac
    write_mods_config "$dlcs" "$mods"
    copy_problem=
    if [ -n "$package" ] && ! copy_diff=$(matches_inventory "$MOD_COPY"); then
      printf '%s\n' "$copy_diff"
      copy_problem="the copy of Old Wounds in Mods isn't the package's"
    fi
    # What the test mod must find active, in any order: the game, the expansions and the mods, as written.
    expected_mods=$(expected_active "$dlcs" "$mods")
    # main starts a quick-test colony; the others start at the main menu, where a test mod loads the saved colony.
    start_arg=()
    if [ -n "$perf_pairs" ]; then
      start_arg=(${perf_args[@]+"${perf_args[@]}"})
      case "$scenario" in
        perf-setup) start_arg+=(-quicktest) ;;
        perf-load-*)
          if [ -z "$perf_saves_picked" ]; then
            perf_pick_saves "$config"
            perf_saves_picked=1
          fi
          if [ ${#perf_saves[@]} -eq 2 ]; then
            case "$scenario" in
              perf-load-off-*) start_arg+=("-owperfsave=${perf_saves[1]}") ;;
              *) start_arg+=("-owperfsave=${perf_saves[0]}") ;;
            esac
          fi
          ;;
      esac
    elif [ "$scenario" = main ] || [ "$scenario" = preview ]; then
      start_arg=(-quicktest)
      if [ -n "$shots_dir" ]; then
        mkdir -p "$shots_dir/$config"
        start_arg+=(-owtestshots="$shots_dir/$config")
      fi
      if [ -n "$mouse" ]; then
        start_arg+=(-owpreviewmouse="$mouse")
      fi
      if [ "$grouped" = 1 ]; then
        start_arg+=(-owpreviewgrouped)
      fi
    fi
    parent=$(builds_on "$scenario")
    set +e
    # -NoCrashDialog: a crash ends the game instead of waiting for someone to close a dialog. --foreground lets Ctrl-C
    # reach the game. env gives the game the environment chosen above and replaces itself with timeout, so both work as
    # before.
    # For the benchmark, /usr/bin/time -l gives the game's peak memory, the largest resident set of the processes it
    # waits for.
    measure=()
    if [ -n "$perf_pairs" ]; then
      measure=(/usr/bin/time -l)
    fi
    stop_reason="$RESULTS/stopped-$config-$scenario.txt"
    rm -f "$stop_reason"
    watch_launch "$stop_reason" "$run_id" "$expected_mods" &
    watcher=$!
    ${measure[@]+"${measure[@]}"} env "${game_env[@]}" "$TIMEOUT_BIN" --foreground -k 10 "$TIMEOUT" "$GAME" ${start_arg[@]+"${start_arg[@]}"} -NoCrashDialog \
      ${window_arg[@]+"${window_arg[@]}"} -savedatafolder="$SAVEDATA" -owtest="$scenario" -owtestrun="$run_id" \
      >"$RESULTS/stdout-$config-$scenario.txt" 2>&1
    game_status=$?
    kill "$watcher" 2>/dev/null
    wait "$watcher" 2>/dev/null
    watcher=
    set -e
    stopped='' stopped_at=''
    if [ -f "$stop_reason" ]; then
      stopped=$(sed -n 1p "$stop_reason")
      stopped_at=$(sed -n 2p "$stop_reason" | tr -d ' ')
    fi
    cp "$LOG_DIR/Player.log" "$log_copy" 2>/dev/null || : >"$log_copy"
    # main's coverage report: each condition def the game loaded, with how Old Wounds handles it.
    if [ "$scenario" = main ]; then
      rm -f "$RESULTS/$config-coverage.tsv"
      if [ -f "$SAVEDATA/owtest-coverage.tsv" ]; then
        mv "$SAVEDATA/owtest-coverage.tsv" "$RESULTS/$config-coverage.tsv"
      fi
    fi

    # Each check, and main's coverage notes and summary, which never fail a run.
    LC_ALL=C grep -a -E '\[OWTEST\] ((PASS|FAIL|SKIP) |NOTE coverage|coverage: )' "$log_copy" | sed -E 's/^.*\[OWTEST\] /  /' || true
    # Error records, each starting with a line like "2026-12-11 02:15:14.231 ERROR [Verse] ...". Errors the engine logs
    # before the game logs its command line are reported but don't fail the run, as in Less Rebuff's tests. In a launch
    # the script stopped, those the game logged as it was stopped are left out. Nor does the game's error for two mods
    # with one package ID when the two folders it names, on the next two lines, are both Workshop items, as when a mod
    # and another maker's port of it are both subscribed: the game then loads neither of them, and the run loads its
    # own copy in Mods, which the active mods' check confirms.
    read -r errors early_errors workshop_dupes < <(LC_ALL=C awk -v upto="${stopped_at:-0}" -v ws="$WORKSHOP_DIR/" '
      upto > 0 && NR > upto { exit }
      /^[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9] [0-9:.]+ +INFO \[Verse\] Command line arguments:/ { started = 1 }
      /^[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9] [0-9:.]+ +(ERROR|FATAL|CRITICAL) \[/ {
        if (started) after++; else before++
        dup = index($0, "] Tried loading mod with the same packageId multiple times: ") > 0
        dupn = 0; dupws = 0; dupafter = started
        next
      }
      dup {
        dupn++
        if (index($0, ws) == 1) dupws++
        if (dupn == 2) {
          if (dupws == 2) { if (dupafter) after--; else before--; workshop++ }
          dup = 0
        }
      }
      END { if (!started) { after += before; before = 0 } print after + 0, before + 0, workshop + 0 }' "$log_copy")
    result=$(LC_ALL=C grep -a -o -E '\[OWTEST\] RESULT .*' "$log_copy" | tail -n 1 || true)

    problems=()
    if [ -n "$copy_problem" ]; then
      problems+=("$copy_problem")
    fi
    start_line=$(LC_ALL=C grep -a -o -E "\[OWTEST\] start scenario=$scenario run=$run_id( .*)?\$" "$log_copy" | tail -n 1 || true)
    logged_mods=
    if [[ $start_line =~ \ mods=([^ ]*) ]]; then
      logged_mods=${BASH_REMATCH[1]}
    fi
    if [ -z "$start_line" ]; then
      if LC_ALL=C grep -a -q -F -e "owtestrun=$run_id" "$log_copy"; then
        problems+=("the test mod didn't start")
      else
        problems+=("the log isn't from this launch")
      fi
    elif [ -z "$logged_mods" ]; then
      problems+=("the test mod didn't say which mods were active")
    elif [ "$(sorted_list "$logged_mods")" != "$expected_mods" ]; then
      problems+=("active mods $(sorted_list "$logged_mods"), not the $expected_mods asked for")
    elif [ "$(other_mods "$logged_mods")" != "$(other_mods "$mods")" ]; then
      problems+=("the mods loaded in the order $(other_mods "$logged_mods"), not $(other_mods "$mods") as asked")
    fi
    # The Old Wounds the game loaded: the test copy's DLL, or none in remove and the benchmark's runs without it.
    if [ -n "$start_line" ]; then
      case ",$(lower "$mods")," in
        *,githubcreaker.oldwounds,*) want_dll="$MOD_COPY/1.7/Assemblies/OldWounds.dll" ;;
        *) want_dll=none ;;
      esac
      if ! [[ $start_line =~ \ oldwounds=(.*)$ ]]; then
        problems+=("the test mod didn't say where Old Wounds was loaded from")
      elif [ "${BASH_REMATCH[1]}" != "$want_dll" ]; then
        problems+=("Old Wounds was loaded from ${BASH_REMATCH[1]}, not $want_dll")
      fi
    fi
    if [ -n "$stopped" ]; then
      problems+=("stopped early, as $stopped")
    elif [ "$game_status" = 124 ] || [ "$game_status" = 137 ]; then
      problems+=("the game was stopped after ${TIMEOUT}s")
    elif [ "$game_status" != 0 ]; then
      problems+=("the game exited with status $game_status")
    fi
    case "$result" in
      "[OWTEST] RESULT PASS "*)
        if ! [[ $result =~ \ checks=([0-9]+) ]] || [ "${BASH_REMATCH[1]}" -eq 0 ]; then
          problems+=("no checks ran")
        fi
        ;;
      "") problems+=("no RESULT line") ;;
      *) problems+=("${result#\[OWTEST\] }") ;;
    esac
    if [ "$errors" != 0 ]; then
      problems+=("$errors error record(s) in the log")
    fi
    if [ "$early_errors" != 0 ]; then
      echo "note: $early_errors error record(s) from the engine before the game started, not counted"
    fi
    if [ "$workshop_dupes" != 0 ]; then
      echo "note: $workshop_dupes error record(s) for two subscribed Workshop items with one package ID, which the run doesn't load, not counted"
    fi
    if [ ${#problems[@]} -gt 0 ] && [ -n "$parent" ]; then
      case "$outcomes" in
        *" $parent=FAILED "*) problems+=("it builds on $parent, which failed") ;;
      esac
    fi

    took="$(($(date +%s) - started)) s"
    checks=
    if [[ $result =~ \ checks=([0-9]+) ]]; then
      checks=${BASH_REMATCH[1]}
    fi
    if [ ${#problems[@]} -eq 0 ]; then
      echo "PASSED $config: $scenario: ${result#\[OWTEST\] RESULT PASS }"
      outcomes="$outcomes$scenario=PASSED "
      tested_ids="$tested_ids,$(lower "$mods")"
      summary+=("  $config: $scenario passed in $took")
      reasons=
      outcome=PASSED
    else
      failed=1
      reasons=$(printf '%s; ' "${problems[@]}")
      reasons=${reasons%; }
      echo "FAILED $config: $scenario: $reasons"
      outcomes="$outcomes$scenario=FAILED "
      summary+=("  $config: $scenario FAILED in $took ($reasons)")
      outcome=FAILED
    fi
    # The checks the harness skipped, by the words before the colon in each SKIP line, separated by semicolons.
    skipped=$(LC_ALL=C sed -n -E 's/^.*\[OWTEST\] SKIP ([^:]*):.*$/\1/p' "$log_copy" | tr -d '\r' | tr '\t\n' ' ;')
    printf '%s\t%s\t%s\t%s\t%s\t%s\t%s\t%s\n' "$config" "$scenario" "$outcome" "$checks" "$early_errors" "$logged_mods" \
      "${skipped%;}" "$(printf '%s' "$reasons" | tr '\t\n' '  ')" >>"$OUTCOMES"
    # Until a launch has started the test mod, one that doesn't shows a setup the game can't run the tests with, as
    # when it reads another Mods folder than MODS, and every later launch would fail the same way: stop here.
    if [ -n "$start_line" ]; then
      test_mod_started=1
    elif [ "$test_mod_started" = 0 ]; then
      echo
      echo "Summary:"
      printf '%s\n' "${summary[@]}"
      echo
      echo "Logs: $RESULTS"
      die "the test mod didn't start in the run's first launch, so the run stopped there: later launches would fail the same way. Check that the game loads mods from $MODS, as RimWorld 1.7.5031 and later do; this launch's log is $log_copy."
    fi
  done
done

echo
if [ "$ran" = 0 ]; then
  summary+=("  No configuration ran.")
  failed=1
fi
if [ -n "$package" ] && ! copy_diff=$(matches_inventory "$MOD_COPY"); then
  printf '%s\n' "$copy_diff"
  summary+=("  After the last launch, the copy of Old Wounds in Mods wasn't the package's.")
  failed=1
fi

# Writes into TESTED_MODS the run's lines for the game and for each mod from Steam that a launch which passed loaded,
# unless it changed during the run, in place of their earlier lines. The lines of the mods this run didn't load stay,
# as each release group tests other mods. The file is written whole, then moved into place.
record_tested_mods() {
  local line id lid tested new="" recorded="" keys="|" added="" updated=""
  while IFS= read -r line; do
    [ -n "$line" ] || continue
    id=$(field 1 "$line")
    lid=$(lower "$id")
    [ -n "$(field 6 "$line")" ] || continue
    case "$(field 2 "$line")" in "folder "*) continue ;; esac
    case ", $(lower "$changed_in_run")," in *", $lid,"*) continue ;; esac
    if [ "$lid" != "$GAME_ID" ]; then
      case "$tested_ids," in *",$lid,"*) ;; *) continue ;; esac
    fi
    new="$new$(field 1-6 "$line")"$'\n'
    recorded="$recorded, $id"
    # Package ID and source, which together pick a line: the line of another item with this package ID stays.
    keys="$keys$lid:$(field 2 "$line")|"
    tested=$(tested_line "$id" "$(field 2 "$line")")
    if [ -z "$tested" ]; then
      added="$added, $id"
    elif [ "$(field 1-6 "$tested")" != "$(field 1-6 "$line")" ]; then
      updated="$updated, $id"
    fi
  done <<<"$mod_list"
  if ! {
    printf '%s\n' "$MOD_HEADER"
    {
      printf '%s' "$new"
      if [ -f "$TESTED_MODS" ]; then
        awk -F '\t' -v keys="$keys" 'NR > 1 && index(keys, "|" tolower($1) ":" $2 "|") == 0' "$TESTED_MODS"
      fi
    } | awk -F '\t' -v game="$GAME_ID" '{ print (tolower($1) == game ? "0" : "1" tolower($1) " " $2) "\t" $0 }' |
      LC_ALL=C sort -t $'\t' -k 1,1 | cut -f 2-
  } >"$TESTED_MODS.new" || ! mv "$TESTED_MODS.new" "$TESTED_MODS"; then
    rm -f "$TESTED_MODS.new"
    echo "run.sh: couldn't write $TESTED_MODS" >&2
    return 1
  fi
  echo "Recorded as tested in $TESTED_MODS_NAME: ${recorded#, }."
  if [ -n "$added" ]; then
    echo "  New there: ${added#, }."
  fi
  if [ -n "$updated" ]; then
    echo "  At another version than before: ${updated#, }."
  fi
}
check_game
if [ "$record_mods" = 1 ]; then
  if [ "$failed" = 0 ]; then
    record_tested_mods || failed=1
  else
    summary+=("  --record-mods: nothing recorded, as the run didn't pass")
  fi
fi
if [ -n "$mods_differ" ]; then
  summary+=("  WARNING: these differed from the versions last tested: $mods_differ (see $RESULTS/mods.tsv)")
fi
if [ -n "$changed_in_run" ]; then
  summary+=("  WARNING: these changed during the run, so mods.tsv doesn't list the version its launches loaded: $changed_in_run")
fi
echo "Summary:"
printf '%s\n' ${summary[@]+"${summary[@]}"}
if [ -n "$perf_pairs" ]; then
  perf_report "${configs[0]}"
  perf_load_report "${configs[0]}"
fi
echo
echo "Logs: $RESULTS"
exit "$failed"
