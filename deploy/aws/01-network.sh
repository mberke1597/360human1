#!/usr/bin/env bash
# VPC, internet gateway, one public subnet (EC2), two private subnets (RDS), security groups, Elastic IP.
# No NAT gateway (saves ~USD 35/month): the instance has a public IP and reaches AWS APIs over the internet.
# Creates only. Re-running finds existing resources by their Name tag and reuses them.
source "$(dirname "$0")/lib.sh"
check_identity

VPC_CIDR=10.60.0.0/16
az_a="${REGION}a"; az_b="${REGION}b"

VPC_ID="$(ec2_find describe-vpcs 'Vpcs[0].VpcId' vpc)"
if [[ -z "$VPC_ID" ]]; then
  log "creating VPC"
  VPC_ID="$(aws_ ec2 create-vpc --cidr-block "$VPC_CIDR" --tag-specifications "$(tags_for vpc vpc)" --query Vpc.VpcId --output text)"
  aws_ ec2 modify-vpc-attribute --vpc-id "$VPC_ID" --enable-dns-hostnames
fi
state_set VPC_ID "$VPC_ID"

IGW_ID="$(ec2_find describe-internet-gateways 'InternetGateways[0].InternetGatewayId' igw)"
if [[ -z "$IGW_ID" ]]; then
  log "creating internet gateway"
  IGW_ID="$(aws_ ec2 create-internet-gateway --tag-specifications "$(tags_for internet-gateway igw)" --query InternetGateway.InternetGatewayId --output text)"
  aws_ ec2 attach-internet-gateway --internet-gateway-id "$IGW_ID" --vpc-id "$VPC_ID"
fi
state_set IGW_ID "$IGW_ID"

mk_subnet() { # name cidr az
  local id; id="$(ec2_find describe-subnets 'Subnets[0].SubnetId' "$1")"
  if [[ -z "$id" ]]; then
    log "creating subnet $1"
    id="$(aws_ ec2 create-subnet --vpc-id "$VPC_ID" --cidr-block "$2" --availability-zone "$3" \
      --tag-specifications "$(tags_for subnet "$1")" --query Subnet.SubnetId --output text)"
  fi
  echo "$id"
}
PUB_SUBNET="$(mk_subnet public-a 10.60.0.0/24 "$az_a")"
aws_ ec2 modify-subnet-attribute --subnet-id "$PUB_SUBNET" --map-public-ip-on-launch
PRIV_A="$(mk_subnet private-a 10.60.10.0/24 "$az_a")"
PRIV_B="$(mk_subnet private-b 10.60.11.0/24 "$az_b")"
state_set PUBLIC_SUBNET "$PUB_SUBNET"; state_set PRIVATE_SUBNET_A "$PRIV_A"; state_set PRIVATE_SUBNET_B "$PRIV_B"

# Public route table: 0.0.0.0/0 -> IGW. Private subnets keep the VPC's main route table (local only, no internet).
RT_ID="$(ec2_find describe-route-tables 'RouteTables[0].RouteTableId' rt-public)"
if [[ -z "$RT_ID" ]]; then
  log "creating public route table"
  RT_ID="$(aws_ ec2 create-route-table --vpc-id "$VPC_ID" --tag-specifications "$(tags_for route-table rt-public)" --query RouteTable.RouteTableId --output text)"
  aws_ ec2 create-route --route-table-id "$RT_ID" --destination-cidr-block 0.0.0.0/0 --gateway-id "$IGW_ID" >/dev/null
  aws_ ec2 associate-route-table --route-table-id "$RT_ID" --subnet-id "$PUB_SUBNET" >/dev/null
fi
state_set PUBLIC_RT "$RT_ID"

mk_sg() { # name description
  local id; id="$(ec2_find describe-security-groups 'SecurityGroups[0].GroupId' "$1" "Name=vpc-id,Values=$VPC_ID")"
  if [[ -z "$id" ]]; then
    log "creating security group $1"
    id="$(aws_ ec2 create-security-group --group-name "$PROJECT-$1" --description "$2" --vpc-id "$VPC_ID" \
      --tag-specifications "$(tags_for security-group "$1")" --query GroupId --output text)"
  fi
  echo "$id"
}
SG_APP="$(mk_sg app '360human API instance: HTTP/HTTPS in, no SSH')"
SG_DB="$(mk_sg db '360human RDS: PostgreSQL from the API instance only')"
state_set SG_APP "$SG_APP"; state_set SG_DB "$SG_DB"

# Rules (authorize-* fails with InvalidPermission.Duplicate when present: ignore that one error).
allow() { # group proto port cidr|sg:<id>
  local out rc=0 src
  if [[ "$4" == sg:* ]]; then src="--source-group ${4#sg:}"; else src="--cidr $4"; fi
  # shellcheck disable=SC2086
  out="$(aws_ ec2 authorize-security-group-ingress --group-id "$1" --protocol "$2" --port "$3" $src 2>&1)" || rc=$?
  if (( rc != 0 )) && [[ "$out" != *InvalidPermission.Duplicate* ]]; then die "$out"; fi
}
allow "$SG_APP" tcp 80  0.0.0.0/0     # Caddy: ACME HTTP-01 challenge and plain-HTTP test mode
allow "$SG_APP" tcp 443 0.0.0.0/0
allow "$SG_APP" udp 443 0.0.0.0/0     # HTTP/3
allow "$SG_DB"  tcp 5432 "sg:$SG_APP" # database reachable from the instance only
# No SSH rule on purpose: use SSM Session Manager (see docs/deploy/aws.md).

# Elastic IP so the address (and the DNS record / sslip.io name) survives instance replacement.
EIP_ALLOC="$(aws_ ec2 describe-addresses --filters "Name=tag:Name,Values=$PROJECT-eip" "Name=tag:$TAG_SPEC_KEY,Values=$TAG_SPEC_VAL" \
  --query 'Addresses[0].AllocationId' --output text | sed 's/^None$//')"
if [[ -z "$EIP_ALLOC" ]]; then
  log "allocating Elastic IP"
  EIP_ALLOC="$(aws_ ec2 allocate-address --domain vpc --tag-specifications "$(tags_for elastic-ip eip)" --query AllocationId --output text)"
fi
EIP="$(aws_ ec2 describe-addresses --allocation-ids "$EIP_ALLOC" --query 'Addresses[0].PublicIp' --output text)"
state_set EIP_ALLOC "$EIP_ALLOC"; state_set EIP "$EIP"

# CloudWatch log group for the container logs (14 days).
if [[ -z "$(aws_ logs describe-log-groups --log-group-name-prefix "$LOG_GROUP" --query "logGroups[?logGroupName=='$LOG_GROUP'].logGroupName" --output text)" ]]; then
  aws_ logs create-log-group --log-group-name "$LOG_GROUP" --tags "$TAG_SPEC_KEY=$TAG_SPEC_VAL"
  aws_ logs put-retention-policy --log-group-name "$LOG_GROUP" --retention-in-days 14
fi
log "done. Elastic IP: $EIP  (point your domain's A record here; sslip.io name: ${EIP//./-}.sslip.io)"
