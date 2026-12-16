#!/usr/bin/env bash
# RDS PostgreSQL: db.t4g.micro, single-AZ, private subnets, not public, encrypted, 7-day backups, SG only from the EC2 SG.
# Needs 01-network and 03-secrets first. Takes ~10 minutes the first time.
source "$(dirname "$0")/lib.sh"
check_identity

DB_CLASS="${DB_CLASS:-db.t4g.micro}"
DB_STORAGE_GB="${DB_STORAGE_GB:-20}"
PG_MAJOR="${PG_MAJOR:-17}"

SG_DB="$(state_get SG_DB)"; PRIV_A="$(state_get PRIVATE_SUBNET_A)"; PRIV_B="$(state_get PRIVATE_SUBNET_B)"
[[ -n "$SG_DB" && -n "$PRIV_A" && -n "$PRIV_B" ]] || die "run 01-network.sh first"

SUBNET_GROUP="human360-db-subnets"  # RDS names must start with a letter
if ! aws_ rds describe-db-subnet-groups --db-subnet-group-name "$SUBNET_GROUP" >/dev/null 2>&1; then
  log "creating DB subnet group"
  aws_ rds create-db-subnet-group --db-subnet-group-name "$SUBNET_GROUP" --db-subnet-group-description "360human private subnets" \
    --subnet-ids "$PRIV_A" "$PRIV_B" --tags "Key=$TAG_SPEC_KEY,Value=$TAG_SPEC_VAL" >/dev/null
fi

if aws_ rds describe-db-instances --db-instance-identifier "$DB_ID" >/dev/null 2>&1; then
  log "DB instance $DB_ID exists"
else
  ENGINE_VERSION="$(aws_ rds describe-db-engine-versions --engine postgres --engine-version "$PG_MAJOR" --default-only \
    --query 'DBEngineVersions[0].EngineVersion' --output text 2>/dev/null | sed 's/^None$//')"
  [[ -n "$ENGINE_VERSION" ]] || ENGINE_VERSION="$(aws_ rds describe-db-engine-versions --engine postgres --default-only \
    --query 'DBEngineVersions[0].EngineVersion' --output text)"
  log "creating $DB_ID (postgres $ENGINE_VERSION, $DB_CLASS, ${DB_STORAGE_GB} GB gp3)"
  PW="$(aws_ secretsmanager get-secret-value --secret-id "$SECRET_DB" --query SecretString --output text)" \
    || die "secret $SECRET_DB missing: run 03-secrets.sh"
  # The password is passed as an argument of this one aws process (visible to local ps while it runs); it is a
  # throw-away demo credential kept in Secrets Manager.
  aws_ rds create-db-instance \
    --db-instance-identifier "$DB_ID" --engine postgres --engine-version "$ENGINE_VERSION" \
    --db-instance-class "$DB_CLASS" --allocated-storage "$DB_STORAGE_GB" --storage-type gp3 --storage-encrypted \
    --db-name human360 --master-username human360 --master-user-password "$PW" \
    --db-subnet-group-name "$SUBNET_GROUP" --vpc-security-group-ids "$SG_DB" \
    --no-publicly-accessible --no-multi-az --backup-retention-period 7 \
    --copy-tags-to-snapshot --no-deletion-protection \
    --tags "Key=$TAG_SPEC_KEY,Value=$TAG_SPEC_VAL" >/dev/null
  unset PW
fi
log "waiting until available (up to ~15 minutes)"
aws_ rds wait db-instance-available --db-instance-identifier "$DB_ID"
ENDPOINT="$(aws_ rds describe-db-instances --db-instance-identifier "$DB_ID" --query 'DBInstances[0].Endpoint.Address' --output text)"
state_set DB_HOST "$ENDPOINT"
log "done. Endpoint (private, only reachable from the instance): $ENDPOINT"
