#!/usr/bin/env bash
# Create the ECR repository and build + push the arm64 image. Needs Docker with buildx running locally.
# Usage: ./02-ecr-build-push.sh            (tag = git short sha + "latest")
source "$(dirname "$0")/lib.sh"
check_identity; require docker

if ! aws_ ecr describe-repositories --repository-names "$ECR_REPO" >/dev/null 2>&1; then
  log "creating ECR repository $ECR_REPO"
  aws_ ecr create-repository --repository-name "$ECR_REPO" --image-scanning-configuration scanOnPush=true \
    --image-tag-mutability MUTABLE --encryption-configuration encryptionType=AES256 \
    --tags "Key=$TAG_SPEC_KEY,Value=$TAG_SPEC_VAL" >/dev/null
  aws_ ecr put-lifecycle-policy --repository-name "$ECR_REPO" --lifecycle-policy-text \
    '{"rules":[{"rulePriority":1,"description":"keep last 5","selection":{"tagStatus":"any","countType":"imageCountMoreThan","countNumber":5},"action":{"type":"expire"}}]}' >/dev/null
fi
REGISTRY="$ACCOUNT_ID.dkr.ecr.$REGION.amazonaws.com"
IMAGE="$REGISTRY/$ECR_REPO"
state_set IMAGE "$IMAGE:latest"

# Log in through a throwaway Docker config: the Windows credential helper rejects the long ECR token
# ("The stub received bad data"), and this way the token never lands in the user's own Docker config.
DOCKER_CONFIG="$(mktemp -d)"; command -v cygpath >/dev/null && DOCKER_CONFIG="$(cygpath -m "$DOCKER_CONFIG")"; export DOCKER_CONFIG
trap 'rm -rf "$DOCKER_CONFIG"' EXIT
AUTH="$(printf 'AWS:%s' "$(aws_ ecr get-login-password)" | base64 | tr -d '\n')"
printf '{"auths":{"%s":{"auth":"%s"}}}\n' "$REGISTRY" "$AUTH" > "$DOCKER_CONFIG/config.json"
unset AUTH

REPO_ROOT="$(cd "$HERE/../.." && { pwd -W 2>/dev/null || pwd; })"  # pwd -W: Windows path for docker.exe under Git Bash
SHA="$(git -C "$REPO_ROOT" rev-parse --short HEAD 2>/dev/null || echo manual)"
log "building linux/arm64 image (QEMU emulation of the small runtime stage is not needed: the SDK stage runs natively)"
docker buildx build --platform linux/arm64 --provenance=false \
  -t "$IMAGE:latest" -t "$IMAGE:$SHA-$(date -u +%Y%m%d%H%M)" --push "$REPO_ROOT"
log "pushed $IMAGE:latest"
