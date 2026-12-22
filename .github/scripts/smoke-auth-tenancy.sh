#!/usr/bin/env bash
set -euo pipefail
base="${API_BASE_URL:-http://127.0.0.1:8080}"
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT

get_token() {
  curl --fail --silent --show-error -c "$1" -b "$1" "$base/api/v1/auth/csrf" |
    python3 -c 'import json,sys; print(json.load(sys.stdin)["requestToken"])'
}

register_student() {
  local jar="$1" email="$2" name="$3" csrf
  csrf="$(get_token "$jar")"
  curl --fail --silent --show-error -c "$jar" -b "$jar" -H 'Content-Type: application/json' \
    -H "X-CSRF-TOKEN: $csrf" \
    -d "{\"email\":\"$email\",\"password\":\"Strong!Pass123\",\"displayName\":\"$name\"}" \
    "$base/api/v1/auth/register"
}

jar_a="$tmp/a.cookies"; jar_b="$tmp/b.cookies"
a="$(register_student "$jar_a" "student-a@example.test" "Student A")"
role_a="$(printf '%s' "$a" | python3 -c 'import json,sys; print(json.load(sys.stdin)["role"])')"
members_a="$(printf '%s' "$a" | python3 -c 'import json,sys; print(len(json.load(sys.stdin)["memberships"]))')"
test "$role_a" = "Student"
test "$members_a" = "0"

tenants_a="$(curl --fail --silent --show-error -b "$jar_a" "$base/api/v1/tenants")"
tenant_count="$(printf '%s' "$tenants_a" | python3 -c 'import json,sys; print(len(json.load(sys.stdin)))')"
test "$tenant_count" = "0"

missing="$(curl --silent --output /dev/null --write-out '%{http_code}' -b "$jar_a" "$base/api/v1/tenant/context")"
test "$missing" = "400"

b="$(register_student "$jar_b" "student-b@example.test" "Student B")"
role_b="$(printf '%s' "$b" | python3 -c 'import json,sys; print(json.load(sys.stdin)["role"])')"
members_b="$(printf '%s' "$b" | python3 -c 'import json,sys; print(len(json.load(sys.stdin)["memberships"]))')"
test "$role_b" = "Student"
test "$members_b" = "0"

echo "PASS: public registration creates Student accounts only; no tenant is created or selected implicitly."
