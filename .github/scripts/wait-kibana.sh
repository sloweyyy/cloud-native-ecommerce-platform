#!/usr/bin/env bash
# Waits until Kibana says that it is available. Kibana reports this only when
# it can use Elasticsearch.
set -euo pipefail

url="$1/api/status"
level=none
for _ in $(seq 72); do
  status=$(curl -fsS --max-time 5 "$url" 2> /dev/null || true)
  level=$(jq -r '.status.overall.level // "none"' <<< "$status" 2> /dev/null || true)
  if [ "$level" = available ]; then
    jq -c '{version: .version.number, level: .status.overall.level, elasticsearch: .status.core.elasticsearch.level}' <<< "$status"
    exit 0
  fi
  sleep 5
done
echo "Kibana is not available after 6 minutes. Last level: ${level:-none}"
exit 1
