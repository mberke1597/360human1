#!/usr/bin/env bash
# Create the IAM role that GitHub Actions assumes (OIDC, no stored keys) to push the image and restart the instance.
# Needs the IAM OIDC provider token.actions.githubusercontent.com (already created in the account).
#   ./08-github-oidc.sh
# Overridable: GITHUB_REPO (owner/name), GITHUB_ENVIRONMENT (the job's environment name; see below).
# Note: a job that uses `environment: X` gets the OIDC subject repo:<repo>:environment:X, not ...:ref:..., so the
# trust policy pins that subject. Restrict the environment to the main branch in GitHub (see docs/deploy/aws.md).
source "$(dirname "$0")/lib.sh"
check_identity

GITHUB_REPO="${GITHUB_REPO:-mberke1597/360human1}"
GITHUB_ENVIRONMENT="${GITHUB_ENVIRONMENT:-production}"
DEPLOY_ROLE="$PROJECT-github-deploy"   # must start with "360human-" (deploy role limit)
OIDC_ARN="arn:aws:iam::$ACCOUNT_ID:oidc-provider/token.actions.githubusercontent.com"
aws_ iam get-open-id-connect-provider --open-id-connect-provider-arn "$OIDC_ARN" >/dev/null 2>&1 \
  || log "WARNING: cannot read OIDC provider token.actions.githubusercontent.com (missing, or no iam:GetOpenIDConnectProvider). Create it in IAM > Identity providers if GitHub sign-in fails."

# GitHub may issue an "immutable" subject with owner/repo ids (repo:owner@<id>/repo@<id>:...). Ask GitHub for the
# repo's prefix when gh is available, or set GITHUB_SUB_PREFIX; the classic form stays accepted as well.
GITHUB_SUB_PREFIX="${GITHUB_SUB_PREFIX:-$(gh api "repos/$GITHUB_REPO/actions/oidc/customization/sub" --jq '.sub_claim_prefix // empty' 2>/dev/null || true)}"
SUBS="\"repo:$GITHUB_REPO:environment:$GITHUB_ENVIRONMENT\""
[[ -n "$GITHUB_SUB_PREFIX" ]] && SUBS="$SUBS,\"$GITHUB_SUB_PREFIX:environment:$GITHUB_ENVIRONMENT\""
log "trusted OIDC subjects: $SUBS"

TMP="$(mktemp -d)"; trap 'rm -rf "$TMP"' EXIT
cat > "$TMP/trust.json" <<JSON
{"Version":"2012-10-17","Statement":[{"Effect":"Allow","Principal":{"Federated":"$OIDC_ARN"},"Action":"sts:AssumeRoleWithWebIdentity",
"Condition":{"StringEquals":{"token.actions.githubusercontent.com:aud":"sts.amazonaws.com",
"token.actions.githubusercontent.com:sub":[$SUBS]}}}]}
JSON
cat > "$TMP/policy.json" <<JSON
{"Version":"2012-10-17","Statement":[
{"Sid":"EcrLogin","Effect":"Allow","Action":"ecr:GetAuthorizationToken","Resource":"*"},
{"Sid":"EcrPush","Effect":"Allow","Action":["ecr:BatchCheckLayerAvailability","ecr:InitiateLayerUpload","ecr:UploadLayerPart","ecr:CompleteLayerUpload","ecr:PutImage","ecr:BatchGetImage","ecr:GetDownloadUrlForLayer"],"Resource":"arn:aws:ecr:$REGION:$ACCOUNT_ID:repository/$ECR_REPO"},
{"Sid":"SsmDocument","Effect":"Allow","Action":"ssm:SendCommand","Resource":"arn:aws:ssm:$REGION::document/AWS-RunShellScript"},
{"Sid":"SsmInstances","Effect":"Allow","Action":"ssm:SendCommand","Resource":"arn:aws:ec2:$REGION:$ACCOUNT_ID:instance/*","Condition":{"StringEquals":{"ssm:resourceTag/$TAG_SPEC_KEY":"$TAG_SPEC_VAL"}}},
{"Sid":"SsmRead","Effect":"Allow","Action":["ssm:GetCommandInvocation","ssm:ListCommandInvocations"],"Resource":"*"},
{"Sid":"FindInstance","Effect":"Allow","Action":"ec2:DescribeInstances","Resource":"*"}]}
JSON

# No --tags: the deploy role has no iam:TagRole.
if aws_ iam get-role --role-name "$DEPLOY_ROLE" >/dev/null 2>&1; then
  log "role $DEPLOY_ROLE exists: updating trust and policy"
  aws_ iam update-assume-role-policy --role-name "$DEPLOY_ROLE" --policy-document "file://$(fpath "$TMP/trust.json")"
  aws_ iam update-role --role-name "$DEPLOY_ROLE" --max-session-duration 3600 >/dev/null
else
  log "creating role $DEPLOY_ROLE"
  aws_ iam create-role --role-name "$DEPLOY_ROLE" --max-session-duration 3600 \
    --description "GitHub Actions deploy for $GITHUB_REPO (push image, restart via SSM)" \
    --assume-role-policy-document "file://$(fpath "$TMP/trust.json")" >/dev/null
fi
aws_ iam put-role-policy --role-name "$DEPLOY_ROLE" --policy-name "$PROJECT-github-deploy" \
  --policy-document "file://$(fpath "$TMP/policy.json")"
ROLE_ARN="$(aws_ iam get-role --role-name "$DEPLOY_ROLE" --query Role.Arn --output text)"
state_set GITHUB_DEPLOY_ROLE_ARN "$ROLE_ARN"
log "done. Set the GitHub repository variable AWS_DEPLOY_ROLE_ARN to:"
echo "$ROLE_ARN"
