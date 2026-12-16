#!/usr/bin/env bash
# Runs once as root from EC2 user-data (06-ec2.sh prepends the variables and the embedded files).
# Expects: REGION IMAGE DB_HOST SITE_ADDRESS ALLOW_LOG_CODES REQUIRE_HTTPS ALLOWED_HOSTS SECRET_DB SECRET_PEPPER
set -euxo pipefail
dnf install -y docker
systemctl enable --now docker
# Compose v2 plugin (not in the AL2023 repositories).
mkdir -p /usr/local/lib/docker/cli-plugins
curl -fsSL "https://github.com/docker/compose/releases/latest/download/docker-compose-linux-aarch64" \
  -o /usr/local/lib/docker/cli-plugins/docker-compose
chmod +x /usr/local/lib/docker/cli-plugins/docker-compose
chmod +x /opt/360human/refresh.sh
cat > /opt/360human/config.env <<CFG
REGION=$REGION
IMAGE=$IMAGE
DB_HOST=$DB_HOST
SITE_ADDRESS=$SITE_ADDRESS
ALLOW_LOG_CODES=$ALLOW_LOG_CODES
REQUIRE_HTTPS=$REQUIRE_HTTPS
ALLOWED_HOSTS=$ALLOWED_HOSTS
SECRET_DB=$SECRET_DB
SECRET_PEPPER=$SECRET_PEPPER
CFG
/opt/360human/refresh.sh
