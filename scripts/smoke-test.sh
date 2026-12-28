#!/usr/bin/env bash
# Checks the whole flow on running services: create order -> payment -> final status.
set -euo pipefail

base_url="${1:-http://localhost:8080}"

wait_until_ready() {
  for _ in $(seq 60); do
    if curl --silent --fail --output /dev/null "$base_url/health/ready"; then
      return
    fi
    sleep 2
  done
  echo "The API did not become ready" >&2
  exit 1
}

# Usage: check_flow <unit price> <expected status>
check_flow() {
  local body id status
  body=$(printf '{"customerId":"0198c5d2-7a10-7000-8000-000000000001","currency":"USD","items":[{"sku":"KEYBOARD","quantity":1,"unitPrice":%s}]}' "$1")
  id=$(curl --silent --show-error --fail --header 'Content-Type: application/json' --data "$body" "$base_url/api/orders" \
    | sed -E 's/^\{"id":"([^"]+)".*/\1/')

  for _ in $(seq 30); do
    status=$(curl --silent --show-error --fail "$base_url/api/orders/$id" | sed -E 's/.*"status":"([^"]+)".*/\1/')
    if [ "$status" = "$2" ]; then
      echo "Order $id with price $1: $status"
      return
    fi
    sleep 1
  done
  echo "Order $id: expected $2, but the status is still $status" >&2
  exit 1
}

wait_until_ready
check_flow 49.90 Paid
check_flow 10000.01 PaymentFailed
