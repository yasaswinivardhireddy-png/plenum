#!/bin/sh
# Creates a certificate authority and a certificate for the local IoT Hub stand-in, once.
set -eu
cd /certs
[ -f devhub.pfx ] && exit 0
openssl req -x509 -newkey rsa:2048 -nodes -days 365 -keyout ca.key -out ca.crt -subj "/CN=Plenum local test CA" 2>/dev/null
openssl req -newkey rsa:2048 -nodes -keyout devhub.key -out devhub.csr -subj "/CN=$HUB_HOST" 2>/dev/null
echo "subjectAltName=DNS:$HUB_HOST" > extensions
openssl x509 -req -in devhub.csr -CA ca.crt -CAkey ca.key -CAcreateserial -days 365 -extfile extensions -out devhub.crt 2>/dev/null
openssl pkcs12 -export -inkey devhub.key -in devhub.crt -out devhub.pfx -passout "pass:$CERTIFICATE_PASSWORD"
rm ca.key devhub.key devhub.csr devhub.crt extensions
chmod 644 ca.crt devhub.pfx
