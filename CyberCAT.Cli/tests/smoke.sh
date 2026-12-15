#!/bin/bash
# Smoke tests for cp7save against a copy of a real save.
#
# Usage: CyberCAT.Cli/tests/smoke.sh [path-to-save-directory-with-sav.dat]
# Default: data/ManualSave-592 (or set CP7_TEST_SAVE to the sav.dat path).
#
# The script never touches the source save: it copies it to /tmp/cp7-smoke-save and works there.
set -u

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/../.." && pwd)"
CLI="$REPO_ROOT/CyberCAT.Cli/bin/Release/net11.0/cp7save"

SAVE="${1:-}"
if [ -z "$SAVE" ]; then
    if [ -n "${CP7_TEST_SAVE:-}" ]; then
        SAVE="$(dirname "$CP7_TEST_SAVE")"
    elif [ -d "$REPO_ROOT/data/ManualSave-592" ]; then
        SAVE="$REPO_ROOT/data/ManualSave-592"
    else
        echo "No save specified: pass a save directory as argument, set CP7_TEST_SAVE, or have data/ManualSave-592" >&2
        exit 2
    fi
fi

if [ ! -x "$CLI" ]; then
    echo "cp7save not built: run 'dotnet build CyberCAT.Cli/CyberCAT.Cli.csproj -c Release' first" >&2
    exit 2
fi

DIR=/tmp/cp7-smoke-save
PERKS_JSON="$REPO_ROOT/CP2077SaveEditor/Resources/Perks.json"
PERK_TYPE=$(python3 -c "import json;print(json.load(open('$PERKS_JSON'))[0]['Type'])")
PASS=0; FAIL=0

run() { # name, expect_exit, command...
    local name="$1"; local expect="$2"; shift 2
    "$@" > /tmp/cp7-last.out 2>&1; local code=$?
    if [ "$code" = "$expect" ]; then PASS=$((PASS+1)); echo "ok   $name";
    else FAIL=$((FAIL+1)); echo "FAIL $name (exit $code, expected $expect)"; head -3 /tmp/cp7-last.out | sed 's/^/     /'; fi
}
check() { # name, 0=pass
    if [ "$2" = "0" ]; then PASS=$((PASS+1)); echo "ok   $1"; else FAIL=$((FAIL+1)); echo "FAIL $1"; fi
}
json_ok() { python3 -m json.tool < /tmp/cp7-last.out > /dev/null 2>&1; }
hash_of() { "$CLI" -s "$DIR/sav.dat" info | grep "Save hash" | awk '{print $NF}'; }

rm -rf "$DIR" && cp -r "$SAVE" "$DIR"
S="-s $DIR/sav.dat"
H_SRC0=$($CLI -s "$SAVE/sav.dat" info | grep "Save hash" | awk '{print $NF}')

echo "== A. info/verify/dump"
run "info" 0 $CLI $S info
run "info --json" 0 $CLI $S info --json; json_ok; check "info json parses" $?
run "verify" 0 $CLI $S verify
check "verify reports stable" $(grep -q "round-trip: stable" /tmp/cp7-last.out && echo 0 || echo 1)
run "dump" 0 $CLI $S dump
check "dump lists nodes" $([ -s /tmp/cp7-last.out ] && echo 0 || echo 1)

echo "== B. parsing"
run "inventory" 0 $CLI $S inventory
check "inventory lists items" $([ -s /tmp/cp7-last.out ] && echo 0 || echo 1)
run "inventory --search" 0 $CLI $S inventory --search money
run "inventory --container player" 0 $CLI $S inventory --container player
run "inventory --json" 0 $CLI $S inventory --json; json_ok; check "inventory json parses" $?
run "perk list --all (flag passthrough)" 0 $CLI $S perk list --all
run "perk list" 0 $CLI $S perk list
run "inventory bad flag" 1 $CLI $S inventory --bogus

echo "== C. money"
MONEY0=$($CLI $S info | grep "Money" | grep -oE "[0-9,]+" | head -1)
run "money set 5000" 0 $CLI $S money set 5000
$CLI $S info | grep "Money" | grep -q "5,000"; check "money=5000 persisted" $?
run "money add 500" 0 $CLI $S money add 500
$CLI $S info | grep "Money" | grep -q "5,500"; check "money=5500 persisted" $?
run "money remove huge (clamp)" 0 $CLI $S money remove 999999999
$CLI $S info | grep -qE "Money +0$"; check "money clamped to 0" $?
run "money bad number" 1 $CLI $S money set abc
run "money bad action" 1 $CLI $S money bogus 5
run "money restore" 0 $CLI $S money set "$MONEY0"

echo "== D. player"
run "level set 40" 0 $CLI $S level set 40
$CLI $S info | grep -qE "Level +40"; check "level=40 persisted" $?
run "level set 99 clamps" 0 $CLI $S level set 99
$CLI $S info | grep -qE "Level +60"; check "level clamped 60" $?
run "level set 1 restore" 0 $CLI $S level set 1
run "xp set 1234" 0 $CLI $S xp set 1234
$CLI $S info | grep -q "xp 1234/"; check "xp=1234 persisted" $?
run "attribute set strength 10" 0 $CLI $S attribute set strength 10
$CLI $S info | grep -q "Strength 10"; check "strength=10 persisted" $?
run "attribute bogus" 1 $CLI $S attribute set wisdom 5
run "skill set streetcred 5" 0 $CLI $S skill set streetcred 5
$CLI $S info | grep -q "StreetCred 5"; check "streetcred=5 persisted" $?
run "perk-points add 10" 0 $CLI $S perk-points add 10
$CLI $S info | grep -qE "Primary points +10 unspent"; check "perk points=10" $?
run "perk-points set 0" 0 $CLI $S perk-points set 0
run "perk set $PERK_TYPE 1 --charge" 0 $CLI $S perk set "$PERK_TYPE" 1 --charge
run "perk set bogus" 1 $CLI $S perk set NotAPerk 1
run "cyberware get" 0 $CLI $S cyberware get
run "cyberware set 5" 0 $CLI $S cyberware set 5
$CLI $S cyberware get | grep -q "+5"; check "cyberware=5 persisted" $?
run "cyberware set 0 restore" 0 $CLI $S cyberware set 0

echo "== E. facts"
run "facts list" 0 $CLI $S facts list
FACT=$(grep -oE "^  [A-Za-z0-9#.-]+" /tmp/cp7-last.out | head -1 | sed 's/^ *//')
if [ -n "$FACT" ]; then
    run "facts set '$FACT' 2" 0 $CLI $S facts set "$FACT" 2
    $CLI $S facts list | grep -qE "$FACT +2$"; check "fact value=2 persisted" $?
fi
run "facts set unknown" 1 $CLI $S facts set NotAFact 1

echo "== F. items"
$CLI $S inventory --json > /tmp/cp7-inv.json
HASH=$(python3 -c "
import json
items=json.load(open('/tmp/cp7-inv.json'))
m=[i for i in items if i['name']=='Items.CommonMaterial1']
print(hex(m[0]['tweakId']) if m else '')")
QTY0=$(python3 -c "
import json
items=json.load(open('/tmp/cp7-inv.json'))
m=[i for i in items if i['name']=='Items.CommonMaterial1']
print(sum(i['quantity'] or 0 for i in m) if m else 0)")
echo "   (CommonMaterial1 hash=$HASH qty=$QTY0)"
if [ -n "$HASH" ]; then
    # Clear existing stacks first, so every check below sees exactly one known stack
    run "remove-item all stacks" 0 $CLI $S remove-item "$HASH" 999999999
    $CLI $S inventory --json | python3 -c "
import json,sys
items=json.load(sys.stdin)
sys.exit(0 if not any(i['name']=='Items.CommonMaterial1' for i in items) else 1)"; check "item removed" $?
    run "add-item $HASH 5" 0 $CLI $S add-item "$HASH" 5
    QTY1=$($CLI $S inventory --json | python3 -c "
import json,sys
items=json.load(sys.stdin)
m=[i for i in items if i['name']=='Items.CommonMaterial1']
print(sum(i['quantity'] or 0 for i in m) if m else -1)")
    check "add-item created stack of 5 (qty=$QTY1)" $([ "$QTY1" = "5" ] && echo 0 || echo 1)
    run "set-qty $HASH 99" 0 $CLI $S set-qty "$HASH" 99
    QTY2=$($CLI $S inventory --json | python3 -c "
import json,sys
items=json.load(sys.stdin)
m=[i for i in items if i['name']=='Items.CommonMaterial1']
print(sum(i['quantity'] or 0 for i in m) if m else -1)")
    check "set-qty=99" $([ "$QTY2" = "99" ] && echo 0 || echo 1)
    run "remove-item $HASH 99" 0 $CLI $S remove-item "$HASH" 99
    QTY3=$($CLI $S inventory --json | python3 -c "
import json,sys
items=json.load(sys.stdin)
m=[i for i in items if i['name']=='Items.CommonMaterial1']
print(sum(i['quantity'] or 0 for i in m) if m else -1)")
    # -1 means no matching item left, which is what removing the whole stack produces
    check "remove-item empties stack" $([ "$QTY3" = "-1" ] || [ "$QTY3" = "0" ] && echo 0 || echo 1)
    run "add-item $HASH $QTY0 restore" 0 $CLI $S add-item "$HASH" "$QTY0"
    run "add-item --stash" 0 $CLI $S add-item "$HASH" 2 --stash
    $CLI $S inventory --container stash --json | python3 -c "
import json,sys
items=json.load(sys.stdin)
sys.exit(0 if any(i['name']=='Items.CommonMaterial1' for i in items) else 1)"; check "item in stash" $?
fi
run "add-item bogus" 1 $CLI $S add-item 0xDEADBEEF 1
run "to-stash non-stashable" 1 $CLI $S to-stash "$HASH"

echo "== G. safety"
H_BEFORE=$(hash_of)
run "dry-run money set" 0 $CLI $S money set 777777 --dry-run
H_AFTER=$(hash_of)
check "dry-run changed nothing" $([ "$H_BEFORE" = "$H_AFTER" ] && echo 0 || echo 1)
rm -rf /tmp/cp7-smoke-save2
run "--output save-as" 0 $CLI $S money set 111 --output /tmp/cp7-smoke-save2
check "save-as written" $([ -f /tmp/cp7-smoke-save2/sav.dat ] && echo 0 || echo 1)
H_ORIG=$(hash_of)
check "original untouched by save-as" $([ "$H_ORIG" = "$H_AFTER" ] && echo 0 || echo 1)
for i in 1 2 3 4 5 6 7; do $CLI $S money set $i > /dev/null 2>&1; done
BAKS=$(ls "$DIR"/sav.*.bak 2>/dev/null | wc -l | tr -d ' ')
check "backup rotation keeps 5 (got $BAKS)" $([ "$BAKS" = "5" ] && echo 0 || echo 1)
check "sav.old exists" $([ -f "$DIR/sav.old" ] && echo 0 || echo 1)
H_REAL=$($CLI -s "$SAVE/sav.dat" info | grep "Save hash" | awk '{print $NF}')
check "source save untouched" $([ "$H_REAL" = "$H_SRC0" ] && echo 0 || echo 1)

echo "== H. errors"
run "nonexistent save" 1 $CLI -s /tmp/nope/sav.dat info
run "unknown command" 1 $CLI bogus-cmd
run "help" 0 $CLI --help
run "version" 0 $CLI --version

echo
echo "PASS=$PASS FAIL=$FAIL"
[ "$FAIL" = "0" ]
