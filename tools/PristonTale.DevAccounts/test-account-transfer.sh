#!/usr/bin/env bash
# Exercise the actual CLI against disposable SQLite copies. No production DB writes.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
cd "$ROOT"
if [[ $# != 1 || ! -f "$1" ]]; then echo 'Usage: bash tools/PristonTale.DevAccounts/test-account-transfer.sh <stopped schema-40 world db>' >&2; exit 2; fi
SOURCE="$(realpath "$1")"
WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT
umask 077
mkdir "$WORK/journal"
python3 - "$SOURCE" "$WORK" <<'PY'
import sqlite3, sys
from pathlib import Path
source, work = Path(sys.argv[1]), Path(sys.argv[2])
with sqlite3.connect(source.as_uri()+'?mode=ro', uri=True) as db:
    for name in ['source.db','target.db']:
        with sqlite3.connect(work/name) as out: db.backup(out)
PY
PROJECT=tools/PristonTale.DevAccounts
dotnet build "$PROJECT" -c Release -m:1 -warnaserror >/dev/null
cli(){ dotnet run --project "$PROJECT" -c Release --no-build -- "$@"; }
USER="transfer_$(python3 -c 'import secrets; print(secrets.token_hex(5))')"
CHAR="T$(python3 -c 'import secrets; print(secrets.token_hex(5))')"
CHAR2="T$(python3 -c 'import secrets; print(secrets.token_hex(5))')"
PASS="$(python3 -c 'import secrets; print(secrets.token_hex(16))')"
NEWPASS="$(python3 -c 'import secrets; print(secrets.token_hex(16))')"
printf '%s\n' "$PASS" | cli create-account "$USER" --password-stdin --sqlite "$WORK/source.db"
cli add-char "$USER" "$CHAR" Knight 20 --sqlite "$WORK/source.db"
cli add-char "$USER" "$CHAR2" Knight 10 --sqlite "$WORK/source.db"
# Non-playable test fixture: exercise raw state preservation with distinctive payloads, including 64-bit values.
# Native gameplay/codec restore must still be tested with a real populated account before release.
python3 - "$WORK/source.db" "$USER" "$CHAR" <<'PY'
import sqlite3, sys, json, uuid
with sqlite3.connect(sys.argv[1]) as db:
    account=db.execute('SELECT id FROM accounts WHERE user_id=?',(sys.argv[2],)).fetchone()[0]
    item=lambda: {'InstanceId':str(uuid.uuid4()), 'Code':123, 'Count':2, 'Anchor':0, 'Slot':None,'UpgradeLevel':7,'DurabilityCurrent':11,'DurabilityMax':12,'JobSpecMask':1,'Roll':{'TestMarker':42}}
    saved=lambda:json.dumps({'Version':1,'Items':[item()], 'Revision':3},separators=(',',':'))
    db.execute('UPDATE characters SET inventory=?,exp=?,money=?,save_seq=? WHERE name=?',(saved(),9223372036854770000,12345,9,sys.argv[3]))
    db.execute('INSERT INTO warehouses(account_id,money,items,revision) VALUES(?,?,?,?)',(account,123,saved(),2))
    db.execute('UPDATE accounts SET gm_level=4,is_tester=1 WHERE id=?',(account,))
PY
printf '%s\n' "$PASS" | cli transfer-export "$USER" "$WORK/account.json" "$WORK/journal" --sqlite "$WORK/source.db"
# Wrong password must not create a file.
if printf '%s\n' 'wrong-password' | cli transfer-export "$USER" "$WORK/wrong.json" "$WORK/journal" --sqlite "$WORK/source.db"; then echo 'FAIL: invalid password accepted'; exit 1; fi
test ! -e "$WORK/wrong.json"
# Force an error on the second character after the first insert and account creation.
python3 - "$WORK/target.db" "$CHAR2" <<'PY_ROLLBACK'
import sqlite3, sys
with sqlite3.connect(sys.argv[1]) as db:
    name=sys.argv[2]
    assert name.isalnum()
    db.execute(f"CREATE TRIGGER transfer_test_abort BEFORE INSERT ON characters WHEN NEW.name='{name}' BEGIN SELECT RAISE(ABORT,'forced test failure'); END")
PY_ROLLBACK
if printf '%s\n' "$NEWPASS" | cli transfer-import "$USER" "$WORK/account.json" "$WORK/journal" --sqlite "$WORK/target.db"; then echo 'FAIL: forced insert failure accepted'; exit 1; fi
python3 - "$WORK/target.db" "$USER" "$CHAR" "$CHAR2" <<'PY_ROLLBACK'
import sqlite3, sys
with sqlite3.connect(sys.argv[1]) as db:
    assert not db.execute('SELECT id FROM accounts WHERE user_id=?',(sys.argv[2],)).fetchall()
    assert not db.execute('SELECT id FROM characters WHERE name IN (?,?)',tuple(sys.argv[3:])).fetchall()
    db.execute('DROP TRIGGER transfer_test_abort')
print('PASS: rollback after partial writes')
PY_ROLLBACK
printf '%s\n' "$NEWPASS" | cli transfer-import "$USER" "$WORK/account.json" "$WORK/journal" --sqlite "$WORK/target.db"
printf '%s\n' "$NEWPASS" | cli transfer-export "$USER" "$WORK/roundtrip.json" "$WORK/journal" --sqlite "$WORK/target.db"
python3 - "$WORK" "$USER" <<'PY'
import json, sqlite3, sys
from pathlib import Path
p=Path(sys.argv[1]); a=json.loads((p/'account.json').read_bytes()); b=json.loads((p/'roundtrip.json').read_bytes())
assert a==b,'Native account state changed on roundtrip'
assert a['schema']=='priston.universal/2' and len(a['characters'])==2
assert a['warehouses'][0]['money']==123
assert a['warehouses'][0]['revision']==2
with sqlite3.connect(p/'target.db') as db:
    assert db.execute('PRAGMA integrity_check').fetchone()==('ok',)
    assert not db.execute('PRAGMA foreign_key_check').fetchall()
    assert db.execute('SELECT gm_level,is_tester,is_blocked FROM accounts WHERE user_id=?',(sys.argv[2],)).fetchone()==(0,0,0)
    assert db.execute('SELECT max(save_seq) FROM characters WHERE account_id=(SELECT id FROM accounts WHERE user_id=?)',(sys.argv[2],)).fetchone()==(0,)
# Force a bad payload with a valid root but bad row. It must not leave an account behind.
a['characters'][1]['name']='UniqueBadName'
a['characters'][1]['slot']=a['characters'][0]['slot']
(p/'bad.json').write_text(json.dumps(a))
print('PASS: native JSON roundtrip, exact persisted state, clean permissions, SQLite integrity')
PY
if printf '%s\n' "$NEWPASS" | cli transfer-import "${USER}_dup" "$WORK/account.json" "$WORK/journal" --sqlite "$WORK/target.db"; then echo 'FAIL: duplicate account data accepted'; exit 1; fi
if printf '%s\n' "$NEWPASS" | cli transfer-import "${USER}_bad" "$WORK/bad.json" "$WORK/journal" --sqlite "$WORK/target.db"; then echo 'FAIL: malformed backup accepted'; exit 1; fi
python3 - "$WORK/target.db" "$USER" <<'PY'
import sqlite3, sys
with sqlite3.connect(sys.argv[1]) as db:
    assert not db.execute('SELECT id FROM accounts WHERE user_id IN (?,?)',(sys.argv[2]+'_dup',sys.argv[2]+'_bad')).fetchall()
print('PASS: refusal leaves no partially imported account')
PY
