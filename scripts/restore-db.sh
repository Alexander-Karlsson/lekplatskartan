#!/usr/bin/env bash
set -euo pipefail

# shellcheck source=scripts/backup-common.sh
source "$(dirname -- "${BASH_SOURCE[0]}")/backup-common.sh"

local_dir='' force=false archive=latest
while (($#)); do
    case $1 in
        --local-dir) local_dir=${2:?Path required after --local-dir}; shift ;;
        --backup) archive=${2:?Name required after --backup}; shift ;;
        --force-production) force=true ;;
        --help) printf 'Usage: %s [--local-dir DIR] [--backup NAME|latest] [--force-production]\n' "$0"; exit 0 ;;
        *) die 'Unknown option. See --help.' ;;
    esac
    shift
done

for tool in python3 psql pg_restore; do
    require_command "$tool"
done
target_database=$(db TARGET_DATABASE_URL)
if ! $force; then
    production_database=$(db BACKUP_DATABASE_URL)
    [[ $target_database != "$production_database" ]] ||
        die 'Restore target database name must differ from production. Use --force-production only for intentional recovery.'
fi
configure_archive

if [[ $archive == latest ]]; then
    archives=$(list_archives | LC_ALL=C sort)
    archive=${archives##*$'\n'}
fi
[[ $archive =~ $archive_pattern ]] || die 'No matching backup. Select an archive produced by backup-db.sh.'

umask 077
temp_dir=$(mktemp -d)
trap 'rm -rf -- "$temp_dir"' EXIT
trap 'exit 130' INT
trap 'exit 143' TERM
if [[ -n $local_dir ]]; then
    cp -- "$archive_dir/$archive" "$temp_dir/$archive"
else
    aws_backup s3 cp --only-show-errors "$(s3_archive "$archive")" "$temp_dir/$archive"
fi

# Extensions belong to the target cluster. Keep any installed PostGIS extension intact.
pg_restore --list "$temp_dir/$archive" |
    sed -E '/^[0-9]+; [0-9]+ [0-9]+ (EXTENSION |COMMENT - EXTENSION )/s/^/;/' > "$temp_dir/restore.list"
actual_database=$(db TARGET_DATABASE_URL psql -X -w -At -v ON_ERROR_STOP=1 -c 'SELECT current_database();')
[[ $actual_database == "$target_database" ]] || die 'The server reported a different target database name. Use a direct connection.'
db TARGET_DATABASE_URL psql -X -w -v ON_ERROR_STOP=1 -c 'CREATE EXTENSION IF NOT EXISTS postgis;'
db TARGET_DATABASE_URL pg_restore --no-password --dbname="$target_database" \
    --clean --if-exists --no-owner --no-acl --single-transaction --exit-on-error \
    --use-list="$temp_dir/restore.list" "$temp_dir/$archive"
db TARGET_DATABASE_URL psql -X -w -v ON_ERROR_STOP=1 -c 'SELECT postgis_full_version();' \
    -c 'SELECT count(*) AS places FROM public.places;'
printf 'Restored %s\n' "$archive"
