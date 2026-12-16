#!/usr/bin/env bash
# On the instance: re-read secrets, log in to ECR, pull the image, (re)start the stack. Safe to run repeatedly.
#   sudo /opt/360human/refresh.sh
set -euo pipefail
cd /opt/360human
# shellcheck disable=SC1091
source ./config.env      # REGION, IMAGE, DB_HOST, SITE_ADDRESS, ALLOW_LOG_CODES, REQUIRE_HTTPS, ALLOWED_HOSTS, SECRET_DB, SECRET_PEPPER
#   optional: GOOGLE_CLIENT_ID_0, EMAIL_FROM, PHONE_SIGNIN_ENABLED, DEMO_SEED

get() { aws secretsmanager get-secret-value --region "$REGION" --secret-id "$1" --query SecretString --output text; }
DB_PASSWORD="$(get "$SECRET_DB")"
AUTH_PEPPER="$(get "$SECRET_PEPPER")"

umask 077
{
  echo "IMAGE=$IMAGE"
  echo "AWS_REGION=$REGION"
  echo "SITE_ADDRESS=$SITE_ADDRESS"
  echo "ALLOWED_HOSTS=$ALLOWED_HOSTS"
  echo "ALLOW_LOG_CODES=$ALLOW_LOG_CODES"
  echo "REQUIRE_HTTPS=$REQUIRE_HTTPS"
  # Optional keys of config.env (not secrets). Google: the WEB OAuth client id (the app's serverClientId, D75).
  echo "GOOGLE_CLIENT_ID_0=${GOOGLE_CLIENT_ID_0:-26892628693-n99cajbggvkbfkb096kol0pv3pqgv2e7.apps.googleusercontent.com}"
  echo "EMAIL_FROM=${EMAIL_FROM:-}"          # a verified SES identity, e.g. giris@360human.app; empty = e-mail sign-in off (503)
  echo "PHONE_SIGNIN_ENABLED=${PHONE_SIGNIN_ENABLED:-false}"
  echo "DEMO_SEED=${DEMO_SEED:-false}"
  # Passwords are letters and digits only (03-secrets.sh), so no quoting problems.
  echo "DB_CONNECTION='Host=$DB_HOST;Port=5432;Database=human360;Username=human360;SSL Mode=Require;Trust Server Certificate=true'"
  echo "DB_PASSWORD=$DB_PASSWORD"
  echo "AUTH_PEPPER=$AUTH_PEPPER"
} > .env.new
mv .env.new .env

aws ecr get-login-password --region "$REGION" | docker login --username AWS --password-stdin "${IMAGE%%/*}" >/dev/null
docker compose pull
docker compose up -d --remove-orphans
docker image prune -f >/dev/null
echo "refresh done: $(date -u +%FT%TZ)"
