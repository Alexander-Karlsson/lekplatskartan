#!/usr/bin/env bash
set -euo pipefail

cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.."

die() {
    printf '%s\n' "$*" >&2
    exit 1
}

for tool in ss pgrep curl; do
    command -v "$tool" >/dev/null || die "Required command missing: $tool"
done

listeners=$(ss -H -ltnp '( sport = :5080 or sport = :5081 )')
processes=$(pgrep -A -af 'Lekplatskartan[.]Api|E2E[.]Host' || [[ $? == 1 ]]) || die 'Could not check for running API processes.'
if [[ -n $listeners || -n $processes ]]; then
    if [[ -n $listeners ]]; then
        printf 'Ports 5080 or 5081 are already in use:\n%s\n' "$listeners" >&2
    fi
    pids=$(
        {
            awk 'NF { print $1 }' <<< "$processes"
            grep -oE 'pid=[0-9]+' <<< "$listeners" | cut -d= -f2 || true
        } | sort -un | paste -sd ' ' -
    )
    if [[ -n $pids ]]; then
        printf 'Conflicting PIDs: %s\nStop them with: kill %s\n' "$pids" "$pids" >&2
    fi
    if [[ -n $listeners ]] && grep -qvE 'pid=[0-9]+' <<< "$listeners"; then
        printf '%s\n' "For listener PIDs hidden by permissions, run: sudo ss -ltnp '( sport = :5080 or sport = :5081 )'" \
            'Then stop the listener with: sudo kill <PID>' >&2
    fi
    exit 1
fi

export ConnectionStrings__Default="${ConnectionStrings__Default-Host=localhost;Port=5432;Database=lekplatskartan_e2e;Username=lekplatskartan;Password=lekplatskartan-dev}"
export ASPNETCORE_ENVIRONMENT="${ASPNETCORE_ENVIRONMENT:-E2E}"
export Auth__AllowHttp="${Auth__AllowHttp:-true}"
export Auth__RequireConfirmedEmail="${Auth__RequireConfirmedEmail:-true}"
export RateLimits__AuthPerMinute="${RateLimits__AuthPerMinute:-100}"
export Auth__AdminEmails__0="${Auth__AdminEmails__0:-foto-admin@example.test}"

connection_error='Use an unquoted Host, Port, Database, Username and Password connection string.'
[[ $ConnectionStrings__Default != *[$'\r\n']* ]] || die "$connection_error"
declare -A connection=()
IFS=';' read -r -a fields <<< "$ConnectionStrings__Default"
for field in "${fields[@]}"; do
    [[ $field =~ ^[[:blank:]]*$ ]] && continue
    [[ $field =~ ^[[:blank:]]*([[:alpha:]]+)[[:blank:]]*=[[:blank:]]*(.*[^[:blank:]]|)[[:blank:]]*$ ]] || die "$connection_error"
    key=${BASH_REMATCH[1],,}
    value=${BASH_REMATCH[2]}
    case $key in
        host|port|database|username|password) ;;
        *) die "$connection_error" ;;
    esac
    [[ ! -v connection[$key] && $value != [\"\']* ]] || die "$connection_error"
    connection[$key]=$value
done

database=${connection[database]:-}
# Keep the suffix intact within PostgreSQL's 63-byte identifier limit.
[[ $database =~ ^[a-zA-Z0-9_-]{0,59}_e2e$ ]] || die 'Refusing to reset a database without a valid name ending in _e2e.'
[[ -n ${connection[host]:-} && -n ${connection[username]:-} ]] || die "$connection_error"

for tool in psql dropdb createdb; do
    command -v "$tool" >/dev/null || die "PostgreSQL client tool missing: $tool. Install the PostgreSQL client tools or add them to PATH."
done

api=src/Lekplatskartan.Api/bin/Release/net10.0/Lekplatskartan.Api.dll
host=tests/Lekplatskartan.E2E.Host/bin/Release/net10.0/Lekplatskartan.E2E.Host.dll
importer=src/Lekplatskartan.Importer/bin/Release/net10.0/Lekplatskartan.Importer.dll
web_root=$PWD/web/dist
if [[ ${1:-} == --build ]]; then
    shift
    dotnet build -c Release
    npm --prefix web ci
    npm --prefix web run build
fi
for artifact in "$api" "$host" "$importer" "$web_root/index.html"; do
    [[ -f $artifact ]] || die "Missing build output: $artifact. Run scripts/e2e.sh --build."
done
temp_root=$(cd -- "${TMPDIR:-/tmp}" && pwd -P)

(
    unset PGHOSTADDR PGSERVICE
    export PGHOST="${connection[host]}" PGPORT="${connection[port]:-5432}"
    export PGUSER="${connection[username]}" PGPASSWORD="${connection[password]:-}" PGDATABASE=postgres

    can_create=$(psql -X -w -Atc 'SELECT rolcreatedb OR rolsuper FROM pg_roles WHERE rolname = current_user')
    [[ $can_create == t ]] || die "PostgreSQL role $PGUSER cannot create databases. The test database was left intact."
    dropdb --no-password --if-exists --force --maintenance-db=postgres -- "$database"
    createdb --no-password --maintenance-db=postgres -- "$database"
)
dotnet run -c Release --no-build --project src/Lekplatskartan.Importer -- osm --file tests/fixtures/pilot-sample.osm

mail_dir='' photo_root='' log_dir=''
api_pids=()
cleanup() {
    local status=$?
    if ((${#api_pids[@]})); then
        kill "${api_pids[@]}" 2>/dev/null || true
        wait "${api_pids[@]}" 2>/dev/null || true
    fi
    rm -rf -- ${mail_dir:+"$mail_dir"} ${photo_root:+"$photo_root"} || true
    if [[ $status != 0 && -n $log_dir ]]; then
        printf 'E2E failed. API logs: %s/api.log and %s/e2e-host.log\n' "$log_dir" "$log_dir" >&2
    fi
    exit "$status"
}
trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM

mail_dir=$(mktemp -d "$temp_root/lekplatskartan-e2e-mail.XXXXXXXX")
photo_root=$(mktemp -d "$temp_root/lekplatskartan-e2e-photos.XXXXXXXX")
log_dir=$(mktemp -d "$temp_root/lekplatskartan-e2e-logs.XXXXXXXX")
export Email__PickupDirectory="$mail_dir" Storage__FileSystem__Root="$photo_root"
printf 'E2E database: %s on %s:%s | photo root: %s | mail dir: %s\n' \
    "$database" "${connection[host]}" "${connection[port]:-5432}" "$photo_root" "$mail_dir"
printf 'API logs: %s/api.log and %s/e2e-host.log\n' "$log_dir" "$log_dir"

dotnet "$api" --urls http://localhost:5080 --webroot "$web_root" > "$log_dir/api.log" 2>&1 &
api_pids+=("$!")
dotnet "$host" "$web_root" > "$log_dir/e2e-host.log" 2>&1 &
api_pids+=("$!")

for port in 5080 5081; do
    curl --retry 30 --retry-connrefused --retry-delay 1 --max-time 5 --retry-max-time 40 \
        --fail --silent --show-error --output /dev/null "http://localhost:$port/health/ready"
done

npm --prefix web run test:e2e -- "$@"
