#!/usr/bin/env bash
set -eo pipefail

# Configuration (can be overridden via environment variables)
KEYCLOAK_URL="${KEYCLOAK_URL:-https://keycloak.example.com}"
REALM="${REALM:-example-realm}"
CLIENT_ID="${CLIENT_ID:-example-client}"
CLIENT_SECRET="${CLIENT_SECRET:-}"
HEAPPE_URL="${HEAPPE_URL:-http://localhost:5001}"

# TLS certificates are verified. Only for a test instance with a self-signed certificate set
# INSECURE_SKIP_TLS_VERIFY=1; the password, client secret and token are then sent without
# checking who receives them.
CURL_TLS_OPTS=()
if [ "${INSECURE_SKIP_TLS_VERIFY:-0}" = "1" ]; then
    echo "WARNING: TLS certificate verification is disabled (INSECURE_SKIP_TLS_VERIFY=1)." >&2
    CURL_TLS_OPTS=(-k)
fi

# Responses can contain credentials, so they go to a private directory that is removed on exit
umask 077
WORK_DIR="$(mktemp -d)"
trap 'rm -rf "$WORK_DIR"' EXIT

echo "=================================================="
echo " HEAppE OIDC Integration Test"
echo " Keycloak: ${KEYCLOAK_URL}/realms/${REALM}"
echo " HEAppE:   ${HEAPPE_URL}"
echo "=================================================="

# 1. Token acquisition
TOKEN="${1:-$TOKEN}"

if [ -z "$TOKEN" ]; then
    echo ""
    echo "No token provided. Attempting to acquire token via password grant..."
    read -p "Enter Keycloak username: " KC_USER
    read -s -p "Enter Keycloak password: " KC_PASS
    echo ""
    if [ -z "$CLIENT_SECRET" ]; then
        read -s -p "Enter Keycloak client secret: " CLIENT_SECRET
        echo ""
    fi

    # The form (with the password and the client secret) is passed to curl on its standard input as
    # a config file, so the secrets never appear in the process list
    urlencode() { jq -rn --arg v "$1" '$v|@uri'; }
    config_quote() { local v="${1//\\/\\\\}"; printf '"%s"' "${v//\"/\\\"}"; }
    FORM_DATA="client_id=$(urlencode "$CLIENT_ID")&client_secret=$(urlencode "$CLIENT_SECRET")&grant_type=password&username=$(urlencode "$KC_USER")&password=$(urlencode "$KC_PASS")&scope=openid%20profile%20email"
    TOKEN_RESPONSE=$(printf 'data = %s\n' "$(config_quote "$FORM_DATA")" | curl "${CURL_TLS_OPTS[@]}" -s -X POST "${KEYCLOAK_URL}/realms/${REALM}/protocol/openid-connect/token" \
        -H "Content-Type: application/x-www-form-urlencoded" \
        --config -)

    TOKEN=$(echo "$TOKEN_RESPONSE" | jq -r '.access_token // empty')

    if [ -z "$TOKEN" ] || [ "$TOKEN" = "null" ]; then
        echo "Error acquiring token from Keycloak:"
        echo "$TOKEN_RESPONSE" | jq . 2>/dev/null || echo "$TOKEN_RESPONSE"
        echo ""
        echo "Tip: If password grant (Direct Access Grants) is not enabled, pass an acquired token as argument:"
        echo "  ./scripts/test-oidc.sh <YOUR_ACCESS_TOKEN>"
        exit 1
    fi
    echo "Token successfully acquired from Keycloak."
fi

# The bearer token is passed to curl from a private file instead of the command line
printf 'Authorization: Bearer %s\n' "$TOKEN" > "$WORK_DIR/auth_header"

# 2. Token claims inspection
echo ""
echo "--- Token Payload (Decoded JWT) ---"
echo "$TOKEN" | awk -F. '{print $2}' | base64 -d 2>/dev/null | jq '{preferred_username, email, groups}' 2>/dev/null || echo "(Unable to decode base64 payload)"

# 3. Test: CurrentUserInfo
echo ""
echo "--- 1. Test: GET /heappe/UserAndLimitationManagement/CurrentUserInfo ---"
USER_INFO_STATUS=$(curl "${CURL_TLS_OPTS[@]}" -s -o "$WORK_DIR/heappe_user_info.json" -w "%{http_code}" \
    -X GET "${HEAPPE_URL}/heappe/UserAndLimitationManagement/CurrentUserInfo" \
    -H @"$WORK_DIR/auth_header" \
    -H "Accept: application/json")

echo "HTTP Status: ${USER_INFO_STATUS}"
if [ -f "$WORK_DIR/heappe_user_info.json" ]; then
    jq . "$WORK_DIR/heappe_user_info.json" 2>/dev/null || cat "$WORK_DIR/heappe_user_info.json"
fi

# 4. Test: ProjectsForCurrentUser
echo ""
echo "--- 2. Test: GET /heappe/UserAndLimitationManagement/ProjectsForCurrentUser ---"
PROJECTS_STATUS=$(curl "${CURL_TLS_OPTS[@]}" -s -o "$WORK_DIR/heappe_projects.json" -w "%{http_code}" \
    -X GET "${HEAPPE_URL}/heappe/UserAndLimitationManagement/ProjectsForCurrentUser" \
    -H @"$WORK_DIR/auth_header" \
    -H "Accept: application/json")

echo "HTTP Status: ${PROJECTS_STATUS}"
if [ -f "$WORK_DIR/heappe_projects.json" ]; then
    jq . "$WORK_DIR/heappe_projects.json" 2>/dev/null || cat "$WORK_DIR/heappe_projects.json"
fi

# 5. Test: GetOrCreatePersonalCredential
echo ""
echo "--- 3. Test: POST /heappe/Credentials/GetOrCreatePersonalCredential (ClusterId: 1) ---"
CRED_STATUS=$(curl "${CURL_TLS_OPTS[@]}" -s -o "$WORK_DIR/heappe_cred.json" -w "%{http_code}" \
    -X POST "${HEAPPE_URL}/heappe/Credentials/GetOrCreatePersonalCredential" \
    -H @"$WORK_DIR/auth_header" \
    -H "Content-Type: application/json" \
    -d '{"ClusterId": 1}')

echo "HTTP Status: ${CRED_STATUS}"
if [ -f "$WORK_DIR/heappe_cred.json" ]; then
    jq . "$WORK_DIR/heappe_cred.json" 2>/dev/null || cat "$WORK_DIR/heappe_cred.json"
fi

echo ""
echo "=================================================="
echo " Tests completed."
echo "=================================================="

