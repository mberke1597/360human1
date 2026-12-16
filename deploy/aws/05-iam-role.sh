#!/usr/bin/env bash
# Instance role + instance profile "360human-ec2" (the deploy role may only create IAM names starting with 360human-).
# Permissions: SSM Session Manager, read the two 360human/* secrets, pull the image, write the log group,
# send sign-in e-mails through SES (ses:SendEmail on verified identities in this region; SES v2 API).
source "$(dirname "$0")/lib.sh"
check_identity

cat > "$STATE_DIR/trust.json" <<JSON
{"Version":"2012-10-17","Statement":[{"Effect":"Allow","Principal":{"Service":"ec2.amazonaws.com"},"Action":"sts:AssumeRole"}]}
JSON
cat > "$STATE_DIR/policy.json" <<JSON
{"Version":"2012-10-17","Statement":[
 {"Sid":"ReadAppSecrets","Effect":"Allow","Action":"secretsmanager:GetSecretValue",
  "Resource":"arn:aws:secretsmanager:$REGION:$ACCOUNT_ID:secret:$PROJECT/*"},
 {"Sid":"EcrLogin","Effect":"Allow","Action":"ecr:GetAuthorizationToken","Resource":"*"},
 {"Sid":"EcrPull","Effect":"Allow","Action":["ecr:BatchGetImage","ecr:GetDownloadUrlForLayer","ecr:BatchCheckLayerAvailability"],
  "Resource":"arn:aws:ecr:$REGION:$ACCOUNT_ID:repository/$ECR_REPO"},
 {"Sid":"SendSignInEmail","Effect":"Allow","Action":"ses:SendEmail",
  "Resource":"arn:aws:ses:$REGION:$ACCOUNT_ID:identity/*"},
 {"Sid":"Logs","Effect":"Allow","Action":["logs:CreateLogStream","logs:PutLogEvents","logs:DescribeLogStreams"],
  "Resource":"arn:aws:logs:$REGION:$ACCOUNT_ID:log-group:$LOG_GROUP:*"}
]}
JSON

if ! aws_ iam get-role --role-name "$ROLE_NAME" >/dev/null 2>&1; then
  log "creating role $ROLE_NAME"
  aws_ iam create-role --role-name "$ROLE_NAME" --assume-role-policy-document "file://$(fpath "$STATE_DIR/trust.json")" \
    --description "360human API instance" >/dev/null  # no --tags: the deploy role has no iam:TagRole/TagInstanceProfile
fi
aws_ iam attach-role-policy --role-name "$ROLE_NAME" --policy-arn arn:aws:iam::aws:policy/AmazonSSMManagedInstanceCore
aws_ iam put-role-policy --role-name "$ROLE_NAME" --policy-name "$PROJECT-app" \
  --policy-document "file://$(fpath "$STATE_DIR/policy.json")"

if ! aws_ iam get-instance-profile --instance-profile-name "$ROLE_NAME" >/dev/null 2>&1; then
  log "creating instance profile $ROLE_NAME"
  aws_ iam create-instance-profile --instance-profile-name "$ROLE_NAME" >/dev/null  # no --tags: the deploy role has no iam:TagRole/TagInstanceProfile
fi
if [[ -z "$(aws_ iam get-instance-profile --instance-profile-name "$ROLE_NAME" --query 'InstanceProfile.Roles[].RoleName' --output text)" ]]; then
  aws_ iam add-role-to-instance-profile --instance-profile-name "$ROLE_NAME" --role-name "$ROLE_NAME"
  log "waiting for IAM propagation"; sleep 15
fi
rm -f "$STATE_DIR/trust.json" "$STATE_DIR/policy.json"
state_set INSTANCE_PROFILE "$ROLE_NAME"
log "done"
