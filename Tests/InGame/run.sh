#!/usr/bin/env bash
# Runs Old Wounds' in-game tests: builds the mod and the two test mods, installs them and Harmony in RimWorld's Mods
# folder, and starts RimWorld once per scenario in each expansion configuration. macOS only. See Tests/InGame/README.md.
#   Tests/InGame/run.sh [--headless] [--with-mod DIR ...] [--config NAME ...]
set -euo pipefail

ROOT=$(cd "$(dirname "$0")/../.." && pwd)
RIMWORLD_DIR=${RIMWORLD_DIR:-"$HOME/Library/Application Support/Steam/steamapps/common/RimWorld"}
LOG_DIR=${LOG_DIR:-"$HOME/Library/Application Support/Ludeon Studios/RimWorld by Ludeon Studios/Logs"}
HARMONY_DIR=${HARMONY_DIR:-"$HOME/Library/Application Support/Steam/steamapps/workshop/content/294100/2009463077"}
WORK=${OW_TEST_DIR:-"${TMPDIR:-/tmp}/oldwounds-ingame-tests"}
TIMEOUT=${OW_TEST_TIMEOUT:-300}
# Absolute: the build would read a relative path from each project's folder, and the game may not run in this one.
case "$RIMWORLD_DIR" in /*) ;; *) RIMWORLD_DIR="$PWD/$RIMWORLD_DIR" ;; esac
case "$LOG_DIR" in /*) ;; *) LOG_DIR="$PWD/$LOG_DIR" ;; esac
case "$HARMONY_DIR" in /*) ;; *) HARMONY_DIR="$PWD/$HARMONY_DIR" ;; esac
case "$WORK" in /*) ;; *) WORK="$PWD/$WORK" ;; esac

MANAGED_DIR="$RIMWORLD_DIR/RimWorld.app/Contents/MacOS"
GAME="$MANAGED_DIR/RimWorld"
MODS="$RIMWORLD_DIR/Mods"
MOD_COPY="$MODS/OWTest_OldWounds"
HARNESS_COPY="$MODS/OWTest_Harness"
PLAIN_COPY="$MODS/OWTest_Plain"
HARMONY_COPY="$MODS/OWTest_Harmony"
COPIES=("$MOD_COPY" "$HARNESS_COPY" "$PLAIN_COPY" "$HARMONY_COPY")
BACKUP="$WORK/log-backup"
PARKED="$WORK/parked-mods"
RESULTS="$WORK/results"
SAVEDATA="$WORK/savedata"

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
  esac
}

die() {
  echo "run.sh: $*" >&2
  exit 2
}

usage() {
  cat <<EOF
usage: Tests/InGame/run.sh [--headless] [--shots DIR] [--with-mod DIR ...] [--config NAME ...]
       Tests/InGame/run.sh --preview DIR [--mouse X,Y] [--config NAME]
  --headless     start the game with no window
  --shots DIR    save screenshots of the settings page, from each configuration's main scenario, in DIR/<config>/
  --with-mod DIR also load the mod in folder DIR, such as a Workshop item, in every scenario; give it again for more.
                 It is copied into Mods for the run and loads after Harmony, before Old Wounds. remove then loads
                 Harmony too, as the saved colony holds the mod's own data
  --preview DIR  instead of the tests, stage the scene for the Workshop preview and save a screenshot of it in
                 DIR/<config>/ (core unless --config names another); with --mouse, a second one with the mouse at X,Y
                 (in the first one's pixels, from its top left), to show a tooltip
  --config NAME  run only this configuration; give it again for more. NAME is core (no expansion), all, or one of:
                 $DLCS (that expansion alone). By default all seven run.
EOF
}

lower() { printf '%s' "$1" | tr '[:upper:]' '[:lower:]'; }

window_arg=()
screen_width=1280 screen_height=800
shots_dir=
preview=0
mouse=
configs=()
extra_dirs=()
while [ $# -gt 0 ]; do
  case "$1" in
    --headless) window_arg=(-Headless) ;;
    --shots | --preview)
      [ -n "${2:-}" ] || { usage >&2; die "$1 needs a folder"; }
      if [ "$1" = --preview ]; then
        preview=1
      fi
      shots_dir=$2
      shift
      ;;
    --with-mod)
      [ -f "${2:-}/About/About.xml" ] || { usage >&2; die "--with-mod needs a mod's folder, with About/About.xml in it"; }
      extra_dirs+=("$(cd "$2" && pwd)")
      shift
      ;;
    --mouse)
      case "${2:-}" in [0-9]*,[0-9]*) ;; *) usage >&2; die "--mouse needs X,Y" ;; esac
      mouse=$2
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
if [ "$preview" = 1 ]; then
  [ ${#window_arg[@]} -eq 0 ] || die "--preview needs the game's window: leave out --headless"
  [ ${#configs[@]} -le 1 ] || die "--preview takes one configuration"
  [ ${#configs[@]} -eq 1 ] || configs=(core)
  SCENARIOS=(preview)
  # Room for the tests' layout, 1280 x 800, drawn half as large again, at the scale the harness sets, so the tooltip
  # reads in the preview image.
  screen_width=1920 screen_height=1200
elif [ -n "$mouse" ]; then
  die "--mouse goes with --preview"
fi
if [ ${#configs[@]} -eq 0 ]; then
  read -r -a configs <<<"$ALL_CONFIGS"
fi

# The mods given with --with-mod: each one's packageId, read from its About.xml, and the copy it gets in Mods. Any other
# copy in Mods with the same packageId is moved aside for the run, as for Old Wounds and Harmony below.
extra_ids=()
park_ids='githubcreaker\.OldWounds|brrainz\.harmony'
for i in ${extra_dirs[@]+"${!extra_dirs[@]}"}; do
  id=$(xmllint --xpath 'string(/ModMetaData/packageId)' "${extra_dirs[$i]}/About/About.xml" 2>/dev/null) ||
    die "couldn't read the packageId in ${extra_dirs[$i]}/About/About.xml"
  case "$(lower "$id")" in
    "" | *[!a-z0-9._]*) die "${extra_dirs[$i]}/About/About.xml has no packageId the game would take: \"$id\"" ;;
    githubcreaker.oldwounds | brrainz.harmony | owtest.*) die "--with-mod ${extra_dirs[$i]}: the tests already load $id" ;;
  esac
  case " $(lower "${extra_ids[*]-}") " in *" $(lower "$id") "*) die "--with-mod: $id is given twice" ;; esac
  extra_ids+=("$id")
  park_ids="$park_ids|${id//./\\.}"
  COPIES+=("$MODS/OWTest_Extra$((i + 1))")
done

# The game ignores -savedatafolder=<folder> when the folder's path has a "=" in it, and would then use the player's own
# save data.
case "$WORK" in
  *=*) die "the path of the tests' folder, $WORK, has a \"=\" in it, which the game can't take; set OW_TEST_DIR to another folder." ;;
esac
if [ -n "$shots_dir" ]; then
  mkdir -p "$shots_dir" || die "can't make the screenshots' folder, $shots_dir"
  shots_dir=$(cd "$shots_dir" && pwd)
  case "$shots_dir" in *=*) die "the screenshots' folder, $shots_dir, has a \"=\" in it, which the game can't take" ;; esac
fi

[ -x "$GAME" ] || die "RimWorld 1.7 was not found at $GAME; set RIMWORLD_DIR."
[ -d "$MODS" ] || die "RimWorld's Mods folder was not found at $MODS."
[ -d "$LOG_DIR" ] || die "RimWorld's log folder was not found at $LOG_DIR; set LOG_DIR."
[ -f "$HARMONY_DIR/About/About.xml" ] || die "Harmony was not found at $HARMONY_DIR; subscribe to it on the Steam Workshop, or set HARMONY_DIR."
TIMEOUT_BIN=$(command -v timeout || command -v gtimeout) ||
  die "timeout was not found. Recent macOS has its own; on older versions, install GNU's: brew install coreutils"

# One run at a time for this install, this log folder and this tests' folder. Each lock is a folder, which mkdir makes
# only if it isn't there, holding the run's process ID; the run removes it as it ends.
mkdir -p "$WORK" || die "couldn't make the tests' folder, $WORK; set OW_TEST_DIR to another folder."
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
for f in "${COPIES[@]}"; do
  [ ! -e "$f" ] || die "$f is left from a run that didn't finish. Make sure no run is going, then delete it."
done
[ ! -e "$BACKUP" ] || die "$BACKUP holds RimWorld's logs from a run that didn't finish. Copy them back to $LOG_DIR, then delete it."
[ ! -e "$PARKED" ] || die "$PARKED holds mods moved out of $MODS by a run that didn't finish. Move them back to $MODS, then delete it."

# Any other copy of the mod, of Harmony or of a --with-mod mod in Mods, such as the one the build's DeployToRimWorld
# option makes, has a test copy's packageId: the game would load only one of the two. Those are moved aside for the run.
# A Workshop copy can stay: the game adds _steam to its packageId when a local copy has the same one.
to_park=()
for about in "$MODS"/*/About/About.xml; do
  [ -f "$about" ] || continue
  dir=${about%/About/About.xml}
  if LC_ALL=C grep -q -i -E "<packageId>[[:space:]]*($park_ids)[[:space:]]*</packageId>" "$about"; then
    to_park+=("${dir##*/}")
  fi
done

echo "Building the mod and the test mods"
# The harness references the mod's project, so this builds both.
dotnet build "$ROOT/Tests/InGame/Harness" -c Release --disable-build-servers -nologo -v quiet "-p:RimWorldManagedDir=$MANAGED_DIR/"
dotnet build "$ROOT/Tests/InGame/Plain" -c Release --disable-build-servers -nologo -v quiet "-p:RimWorldManagedDir=$MANAGED_DIR/"

saved_logs=()
logs_saved=0

# Invoked by the EXIT trap below, which shellcheck doesn't see. Undoes everything the run changed, then releases the
# locks.
# shellcheck disable=SC2329
cleanup() {
  local status=$? restored=1 parked_back=1 f
  rm -rf "${COPIES[@]}"
  if [ -d "$PARKED" ]; then
    for f in "$PARKED"/*; do
      [ -e "$f" ] || continue
      if [ -e "$MODS/${f##*/}" ] || ! mv "$f" "$MODS/"; then
        parked_back=0
      fi
    done
    if [ "$parked_back" = 1 ]; then
      rm -f "$PARKED/.DS_Store"
      rmdir "$PARKED" || echo "run.sh: $PARKED isn't empty; check it, then delete it" >&2
    else
      echo "run.sh: couldn't move every mod back to $MODS; the rest are in $PARKED" >&2
      status=1
    fi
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
for f in Player.log Player-prev.log; do
  if [ -e "$LOG_DIR/$f" ]; then
    cp -p "$LOG_DIR/$f" "$BACKUP/$f"
    saved_logs+=("$f")
  fi
done
logs_saved=1

if [ ${#to_park[@]} -gt 0 ]; then
  mkdir -p "$PARKED"
  for f in "${to_park[@]}"; do
    echo "Moving Mods/$f aside for the run; it goes back afterwards"
    mv "$MODS/$f" "$PARKED/"
  done
fi

# The game loads mods from the Mods folder, so all four go there, and any --with-mod ones. Harmony and those are copies
# without their PublishedFileId.txt, so the game takes them for local mods.
rsync -a --exclude .DS_Store "$ROOT/Old Wounds/" "$MOD_COPY/"
mkdir -p "$HARNESS_COPY/Assemblies" "$PLAIN_COPY/Assemblies"
rsync -a --exclude .DS_Store "$ROOT/Tests/InGame/Harness/About/" "$HARNESS_COPY/About/"
cp "$ROOT/Tests/InGame/Harness/bin/OWTestHarness.dll" "$HARNESS_COPY/Assemblies/"
rsync -a --exclude .DS_Store "$ROOT/Tests/InGame/Plain/About/" "$PLAIN_COPY/About/"
cp "$ROOT/Tests/InGame/Plain/bin/OWTestPlain.dll" "$PLAIN_COPY/Assemblies/"
cp -RH "$HARMONY_DIR" "$HARMONY_COPY"
rm -f "$HARMONY_COPY/About/PublishedFileId.txt"
for i in ${extra_dirs[@]+"${!extra_dirs[@]}"}; do
  echo "Loading ${extra_ids[$i]} from ${extra_dirs[$i]} in every scenario"
  cp -RH "${extra_dirs[$i]}" "$MODS/OWTest_Extra$((i + 1))"
  rm -f "$MODS/OWTest_Extra$((i + 1))/About/PublishedFileId.txt"
done
extras=$(IFS=,; printf '%s' "${extra_ids[*]-}")

# Before each launch: a 1280 x 800 window (1920 x 1200 for --preview), muted, still running when it isn't the front
# window, no learning helper, and dev mode, as Less Rebuff's tests set them.
write_prefs() {
  mkdir -p "$SAVEDATA/Config"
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

# The expansions of a configuration.
config_dlcs() {
  case "$1" in
    core) echo "" ;;
    all) echo "$DLCS" ;;
    *) echo "$1" ;;
  esac
}

failed=0
summary=()
for config in "${configs[@]}"; do
  dlcs=$(config_dlcs "$config")
  missing=""
  for dlc in $dlcs; do
    [ -d "$RIMWORLD_DIR/Data/$dlc" ] || missing="$missing $dlc"
  done
  if [ -n "$missing" ]; then
    echo
    echo "=== $config: skipped, as these expansions aren't installed:$missing"
    summary+=("  $config: SKIPPED (not installed:$missing)")
    continue
  fi
  echo
  echo "=== $config (expansions: ${dlcs:-none})"
  # Each configuration starts with no save data: its colony is saved in main and loaded in the scenarios after it.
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
      *) mods="brrainz.harmony${extras:+,$extras},githubcreaker.OldWounds,owtest.harness" ;;
    esac
    write_mods_config "$dlcs" "$mods"
    # main starts a quick-test colony; the others start at the main menu, where a test mod loads the saved colony.
    start_arg=()
    if [ "$scenario" = main ] || [ "$scenario" = preview ]; then
      start_arg=(-quicktest)
      if [ -n "$shots_dir" ]; then
        mkdir -p "$shots_dir/$config"
        start_arg+=(-owtestshots="$shots_dir/$config")
      fi
      if [ -n "$mouse" ]; then
        start_arg+=(-owpreviewmouse="$mouse")
      fi
    fi
    parent=$(builds_on "$scenario")
    set +e
    # -NoCrashDialog: a crash ends the game instead of waiting for someone to close a dialog. --foreground lets Ctrl-C
    # reach the game.
    "$TIMEOUT_BIN" --foreground -k 10 "$TIMEOUT" "$GAME" ${start_arg[@]+"${start_arg[@]}"} -NoCrashDialog ${window_arg[@]+"${window_arg[@]}"} \
      -savedatafolder="$SAVEDATA" -owtest="$scenario" -owtestrun="$run_id" >"$RESULTS/stdout-$config-$scenario.txt" 2>&1
    game_status=$?
    set -e
    cp "$LOG_DIR/Player.log" "$log_copy" 2>/dev/null || : >"$log_copy"

    LC_ALL=C grep -a -E '\[OWTEST\] (PASS|FAIL|SKIP) ' "$log_copy" | sed -E 's/^.*\[OWTEST\] /  /' || true
    # Error records, each starting with a line like "2026-12-11 02:15:14.231 ERROR [Verse] ...". Errors the engine logs
    # before the game logs its command line are reported but don't fail the run, as in Less Rebuff's tests.
    read -r errors early_errors < <(LC_ALL=C awk '
      /^[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9] [0-9:.]+ +INFO \[Verse\] Command line arguments:/ { started = 1 }
      /^[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9] [0-9:.]+ +(ERROR|FATAL|CRITICAL) \[/ { if (started) after++; else before++ }
      END { if (!started) { after += before; before = 0 } print after + 0, before + 0 }' "$log_copy")
    result=$(LC_ALL=C grep -a -o -E '\[OWTEST\] RESULT .*' "$log_copy" | tail -n 1 || true)

    problems=()
    if ! LC_ALL=C grep -a -q -F "[OWTEST] start scenario=$scenario run=$run_id" "$log_copy"; then
      problems+=("the log isn't from this launch")
    fi
    if [ "$game_status" = 124 ] || [ "$game_status" = 137 ]; then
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
    if [ ${#problems[@]} -gt 0 ] && [ -n "$parent" ]; then
      case "$outcomes" in
        *" $parent=FAILED "*) problems+=("it builds on $parent, which failed") ;;
      esac
    fi

    took="$(($(date +%s) - started)) s"
    if [ ${#problems[@]} -eq 0 ]; then
      echo "PASSED $config: $scenario: ${result#\[OWTEST\] RESULT PASS }"
      outcomes="$outcomes$scenario=PASSED "
      summary+=("  $config: $scenario passed in $took")
    else
      failed=1
      reasons=$(printf '%s; ' "${problems[@]}")
      reasons=${reasons%; }
      echo "FAILED $config: $scenario: $reasons"
      outcomes="$outcomes$scenario=FAILED "
      summary+=("  $config: $scenario FAILED in $took ($reasons)")
    fi
  done
done

echo
echo "Summary:"
printf '%s\n' ${summary[@]+"${summary[@]}"}
echo
echo "Logs: $RESULTS"
exit "$failed"
