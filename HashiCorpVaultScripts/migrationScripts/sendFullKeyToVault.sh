#!/bin/bash
# Stores one credentials record in Vault.
#
# Secrets are read from the environment, never from the command line, so they do not show up
# in the process list or in the shell history:
#   VAULT_TOKEN                     Vault root token
#   CRED_ID                         numeric Id of the ClusterAuthenticationCredentials record
#   CRED_PRIVATE_KEY                private key (base64)
#   CRED_PRIVATE_KEY_CERTIFICATE    private key certificate (a single space when there is none)
#   CRED_PASSWORD                   password (a single space when there is none)
#   CRED_PRIVATE_KEY_PASSWORD       private key passphrase

if [[ $# -gt 0 ]]; then
    echo "This script takes no arguments; pass the values in environment variables (see the header of the script)." >&2
    exit 1
fi

missing=()
for name in VAULT_TOKEN CRED_ID CRED_PRIVATE_KEY CRED_PRIVATE_KEY_CERTIFICATE CRED_PASSWORD CRED_PRIVATE_KEY_PASSWORD; do
    [[ -z "${!name}" ]] && missing+=("$name")
done
if [[ ${#missing[@]} -gt 0 ]]; then
    # Only the names are printed, never the values
    echo "Missing parameters: ${missing[*]}" >&2
    exit 1
fi

if ! [[ "$CRED_ID" =~ ^[0-9]+$ ]]; then
    echo "CRED_ID must be a number." >&2
    exit 1
fi

if ! command -v jq &> /dev/null; then
    echo "jq is not installed. Please install it and try again." >&2
    exit 1
fi

url="http://vaultagent:8100/v1/HEAppE/data/ClusterAuthenticationCredentials/$CRED_ID"

password="${CRED_PASSWORD// /}"
private_key_password="${CRED_PRIVATE_KEY_PASSWORD// /}"

export VAULT_TOKEN

# The body is built by jq (so every value is escaped as JSON) from environment variables and
# goes to curl on its standard input; no value is ever part of a shell command line.
status_code=$(
    CRED_PASSWORD="$password" CRED_PRIVATE_KEY_PASSWORD="$private_key_password" \
    CRED_PRIVATE_KEY="$CRED_PRIVATE_KEY" CRED_PRIVATE_KEY_CERTIFICATE="$CRED_PRIVATE_KEY_CERTIFICATE" \
    jq -n --argjson id "$CRED_ID" '{
        data: {
            Id: $id,
            Password: env.CRED_PASSWORD,
            PrivateKey: env.CRED_PRIVATE_KEY,
            PrivateKeyPassword: env.CRED_PRIVATE_KEY_PASSWORD,
            PrivateKeyCertificate: env.CRED_PRIVATE_KEY_CERTIFICATE
        },
        options: {}
    }' | docker exec -i -e VAULT_TOKEN heappe curl -o /dev/null -s -w '%{http_code}' \
        -H 'Content-Type: application/json' --data-binary @- "$url"
)

# Output the status code
echo "Status code: $status_code"
exit $status_code
