#!/usr/bin/env bash
# After pushing a new image with 02-ecr-build-push.sh: tell the instance to pull and restart (via SSM, no SSH).
source "$(dirname "$0")/lib.sh"
check_identity
ID="$(state_get INSTANCE_ID)"; [[ -n "$ID" ]] || die "no INSTANCE_ID in state: run 06-ec2.sh"
CMD="$(aws_ ssm send-command --instance-ids "$ID" --document-name AWS-RunShellScript \
  --parameters 'commands=["/opt/360human/refresh.sh"]' --query Command.CommandId --output text)"
log "sent $CMD; waiting"
aws_ ssm wait command-executed --command-id "$CMD" --instance-id "$ID" || true
aws_ ssm get-command-invocation --command-id "$CMD" --instance-id "$ID" --query '[Status,StandardOutputContent,StandardErrorContent]' --output text
