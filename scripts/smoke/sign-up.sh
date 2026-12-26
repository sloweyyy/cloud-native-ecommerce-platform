#!/usr/bin/env bash
# Makes a new customer account on the sign-up page of the local Keycloak, as a browser does,
# and writes the Authorization header to a file, for "curl -H @FILE". Prints the user id (the
# "sub" claim). Never prints the token or the password.
#
# Every run leaves one account in Keycloak. The token is valid for five minutes.
#
# Usage: sign-up.sh FILE [ACCOUNT_FILE]
#        ACCOUNT_FILE gets the name and the password, for sign-in.sh.
# Env:   KEYCLOAK_URL   (default http://localhost:8180)
set -euo pipefail
umask 077

FILE="${1:?Usage: sign-up.sh FILE [ACCOUNT_FILE]}"

python3 - "$FILE" "${KEYCLOAK_URL:-http://localhost:8180}" "${2:-}" <<'PY'
import base64, hashlib, html, json, re, secrets, sys
from urllib import error, parse, request

file, keycloak, account = sys.argv[1], sys.argv[2].rstrip("/"), sys.argv[3]
realm = keycloak + "/realms/ecommerce"
callback = "http://localhost:4200/auth/callback"
cookies = {}


class NoRedirect(request.HTTPRedirectHandler):
    def redirect_request(self, *args):
        return None


def send(address, form=None):
    """Returns the page and the redirect address. The pages use the public address of Keycloak."""
    if not address.startswith(callback):
        address = keycloak + parse.urlsplit(address)._replace(scheme="", netloc="").geturl()
    message = request.Request(address, parse.urlencode(form).encode() if form else None)
    if cookies:
        message.add_header("Cookie", "; ".join(f"{name}={value}" for name, value in cookies.items()))
    try:
        answer = request.build_opener(NoRedirect).open(message, timeout=20)
    except error.HTTPError as other:
        answer = other
    for cookie in answer.headers.get_all("Set-Cookie") or []:
        name, value = cookie.split(";")[0].split("=", 1)
        cookies[name] = value
    return answer.read().decode(), answer.headers.get("Location")


verifier = secrets.token_urlsafe(48)
challenge = base64.urlsafe_b64encode(hashlib.sha256(verifier.encode()).digest()).decode().rstrip("=")
page, target = send(realm + "/protocol/openid-connect/auth?" + parse.urlencode({
    "client_id": "ecommerce-web", "response_type": "code", "scope": "openid profile email",
    "redirect_uri": callback, "code_challenge_method": "S256", "code_challenge": challenge}))
link = re.search(r'href="([^"]*/login-actions/registration[^"]*)"', page)
if not link:
    sys.exit("The sign-in page has no link to sign up. An older realm needs the steps on the page 'Sign-in' of the docs.")
page, target = send(html.unescape(link[1]))

name, password = "smoke-" + secrets.token_hex(6), secrets.token_urlsafe(24)
page, target = send(html.unescape(re.search(r'action="([^"]+)"', page)[1]), {
    "username": name, "email": name + "@example.com", "firstName": "Smoke", "lastName": "Test",
    "password": password, "password-confirm": password})
if not target or not target.startswith(callback):
    sys.exit("Sign-up failed: Keycloak did not return to the web app. Does the realm check email addresses?")

page, target = send(realm + "/protocol/openid-connect/token", {
    "grant_type": "authorization_code", "client_id": "ecommerce-web", "redirect_uri": callback,
    "code_verifier": verifier, "code": parse.parse_qs(parse.urlsplit(target).query)["code"][0]})
token = json.loads(page).get("access_token") or sys.exit("Sign-up failed: no token")
with open(file, "w") as output:
    output.write("Authorization: Bearer " + token + "\n")
if account:
    with open(account, "w") as output:
        output.write(parse.urlencode({"username": name, "password": password}))
claims = token.split(".")[1]
print(json.loads(base64.urlsafe_b64decode(claims + "=" * (-len(claims) % 4)))["sub"])
PY
