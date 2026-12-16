#!/usr/bin/env bash
# One t4g.small (Amazon Linux 2023, arm64) in the public subnet: IMDSv2 required, encrypted gp3 disk, no key pair, no SSH.
# Needs 01 (network), 02 (image pushed), 03 (secrets), 04 (database), 05 (role).
#
# Address mode (choose one, default sslip):
#   DOMAIN=api.example.com ./06-ec2.sh    own domain: create an A record -> Elastic IP (printed by 01-network.sh)
#   ./06-ec2.sh                           <ip-with-dashes>.sslip.io: real HTTPS certificate, no domain needed
#   NO_TLS=1 ./06-ec2.sh                  plain HTTP on the IP (test only; Debug app only, Release blocks cleartext)
# Other: INSTANCE_TYPE (default t4g.small), ALLOW_LOG_CODES (default true = demo-only, see docs/deploy/aws.md)
source "$(dirname "$0")/lib.sh"
check_identity

INSTANCE_TYPE="${INSTANCE_TYPE:-t4g.small}"
ALLOW_LOG_CODES="${ALLOW_LOG_CODES:-true}"

SUBNET="$(state_get PUBLIC_SUBNET)"; SG_APP="$(state_get SG_APP)"; EIP="$(state_get EIP)"; EIP_ALLOC="$(state_get EIP_ALLOC)"
[[ -n "$SUBNET" && -n "$SG_APP" && -n "$EIP_ALLOC" ]] || die "run 01-network.sh first"
IMAGE="$(state_get IMAGE)"; [[ -n "$IMAGE" ]] || die "run 02-ecr-build-push.sh first"
aws_ iam get-instance-profile --instance-profile-name "$ROLE_NAME" >/dev/null 2>&1 || die "run 05-iam-role.sh first"
DB_HOST="$(aws_ rds describe-db-instances --db-instance-identifier "$DB_ID" --query 'DBInstances[0].Endpoint.Address' --output text 2>/dev/null | sed 's/^None$//')" \
  || true
[[ -n "$DB_HOST" ]] || die "database not available: run 04-rds.sh first"

if [[ -n "${NO_TLS:-}" ]]; then
  SITE_ADDRESS=":80"; REQUIRE_HTTPS=false; ALLOWED_HOSTS='*'
elif [[ -n "${DOMAIN:-}" ]]; then
  SITE_ADDRESS="$DOMAIN"; REQUIRE_HTTPS=true; ALLOWED_HOSTS="$DOMAIN"
else
  SITE_ADDRESS="${EIP//./-}.sslip.io"; REQUIRE_HTTPS=true; ALLOWED_HOSTS="$SITE_ADDRESS"
fi

EXISTING="$(ec2_find describe-instances 'Reservations[].Instances[0].InstanceId' instance \
  "Name=instance-state-name,Values=pending,running,stopping,stopped")"
if [[ -n "$EXISTING" ]]; then
  log "instance $EXISTING already exists; user-data only runs on first boot."
  log "To change settings: terminate it (99-teardown.sh removes everything; or terminate just the instance) and re-run, or edit /opt/360human/config.env via SSM and run refresh.sh."
  state_set INSTANCE_ID "$EXISTING"; exit 0
fi

AMI="$(aws_ ssm get-parameter --name /aws/service/ami-amazon-linux-latest/al2023-ami-kernel-default-arm64 --query Parameter.Value --output text 2>/dev/null)" || \
  AMI="$(aws_ ec2 describe-images --owners amazon --filters 'Name=name,Values=al2023-ami-2023.*-kernel-*-arm64' 'Name=state,Values=available' --query 'sort_by(Images,&CreationDate)[-1].ImageId' --output text)"  # fallback without ssm:GetParameter
[[ -n "$AMI" && "$AMI" != None ]] || die "no Amazon Linux 2023 arm64 image found"
log "AMI $AMI, type $INSTANCE_TYPE, address $SITE_ADDRESS"

UD="$STATE_DIR/user-data.sh"
{
  echo '#!/usr/bin/env bash'
  echo 'mkdir -p /opt/360human'
  for f in docker-compose.yml Caddyfile refresh.sh; do
    echo "base64 -d > /opt/360human/$f <<'B64_EOF'"; base64 < "$HERE/$f" | tr -d '\r'; echo "B64_EOF"
  done
  printf 'export REGION=%q IMAGE=%q DB_HOST=%q SITE_ADDRESS=%q ALLOW_LOG_CODES=%q REQUIRE_HTTPS=%q ALLOWED_HOSTS=%q SECRET_DB=%q SECRET_PEPPER=%q\n' \
    "$REGION" "$IMAGE" "$DB_HOST" "$SITE_ADDRESS" "$ALLOW_LOG_CODES" "$REQUIRE_HTTPS" "$ALLOWED_HOSTS" "$SECRET_DB" "$SECRET_PEPPER"
  tail -n +2 "$HERE/instance-bootstrap.sh"
} > "$UD"
# No secrets in user-data: it holds only names and host names (user-data is readable from the console).

INSTANCE_ID="$(aws_ ec2 run-instances \
  --image-id "$AMI" --instance-type "$INSTANCE_TYPE" --count 1 \
  --subnet-id "$SUBNET" --security-group-ids "$SG_APP" --associate-public-ip-address \
  --iam-instance-profile "Name=$ROLE_NAME" \
  --metadata-options HttpTokens=required,HttpEndpoint=enabled,HttpPutResponseHopLimit=1 \
  --block-device-mappings 'DeviceName=/dev/xvda,Ebs={VolumeSize=20,VolumeType=gp3,Encrypted=true,DeleteOnTermination=true}' \
  --user-data "file://$(fpath "$UD")" \
  --tag-specifications "$(tags_for instance instance)" "$(tags_for volume volume)" \
  --query 'Instances[0].InstanceId' --output text)"
state_set INSTANCE_ID "$INSTANCE_ID"
log "waiting for $INSTANCE_ID to run"
aws_ ec2 wait instance-running --instance-ids "$INSTANCE_ID"
aws_ ec2 associate-address --instance-id "$INSTANCE_ID" --allocation-id "$EIP_ALLOC" >/dev/null
state_set SITE_ADDRESS "$SITE_ADDRESS"
log "done. First boot installs Docker and starts the stack (~3-5 minutes; certificate a little later)."
if [[ "$SITE_ADDRESS" == :80 ]]; then log "API: http://$EIP/api/health"; else log "API: https://$SITE_ADDRESS/api/health"; fi
log "Shell without SSH: aws ssm start-session --target $INSTANCE_ID --profile $PROFILE --region $REGION"
