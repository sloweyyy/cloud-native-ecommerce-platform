#!/usr/bin/env bash
# Fail when the rendered base, or a default of a Helm chart, has a test user, a password of
# Keycloak or the password-grant client. Every overlay would get them. They belong only in
# components/local-sign-in. deploy-all.sh runs this before it applies anything.
set -euo pipefail

cd "$(dirname "${BASH_SOURCE[0]}")"

# A user list, a stored password, the password grant, a value for the admin account.
FORBIDDEN='"users"|"credentials"|local-only|ecommerce-scripts|"directAccessGrantsEnabled": true|^ *KC_BOOTSTRAP_ADMIN_[A-Z]*:|name: keycloak(-admin|db-credentials)-'

base="$(kubectl kustomize base)"
# The local component has all of them. When it does not match, the pattern is out of date.
local_only="$(kubectl kustomize overlays/ci)"
for word in '"users"' '"credentials"' local-only ecommerce-scripts '"directAccessGrantsEnabled": true' \
  'KC_BOOTSTRAP_ADMIN_PASSWORD: ' 'name: keycloak-admin-' 'name: keycloakdb-credentials-'; do
  grep -qF -- "${word}" <<< "${local_only}" || { echo "FAIL: overlays/ci has no ${word}, update this check" >&2; exit 1; }
done
grep -qF '"ecommerce-web"' <<< "${base}" || { echo "FAIL: the base has no realm file" >&2; exit 1; }

grep -qF 'REALM_VERIFY_EMAIL: "true"' <<< "${base}" ||
  { echo "FAIL: the base does not check the email address of a new account" >&2; exit 1; }

if grep -nE -- "${FORBIDDEN}" <<< "${base}"; then
  echo "FAIL: the rendered base has local sign-in data (see the lines above)" >&2
  exit 1
fi
if grep -rnE -- "${FORBIDDEN}" ../helm; then
  echo "FAIL: a Helm chart has local sign-in data (see the lines above)" >&2
  exit 1
fi
echo "ok:   the base and the Helm charts have no local sign-in data"
