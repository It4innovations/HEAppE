#!/bin/bash

# Usage: VAULT_TOKEN=<root_token> ./getClusterAuthCredFromVault.sh <record_id>
# The root token is read from the VAULT_TOKEN environment variable (the script asks for it when it
# is not set), so it never appears on a command line.

record_id=$1

if [ -z "$VAULT_TOKEN" ]; then
  read -r -s -p "Vault root token: " VAULT_TOKEN
  echo
fi

if [ -z "$VAULT_TOKEN" ] || ! [[ "$record_id" =~ ^[0-9]+$ ]]; then
  echo "Usage: VAULT_TOKEN=<root_token> $0 <record_id>"
  exit 1
fi

export VAULT_TOKEN
docker compose exec -e VAULT_TOKEN vault vault kv get "HEAppE/ClusterAuthenticationCredentials/$record_id"
