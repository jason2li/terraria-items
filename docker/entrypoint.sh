#!/bin/sh
# Runs the server as PUID:PGID (Unraid convention: 99:100 = nobody:users) so files in the appdata
# folder stay owned by the host user, not root.
set -e

DATA_DIR="${DATA_DIR:-/data}"
mkdir -p "$DATA_DIR"
umask "${UMASK:-022}"
export HOME=/tmp

if [ "$(id -u)" = "0" ]; then
    PUID="${PUID:-99}"
    PGID="${PGID:-100}"
    # Only touch files whose owner is wrong, so restarts stay fast.
    find "$DATA_DIR" \( ! -user "$PUID" -o ! -group "$PGID" \) -exec chown "$PUID:$PGID" {} +
    exec setpriv --reuid="$PUID" --regid="$PGID" --clear-groups --inh-caps=-all \
        dotnet /app/TerrariaItems.Server.dll "$@"
fi

# Started with --user: run as that user.
exec dotnet /app/TerrariaItems.Server.dll "$@"
