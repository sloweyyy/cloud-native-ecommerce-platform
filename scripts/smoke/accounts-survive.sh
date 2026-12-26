#!/usr/bin/env bash
# Checks that a customer account and its orders survive a new Keycloak: a new customer signs up
# and orders, the given command replaces Keycloak, the customer signs in and sees the order.
#
# Usage: accounts-survive.sh COMMAND [ARGUMENT...]
#   accounts-survive.sh docker compose up -d --wait --force-recreate keycloakdb keycloak
# Env:   GATEWAY_URL    (default http://localhost:8010)
#        KEYCLOAK_URL   (default http://localhost:8180)
set -euo pipefail

[[ $# -gt 0 ]] || { echo "Usage: accounts-survive.sh COMMAND [ARGUMENT...]" >&2; exit 2; }
GATEWAY_URL="${GATEWAY_URL:-http://localhost:8010}"
export KEYCLOAK_URL="${KEYCLOAK_URL:-http://localhost:8180}"
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT

fail() { echo "FAIL: $*" >&2; exit 1; }
api() { curl -fsS --max-time 30 --retry 10 --retry-delay 3 --retry-all-errors -H "@$WORK/header" "$@"; }
order_ids() { api "$GATEWAY_URL/Order/$1" | python3 -c 'import json, sys; print(*sorted(o["id"] for o in json.load(sys.stdin)))'; }

# A port-forward or a new Keycloak needs a moment before it answers.
wait_for_keycloak() {
  curl -fsS -o /dev/null --max-time 10 --retry 40 --retry-delay 3 --retry-all-errors \
    "$KEYCLOAK_URL/realms/ecommerce" 2>/dev/null || fail "Keycloak does not answer at $KEYCLOAK_URL"
}

wait_for_keycloak
user="$("$HERE/sign-up.sh" "$WORK/header" "$WORK/account")"
echo "==> $user signed up"

product="$(api "$GATEWAY_URL/Catalog/GetAllProducts?pageIndex=1&pageSize=1" | python3 -c 'import json, sys; print(json.load(sys.stdin)["data"][0]["id"])')"
api -o /dev/null -H 'Content-Type: application/json' "$GATEWAY_URL/Basket/CreateBasket" \
  --data "{\"userName\": \"$user\", \"items\": [{\"productId\": \"$product\", \"quantity\": 1}]}"
api -o /dev/null -H 'Content-Type: application/json' "$GATEWAY_URL/Basket/Checkout" \
  --data "{\"userName\": \"$user\", \"totalPrice\": 0, \"firstName\": \"Smoke\", \"lastName\": \"Test\",
    \"emailAddress\": \"smoke@example.com\", \"addressLine\": \"1 Test Street\", \"country\": \"VN\",
    \"state\": \"HCM\", \"zipCode\": \"700000\", \"paymentMethod\": 1}"
for _ in {1..30}; do
  order="$(order_ids "$user")"
  [[ -z "$order" ]] || break
  sleep 3
done
[[ -n "$order" ]] || fail "no order after 90 seconds"
echo "==> order $order"

echo "==> $*"
"$@"

rm "$WORK/header"
wait_for_keycloak
again="$("$HERE/sign-in.sh" "$WORK/header" "$WORK/account")" || fail "the account is lost"
[[ "$again" == "$user" ]] || fail "the user id changed from $user to $again"
found="$(order_ids "$again")"
[[ "$found" == "$order" ]] || fail "expected order $order, found '$found'"
echo "ok:   the same customer signed in and sees order $order"
