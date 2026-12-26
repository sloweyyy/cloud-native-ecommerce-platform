#!/usr/bin/env bash
# End-to-end smoke test through the Ocelot API gateway.
#
# Prerequisites: the compose stack is up, e.g.
#   cp .env.example .env            # once; compose needs the DB/RabbitMQ credentials
#   docker compose up -d --build
#
# Signs in as the local customer (scripts/smoke/sign-in.sh) and replaces the basket of that user.
#
# Flow: wait for gateway + Catalog -> list products -> get one product -> create a
# basket (preferring a product with a seeded coupon) -> get basket -> checkout ->
# poll Ordering until the order shows up. Also checks a few error contracts
# (404 for unknown product, 400 for invalid checkout) and the access rules (401 without a
# token, 403 for the data of another user, catalog changes only for the admin). At the end a
# new customer signs up (scripts/smoke/sign-up.sh) and orders. That account stays in Keycloak.
#
# Env:
#   GATEWAY_URL   gateway base URL            (default http://localhost:8010)
#   KEYCLOAK_URL  sign-in provider            (default http://localhost:8180)
#   WAIT_TIMEOUT  seconds to wait for startup (default 300)
#   ORDER_TIMEOUT seconds to wait for order   (default 90)
#   COUPON_PRODUCT product name with a seeded Discount coupon
#                 (default "ASUS ZenBook 13 OLED Ultrabook")
#
# Exits non-zero with the failing step, HTTP status and response body.
set -euo pipefail

GATEWAY_URL="${GATEWAY_URL:-http://localhost:8010}"
WAIT_TIMEOUT="${WAIT_TIMEOUT:-300}"
ORDER_TIMEOUT="${ORDER_TIMEOUT:-90}"
COUPON_PRODUCT="${COUPON_PRODUCT:-ASUS ZenBook 13 OLED Ultrabook}"
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

command -v curl >/dev/null || { echo "curl is required" >&2; exit 2; }
command -v python3 >/dev/null || { echo "python3 is required" >&2; exit 2; }

BODY_FILE="$(mktemp)"
AUTH_FILE="$(mktemp)"   # Authorization header of the signed-in user; empty before sign-in
ADMIN_FILE="$(mktemp)"  # the same for the admin
NEW_FILE="$(mktemp)"    # the same for the new customer
trap 'rm -f "$BODY_FILE" "$AUTH_FILE" "$ADMIN_FILE" "$NEW_FILE" "${CUSTOMER_FILE:-}"' EXIT

STEP=""
HTTP_CODE=""

step() { STEP="$1"; echo "==> $STEP"; }
ok() { echo "    OK: $*"; }
warn() { echo "    WARN: $*" >&2; }
fail() {
  echo "" >&2
  echo "SMOKE TEST FAILED at step: $STEP" >&2
  echo "  reason: $*" >&2
  [[ -n "$HTTP_CODE" ]] && echo "  last HTTP status: $HTTP_CODE" >&2
  if [[ -s "$BODY_FILE" ]]; then
    echo "  last response body:" >&2
    head -c 2000 "$BODY_FILE" | sed 's/^/    /' >&2
    echo "" >&2
  fi
  exit 1
}

# request METHOD PATH [JSON_BODY] -> sets HTTP_CODE, body in $BODY_FILE
request() {
  local method="$1" path="$2" data="${3:-}"
  local args=(-sS -o "$BODY_FILE" -w '%{http_code}' -X "$method" --max-time 30
    -H 'Accept: application/json')
  # From a file, so that the token is not in the process list.
  [[ -s "$AUTH_FILE" ]] && args+=(-H "@$AUTH_FILE")
  [[ -n "$data" ]] && args+=(-H 'Content-Type: application/json' --data "$data")
  : >"$BODY_FILE"
  # curl prints 000 for connection errors; don't let set -e abort on them.
  HTTP_CODE="$(curl "${args[@]}" "$GATEWAY_URL$path" 2>/dev/null || true)"
  HTTP_CODE="${HTTP_CODE:-000}"
}

# request_retry_429 METHOD PATH [DATA]: like request, but waits and tries again while
# Basket answers 429. Each customer can check out 3 times at once, then once every 3s.
request_retry_429() {
  local attempt
  for attempt in 1 2 3 4 5; do
    request "$@"
    [[ "$HTTP_CODE" == "429" ]] || return 0
    sleep 3
  done
}

expect_status() {
  local expected="$1"
  [[ "$HTTP_CODE" == "$expected" ]] || fail "expected HTTP $expected, got $HTTP_CODE"
}

# json EXPR -> evaluates a python expression against the parsed body bound to `d`
json() {
  python3 -c "import json,sys; d=json.load(open(sys.argv[1])); r=($1); print('' if r is None else (json.dumps(r) if isinstance(r,(dict,list)) else r))" "$BODY_FILE"
}

wait_for() {
  local path="$1" deadline=$((SECONDS + WAIT_TIMEOUT))
  until request GET "$path" && [[ "$HTTP_CODE" == "200" ]]; do
    (( SECONDS < deadline )) || fail "timed out after ${WAIT_TIMEOUT}s waiting for GET $path"
    sleep 5
  done
}

step "Wait for gateway at $GATEWAY_URL"
wait_for "/"
ok "gateway is up"

step "Wait for Catalog via gateway"
wait_for "/Catalog/GetAllProducts?pageIndex=1&pageSize=5"
ok "Catalog is reachable"

step "List products"
request GET "/Catalog/GetAllProducts?pageIndex=1&pageSize=70"
expect_status 200
COUNT="$(json "d['count']")"
[[ "$COUNT" -gt 0 ]] || fail "catalog returned no products (seeding failed?)"
PRODUCT_ID="$(json "next((p['id'] for p in d['data'] if p['name'] == '''$COUPON_PRODUCT'''), d['data'][0]['id'])")"
ok "$COUNT products; using product $PRODUCT_ID"

step "Paging is clamped (pageIndex=0, pageSize=0)"
request GET "/Catalog/GetAllProducts?pageIndex=0&pageSize=0"
expect_status 200
[[ "$(json "len(d['data'])")" == "1" ]] || fail "pageSize=0 should be clamped to 1 item"
ok "clamped to page 1 / size 1"

step "Get product by id"
request GET "/Catalog/GetProductById/$PRODUCT_ID"
expect_status 200
PRODUCT_NAME="$(json "d['name']")"
PRODUCT_PRICE="$(json "d['price']")"
PRODUCT_IMAGE="$(json "d.get('imageFile') or ''")"
NEW_PRODUCT="$(json "{'name': 'Smoke test product', 'summary': 's', 'description': 'd', 'imageFile': '', 'price': 1, 'brands': d['brands'], 'types': d['types']}")"
ok "$PRODUCT_NAME @ $PRODUCT_PRICE"

step "Unknown / malformed product id returns 404"
request GET "/Catalog/GetProductById/000000000000000000000000"
expect_status 404
request GET "/Catalog/GetProductById/not-an-object-id"
expect_status 404
ok "404 problem details"

step "No route to Discount"
request GET "/Discount/test"
expect_status 404
ok "the gateway does not reach Discount"

step "Baskets, orders and catalog changes need sign-in"
request POST "/Catalog/CreateProduct" "$NEW_PRODUCT"
expect_status 401
request GET "/Basket/GetBasket/anyone"
expect_status 401
request GET "/Order/anyone"
expect_status 401
ok "401 without a token"

step "Sign in as the local customer"
USER_NAME="$("$SCRIPT_DIR/sign-in.sh" "$AUTH_FILE")" || fail "no token from Keycloak"
ok "signed in as $USER_NAME"

step "Only the admin changes the catalog"
request POST "/Catalog/CreateProduct" "$NEW_PRODUCT"
expect_status 403
request DELETE "/Catalog/$PRODUCT_ID"
expect_status 403
"$SCRIPT_DIR/sign-in.sh" "$ADMIN_FILE" admin >/dev/null || fail "no admin token from Keycloak"
CUSTOMER_FILE="$AUTH_FILE"; AUTH_FILE="$ADMIN_FILE"
request POST "/Catalog/CreateProduct" "$NEW_PRODUCT"
expect_status 200
NEW_ID="$(json "d['id']")"
request DELETE "/Catalog/$NEW_ID"
expect_status 200
# An unusable token must not close the public catalog.
echo "Authorization: Bearer not-a-token" >"$ADMIN_FILE"
request GET "/Catalog/GetProductById/$PRODUCT_ID"
expect_status 200
request POST "/Catalog/CreateProduct" "$NEW_PRODUCT"
expect_status 401
AUTH_FILE="$CUSTOMER_FILE"
ok "403 for the customer; the admin added and deleted a product; reading works with a bad token"

step "Data of another user is refused"
request GET "/Basket/GetBasket/anyone"
expect_status 403
request GET "/Order/anyone"
expect_status 403
request GET "/Activity"
expect_status 403
ok "403 for another user and for admin data"

step "Basket without items is empty (not 500)"
request DELETE "/Basket/DeleteBasket/$USER_NAME"
expect_status 200
request GET "/Basket/GetBasket/$USER_NAME"
expect_status 200
[[ "$(json "len(d['items'])")" == "0" ]] || fail "expected an empty basket"
ok "empty basket"

step "Create basket"
BASKET_JSON="$(python3 -c '
import json,sys
print(json.dumps({"userName": sys.argv[1], "items": [{
  "quantity": 2, "productId": sys.argv[2],
  # False values. The service must take all of these from Catalog and Discount.
  "price": 0.01, "originalPrice": 0.01, "discountAmount": 0, "productName": "False name", "imageFile": "false.png"}]}))
' "$USER_NAME" "$PRODUCT_ID")"
request POST "/Basket/CreateBasket" "$BASKET_JSON"
expect_status 200
DISCOUNT="$(json "d['items'][0]['discountAmount']")"
TOTAL="$(json "d['totalPrice']")"
[[ "$(json "d['items'][0]['productName']")" == "$PRODUCT_NAME" ]] || fail "the name must come from Catalog"
[[ "$(json "d['items'][0]['imageFile']")" == "$PRODUCT_IMAGE" ]] || fail "the image must come from Catalog"
[[ "$(json "abs(d['totalPrice'] - 2 * ($PRODUCT_PRICE - $DISCOUNT)) < 0.01")" == "True" ]] || fail "the price must come from Catalog, but the total is $TOTAL"
if [[ "$PRODUCT_NAME" == "$COUPON_PRODUCT" ]] && python3 -c "import sys; sys.exit(0 if float(sys.argv[1]) > 0 else 1)" "$DISCOUNT"; then
  ok "basket total $TOTAL (coupon applied: -$DISCOUNT per item)"
elif [[ "$PRODUCT_NAME" == "$COUPON_PRODUCT" ]]; then
  warn "no discount applied for '$COUPON_PRODUCT' (Discount service down or coupon not seeded); basket still created, total $TOTAL"
else
  ok "basket total $TOTAL (no coupon product in catalog)"
fi

step "Unknown product and wrong quantity are refused"
basket_of() { echo "{\"userName\": \"$USER_NAME\", \"items\": [{\"productId\": \"$1\", \"quantity\": $2}]}"; }
request POST "/Basket/CreateBasket" "$(basket_of 000000000000000000000000 1)"
expect_status 400
[[ "$(json "d['code']")" == "product-unavailable" ]] || fail "expected the code product-unavailable"
for quantity in 0 101; do
  request POST "/Basket/CreateBasket" "$(basket_of "$PRODUCT_ID" "$quantity")"
  expect_status 400
  [[ "$(json "d['code']")" == "quantity-not-allowed" ]] || fail "expected the code quantity-not-allowed"
done
ok "400 with a code; the saved basket stays"

step "Get basket"
request GET "/Basket/GetBasket/$USER_NAME"
expect_status 200
[[ "$(json "len(d['items'])")" == "1" ]] || fail "expected 1 basket item"
ok "basket has 1 item"

checkout_json() {
  python3 -c '
import json,sys
print(json.dumps({"userName": sys.argv[1], "totalPrice": 0,
  "firstName": "Smoke", "lastName": "Test", "emailAddress": sys.argv[2],
  "addressLine": "1 Test Street", "country": "VN", "state": "HCM", "zipCode": "700000",
  "paymentMethod": 1}))
' "$USER_NAME" "$1"
}

step "A changed price and a deleted product stop the checkout"
"$SCRIPT_DIR/sign-in.sh" "$ADMIN_FILE" admin >/dev/null || fail "no admin token from Keycloak"
as_admin() { AUTH_FILE="$ADMIN_FILE"; request "$@"; AUTH_FILE="$CUSTOMER_FILE"; expect_status 200; }
as_admin POST "/Catalog/CreateProduct" "$NEW_PRODUCT"
NEW_ID="$(json "d['id']")"
CHANGED_PRODUCT="$(json "{'id': d['id'], 'name': d['name'], 'summary': 's', 'description': 'd', 'imageFile': '', 'price': 7, 'brands': d['brands'], 'types': d['types']}")"
request POST "/Basket/CreateBasket" "$(basket_of "$NEW_ID" 1)"
expect_status 200
as_admin PUT "/Catalog/UpdateProduct" "$CHANGED_PRODUCT"
request_retry_429 POST "/Basket/Checkout" "$(checkout_json "smoke@example.com")"
expect_status 409
[[ "$(json "d['code']")" == "basket-price-changed" ]] || fail "expected the code basket-price-changed"
request GET "/Basket/GetBasket/$USER_NAME"
[[ "$(json "float(d['totalPrice'])")" == "7.0" ]] || fail "the basket should show the new price"
as_admin DELETE "/Catalog/$NEW_ID"
request_retry_429 POST "/Basket/Checkout" "$(checkout_json "smoke@example.com")"
expect_status 409
[[ "$(json "d['code']")" == "product-unavailable" ]] || fail "expected the code product-unavailable"
request POST "/Basket/CreateBasket" "$BASKET_JSON"
expect_status 200
ok "409 with a code; the basket shows the new price"

step "Invalid checkout is rejected with 400 and keeps the basket"
request_retry_429 POST "/Basket/Checkout" "$(checkout_json "not-an-email")"
expect_status 400
[[ -n "$(json "(d.get('errors') or {}).get('EmailAddress') or (d.get('errors') or {}).get('emailAddress')")" ]] || fail "expected an EmailAddress validation error"
request GET "/Basket/GetBasket/$USER_NAME"
[[ "$(json "len(d['items'])")" == "1" ]] || fail "invalid checkout must not delete the basket"
ok "400 with errors.EmailAddress; basket intact"

step "Checkout"
# Orders of earlier runs stay, so remember the newest one.
request GET "/Order/$USER_NAME"
expect_status 200
LAST_ORDER="$(json "max([o['id'] for o in d] or [0])")"
request_retry_429 POST "/Basket/Checkout" "$(checkout_json "smoke@example.com")"
expect_status 202
ok "checkout accepted"

step "Basket is removed after checkout"
request GET "/Basket/GetBasket/$USER_NAME"
expect_status 200
[[ "$(json "len(d['items'])")" == "0" ]] || fail "basket should be empty after checkout"
ok "basket emptied"

step "Too many checkouts of one customer get 429, also with another ClientId header"
# The basket is empty, so an allowed checkout gets 400.
LIMITED=""
for attempt in 1 2 3 4 5 6 7 8; do
  : >"$BODY_FILE"
  HTTP_CODE="$(curl -sS -o "$BODY_FILE" -w '%{http_code} %header{retry-after}' -X POST --max-time 30 -H "@$AUTH_FILE" \
    -H 'Content-Type: application/json' -H "ClientId: client-$attempt" -H "X-Forwarded-For: 10.0.0.$attempt" \
    --data "$(checkout_json "smoke@example.com")" "$GATEWAY_URL/Basket/Checkout" || true)"
  RETRY_AFTER="${HTTP_CODE#* }"
  HTTP_CODE="${HTTP_CODE%% *}"
  if [[ "$HTTP_CODE" == "429" ]]; then LIMITED=1; break; fi
  expect_status 400
done
[[ -n "$LIMITED" ]] || fail "no 429 after 8 checkouts"
[[ "$(json "d['code']")" == "too-many-requests" ]] || fail "expected the code too-many-requests"
[[ "$RETRY_AFTER" =~ ^[1-9][0-9]*$ ]] || fail "expected a Retry-After header in seconds, got '$RETRY_AFTER'"
ok "429 with a code and Retry-After: $RETRY_AFTER"

step "Wait for order in Ordering (up to ${ORDER_TIMEOUT}s)"
deadline=$((SECONDS + ORDER_TIMEOUT))
while :; do
  request GET "/Order/$USER_NAME"
  if [[ "$HTTP_CODE" == "200" && "$(json "sum(o['id'] > $LAST_ORDER for o in d)")" -ge 1 ]]; then break; fi
  (( SECONDS < deadline )) || fail "order for $USER_NAME not found after ${ORDER_TIMEOUT}s (check ordering.api logs: consumer/DB)"
  sleep 3
done
NEWEST="max(d, key=lambda o: o['id'])"
ORDER_TOTAL="$(json "$NEWEST['totalPrice']")"
[[ "$(json "$NEWEST['emailAddress']")" == "smoke@example.com" ]] || fail "order has unexpected email"
python3 -c "import sys; sys.exit(0 if abs(float(sys.argv[1]) - float(sys.argv[2])) < 0.01 else 1)" "$ORDER_TOTAL" "$TOTAL" \
  || fail "order total $ORDER_TOTAL does not match basket total $TOTAL"
ok "order created for $USER_NAME, total $ORDER_TOTAL"

step "A new customer signs up and orders"
OTHER_USER="$USER_NAME"
USER_NAME="$("$SCRIPT_DIR/sign-up.sh" "$NEW_FILE")" || fail "no account from Keycloak"
AUTH_FILE="$NEW_FILE"
request GET "/Order/$USER_NAME"
expect_status 200
[[ "$(json "len(d)")" == "0" ]] || fail "a new customer must have no orders"
request POST "/Basket/CreateBasket" "$(basket_of "$PRODUCT_ID" 1)"
expect_status 200
request_retry_429 POST "/Basket/Checkout" "$(checkout_json "new@example.com")"
expect_status 202
deadline=$((SECONDS + ORDER_TIMEOUT))
until request GET "/Order/$USER_NAME" && [[ "$HTTP_CODE" == "200" && "$(json "len(d)")" == "1" ]]; do
  (( SECONDS < deadline )) || fail "order for $USER_NAME not found after ${ORDER_TIMEOUT}s"
  sleep 3
done
[[ "$(json "d[0]['emailAddress']")" == "new@example.com" ]] || fail "a new customer must see only the own order"
ok "$USER_NAME sees one order"

step "The new customer has no other rights"
for path in "/Order/$OTHER_USER" "/Basket/GetBasket/$OTHER_USER" "/Order?pageIndex=0&pageSize=10" "/Activity"; do
  request GET "$path"
  expect_status 403
done
request POST "/Catalog/CreateProduct" "$NEW_PRODUCT"
expect_status 403
request DELETE "/Catalog/$PRODUCT_ID"
expect_status 403
ok "403 for the data of others and for admin calls"

echo ""
echo "SMOKE TEST PASSED ($USER_NAME)"
