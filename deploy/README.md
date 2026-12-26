# Cloud Native E-commerce Platform - Deployment Guide

This directory contains deployment configurations for the Cloud Native E-commerce Platform using both Helm charts and raw Kubernetes manifests.

## Table of Contents

- [Prerequisites](#prerequisites)
- [Deployment Options](#deployment-options)
- [Helm Deployment](#helm-deployment)
- [Kubernetes Manifest Deployment](#kubernetes-manifest-deployment)
- [CI/CD Integration](#cicd-integration)
- [Monitoring and Management](#monitoring-and-management)
- [Troubleshooting](#troubleshooting)

## Prerequisites

### Required Tools

- **Kubernetes Cluster**: v1.28+ (Minikube, Kind, EKS, GKE, AKS, etc.)
- **kubectl**: v1.28+
- **Helm**: v3.0+ (for Helm deployments)
- **Docker**: v20.0+ (for building images)

### Minimum Resource Requirements

| Environment | CPUs | Memory | Disk Space |
|-------------|------|--------|------------|
| Development | 4    | 12GB   | 50GB       |
| Testing     | 6    | 16GB   | 100GB      |
| Production  | 12   | 32GB   | 200GB      |

### Cluster Setup

**Using Minikube:**
```bash
minikube start --cpus=6 --memory=16384 --disk-size=100g --driver=docker
```

**Using Kind:**
```bash
kind create cluster --name eshopping
```

## Deployment Options

### 1. Helm Deployment (Recommended for Production)

Helm charts provide:
- Templating and configuration management
- Easy upgrades and rollbacks
- Version control
- Package management

### 2. Kubernetes Manifest Deployment (Good for CI/CD)

Raw Kubernetes manifests provide:
- Full control and transparency
- No external dependencies
- Faster CI/CD pipelines
- Easier troubleshooting

## Helm Deployment

### Quick Start

```bash
cd deploy/helm

# Address of the sign-in provider. The services do not start without it.
export OIDC_AUTHORITY=https://login.example.com/realms/ecommerce

# Install all components
./install-helm.sh

# Or with custom app name
./install-helm.sh myapp
```

### Manual Installation

```bash
cd deploy/helm

# Install infrastructure
helm install eshopping-basketdb basketdb
helm install eshopping-catalogdb catalogdb
helm install eshopping-discountdb discountdb
helm install eshopping-orderdb orderdb
helm install eshopping-rabbitmq rabbitmq
helm install eshopping-elasticsearch elasticsearch
helm install eshopping-kibana kibana

# Install microservices
helm install eshopping-catalog catalog --set authentication.authority=$OIDC_AUTHORITY
helm install eshopping-basket basket --set authentication.authority=$OIDC_AUTHORITY
helm install eshopping-discount discount --set authentication.authority=$OIDC_AUTHORITY
helm install eshopping-ordering ordering --set authentication.authority=$OIDC_AUTHORITY

# Install API gateway
helm install eshopping-gateway ocelotapigw

# Install monitoring (optional)
helm install eshopping-prometheus prometheus
helm install eshopping-portainer portainer
helm install eshopping-pgadmin pgadmin
```

### Uninstallation

```bash
cd deploy/helm

# Uninstall all components
./uninstall-helm.sh

# Or manually
helm uninstall eshopping-gateway
helm uninstall eshopping-ordering
helm uninstall eshopping-discount
helm uninstall eshopping-catalog
helm uninstall eshopping-basket
# ... and so on
```

The volumes of the databases stay, see [Uninstall and delete the data](#uninstall-and-delete-the-data).

### Upgrade Existing Release

```bash
helm upgrade eshopping-catalog catalog --set image.tag=v2.0.0
```

The database charts from before version 1.0.0 need more steps, see
[Upgrade a database from a chart without a volume](#upgrade-a-database-from-a-chart-without-a-volume).

### Data of the Helm databases

`catalogdb`, `basketdb`, `discountdb`, `orderdb`, `rabbitmq` and `elasticsearch` keep their data
on a volume, `data-<release>-0`. They start the same database as `deploy/k8s`: CI fails when
image, user, security settings, probes, resources or volume of a chart and its manifest differ
(`.github/scripts/compare-helm-with-manifests.py`). Two differences are intended: a chart takes
the login from `values.yaml` and keeps its own Istio setting.

| Value | Default | Meaning |
|-------|---------|---------|
| `persistence.enabled` | `true` | `false`: each new pod starts without data |
| `persistence.size` | as in `deploy/k8s` (1 to 5 GiB) | Size of the volume |
| `persistence.storageClass` | empty | Empty: the default storage class of the cluster |

- **EKS:** use `--set persistence.storageClass=gp2`. EKS has no default storage class since 1.30.
  The cluster also needs the EBS CSI driver, and the role of its nodes needs the policy
  `AmazonEBSCSIDriverPolicy`. Without them the volume and the pod stay `Pending`. The
  CloudFormation templates add the policy to a new cluster. The Terraform module does not.
- **Login:** the database reads user and password only when its volume is empty. A new password
  in `values.yaml` does not change the password of an existing database.
- **Size, storage class and `enabled`** cannot change with `helm upgrade`: Kubernetes refuses it. For a
  larger volume (never a smaller one):

  ```bash
  # Only when the storage class does not allow larger volumes yet. "gp2" of EKS often does not.
  kubectl patch storageclass gp2 -p '{"allowVolumeExpansion":true}'

  kubectl patch pvc data-eshopping-catalogdb-0 -p '{"spec":{"resources":{"requests":{"storage":"5Gi"}}}}'
  kubectl delete statefulset eshopping-catalogdb --cascade=orphan   # the pod and the data stay
  helm upgrade eshopping-catalogdb catalogdb --set persistence.size=5Gi
  ```

- **Keycloak** has no Helm chart. In `deploy/k8s` it has its own PostgreSQL. With Helm you bring
  your own sign-in provider (`OIDC_AUTHORITY`), and its data is not covered here.

#### Uninstall and delete the data

`helm uninstall` deletes the pod but **not** the volume. A new install with the same release name
in the same namespace uses the old data and the old password again. To delete the data for ever:

```bash
helm uninstall eshopping-catalogdb
kubectl get pvc                                    # look first
kubectl delete pvc data-eshopping-catalogdb-0      # the data is lost
```

Deleting the namespace or the cluster deletes the data too. `scripts/cleanup/cleanup-aws.sh`
deletes all volumes on purpose.

#### Upgrade a database from a chart without a volume

> **Warning: the data in the old pod is lost.** Before version 1.0.0 these charts had a
> Deployment without a volume. Version 1.0.0 has a StatefulSet, and Helm deletes the Deployment
> with its data. Every other change of the old pod deletes the data too.

To protect the data, `helm upgrade` stops with an error and changes nothing while the old
Deployment exists. This also stops the CD workflow. `deploy-aws.sh` and `deploy-aws-minimal.sh`
show the error and continue with the old database. Do these steps for each database:

1. On EKS, make sure that the cluster can create a volume (see above).
2. Stop the services, so that nothing writes:
   `kubectl scale deployment eshopping-catalog eshopping-basket eshopping-discount-discount-grpc eshopping-ordering --replicas=0`
3. Save the data. Skip this only when you do not need it.

   ```bash
   # MongoDB
   kubectl exec deploy/eshopping-catalogdb -- sh -c 'mongodump -u "$MONGO_INITDB_ROOT_USERNAME" -p "$MONGO_INITDB_ROOT_PASSWORD" --authenticationDatabase admin --db CatalogDb --archive --gzip' > catalogdb.gz

   # Redis. The old chart ran a newer Redis. Version 7.2 cannot read its RDB file, so save commands.
   kubectl exec deploy/eshopping-basketdb -- sh -c 'redis-cli config set aof-use-rdb-preamble no && redis-cli config set appendonly yes && while redis-cli info persistence | grep -qE "aof_rewrite_(in_progress|scheduled):1"; do sleep 1; done'
   kubectl exec deploy/eshopping-basketdb -- sh -c 'cat /data/appendonlydir/*.aof' > basketdb.aof

   # PostgreSQL
   kubectl exec deploy/eshopping-discountdb -- sh -c 'pg_dump -U "$POSTGRES_USER" --clean --if-exists "$POSTGRES_DB"' > discountdb.sql

   # SQL Server
   kubectl exec deploy/eshopping-orderdb -- sh -c '/opt/mssql-tools18/bin/sqlcmd -C -b -S localhost -U sa -P "$SA_PASSWORD" -Q "BACKUP DATABASE OrderDb TO DISK='"'/var/opt/mssql/OrderDb.bak'"'"'
   kubectl exec deploy/eshopping-orderdb -- cat /var/opt/mssql/OrderDb.bak > orderdb.bak

   # RabbitMQ: the services create the queues again. Look for messages that are still there,
   # and save a queue that you need, for example an error queue.
   kubectl exec deploy/eshopping-rabbitmq -- rabbitmqctl list_queues name messages
   kubectl exec deploy/eshopping-rabbitmq -- rabbitmqadmin -f raw_json get queue=<name> count=10000 ackmode=ack_requeue_true > <name>.json

   # Elasticsearch: only logs. This saves at most 10,000 lines, to read and not to restore.
   kubectl exec deploy/eshopping-elasticsearch -- curl -fsS 'localhost:9200/ecommerce-logs-*,logs-ecommerce-*/_search?size=10000' > logs.json
   ```

4. Look into the files: `ls -l`. An empty file is not a backup.
5. Delete the old Deployment. **Its data is gone after this.** Then upgrade:

   ```bash
   kubectl delete deployment eshopping-catalogdb
   helm upgrade eshopping-catalogdb catalogdb --wait --timeout 10m
   ```

   Do not use `--reuse-values`: the old values have no `persistence`, so Helm stops with an error. Your own values
   file must use `MSSQL_SA_PASSWORD` in place of `SA_PASSWORD`, and `ingress`, `autoscaling` and
   `replicaCount` have no effect any more.
6. Put the data back:

   ```bash
   kubectl exec -i eshopping-catalogdb-0 -- sh -c 'mongorestore -u "$MONGO_INITDB_ROOT_USERNAME" -p "$MONGO_INITDB_ROOT_PASSWORD" --authenticationDatabase admin --archive --gzip --drop' < catalogdb.gz

   kubectl exec -i eshopping-basketdb-0 -- redis-cli --pipe < basketdb.aof

   kubectl exec -i eshopping-discountdb-0 -- sh -c 'psql -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" -d "$POSTGRES_DB"' < discountdb.sql

   kubectl exec -i eshopping-orderdb-0 -- sh -c 'cat > /var/opt/mssql/OrderDb.bak' < orderdb.bak
   kubectl exec eshopping-orderdb-0 -- sh -c '/opt/mssql-tools18/bin/sqlcmd -C -b -S localhost -U sa -P "$MSSQL_SA_PASSWORD" -Q "RESTORE DATABASE OrderDb FROM DISK='"'/var/opt/mssql/OrderDb.bak'"' WITH REPLACE" && rm /var/opt/mssql/OrderDb.bak'
   ```

7. Start the services again with the command of step 2 and `--replicas=1`.

The new charts have other major versions: MongoDB 4.4 became 7.0, PostgreSQL 13 became 16 and
Redis 8 became 7.2, all as in `deploy/k8s`. No data files need a migration, because the old
charts had no volume and the new volume starts empty. The files of step 3 work across these versions.

## Kubernetes Manifest Deployment

The raw manifests are a single [kustomize](https://kustomize.io/) tree (built
into `kubectl apply -k`). Everything lands in **one namespace, `ecommerce`**, and
resource names match the Helm release names (`eshopping-<chart>`), so the gateway
routing file `src/ApiGateways/Ocelot.ApiGateway/ocelot.k8s.json` serves both
deployment paths.

```
deploy/k8s/
├── base/                     # the platform: namespace, config, secrets, workloads
│   ├── kustomization.yaml    # ConfigMaps/Secrets (exact .NET config keys), image tags
│   ├── databases/            # MongoDB, Redis, PostgreSQL (Discount, Keycloak), SQL Server (StatefulSets + PVCs)
│   ├── messaging/            # RabbitMQ (StatefulSet + PVC)
│   ├── storage/              # LocalStack S3 (stands in for the product-images bucket)
│   ├── identity/             # Keycloak + realm file (no users, no passwords)
│   ├── services/             # catalog, basket, discount (gRPC), ordering
│   ├── gateway/              # Ocelot + ocelot.k8s.json (kept in sync with src/ by CI)
│   └── policies/             # PodDisruptionBudgets (maxUnavailable: 1)
├── components/               # opt-in features
│   ├── local-sign-in/        # test users and Keycloak admin account, only for local and CI
│   ├── logging/              # Elasticsearch + Kibana (Serilog sink target)
│   ├── network-policies/     # default-deny + explicit allow-list (DNS, data stores, bus, OTLP, S3)
│   ├── network-policies-logging/  # allow-list of Elasticsearch and Kibana
│   ├── ingress/              # ingress-nginx host routes: api/rabbitmq/kibana.localhost
│   └── istio/                # sidecar injection for the namespace
├── overlays/
│   ├── local/                # base + local-sign-in + logging + both network-policies + ingress   (default)
│   ├── local-istio/          # local + istio
│   └── ci/                   # base + local-sign-in + network-policies (smaller, without logging)
├── addons/
│   ├── monitoring/           # Prometheus + Grafana in namespace `monitoring`
│   └── management/           # pgAdmin + Portainer (dev only; Portainer is cluster-admin)
├── check-sign-in-defaults.sh # fails when the base has local accounts
├── deploy-all.sh             # apply an overlay (+ addons/Istio) and wait for rollouts
├── cleanup-all.sh            # delete everything deploy-all.sh created
├── validate-deployment.sh    # rollouts + endpoints + end-to-end gateway smoke test
└── port-forward.sh           # forward every deployed service to localhost
```

`deploy-k8s.sh` and `cleanup-k8s.sh` are kept as thin aliases for the scripts above.

### Configuration and secrets

Services read their settings from environment variables named after the real
.NET configuration keys (`DatabaseSettings__ConnectionString`,
`CacheSettings__ConnectionString`, `GrpcSettings__DiscountUrl`,
`CatalogSettings__CatalogUrl`,
`EventBusSettings__HostAddress`, `ConnectionStrings__OrderingConnectionString`,
`ElasticConfiguration__Uri`, `AWS__S3__*`, ...), the same keys the Helm charts
set, so the `${MONGODB_URL}`-style placeholders in `appsettings.json` are always
overridden. Non-secret values come from `<service>-config` ConfigMaps;
connection strings and credentials from `<service>-secrets` Secrets. Both are
generated by kustomize with a content hash in the name, so changing a value
rolls the affected pods.

`AWS__S3__PublicBaseUrl` is the address of the image bucket for the browser. In
the base it is `http://localhost:4566/ecommerce-product-images`, which works
while `port-forward.sh` runs. The bucket starts empty:
`scripts/init-localstack-s3.sh` uploads the product images through that port.

> The credentials in `base/kustomization.yaml` are **development/CI-only**.
> Production uses the Helm charts with managed AWS data stores (`deploy/terraform`).

### Sign-in

The base runs Keycloak without users. Keycloak and its PostgreSQL database do not start until
two Secrets exist: `keycloak-admin` with the keys `KC_BOOTSTRAP_ADMIN_USERNAME` and
`KC_BOOTSTRAP_ADMIN_PASSWORD`, and `keycloakdb-credentials` with the key
`POSTGRES_PASSWORD`. The `local` and `ci` overlays get these Secrets and two
test users from `components/local-sign-in`. Never use that component in a shared cluster.

Visitors can create a customer account. In the base they must confirm their email address
(`REALM_VERIFY_EMAIL=true` in the `keycloak-config` ConfigMap), so Keycloak needs a mail
server: create the Secret `keycloak-smtp` with the `REALM_SMTP_*` keys. The `local` and `ci`
overlays turn the check off. The keys, and the steps for a Keycloak that already has the
realm, are on the page "Sign-in" of the documentation.

The base is set up for `http://localhost:8180`. An overlay for a shared cluster must
change `KC_HOSTNAME`, the redirect addresses in the realm file and the
`authentication-config` ConfigMap, and Keycloak needs its production mode and back-ups
of its database. The accounts are on the volume `data-eshopping-keycloakdb-0`. A later change
of the realm file does not change a realm that exists.

### Ports and health probes

| Workload | Service | Port | Probes |
|----------|---------|------|--------|
| Catalog / Basket / Ordering | `eshopping-<name>` | 80 → `http` (80) | startup + liveness `/health/live`, readiness `/health/ready` |
| API gateway (Ocelot) | `eshopping-ocelotapigw` | 80 → `http` (80) | same; `ASPNETCORE_ENVIRONMENT=k8s` loads the mounted `ocelot.k8s.json` |
| Keycloak | `eshopping-keycloak` | 8080 → `http` (8080) | `/health/started`, `/health/live` and `/health/ready` on port 9000 |
| Discount (gRPC, h2c only) | `eshopping-discount-discount-grpc` | 8080 → `grpc` (8080), `appProtocol: grpc` | same paths on port 8081 with HTTP/1.1 (kubelet HTTP probes cannot speak h2c); the Service does not expose this port |

The HTTP probes rely on the `/health/live` and `/health/ready` endpoints of the
services; images built before those endpoints existed never become Ready.

The five service containers run as user 10001 with a read-only root file system. They can
write only to `/tmp`, an `emptyDir` of at most 512 MiB that is lost with the pod.

The databases and tools have a read-only root file system too. They write to their volume and
to `emptyDir` folders. A database runs as the user of its image, because the files on the
volume belong to that user. Do not change these user IDs: the database then cannot read its data.

Images from a registry have an exact version and `imagePullPolicy: IfNotPresent`. A pod can
therefore restart on its node while the registry does not answer. Dependabot
proposes new versions, and a person merges them.

### Quick start (kind)

```bash
kind create cluster --name eshopping

# Build the images with the names the manifests expect, then side-load them
docker build -f src/Services/Catalog/Catalog.API/Dockerfile     -t eshop/catalog.api:local .
docker build -f src/Services/Basket/Basket.API/Dockerfile       -t eshop/basket.api:local .
docker build -f src/Services/Discount/Discount.API/Dockerfile   -t eshop/discount.grpc:local .
docker build -f src/Services/Ordering/Ordering.API/Dockerfile   -t eshop/ordering.api:local .
docker build -f src/ApiGateways/Ocelot.ApiGateway/Dockerfile    -t eshop/ocelot.apigw:local .
kind load docker-image --name eshopping eshop/catalog.api:local eshop/basket.api:local \
  eshop/discount.grpc:local eshop/ordering.api:local eshop/ocelot.apigw:local
# (minikube: `minikube image load <image>`; Docker Desktop shares local images automatically)

deploy/k8s/deploy-all.sh                                   # overlays/local
deploy/k8s/deploy-all.sh --with-monitoring --with-management
deploy/k8s/deploy-all.sh --image-tag "$(git rev-parse HEAD)"  # images with this tag instead of "local"
deploy/k8s/deploy-all.sh --with-istio                      # needs istioctl
deploy/k8s/validate-deployment.sh
deploy/k8s/port-forward.sh                                 # gateway on http://localhost:8010
```

Plain kubectl works too:

```bash
kubectl kustomize deploy/k8s/overlays/local     # render / review
kubectl apply -k deploy/k8s/overlays/local
kubectl apply -k deploy/k8s/addons/monitoring   # optional
```

### kube-score

CI fails when kube-score has a critical finding in the `local` or `ci` overlay. When a check
does not fit one object, add the annotation `kube-score/ignore` to that object and write the
reason next to it.

### Network policies

`components/network-policies` puts a `default-deny-all` policy on the namespace
and ships, in the same component, the allow rules each workload needs: DNS to
kube-dns, service → own data store, publishers/consumers → RabbitMQ, Basket →
Discount gRPC and Catalog (prices), Catalog → LocalStack/AWS S3 (443), all .NET workloads →
Elasticsearch, Keycloak and the OTLP collector in `istio-system`, and gateway → the four
APIs. The gateway and Kibana accept ingress from anywhere; the APIs only from the
gateway, `istio-system` and `monitoring`, and Catalog also from Basket. Enforcement needs a policy-capable CNI
(Calico, Cilium, kindnet ≥ v0.24, AWS VPC CNI with network policies enabled).

### Cleanup

```bash
deploy/k8s/cleanup-all.sh            # asks for confirmation; --yes for CI
```

Deleting the namespace also deletes the database PVCs.

### Istio

`deploy/istio/gateway.yaml` and `virtualservices.yaml` expose the Ocelot gateway
through the Istio ingress gateway (Ocelot owns all public routes) and add gRPC
retries for Basket → Discount. `monitoring-virtualservices.yaml` exposes Grafana,
Prometheus, Jaeger and Kiali on `*.localhost` hosts through the same Gateway.
`deploy/k8s/deploy-all.sh --with-istio [--with-monitoring]` applies them.

## CI/CD Integration

### GitHub Actions

**K8s Deployment Test** (`.github/workflows/k8s-deployment-test.yml`), on PRs that
touch `deploy/k8s`, `deploy/istio`, `src` or Dockerfiles:
- builds all five images in a minikube cluster
- applies `deploy/k8s/overlays/local` with `deploy-all.sh` and fails if any workload
  does not roll out
- runs `validate-deployment.sh` (endpoints + an end-to-end request through the
  gateway to Catalog, crossing the network policies) and fails on any error
- calls each HTTP service directly and through the gateway, and fails on any error
- shows the last log of each container that restarted
- collects pod status, events and logs as diagnostics when something fails

**CI** (`ci.yml`, `kubernetes-validation` job) validates every change under
`deploy/` offline with `.github/scripts/validate-k8s-manifests.sh`: yamllint,
`kubectl kustomize` for every overlay/addon, strict kubeconform schema
validation, `helm lint` + `helm template | kubeconform` for every chart, and a
drift check between `base/gateway/ocelot.k8s.json` and the copy in `src/`.

Run the same checks locally:

```bash
.github/scripts/validate-k8s-manifests.sh    # needs kubectl, helm, kubeconform, yamllint
```

## Monitoring and Management

### Access URLs (using port-forward)

`deploy/k8s/port-forward.sh` forwards everything that is deployed:

| Service | URL | Notes |
|---------|-----|-------|
| API gateway | http://localhost:8010 | |
| RabbitMQ management | http://localhost:15672 | `eshop` / `eshop1234` (dev only) |
| Kibana | http://localhost:5601 | local overlay |
| Grafana | http://localhost:3000 | addons/monitoring, `admin` / `admin` |
| Prometheus | http://localhost:9090 | addons/monitoring |
| pgAdmin | http://localhost:5050 | addons/management, `admin@eshopping.dev` / `admin1234` |
| Portainer | http://localhost:9000 | addons/management |

With ingress-nginx installed the same UIs are available on `api.localhost`,
`rabbitmq.localhost`, `kibana.localhost`, `grafana.localhost`,
`prometheus.localhost`, `pgadmin.localhost` and `portainer.localhost`.

### Viewing Logs

```bash
# View pod logs
kubectl logs -f <pod-name> -n ecommerce

# View logs for a deployment
kubectl logs -f deployment/eshopping-catalog -n ecommerce

# View logs from all containers in a pod
kubectl logs -f <pod-name> -n ecommerce --all-containers=true
```

### Checking Status

```bash
# Check all pods
kubectl get pods -n ecommerce
kubectl get pods -n monitoring

# Check services
kubectl get svc -n ecommerce
kubectl get svc -n monitoring

# Check deployments
kubectl get deployments -n ecommerce

# Check events
kubectl get events -n ecommerce --sort-by='.lastTimestamp'

# Describe a pod for detailed information
kubectl describe pod <pod-name> -n ecommerce
```

## Troubleshooting

### Common Issues

#### 1. Pods in CrashLoopBackOff

```bash
# Check pod logs
kubectl logs <pod-name> -n ecommerce --previous

# Describe pod for events
kubectl describe pod <pod-name> -n ecommerce
```

**Common causes:**
- Database not ready (wait for DB pods)
- Configuration errors (check configmaps/secrets)
- Resource constraints (check node resources)

#### 2. Kibana Takes Long to Start

Kibana requires significant resources and Elasticsearch to be fully ready.

**Solutions:**
- Wait 5-10 minutes for first startup
- Check Elasticsearch is ready: `kubectl get pods -l app=elasticsearch -n ecommerce`
- Increase resources: Edit `infrastructure/kibana.yaml`
- Check logs: `kubectl logs -f <kibana-pod> -n ecommerce`

#### 3. Services Not Accessible

```bash
# Check service endpoints
kubectl get endpoints -n ecommerce

# Check if pods are running
kubectl get pods -n ecommerce

# Test internal connectivity
kubectl run test-pod --image=busybox --rm -i --restart=Never -- /bin/sh -c "nslookup eshopping-catalog.ecommerce.svc.cluster.local"
```

#### 4. ImagePullBackOff

```bash
# For Minikube, ensure images are loaded
minikube image load <image-name>

# For other clusters, push to registry
docker tag <image-name> <registry>/<image-name>
docker push <registry>/<image-name>
```

#### 5. Resource Exhaustion

```bash
# Check node resources
kubectl top nodes

# Check pod resources
kubectl top pods -n ecommerce

# Describe node for capacity
kubectl describe node <node-name>
```

**Solutions:**
- Increase cluster resources
- Reduce replica counts
- Adjust resource requests/limits

### Validation Script

```bash
deploy/k8s/validate-deployment.sh
```

It exits non-zero if any Deployment/StatefulSet is not rolled out, any Service
has no ready endpoint, or a request through the API gateway to the Catalog API
fails.

### Health Checks

```bash
# with deploy/k8s/port-forward.sh running
curl http://localhost:8010/health/ready          # API gateway
curl http://localhost:8010/Catalog/GetAllBrands  # gateway -> Catalog
curl http://localhost:3000/api/health            # Grafana (addons/monitoring)
```

## Performance Tuning

### Production Recommendations

1. **Resource Limits**: Adjust based on load testing
2. **Horizontal Pod Autoscaling**: Enable HPA for APIs
3. **Persistent Volume**: Use production-grade storage classes
4. **Networking**: Configure proper ingress with TLS
5. **Security**: Enable RBAC, network policies, pod security policies
6. **Monitoring**: Set up proper alerting rules in Prometheus
7. **Logging**: Configure log aggregation and retention

### Example HPA Configuration

```yaml
apiVersion: autoscaling/v2
kind: HorizontalPodAutoscaler
metadata:
  name: catalog-api-hpa
  namespace: ecommerce
spec:
  scaleTargetRef:
    apiVersion: apps/v1
    kind: Deployment
    name: eshopping-catalog
  minReplicas: 2
  maxReplicas: 10
  metrics:
  - type: Resource
    resource:
      name: cpu
      target:
        type: Utilization
        averageUtilization: 70
```

## Support

For issues and questions:
- **GitHub Issues**: https://github.com/sloweyyy/cloud-native-ecommerce-platform/issues
- **Documentation**: Check the main README.md
- **Logs**: Always include pod logs when reporting issues

## License

This project is part of the Cloud Native E-commerce Platform.
