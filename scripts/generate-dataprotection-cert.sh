#!/usr/bin/env bash
set -euo pipefail

if (($# != 2)); then
    printf 'Usage: %s PFX_BASE64_FILE PASSWORD_FILE\n' "$0" >&2
    exit 2
fi

pfx_file=$1
password_file=$2
umask 077
set -o noclobber
tmp_dir=$(mktemp -d)
pfx_created=false password_created=false generated=false

cleanup() {
    rm -rf -- "$tmp_dir"
    if ! $generated; then
        if $pfx_created; then rm -f -- "$pfx_file"; fi
        if $password_created; then rm -f -- "$password_file"; fi
    fi
}
trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM

# Reserve both paths without overwriting existing files.
: > "$pfx_file"
pfx_created=true
: > "$password_file"
password_created=true
chmod 600 -- "$pfx_file" "$password_file"

openssl rand -hex 32 >| "$password_file"
openssl req -x509 -newkey rsa:3072 -sha256 -noenc -quiet -days 3650 \
    -subj '/CN=Lekplatskartan Data Protection' -addext 'keyUsage=critical,keyEncipherment' \
    -keyout "$tmp_dir/key.pem" -out "$tmp_dir/cert.pem"
openssl pkcs12 -export -in "$tmp_dir/cert.pem" -inkey "$tmp_dir/key.pem" \
    -passout "file:$password_file" -out "$tmp_dir/cert.pfx"
openssl base64 -A -in "$tmp_dir/cert.pfx" >| "$pfx_file"
generated=true
