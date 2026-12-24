#!/bin/sh
# Writes random secrets for a local installation to .env. Existing secrets stay as they are.
set -eu
cd "$(dirname "$0")/.."
[ -f .env ] && { echo ".env exists already"; exit 0; }
random() { openssl rand -base64 "$1" | tr -d '\n'; }
password() { echo "Aa1-$(openssl rand -hex 16)"; }
umask 077
cat > .env <<EOF
SQL_ADMIN_PASSWORD=$(password)
SQL_SERVICE_PASSWORD=$(password)
DOCUMENTDB_PASSWORD=$(password)
CERTIFICATE_PASSWORD=$(password)
AUTH_SIGNING_KEY=$(random 48)
HUB_SERVICE_KEY=$(random 32)
MERIDIAN_GATEWAY_KEY=$(random 32)
LAKESIDE_GATEWAY_KEY=$(random 32)
DEMO_PASSWORD=${DEMO_PASSWORD:-$(password)}
EOF
echo "Wrote .env. The demo users sign in with the DEMO_PASSWORD in it."
