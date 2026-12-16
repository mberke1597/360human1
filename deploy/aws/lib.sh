#!/usr/bin/env bash
# Shared helpers for the 360human AWS scripts. Source it; do not run it.
# Overridable: AWS_PROFILE_NAME, AWS_REGION_NAME, PROJECT (resource tag/name prefix).
set -euo pipefail

PROFILE="${AWS_PROFILE_NAME:-360human}"
REGION="${AWS_REGION_NAME:-eu-central-1}"
PROJECT="${PROJECT:-360human}"      # IAM roles/instance profiles MUST start with "360human-" (deploy role limit)
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
STATE_DIR="$HERE/state"
STATE_FILE="$STATE_DIR/state.env"
mkdir -p "$STATE_DIR"
touch "$STATE_FILE"

# Prevent Git Bash (Windows) from rewriting /aws/... style arguments into C:/Program Files/Git/aws/...
export MSYS_NO_PATHCONV=1 MSYS2_ARG_CONV_EXCL='*'

aws_() { aws --profile "$PROFILE" --region "$REGION" --no-cli-pager "$@"; }
log()  { printf '[%s] %s\n' "$(basename "$0")" "$*" >&2; }
die()  { log "ERROR: $*"; exit 1; }

require() { command -v "$1" >/dev/null 2>&1 || die "'$1' is required but not installed"; }

# Refuse to run against the wrong account/credentials (read-only call).
check_identity() {
  ACCOUNT_ID="$(aws_ sts get-caller-identity --query Account --output text)" \
    || die "cannot call STS with profile '$PROFILE' (try: aws sso login --profile $PROFILE)"
  export ACCOUNT_ID
}

# Tiny key=value state store; values are always re-discoverable from AWS by tag/name, the file is only a cache.
state_get() { grep -E "^$1=" "$STATE_FILE" | tail -n1 | cut -d= -f2- || true; }
state_set() {
  local k="$1" v="$2" tmp="$STATE_FILE.tmp"
  { grep -vE "^$k=" "$STATE_FILE" || true; echo "$k=$v"; } > "$tmp" && mv "$tmp" "$STATE_FILE"
}

TAG_SPEC_KEY="Project"; TAG_SPEC_VAL="$PROJECT"
# tags_for <resource-type> <name>  -> --tag-specifications value for ec2 create-* calls
tags_for() { echo "ResourceType=$1,Tags=[{Key=Name,Value=$PROJECT-$2},{Key=$TAG_SPEC_KEY,Value=$TAG_SPEC_VAL}]"; }

# find_one <ec2 describe-subcommand> <jq-ish --query> <name>   (looks up by Name tag + Project tag, ignores deleted)
ec2_find() { # $1 subcommand, $2 query, $3 Name tag value, extra filters after
  local sub="$1" q="$2" name="$3"; shift 3
  aws_ ec2 "$sub" --filters "Name=tag:Name,Values=$PROJECT-$name" "Name=tag:$TAG_SPEC_KEY,Values=$TAG_SPEC_VAL" "$@" \
    --query "$q" --output text | sed 's/^None$//'
}

# fpath <file>: path form the AWS CLI accepts for file:// on Windows (Git Bash) and Linux/macOS
fpath() { cygpath -m "$1" 2>/dev/null || echo "$1"; }

DB_ID="human360-db"            # RDS identifiers must start with a letter
SECRET_DB="$PROJECT/db-password"
SECRET_PEPPER="$PROJECT/auth-pepper"
ECR_REPO="$PROJECT-api"
ROLE_NAME="$PROJECT-ec2"            # role and instance profile share this name
LOG_GROUP="/$PROJECT/api"
