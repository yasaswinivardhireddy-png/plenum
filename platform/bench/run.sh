#!/bin/bash
# Load test of the ingest service. Needs Docker, the .NET SDK, and sudo to kill a process.
# It starts with empty containers, so the data of a running demo is deleted.
#
#   ./platform/bench/run.sh [--gateways 10] [--zones 100] [--rounds 300] [--crashes 5]
set -euo pipefail
cd "$(dirname "$0")/../.."
[ -f .env ] || ./deploy/init.sh >&2
set -a && . ./.env && set +a
export BENCH_SQL="Server=127.0.0.1,14330;Database=Plenum;User ID=sa;Password=$SQL_ADMIN_PASSWORD;TrustServerCertificate=true"
export BENCH_MONGO="mongodb://plenum:$DOCUMENTDB_PASSWORD@127.0.0.1:10260/?tls=true&tlsInsecure=true"
export BENCH_STORAGE="UseDevelopmentStorage=true"
export BENCH_EVENTHUB="Endpoint=sb://127.0.0.1;SharedAccessKeyName=RootManageSharedAccessKey;SharedAccessKey=SAS_KEY_VALUE;UseDevelopmentEmulator=true;"
dotnet build -c Release platform/bench/Plenum.Bench >&2

attempt() {
  docker compose down --volumes >&2
  docker compose up --build --detach ingest >&2
  dotnet run -c Release --no-build --project platform/bench/Plenum.Bench -- "$@"
}

attempt "$@" && exit
# Microsoft's Event Hubs emulator sometimes dies of a segmentation fault. That says nothing about the platform.
[ "$(docker inspect -f '{{.State.ExitCode}}' plenum-eventhubs-1)" = 139 ] && attempt "$@"
