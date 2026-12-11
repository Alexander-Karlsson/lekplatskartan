#!/usr/bin/env bash
set -euo pipefail

# Use PGHOST, PGPORT, PGUSER and PGPASSWORD for a local role that can create databases and PostGIS.
cd -- "$(dirname -- "${BASH_SOURCE[0]}")"
export PGHOST=${PGHOST:-localhost} PGPORT=${PGPORT:-5432}
unset PGHOSTADDR PGSERVICE DATABASE_URL_DIRECT
work_dir=$(mktemp -d)
source_db=lekplatskartan_backup_test_${BASHPID}_source
target_db=lekplatskartan_backup_test_${BASHPID}_target
source_created=false target_created=false
cleanup() {
    if $target_created; then dropdb -w --if-exists -- "$target_db" || true; fi
    if $source_created; then dropdb -w --if-exists -- "$source_db" || true; fi
    rm -rf -- "$work_dir"
}
trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM

createdb -w -- "$source_db"
source_created=true
createdb -w -- "$target_db"
target_created=true
psql -X -w -v ON_ERROR_STOP=1 --dbname="$source_db" <<'SQL'
CREATE EXTENSION postgis;
CREATE TABLE public.places (id integer PRIMARY KEY, location geography(Point,4326));
INSERT INTO public.places VALUES (1, 'SRID=4326;POINT(12 58)');
SQL
psql -X -w -v ON_ERROR_STOP=1 --dbname="$target_db" <<'SQL'
CREATE EXTENSION postgis;
CREATE TABLE public.places (old_column integer);
SQL

export BACKUP_DATABASE_URL="postgresql://$PGHOST:$PGPORT/$source_db"
export TARGET_DATABASE_URL="postgresql://$PGHOST:$PGPORT/$target_db"
export BACKUP_PREFIX=roundtrip BACKUP_RETENTION_DAYS=2
./backup-db.sh --local-dir "$work_dir" --dry-run
BACKUP_DATABASE_URL="postgresql://example%40user:example%3Bvalue@ep-test.eu-central-1.aws.neon.tech/$source_db?sslmode=require&channel_binding=require" \
    ./backup-db.sh --local-dir "$work_dir" --dry-run
[[ ! -e $work_dir/$BACKUP_PREFIX ]]
mkdir -- "$work_dir/$BACKUP_PREFIX"
expired=$work_dir/$BACKUP_PREFIX/lekplatskartan-20000101T000000Z-abcd1234.dump
other=$work_dir/$BACKUP_PREFIX/keep.dump
touch -- "$expired" "$other"

mkdir -- "$work_dir/old-client"
cat > "$work_dir/old-client/pg_dump" <<'SH'
#!/usr/bin/env bash
printf 'pg_dump (PostgreSQL) 9.6.1\n'
SH
chmod +x -- "$work_dir/old-client/pg_dump"
if output=$(PATH="$work_dir/old-client:$PATH" ./backup-db.sh --local-dir "$work_dir" 2>&1) ||
    [[ $output != *'pg_dump major version 9 is older than server major version'* ]]; then
    printf 'Expected the backup to reject an older pg_dump client.\n%s\n' "$output" >&2
    exit 1
fi

./backup-db.sh --local-dir "$work_dir"
[[ ! -e $expired && -f $other ]]

reject_restore() {
    local output
    if output=$("./restore-db.sh" --local-dir "$work_dir" 2>&1) ||
        [[ $output != *'Restore target matches a production host, port and database.'* ]]; then
        printf 'Expected the restore guard to refuse the target.\n%s\n' "$output" >&2
        exit 1
    fi
}

TARGET_DATABASE_URL="$BACKUP_DATABASE_URL?sslmode=prefer" reject_restore
BACKUP_DATABASE_URL="postgresql://LOCALHOST/$source_db" \
    TARGET_DATABASE_URL="postgresql://127.0.0.1:5432/$source_db" reject_restore
BACKUP_DATABASE_URL="postgresql://ep-test.eu-central-1.aws.neon.tech/$source_db" \
    TARGET_DATABASE_URL="postgresql://EP-TEST-POOLER.eu-central-1.aws.neon.tech:5432/$source_db" reject_restore
DATABASE_URL_DIRECT="postgresql://ep-test.eu-central-1.aws.neon.tech/$target_db" \
    TARGET_DATABASE_URL="postgresql://ep-test-pooler.eu-central-1.aws.neon.tech/$target_db" reject_restore

./restore-db.sh --local-dir "$work_dir"
archives=("$work_dir/$BACKUP_PREFIX"/lekplatskartan-*.dump)
[[ ${#archives[@]} == 1 ]]
# This represents a dump from another server into a local database with the same name.
BACKUP_DATABASE_URL="postgresql://other.example.test:$PGPORT/$target_db" \
    ./restore-db.sh --local-dir "$work_dir" --backup "${archives[0]##*/}"
# A separate port on the same host is a different target.
BACKUP_DATABASE_URL="postgresql://$PGHOST:$((PGPORT == 5432 ? 5433 : 5432))/$target_db" \
    ./restore-db.sh --local-dir "$work_dir" --backup "${archives[0]##*/}"
result=$(psql -X -w -v ON_ERROR_STOP=1 --dbname="$target_db" -Atc 'SELECT id, ST_AsText(location) FROM public.places;')
[[ $result == '1|POINT(12 58)' ]]
printf 'Backup round-trip, safety guard and retention passed.\n'
