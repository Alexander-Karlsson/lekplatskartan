"""Use a PostgreSQL URI without putting its password in a process argument."""

import os
import re
import sys
from urllib.parse import parse_qsl, unquote, urlsplit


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
        }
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
    database, environment = connection(sys.argv[1])
    command = sys.argv[2:]
    if command:
        os.execvpe(command[0], command, environment)
    else:
        print(database)
