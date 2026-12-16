#!/usr/bin/env bash
# Generate the database password and the sign-in code pepper into Secrets Manager. Existing secrets are NOT rotated.
# Values never touch the disk or the terminal.
source "$(dirname "$0")/lib.sh"
check_identity

ensure_secret() { # name description exclude-chars length
  if aws_ secretsmanager describe-secret --secret-id "$1" >/dev/null 2>&1; then
    log "secret $1 exists, keeping it"; return
  fi
  log "creating secret $1"
  local pw
  pw="$(aws_ secretsmanager get-random-password --password-length "$3" --exclude-punctuation --query RandomPassword --output text)"
  aws_ secretsmanager create-secret --name "$1" --description "$2" --secret-string "$pw" \
    --tags "Key=$TAG_SPEC_KEY,Value=$TAG_SPEC_VAL" >/dev/null
}
# --exclude-punctuation keeps the password safe inside a connection string and an env file (letters + digits only).
ensure_secret "$SECRET_DB"     "360human RDS master password"            32
ensure_secret "$SECRET_PEPPER" "360human Auth:CodePepper (HMAC key)"     48
log "done"
