#!/usr/bin/env bash
# Proves that a database chart keeps its data. For one chart:
#   install, write, upgrade with a pod change, read, delete the pod, read,
#   uninstall (the volume must stay), install again, read.
# Usage: helm-keeps-data.sh <chart> [helm options]   (needs helm and a cluster only for tests)
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/../.."

chart=$1
shift
options=("$@")
name="eshopping-$chart"
value="kept-$RANDOM$RANDOM"

in_pod() { kubectl exec "$name-0" -- sh -ec "$1"; }

case $chart in
  catalogdb)
    login='mongosh --quiet -u "$MONGO_INITDB_ROOT_USERNAME" -p "$MONGO_INITDB_ROOT_PASSWORD" --authenticationDatabase admin CatalogDb --eval'
    write="$login 'db.proof.insertOne({v:\"$value\"},{writeConcern:{w:1,j:true}})'"
    read="$login 'db.proof.findOne().v'" ;;
  basketdb)
    write="redis-cli set proof $value"
    read="redis-cli get proof" ;;
  discountdb)
    login='psql -h 127.0.0.1 -U "$POSTGRES_USER" -d "$POSTGRES_DB" -v ON_ERROR_STOP=1 -tA -c'
    write="$login \"CREATE TABLE proof (v text)\" -c \"INSERT INTO proof VALUES ('$value')\""
    read="$login 'SELECT v FROM proof'" ;;
  orderdb)
    login='/opt/mssql-tools18/bin/sqlcmd -C -b -h -1 -S localhost -U sa -P "$MSSQL_SA_PASSWORD" -Q'
    write="$login \"CREATE DATABASE proof\" && $login \"CREATE TABLE proof.dbo.t (v varchar(40)); INSERT INTO proof.dbo.t VALUES ('$value')\""
    read="$login 'SET NOCOUNT ON; SELECT v FROM proof.dbo.t'" ;;
  rabbitmq)
    write="rabbitmqadmin declare queue name=proof durable=true
      rabbitmqadmin publish routing_key=proof payload=$value properties='{\"delivery_mode\":2}'"
    read="rabbitmqadmin -f raw_json get queue=proof ackmode=ack_requeue_true" ;;
  elasticsearch)
    write="curl -fsS -XPUT 'localhost:9200/proof/_doc/1?refresh=true' -H 'Content-Type: application/json' -d '{\"v\":\"$value\"}'"
    read="curl -fsS localhost:9200/proof/_doc/1" ;;
  *) echo "Unknown chart: $chart" >&2; exit 2 ;;
esac

deploy() {
  helm upgrade --install "$name" "deploy/helm/$chart" --wait --timeout 8m \
    ${options[@]+"${options[@]}"} "$@" > /dev/null
  # "helm --wait" can return before the new pod of a StatefulSet replaces the old one.
  kubectl rollout status "statefulset/$name" --timeout=8m
}

pod_uid() { kubectl get pod "$name-0" -o jsonpath='{.metadata.uid}'; }

# The data must be there, and it must be a new pod that answers.
check() {
  local uid answer
  uid=$(pod_uid)
  [ "$uid" != "$last_uid" ] || { echo "FAILED, $1: the pod is the same as before" >&2; exit 1; }
  last_uid=$uid
  answer=$(in_pod "$read")
  grep -qF "$value" <<< "$answer" || { echo "FAILED, $1: no \"$value\" in: $answer" >&2; exit 1; }
  echo "OK: $chart has its data after $1"
}

deploy
last_uid=$(pod_uid)
in_pod "$write"

deploy --set-string podAnnotations.proof=changed
check "helm upgrade with a pod change"

kubectl delete pod "$name-0"
kubectl rollout status "statefulset/$name" --timeout=8m
check "the pod was deleted"

helm uninstall "$name" --wait
kubectl wait --for=delete "pod/$name-0" --timeout=120s
kubectl get pvc "data-$name-0"
deploy
check "helm uninstall and a new install"
