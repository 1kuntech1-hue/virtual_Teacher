#!/usr/bin/env bash
set -euo pipefail
base="${API_BASE_URL:-http://127.0.0.1:8080}"
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT
get_token() {
  curl --fail --silent --show-error -c "$1" -b "$1" "$base/api/v1/auth/csrf" |
    python3 -c 'import json,sys; print(json.load(sys.stdin)["requestToken"])'
}
register() {
  local jar="$1" email="$2" name="$3" tenant="$4" slug="$5" csrf
  csrf="$(get_token "$jar")"
  curl --fail --silent --show-error -c "$jar" -b "$jar" -H 'Content-Type: application/json' \
    -H "X-CSRF-TOKEN: $csrf" \
    -d "{\"email\":\"$email\",\"password\":\"Strong!Pass123\",\"displayName\":\"$name\",\"tenantName\":\"$tenant\",\"tenantSlug\":\"$slug\"}" \
    "$base/api/v1/auth/register"
}
jar_a="$tmp/a.cookies"; jar_b="$tmp/b.cookies"
a="$(register "$jar_a" "owner-a@example.test" "Owner A" "Institution A" "institution-a")"
tenant_a="$(printf '%s' "$a" | python3 -c 'import json,sys; print(json.load(sys.stdin)["tenant"]["id"])')"
curl --fail --silent --show-error -b "$jar_a" "$base/api/v1/tenants" >/dev/null
curl --fail --silent --show-error -b "$jar_a" -H "X-Tenant-Id: $tenant_a" "$base/api/v1/tenant/context" >/dev/null
csrf_a="$(get_token "$jar_a")"
curl --fail --silent --show-error -b "$jar_a" -c "$jar_a" -H 'Content-Type: application/json' \
  -H "X-CSRF-TOKEN: $csrf_a" -H "X-Tenant-Id: $tenant_a" \
  -d '{"name":"Isolation smoke test"}' "$base/api/v1/tenant/resources" >/dev/null
missing="$(curl --silent --output /dev/null --write-out '%{http_code}' -b "$jar_a" "$base/api/v1/tenant/resources")"
test "$missing" = "400"
b="$(register "$jar_b" "owner-b@example.test" "Owner B" "Institution B" "institution-b")"
tenant_b="$(printf '%s' "$b" | python3 -c 'import json,sys; print(json.load(sys.stdin)["tenant"]["id"])')"
cross="$(curl --silent --output /dev/null --write-out '%{http_code}' -b "$jar_a" -H "X-Tenant-Id: $tenant_b" "$base/api/v1/tenant/resources")"
test "$cross" = "403"
echo "PASS: registration, cookie auth, tenant selection, resource creation and cross-tenant denial."
