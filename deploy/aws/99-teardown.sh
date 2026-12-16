#!/usr/bin/env bash
# Deletes EVERYTHING the 01-07 scripts created (found by name/tag, not only from the state file). Data is destroyed:
# the database is deleted without a final snapshot and the secrets without a recovery window.
#   ./99-teardown.sh --yes
source "$(dirname "$0")/lib.sh"
[[ "${1:-}" == "--yes" ]] || die "this deletes the 360human database, instance, secrets, image repository and network. Re-run with --yes"
check_identity
try() { "$@" >/dev/null 2>&1 || true; }

# 1. instance (terminating also frees the Elastic IP association and the disk)
IDS="$(aws_ ec2 describe-instances --filters "Name=tag:Name,Values=$PROJECT-instance" "Name=tag:$TAG_SPEC_KEY,Values=$TAG_SPEC_VAL" \
  "Name=instance-state-name,Values=pending,running,stopping,stopped" --query 'Reservations[].Instances[].InstanceId' --output text)"
if [[ -n "$IDS" ]]; then
  log "terminating $IDS"; # shellcheck disable=SC2086
  aws_ ec2 terminate-instances --instance-ids $IDS >/dev/null
  # shellcheck disable=SC2086
  aws_ ec2 wait instance-terminated --instance-ids $IDS
fi

# 2. Elastic IP
for A in $(aws_ ec2 describe-addresses --filters "Name=tag:Name,Values=$PROJECT-eip" "Name=tag:$TAG_SPEC_KEY,Values=$TAG_SPEC_VAL" --query 'Addresses[].AllocationId' --output text); do
  log "releasing Elastic IP $A"; aws_ ec2 release-address --allocation-id "$A"
done

# 3. database and its subnet group
if aws_ rds describe-db-instances --db-instance-identifier "$DB_ID" >/dev/null 2>&1; then
  log "deleting RDS instance $DB_ID (no final snapshot, backups removed)"
  try aws_ rds modify-db-instance --db-instance-identifier "$DB_ID" --no-deletion-protection --apply-immediately
  aws_ rds delete-db-instance --db-instance-identifier "$DB_ID" --skip-final-snapshot --delete-automated-backups >/dev/null
  aws_ rds wait db-instance-deleted --db-instance-identifier "$DB_ID"
fi
try aws_ rds delete-db-subnet-group --db-subnet-group-name "human360-db-subnets"

# 4. secrets, image repository, log group
for S in "$SECRET_DB" "$SECRET_PEPPER"; do
  if aws_ secretsmanager describe-secret --secret-id "$S" >/dev/null 2>&1; then
    log "deleting secret $S"; aws_ secretsmanager delete-secret --secret-id "$S" --force-delete-without-recovery >/dev/null
  fi
done
if aws_ ecr describe-repositories --repository-names "$ECR_REPO" >/dev/null 2>&1; then
  log "deleting ECR repository $ECR_REPO"; aws_ ecr delete-repository --repository-name "$ECR_REPO" --force >/dev/null
fi
try aws_ logs delete-log-group --log-group-name "$LOG_GROUP"

# 5. IAM (only names that start with 360human-)
if aws_ iam get-instance-profile --instance-profile-name "$ROLE_NAME" >/dev/null 2>&1; then
  log "deleting instance profile $ROLE_NAME"
  try aws_ iam remove-role-from-instance-profile --instance-profile-name "$ROLE_NAME" --role-name "$ROLE_NAME"
  aws_ iam delete-instance-profile --instance-profile-name "$ROLE_NAME"
fi
if aws_ iam get-role --role-name "$ROLE_NAME" >/dev/null 2>&1; then
  log "deleting role $ROLE_NAME"
  try aws_ iam detach-role-policy --role-name "$ROLE_NAME" --policy-arn arn:aws:iam::aws:policy/AmazonSSMManagedInstanceCore
  try aws_ iam delete-role-policy --role-name "$ROLE_NAME" --policy-name "$PROJECT-app"
  aws_ iam delete-role --role-name "$ROLE_NAME"
fi

DEPLOY_ROLE="$PROJECT-github-deploy"
if aws_ iam get-role --role-name "$DEPLOY_ROLE" >/dev/null 2>&1; then
  log "deleting role $DEPLOY_ROLE"
  try aws_ iam delete-role-policy --role-name "$DEPLOY_ROLE" --policy-name "$PROJECT-github-deploy"
  aws_ iam delete-role --role-name "$DEPLOY_ROLE"
fi

# 6. network (security groups can lag behind the instance/database for a minute: retry)
VPC_ID="$(ec2_find describe-vpcs 'Vpcs[0].VpcId' vpc)"
if [[ -n "$VPC_ID" ]]; then
  for SGN in db app; do
    SG="$(ec2_find describe-security-groups 'SecurityGroups[0].GroupId' "$SGN" "Name=vpc-id,Values=$VPC_ID")"
    [[ -n "$SG" ]] || continue
    for _ in 1 2 3 4 5 6; do aws_ ec2 delete-security-group --group-id "$SG" >/dev/null 2>&1 && break; sleep 10; done
  done
  RT="$(ec2_find describe-route-tables 'RouteTables[0].RouteTableId' rt-public)"
  if [[ -n "$RT" ]]; then
    for ASSOC in $(aws_ ec2 describe-route-tables --route-table-ids "$RT" --query 'RouteTables[0].Associations[?!Main].RouteTableAssociationId' --output text); do
      try aws_ ec2 disassociate-route-table --association-id "$ASSOC"
    done
    try aws_ ec2 delete-route-table --route-table-id "$RT"
  fi
  for N in public-a private-a private-b; do
    SN="$(ec2_find describe-subnets 'Subnets[0].SubnetId' "$N")"
    [[ -z "$SN" ]] || try aws_ ec2 delete-subnet --subnet-id "$SN"
  done
  IGW="$(ec2_find describe-internet-gateways 'InternetGateways[0].InternetGatewayId' igw)"
  if [[ -n "$IGW" ]]; then
    try aws_ ec2 detach-internet-gateway --internet-gateway-id "$IGW" --vpc-id "$VPC_ID"
    try aws_ ec2 delete-internet-gateway --internet-gateway-id "$IGW"
  fi
  aws_ ec2 delete-vpc --vpc-id "$VPC_ID" || log "VPC not deleted (something still uses it); re-run this script in a few minutes"
fi
rm -f "$STATE_FILE"
log "teardown finished. Check the console (EC2, RDS, Secrets Manager, ECR, VPC, Billing) to be sure nothing is left."
