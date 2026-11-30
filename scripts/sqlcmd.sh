#!/usr/bin/env bash
# sqlcmd for local development, whichever way this machine can run it.
#
#   ./scripts/sqlcmd.sh -Q "SELECT @@VERSION"
#   ./scripts/sqlcmd.sh -b -i deploy/sql/create_databases.sql
#   ./scripts/sqlcmd.sh -b -v WorkflowPassword=… WorkflowDeployPassword=… \
#                       -i deploy/sql/create_workflow_logins.sql
#
# Apple Silicon runs azure-sql-edge, which ships **no** sqlcmd, and a developer host usually has none
# either. In that case the client runs from the SQL Server 2022 image, which carries sqlcmd 18 (the
# standalone `mcr.microsoft.com/mssql-tools` image is sqlcmd 13.1 and has no `-v`, so it cannot run the
# password-substituting scripts in deploy/sql). It joins the compose network, with this repository mounted
# at the same working directory so `-i deploy/sql/*.sql` resolves. Pulling that image once (~1.5 GB) is the
# price of provisioning from an Apple Silicon host; the base compose file already names it.
#
# Every argument is passed through untouched; the connection defaults to the local compose stack and can
# be overridden with OPTIMAFY_SQL_SERVER / OPTIMAFY_SA_PASSWORD / OPTIMAFY_SQLCMD_IMAGE.
set -euo pipefail

cd "$(dirname "$0")/.."

SERVER="${OPTIMAFY_SQL_SERVER:-localhost,14334}"
SA_PASSWORD="${OPTIMAFY_SA_PASSWORD:-OptimaFY!2026}"
IMAGE="${OPTIMAFY_SQLCMD_IMAGE:-mcr.microsoft.com/mssql/server:2022-latest}"

if command -v sqlcmd >/dev/null 2>&1; then
  exec sqlcmd -S "$SERVER" -U sa -P "$SA_PASSWORD" -C "$@"
fi

if ! docker image inspect "$IMAGE" >/dev/null 2>&1; then
  echo "Pulling $IMAGE (one-off, for sqlcmd 18) ..." >&2
  docker pull --quiet --platform linux/amd64 "$IMAGE" >/dev/null
fi

# Inside the container sqlcmd reaches the compose service by name, not through the forwarded host port.
exec docker run --rm -i \
  --platform linux/amd64 \
  --network optimafy_default \
  -v "$PWD:/work" -w /work \
  "$IMAGE" \
  /opt/mssql-tools18/bin/sqlcmd -S optimafy-sql -U sa -P "$SA_PASSWORD" -C "$@"
