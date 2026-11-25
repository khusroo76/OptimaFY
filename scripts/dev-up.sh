#!/usr/bin/env bash
# Bring up OptimaFY local infrastructure (SQL Server + Kafka) on the right architecture.
#
#   ./scripts/dev-up.sh          # start
#   ./scripts/dev-up.sh --down   # stop and remove the containers (volumes are kept)
#   ./scripts/dev-up.sh --reset  # stop and delete the volumes as well
set -euo pipefail

cd "$(dirname "$0")/.."

COMPOSE_FILES=(-f docker-compose.yml)

if [[ "$(uname -m)" == "arm64" ]]; then
  COMPOSE_FILES+=(-f docker-compose.arm64.yml)
  echo "Apple Silicon detected: using the azure-sql-edge image"
fi

case "${1:-}" in
  --down)
    docker compose "${COMPOSE_FILES[@]}" down
    exit 0
    ;;
  --reset)
    docker compose "${COMPOSE_FILES[@]}" down -v
    exit 0
    ;;
esac

docker compose "${COMPOSE_FILES[@]}" up -d

echo "Waiting for SQL Server on localhost:14334 ..."
for _ in $(seq 1 60); do
  if nc -z localhost 14334 2>/dev/null; then
    echo "SQL Server is accepting connections."
    break
  fi
  sleep 2
done

echo
echo "SQL Server : localhost,14334  (sa / OptimaFY!2026)"
echo "Kafka      : localhost:29092"
echo
echo "Next: run the hosts (see docs/wiki/02-Getting-Started.md) and then ./scripts/smoke.sh"
