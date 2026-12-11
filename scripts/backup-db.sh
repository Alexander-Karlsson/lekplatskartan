#!/usr/bin/env bash
set -euo pipefail

# shellcheck source=scripts/backup-common.sh
source "$(dirname -- "${BASH_SOURCE[0]}")/backup-common.sh"

local_dir='' dry_run=false
while (($#)); do
    case $1 in
        --local-dir) local_dir=${2:?Path required after --local-dir}; shift ;;
        --dry-run) dry_run=true ;;
        --help) printf 'Usage: %s [--local-dir DIR] [--dry-run]\n' "$0"; exit 0 ;;
        *) die 'Unknown option. See --help.' ;;
    esac
    shift
done

require_command python3
db BACKUP_DATABASE_URL --check-backup-source
configure_archive
retention_days=${BACKUP_RETENTION_DAYS:-30}
[[ $retention_days =~ ^[1-9][0-9]{0,3}$ ]] || die 'BACKUP_RETENTION_DAYS must be between 1 and 9999.'
if $dry_run; then
    printf 'Dry run. Would dump PostgreSQL in custom format, store it and prune matching backups older than %s days.\n' "$retention_days"
    exit 0
fi

for tool in psql pg_dump pg_restore; do
    require_command "$tool"
done
server_version=$(db BACKUP_DATABASE_URL psql -X -w -At -c 'SHOW server_version_num;')
[[ $server_version =~ ^[0-9]+$ ]] || die 'Could not determine the PostgreSQL server major version.'
server_major=$((server_version / 10000))
client_version=$(pg_dump --version)
[[ $client_version =~ ^pg_dump\ \(PostgreSQL\)\ ([0-9]+)(\.|$) ]] || die 'Could not determine the pg_dump major version.'
client_major=${BASH_REMATCH[1]}
((client_major >= server_major)) ||
    die "pg_dump major version $client_major is older than server major version $server_major. Install PostgreSQL client $server_major or newer."

umask 077
temp_dir=$(mktemp -d "${TMPDIR:-/tmp}/lekplatskartan-backup.XXXXXXXX")
trap 'rm -rf -- "$temp_dir"' EXIT
trap 'exit 130' INT
trap 'exit 143' TERM
archive=lekplatskartan-$(date -u +%Y%m%dT%H%M%SZ)-${temp_dir: -8}.dump
db BACKUP_DATABASE_URL pg_dump --no-password --format=custom --file="$temp_dir/$archive"
pg_restore --list "$temp_dir/$archive" > /dev/null

if [[ -n $local_dir ]]; then
    mkdir -p -- "$archive_dir"
    # Rename within the destination filesystem so readers see only complete archives.
    pending=$(mktemp "$archive_dir/.pending.XXXXXXXX")
    trap 'rm -f -- "$pending"; rm -rf -- "$temp_dir"' EXIT
    cp -- "$temp_dir/$archive" "$pending"
    mv -- "$pending" "$archive_dir/$archive"
else
    aws_backup s3 cp --only-show-errors "$temp_dir/$archive" "$(s3_archive "$archive")"
fi
printf 'Stored %s\n' "$archive"

cutoff=$(date -u -d "$retention_days days ago" +%Y%m%dT%H%M%SZ)
archives=$(list_archives)
while IFS= read -r previous; do
    timestamp=${previous#lekplatskartan-}
    [[ -n $previous && ${timestamp:0:16} < $cutoff ]] || continue
    if [[ -n $local_dir ]]; then
        rm -- "$archive_dir/$previous"
    else
        aws_backup s3 rm --only-show-errors "$(s3_archive "$previous")"
    fi
    printf 'Pruned %s\n' "$previous"
done <<< "$archives"
