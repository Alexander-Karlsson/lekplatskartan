#!/usr/bin/env bash
# Shared by the backup and restore scripts.

script_dir=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)
archive_pattern='^lekplatskartan-[0-9]{8}T[0-9]{6}Z-[a-zA-Z0-9]{8}\.dump$'

die() {
    printf '%s\n' "$*" >&2
    exit 1
}

require_command() {
    command -v "$1" >/dev/null || die "Required command missing: $1"
}

db() {
    python3 "$script_dir/backup-db-env.py" "$@"
}

configure_archive() {
    backup_prefix=${BACKUP_PREFIX:-database}
    archive_dir=''
    [[ $backup_prefix =~ ^[a-zA-Z0-9_-]+(/[a-zA-Z0-9_-]+)*$ ]] || die 'Invalid BACKUP_PREFIX.'
    if [[ -n $local_dir ]]; then
        archive_dir=${local_dir%/}/$backup_prefix
        return
    fi
    for key in BACKUP_S3_ENDPOINT BACKUP_S3_BUCKET BACKUP_S3_ACCESS_KEY_ID BACKUP_S3_SECRET_ACCESS_KEY; do
        [[ -n ${!key:-} ]] || die "$key is required."
    done
    [[ $BACKUP_S3_ENDPOINT =~ ^https://[a-zA-Z0-9.-]+(:[0-9]+)?/?$ ]] || die 'BACKUP_S3_ENDPOINT must be an HTTPS origin.'
    [[ $BACKUP_S3_BUCKET =~ ^[a-z0-9][a-z0-9.-]{1,61}[a-z0-9]$ ]] || die 'Invalid BACKUP_S3_BUCKET.'
    require_command aws
}

s3_archive() {
    printf 's3://%s/%s/%s' "$BACKUP_S3_BUCKET" "$backup_prefix" "$1"
}

aws_backup() {
    AWS_ACCESS_KEY_ID=$BACKUP_S3_ACCESS_KEY_ID AWS_SECRET_ACCESS_KEY=$BACKUP_S3_SECRET_ACCESS_KEY \
        AWS_SESSION_TOKEN='' AWS_DEFAULT_REGION=${BACKUP_S3_REGION:-auto} AWS_REGION=${BACKUP_S3_REGION:-auto} \
        AWS_REQUEST_CHECKSUM_CALCULATION=when_required AWS_RESPONSE_CHECKSUM_VALIDATION=when_required \
        AWS_EC2_METADATA_DISABLED=true AWS_PAGER='' \
        aws --endpoint-url "$BACKUP_S3_ENDPOINT" "$@"
}

list_archives() {
    if [[ -n $local_dir ]]; then
        find "$archive_dir" -maxdepth 1 -type f -print0
    else
        aws_backup s3api list-objects-v2 --bucket "$BACKUP_S3_BUCKET" --prefix "$backup_prefix/lekplatskartan-" \
            --query 'Contents[].Key' --output json |
            python3 -c 'import json, sys
for key in json.load(sys.stdin) or []:
    sys.stdout.buffer.write(key.encode() + b"\0")'
    fi | {
        while IFS= read -r -d '' key; do
            name=${key##*/}
            if [[ $name =~ $archive_pattern && $key == "${archive_dir:-$backup_prefix}/$name" ]]; then
                printf '%s\n' "$name"
            fi
        done
    }
}
