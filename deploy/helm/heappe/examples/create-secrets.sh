#!/usr/bin/env bash
# Creates the Secrets referenced by the example values in this directory. Passwords are
# generated, client credentials are asked for and never echoed; an existing Secret is
# left untouched.
#
#   ./create-secrets.sh single-idp        values-single-idp-userorg.yaml
#   ./create-secrets.sh two-idp           values-two-idp-sshca.yaml
#   ./create-secrets.sh idp-groups   values-idp-groups.yaml
set -euo pipefail
NS="${NS:-heappe}"
SCENARIO="${1:-}"

case "$SCENARIO" in
  single-idp|two-idp|idp-groups) ;;
  *) echo "Usage: $0 single-idp|two-idp|idp-groups" >&2; exit 2 ;;
esac

exists() { oc get secret "$1" -n "$NS" >/dev/null 2>&1; }
gen()    { openssl rand -base64 48 | tr -dc 'A-Za-z0-9' | head -c "$1"; }

oc get namespace "$NS" >/dev/null 2>&1 || oc create namespace "$NS"

# Client HEAppE uses for token introspection and RFC 8693 exchange. In the two-idp
# scenario it is the client at the second identity provider.
if ! exists heappe-oidc; then
  read -r  -p "Identity provider client id: " OIDC_ID
  read -rs -p "Identity provider client secret: " OIDC_SECRET; echo
  oc create secret generic heappe-oidc -n "$NS" \
    --from-literal=ClientId="$OIDC_ID" --from-literal=ClientSecret="$OIDC_SECRET"
fi

if [ "$SCENARIO" = "two-idp" ] && ! exists heappe-platform-idp; then
  read -r  -p "Platform identity provider URL (https://.../realms/<realm>): " PLATFORM_URL
  read -r  -p "Platform identity provider client id: " PLATFORM_ID
  read -rs -p "Platform identity provider client secret: " PLATFORM_SECRET; echo
  oc create secret generic heappe-platform-idp -n "$NS" \
    --from-literal=Authority="$PLATFORM_URL" --from-literal=ClientId="$PLATFORM_ID" \
    --from-literal=ClientSecret="$PLATFORM_SECRET"
fi

if ! exists heappe-scripts-repo; then
  # Leave both empty while the scripts repository is public.
  read -r  -p "Scripts repository deploy token name (empty = public repository): " REPO_USER
  REPO_HEADER=""
  if [ -n "$REPO_USER" ]; then
    read -rs -p "Scripts repository deploy token (read_repository only): " REPO_TOKEN; echo
    REPO_HEADER="Authorization: Basic $(printf '%s:%s' "$REPO_USER" "$REPO_TOKEN" | base64 | tr -d '\n')"
  fi
  oc create secret generic heappe-scripts-repo -n "$NS" --from-literal=AuthHeader="$REPO_HEADER"
fi

exists heappe-admin-password || oc create secret generic heappe-admin-password -n "$NS" \
  --from-literal=password="$(gen 32)" \
  --from-literal=createdAt="$(date -u '+%Y-%m-%d %H:%M:%S')"

exists heappe-mssql-password || oc create secret generic heappe-mssql-password -n "$NS" \
  --from-literal=mssql-root-password="$(gen 28)-aA1"

exists heappe-vault-unseal-password || oc create secret generic heappe-vault-unseal-password -n "$NS" \
  --from-literal=password="$(gen 48)"

echo "Secrets ready in namespace $NS."
