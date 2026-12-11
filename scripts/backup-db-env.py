"""Use a PostgreSQL URI without putting its password in a process argument."""

import os
import re
import sys
from urllib.parse import parse_qsl, unquote, urlsplit


def neon_host(host):
    return host.rstrip(".").lower().endswith(".neon.tech")


def target_identity(environment):
    host = environment["PGHOST"].lower().rstrip(".")
    if host in ("localhost", "127.0.0.1", "::1"):
        host = "localhost"
    if neon_host(host):
        endpoint, _, domain = host.partition(".")
        host = f"{endpoint.removesuffix('-pooler')}.{domain}"
    return host, environment["PGPORT"], environment["PGDATABASE"]


def connection(variable):
    value = os.environ.get(variable, "")
    try:
        if any(c.isspace() for c in value) or re.search(r"%(?![0-9a-fA-F]{2})", value):
            raise ValueError
        url = urlsplit(value)
        name = unquote(url.path[1:], errors="strict")
        # A plain database name keeps libpq from expanding it as a new connection string.
        if (
            url.scheme not in ("postgresql", "postgres")
            or not url.hostname
            or not re.fullmatch(r"[a-zA-Z0-9.:-]+", url.hostname)
            or not re.fullmatch(r"[a-zA-Z0-9_-]{1,63}", name)
            or url.fragment
            or url.port == 0
        ):
            raise ValueError

        env = os.environ.copy()
        for key in ("PGHOSTADDR", "PGSERVICE", "PGOPTIONS"):
            env.pop(key, None)
        env.update(PGHOST=url.hostname, PGPORT=str(url.port or 5432), PGDATABASE=name)
        for key, part in (("PGUSER", url.username), ("PGPASSWORD", url.password)):
            if part is not None:
                env[key] = unquote(part, errors="strict")
        aliases = {
            "sslmode": "PGSSLMODE",
            "sslrootcert": "PGSSLROOTCERT",
            "connect_timeout": "PGCONNECT_TIMEOUT",
            "channel_binding": "PGCHANNELBINDING",
        }
        if neon_host(url.hostname):
            env.update(PGSSLMODE="require", PGCONNECT_TIMEOUT="30")
        seen = set()
        for key, option in parse_qsl(url.query, strict_parsing=True, errors="strict"):
            if key not in aliases or key in seen:
                raise ValueError
            env[aliases[key]] = option
            seen.add(key)
        if any("\x00" in env[key] for key in (*aliases.values(), "PGUSER", "PGPASSWORD") if key in env):
            raise ValueError
    except ValueError:
        sys.exit(f"{variable} must be a PostgreSQL URI with a single host and a plain database name.")
    return name, env


if __name__ == "__main__":
    variable = sys.argv[1]
    database, environment = connection(variable)
    command = sys.argv[2:]
    if command == ["--check-restore-target"]:
        sources = ["BACKUP_DATABASE_URL"]
        if os.environ.get("DATABASE_URL_DIRECT"):
            sources.append("DATABASE_URL_DIRECT")
        for source in sources:
            _, production = connection(source)
            if target_identity(environment) == target_identity(production):
                sys.exit("Restore target matches a production host, port and database. "
                         "Use --force-production only for intentional recovery.")
    elif command == ["--check-backup-source"]:
        host = environment["PGHOST"].lower().rstrip(".")
        if neon_host(host):
            if host.split(".", 1)[0].endswith("-pooler"):
                sys.exit("BACKUP_DATABASE_URL must use the direct Neon host.")
            if environment["PGSSLMODE"] not in ("require", "verify-ca", "verify-full"):
                sys.exit("BACKUP_DATABASE_URL must require TLS for Neon.")
    elif command:
        os.execvpe(command[0], command, environment)
    else:
        print(database)
