#!/usr/bin/env bash
set -euo pipefail

# Use PGHOST, PGPORT, PGUSER and PGPASSWORD for a local role that can create databases and PostGIS.
cd -- "$(dirname -- "${BASH_SOURCE[0]}")"
export PGHOST=${PGHOST:-localhost} PGPORT=${PGPORT:-5432}
unset PGHOSTADDR PGSERVICE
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
[[ ! -e $work_dir/$BACKUP_PREFIX ]]
mkdir -- "$work_dir/$BACKUP_PREFIX"
expired=$work_dir/$BACKUP_PREFIX/lekplatskartan-20000101T000000Z-abcd1234.dump
other=$work_dir/$BACKUP_PREFIX/keep.dump
touch -- "$expired" "$other"
./backup-db.sh --local-dir "$work_dir"
[[ ! -e $expired && -f $other ]]

if TARGET_DATABASE_URL="$BACKUP_DATABASE_URL?sslmode=prefer" ./restore-db.sh --local-dir "$work_dir"; then
    printf 'Restore incorrectly accepted the production database as target.\n' >&2
    exit 1
fi
./restore-db.sh --local-dir "$work_dir"
archives=("$work_dir/$BACKUP_PREFIX"/lekplatskartan-*.dump)
[[ ${#archives[@]} == 1 ]]
./restore-db.sh --local-dir "$work_dir" --backup "${archives[0]##*/}"
result=$(psql -X -w -v ON_ERROR_STOP=1 --dbname="$target_db" -Atc 'SELECT id, ST_AsText(location) FROM public.places;')
[[ $result == '1|POINT(12 58)' ]]
printf 'Backup round-trip, safety guard and retention passed.\n'
