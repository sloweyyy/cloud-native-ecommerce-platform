#!/usr/bin/env bash
# Signs in to the local Keycloak and writes the Authorization header to a file, for
# "curl -H @FILE". Prints the user id (the "sub" claim). Never prints the token.
#
# Works only where the client ecommerce-scripts exists: Docker Compose and the local and ci
# overlays in Kubernetes. The token is valid for five minutes.
#
# Usage: sign-in.sh FILE [customer|admin|ACCOUNT_FILE]
#        ACCOUNT_FILE is a file from sign-up.sh. Give a path with a slash.
# Env:   KEYCLOAK_URL   (default http://localhost:8180)
set -euo pipefail
umask 077

FILE="${1:?Usage: sign-in.sh FILE [customer|admin|ACCOUNT_FILE]}"
USER_NAME="${2:-customer}"
KEYCLOAK_URL="${KEYCLOAK_URL:-http://localhost:8180}"

if [[ "$USER_NAME" == */* ]]; then
  ACCOUNT=(-d "@$USER_NAME")
else
  # The passwords are in the local realm file and are valid only there.
  ACCOUNT=(-d "username=$USER_NAME" -d "password=$USER_NAME-local-only")
fi

curl -sS --max-time 20 --retry 10 --retry-delay 3 --retry-all-errors \
  "$KEYCLOAK_URL/realms/ecommerce/protocol/openid-connect/token" \
  -d grant_type=password -d client_id=ecommerce-scripts -d scope=openid \
  "${ACCOUNT[@]}" |
  python3 -c '
import base64, json, sys
answer = json.load(sys.stdin)
if "access_token" not in answer:
    sys.exit("Sign-in failed: " + str(answer.get("error_description") or answer.get("error")))
token = answer["access_token"]
with open(sys.argv[1], "w") as file:
    file.write("Authorization: Bearer " + token + "\n")
claims = token.split(".")[1]
print(json.loads(base64.urlsafe_b64decode(claims + "=" * (-len(claims) % 4)))["sub"])
' "$FILE"
