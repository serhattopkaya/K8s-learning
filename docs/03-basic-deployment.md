# Phase 3: Basic Deployment

This phase creates a Talos Linux Kubernetes cluster on Docker and deploys the three-tier application (PostgreSQL, .NET API, Angular frontend) using plain Kubernetes manifests. No advanced tooling — just kubectl and YAML.

---

## Table of Contents

1. [Create the Talos Cluster](#1-create-the-talos-cluster)
2. [Explore the Cluster](#2-explore-the-cluster)
3. [Create the Application Namespace](#3-create-the-application-namespace)
4. [Deploy PostgreSQL](#4-deploy-postgresql)
5. [Build and Load Container Images](#5-build-and-load-container-images)
6. [Deploy the Backend API](#6-deploy-the-backend-api)
7. [Deploy the Frontend](#7-deploy-the-frontend)
8. [Access the Application](#8-access-the-application)
9. [Test the Full Stack](#9-test-the-full-stack)
10. [Common Operations](#10-common-operations)
11. [Troubleshooting](#11-troubleshooting)
12. [Cleanup](#12-cleanup)

---

## 1. Create the Talos Cluster

### 1.1 Create a Single-Node Talos Cluster

```bash
talosctl cluster create \
  --name k8s-lab \
  --provisioner docker \
  --controlplanes 1 \
  --workers 0 \
  --cpus 4 \
  --memory 8192 \
  --wait-timeout 10m
```

**What this does:**
- `--name k8s-lab`: Names the cluster "k8s-lab."
- `--provisioner docker`: Runs Talos as Docker containers (instead of VMs).
- `--controlplanes 1 --workers 0`: Single control plane node that also runs workloads.
- `--cpus 4 --memory 8192`: Allocates 4 CPU cores and 8 GB RAM to the node.
- `--wait-timeout 10m`: Waits up to 10 minutes for the cluster to be ready.

This command will:
1. Pull the Talos Linux container image.
2. Generate machine configs for the cluster.
3. Start the Talos node as a Docker container.
4. Bootstrap etcd and the Kubernetes control plane.
5. Wait for the cluster to be healthy.

> **Estimated time**: 2-5 minutes on first run (image download), ~1 minute on subsequent runs.

### 1.2 Configure kubectl

Talos automatically merges the kubeconfig, but let's verify:

```bash
talosctl kubeconfig --nodes 10.5.0.2 --force
```

Set the context:
```bash
kubectl config use-context admin@k8s-lab
```

### 1.3 Verify the Cluster

```bash
# Check cluster nodes
kubectl get nodes

# Expected output:
# NAME                     STATUS   ROLES           AGE   VERSION
# k8s-lab-controlplane-1   Ready    control-plane   1m    v1.x.x
```

```bash
# Check system pods
kubectl get pods -n kube-system

# Expected: All pods in Running or Completed state
```

```bash
# Check Talos health
talosctl health --nodes 10.5.0.2
```

If `kubectl get nodes` shows the node as `Ready`, your cluster is working.

---

## 2. Explore the Cluster

Before deploying, let's explore what Talos set up for us.

### 2.1 Talos Dashboard

```bash
talosctl dashboard --nodes 10.5.0.2
```

This opens an interactive terminal dashboard showing CPU, memory, processes, and logs. Press `Ctrl+C` to exit.

### 2.2 What's Running

```bash
# All namespaces and their pods
kubectl get pods --all-namespaces

# Cluster services
kubectl get services --all-namespaces

# Storage classes (for PVCs later)
kubectl get storageclasses
```

### 2.3 Key Observations

- The `kube-system` namespace contains core components (CoreDNS, kube-proxy, etc.).
- Talos uses `flannel` as the default CNI (we'll replace this with Cilium in Phase 4).
- There's a default `StorageClass` for provisioning persistent volumes.

---

## 3. Create the Application Namespace

### 3.1 Write the Namespace Manifest

Create the directory structure:

```bash
mkdir -p k8s/base/postgres k8s/base/backend k8s/base/frontend
```

Create `k8s/base/namespace.yaml`:

```yaml
apiVersion: v1
kind: Namespace
metadata:
  name: items-app
  labels:
    app.kubernetes.io/part-of: items-app
```

### 3.2 Apply

```bash
kubectl apply -f k8s/base/namespace.yaml
```

### 3.3 Verify

```bash
kubectl get namespaces

# Should include:
# NAME         STATUS   AGE
# items-app    Active   5s
# ...
```

> **Tip**: To avoid typing `-n items-app` on every command, you can set the default namespace:
> ```bash
> kubectl config set-context --current --namespace=items-app
> ```

---

## 4. Deploy PostgreSQL

### 4.1 Create PostgreSQL Secret

Create `k8s/base/postgres/secret.yaml`:

```yaml
apiVersion: v1
kind: Secret
metadata:
  name: postgres-credentials
  namespace: items-app
type: Opaque
stringData:                      # stringData auto-encodes to base64
  POSTGRES_DB: itemsdb
  POSTGRES_USER: postgres
  POSTGRES_PASSWORD: postgres
  # Connection string for the .NET API
  CONNECTION_STRING: "Host=postgres-service;Database=itemsdb;Username=postgres;Password=postgres"
```

> **Note**: `stringData` lets you write plain text — Kubernetes encodes it to base64 when it stores it. In Phase 4 we'll replace this with OpenBao.

### 4.2 Create PersistentVolumeClaim

Create `k8s/base/postgres/pvc.yaml`:

```yaml
apiVersion: v1
kind: PersistentVolumeClaim
metadata:
  name: postgres-data
  namespace: items-app
spec:
  accessModes:
    - ReadWriteOnce
  resources:
    requests:
      storage: 1Gi
```

### 4.3 Create Deployment

Create `k8s/base/postgres/deployment.yaml`:

```yaml
apiVersion: apps/v1
kind: Deployment
metadata:
  name: postgres
  namespace: items-app
  labels:
    app: postgres
spec:
  replicas: 1                    # Single instance (not HA — fine for learning)
  selector:
    matchLabels:
      app: postgres
  template:
    metadata:
      labels:
        app: postgres
    spec:
      containers:
        - name: postgres
          image: postgres:16-alpine
          ports:
            - containerPort: 5432
          envFrom:
            - secretRef:
                name: postgres-credentials
          volumeMounts:
            - name: postgres-storage
              mountPath: /var/lib/postgresql/data
              subPath: pgdata        # Avoids "lost+found" directory issues
          resources:
            requests:
              cpu: 250m
              memory: 256Mi
            limits:
              cpu: 500m
              memory: 512Mi
          readinessProbe:
            exec:
              command:
                - pg_isready
                - -U
                - postgres
            initialDelaySeconds: 5
            periodSeconds: 10
          livenessProbe:
            exec:
              command:
                - pg_isready
                - -U
                - postgres
            initialDelaySeconds: 30
            periodSeconds: 10
      volumes:
        - name: postgres-storage
          persistentVolumeClaim:
            claimName: postgres-data
```

**Key concepts in this manifest:**
- `envFrom.secretRef`: Injects all keys from the Secret as environment variables.
- `volumeMounts` + `volumes`: Connects the PVC to the container at `/var/lib/postgresql/data`.
- `subPath: pgdata`: Puts data in a subdirectory to avoid issues with the `lost+found` directory that exists on some filesystems.
- `resources`: CPU and memory requests (guaranteed) and limits (maximum).
- `readinessProbe`: Tells K8s when the Pod is ready to receive traffic.
- `livenessProbe`: Tells K8s to restart the Pod if it becomes unhealthy.

### 4.4 Create Service

Create `k8s/base/postgres/service.yaml`:

```yaml
apiVersion: v1
kind: Service
metadata:
  name: postgres-service
  namespace: items-app
spec:
  selector:
    app: postgres
  ports:
    - port: 5432
      targetPort: 5432
  type: ClusterIP                # Internal only — no external access needed
```

### 4.5 Deploy PostgreSQL

```bash
kubectl apply -f k8s/base/postgres/
```

This applies all files in the `postgres/` directory.

### 4.6 Verify PostgreSQL

```bash
# Check the PVC was bound
kubectl get pvc -n items-app

# Expected:
# NAME            STATUS   VOLUME     CAPACITY   ACCESS MODES
# postgres-data   Bound    pvc-xxx    1Gi        RWO

# Check the Pod
kubectl get pods -n items-app

# Expected:
# NAME                        READY   STATUS    RESTARTS   AGE
# postgres-xxxxxxxxxx-xxxxx   1/1     Running   0          30s

# Check the Service
kubectl get services -n items-app

# Expected:
# NAME               TYPE        CLUSTER-IP      EXTERNAL-IP   PORT(S)
# postgres-service   ClusterIP   10.x.x.x        <none>        5432/TCP

# Check logs
kubectl logs -n items-app deployment/postgres

# Should show: "database system is ready to accept connections"
```

### 4.7 Test PostgreSQL Connectivity (Optional)

```bash
# Open a temporary pod with psql to test the database
kubectl run psql-test --rm -it \
  --namespace items-app \
  --image postgres:16-alpine \
  --env="PGPASSWORD=postgres" \
  -- psql -h postgres-service -U postgres -d itemsdb -c "SELECT 1;"

# Expected: Returns a row with "1"
```

---

## 5. Build and Load Container Images

Since we're running Talos inside Docker, we need to make our images available to the Talos node. There are several approaches:

### 5.1 Option A: Use a Local Registry (Recommended)

Start a local Docker registry and push images there:

```bash
# Start a local registry container
docker run -d --name local-registry \
  --restart=always \
  -p 5050:5000 \
  registry:2
```

> We use port 5050 to avoid conflicts with our backend API on port 5000.

Build and push images:

```bash
# Build and tag for local registry
docker build -t localhost:5050/items-api:1.0 ./src/backend/ItemsApi
docker build -t localhost:5050/items-frontend:1.0 ./src/frontend

# Push to local registry
docker push localhost:5050/items-api:1.0
docker push localhost:5050/items-frontend:1.0
```

Verify images are in the registry:

```bash
curl http://localhost:5050/v2/_catalog
# Expected: {"repositories":["items-api","items-frontend"]}
```

### 5.2 Make the Registry Accessible from Talos

The Talos node running in Docker needs to reach the local registry. Since both run in Docker, we can use the Docker network.

Find the registry's IP on the Docker network:

```bash
docker inspect local-registry | grep IPAddress
```

Or, since the Talos node and the registry container are both on the host's Docker network, you can use the host gateway. The approach depends on your Talos cluster's Docker network setup.

**Simpler approach** — connect the registry to the Talos network:

```bash
# Find the Talos cluster's Docker network
docker network ls | grep k8s-lab

# Connect the registry to it
docker network connect k8s-lab local-registry
```

Now, within the Talos cluster, the registry is reachable at `local-registry:5000`.

### 5.3 Configure Talos to Trust the Insecure Registry

The local registry uses HTTP (no TLS). We need to tell Talos/containerd to allow this.

Create a machine config patch file `talos/patches/registry-patch.yaml`:

```yaml
machine:
  registries:
    mirrors:
      "local-registry:5000":
        endpoints:
          - http://local-registry:5000
    config:
      "local-registry:5000":
        tls:
          insecureSkipVerify: true
```

Apply the patch to the running cluster:

```bash
talosctl patch machineconfig \
  --nodes 10.5.0.2 \
  --patch @talos/patches/registry-patch.yaml
```

> **Note**: Talos will apply the config change. Some changes require a reboot — registry config usually doesn't, but if you see issues, run:
> ```bash
> talosctl reboot --nodes 10.5.0.2
> ```

### 5.4 Alternatively: Recreate the Cluster with the Registry Patch

If patching doesn't work smoothly, you can destroy and recreate the cluster with the patch included from the start:

```bash
talosctl cluster destroy --name k8s-lab

talosctl cluster create \
  --name k8s-lab \
  --provisioner docker \
  --controlplanes 1 \
  --workers 0 \
  --cpus 4 \
  --memory 8192 \
  --config-patch @talos/patches/registry-patch.yaml \
  --wait-timeout 10m

# Re-apply namespace and postgres
kubectl apply -f k8s/base/namespace.yaml
kubectl apply -f k8s/base/postgres/
```

---

## 6. Deploy the Backend API

### 6.1 Create ConfigMap

Create `k8s/base/backend/configmap.yaml`:

```yaml
apiVersion: v1
kind: ConfigMap
metadata:
  name: backend-config
  namespace: items-app
data:
  ASPNETCORE_ENVIRONMENT: "Production"
  ASPNETCORE_URLS: "http://+:5000"
```

### 6.2 Create Deployment

Create `k8s/base/backend/deployment.yaml`:

```yaml
apiVersion: apps/v1
kind: Deployment
metadata:
  name: backend
  namespace: items-app
  labels:
    app: backend
spec:
  replicas: 2                    # Run 2 instances for learning about replicas
  selector:
    matchLabels:
      app: backend
  template:
    metadata:
      labels:
        app: backend
    spec:
      containers:
        - name: backend
          image: local-registry:5000/items-api:1.0
          ports:
            - containerPort: 5000
          envFrom:
            - configMapRef:
                name: backend-config
          env:
            - name: ConnectionStrings__DefaultConnection
              valueFrom:
                secretKeyRef:
                  name: postgres-credentials
                  key: CONNECTION_STRING
          resources:
            requests:
              cpu: 100m
              memory: 128Mi
            limits:
              cpu: 500m
              memory: 256Mi
          readinessProbe:
            httpGet:
              path: /health
              port: 5000
            initialDelaySeconds: 10
            periodSeconds: 5
          livenessProbe:
            httpGet:
              path: /health
              port: 5000
            initialDelaySeconds: 30
            periodSeconds: 10
```

**Key concepts:**
- `replicas: 2`: Two instances of the API run behind the service — Kubernetes load-balances between them.
- `envFrom.configMapRef`: Injects all ConfigMap keys as environment variables.
- `env[].valueFrom.secretKeyRef`: Injects a single key from a Secret.
- `readinessProbe` with `httpGet`: K8s hits `/health` — if it returns 200, the Pod is ready for traffic.

### 6.3 Create Service

Create `k8s/base/backend/service.yaml`:

```yaml
apiVersion: v1
kind: Service
metadata:
  name: backend-service
  namespace: items-app
spec:
  selector:
    app: backend
  ports:
    - port: 5000
      targetPort: 5000
  type: ClusterIP
```

### 6.4 Deploy

```bash
kubectl apply -f k8s/base/backend/
```

### 6.5 Verify

```bash
# Check pods
kubectl get pods -n items-app -l app=backend

# Expected: 2 pods, both Running and Ready (1/1)
# NAME                       READY   STATUS    RESTARTS   AGE
# backend-xxxxxxxxxx-xxxxx   1/1     Running   0          30s
# backend-xxxxxxxxxx-yyyyy   1/1     Running   0          30s

# Check service
kubectl get svc -n items-app backend-service

# Check logs
kubectl logs -n items-app -l app=backend --tail=20

# Quick test via port-forward
kubectl port-forward -n items-app svc/backend-service 5000:5000 &
curl http://localhost:5000/health
# Expected: {"status":"healthy"}

curl http://localhost:5000/items
# Expected: []

# Stop port-forward
kill %1
```

---

## 7. Deploy the Frontend

### 7.1 Create Deployment

Create `k8s/base/frontend/deployment.yaml`:

```yaml
apiVersion: apps/v1
kind: Deployment
metadata:
  name: frontend
  namespace: items-app
  labels:
    app: frontend
spec:
  replicas: 1
  selector:
    matchLabels:
      app: frontend
  template:
    metadata:
      labels:
        app: frontend
    spec:
      containers:
        - name: frontend
          image: local-registry:5000/items-frontend:1.0
          ports:
            - containerPort: 80
          resources:
            requests:
              cpu: 50m
              memory: 64Mi
            limits:
              cpu: 200m
              memory: 128Mi
          readinessProbe:
            httpGet:
              path: /
              port: 80
            initialDelaySeconds: 5
            periodSeconds: 10
          livenessProbe:
            httpGet:
              path: /
              port: 80
            initialDelaySeconds: 10
            periodSeconds: 10
```

### 7.2 Create Service

Create `k8s/base/frontend/service.yaml`:

```yaml
apiVersion: v1
kind: Service
metadata:
  name: frontend-service
  namespace: items-app
spec:
  selector:
    app: frontend
  ports:
    - port: 80
      targetPort: 80
  type: ClusterIP
```

### 7.3 Deploy

```bash
kubectl apply -f k8s/base/frontend/
```

### 7.4 Verify

```bash
# Check pods
kubectl get pods -n items-app -l app=frontend

# Check service
kubectl get svc -n items-app frontend-service
```

---

## 8. Access the Application

In Phase 3, we use `kubectl port-forward` to access the application. Phase 4 introduces proper ingress via Cilium.

### 8.1 Port-Forward the Frontend

```bash
kubectl port-forward -n items-app svc/frontend-service 4200:80
```

Open http://localhost:4200 in your browser.

### 8.2 Port-Forward the Backend (API direct access)

In a separate terminal:

```bash
kubectl port-forward -n items-app svc/backend-service 5000:5000
```

Test: http://localhost:5000/items

### 8.3 Understanding the Request Flow

```
Browser → http://localhost:4200 (port-forward → frontend-service → Nginx)
    │
    │  User adds an item (POST /api/items)
    │
    ▼
Nginx (in frontend pod) → proxy_pass → http://backend-service:5000/items
    │                                    (K8s DNS resolves the service name)
    ▼
Backend Pod → PostgreSQL query → postgres-service:5432
    │
    ▼
Response flows back to the browser
```

**Key insight**: Inside the cluster, services find each other by DNS name. The frontend's Nginx config proxies `/api/` requests to `backend-service:5000`, which Kubernetes DNS resolves to the backend pods.

---

## 9. Test the Full Stack

### 9.1 Through the Browser

1. Open http://localhost:4200
2. Add an item: Name = "Kubernetes Pod", Description = "My first K8s resource"
3. Verify it appears in the list
4. Refresh the page — the item should persist (PostgreSQL is storing it)

### 9.2 Through curl

```bash
# Create items
curl -X POST http://localhost:5000/items \
  -H "Content-Type: application/json" \
  -d '{"name": "ConfigMap", "description": "Non-sensitive configuration"}'

curl -X POST http://localhost:5000/items \
  -H "Content-Type: application/json" \
  -d '{"name": "Secret", "description": "Sensitive data (base64 encoded)"}'

# List all items
curl http://localhost:5000/items | python3 -m json.tool

# Get a specific item
curl http://localhost:5000/items/1 | python3 -m json.tool
```

### 9.3 Verify Pod Resilience

One of Kubernetes' key features is self-healing. Let's test it:

```bash
# List backend pods
kubectl get pods -n items-app -l app=backend

# Delete one pod (simulate a crash)
kubectl delete pod -n items-app <pod-name-from-above>

# Immediately check again
kubectl get pods -n items-app -l app=backend

# A new pod is already being created! The Deployment ensures 2 replicas exist.
```

### 9.4 Check Scaling

```bash
# Scale backend to 3 replicas
kubectl scale deployment backend -n items-app --replicas=3

# Watch pods being created
kubectl get pods -n items-app -l app=backend -w

# Scale back to 2
kubectl scale deployment backend -n items-app --replicas=2
```

---

## 10. Common Operations

### View All Resources in the Namespace

```bash
kubectl get all -n items-app
```

### View Pod Details (Useful for Debugging)

```bash
kubectl describe pod <pod-name> -n items-app
```

This shows events, container status, environment variables, and more.

### View Logs

```bash
# Specific pod
kubectl logs <pod-name> -n items-app

# All pods with a label
kubectl logs -n items-app -l app=backend --tail=50

# Follow logs in real-time
kubectl logs -n items-app -l app=backend -f
```

### Execute a Command Inside a Pod

```bash
# Open a shell
kubectl exec -it <pod-name> -n items-app -- /bin/sh

# Run a single command
kubectl exec <pod-name> -n items-app -- env
```

### View Cluster Events

```bash
kubectl get events -n items-app --sort-by=.metadata.creationTimestamp
```

### Resource Usage

```bash
# If metrics-server is installed
kubectl top pods -n items-app
kubectl top nodes
```

---

## 11. Troubleshooting

### Pod Stuck in `Pending`

```bash
kubectl describe pod <pod-name> -n items-app
```

**Common causes**:
- Insufficient resources: The node doesn't have enough CPU/memory.
- PVC not bound: The storage provisioner failed.
- Image pull issues: The image can't be found.

### Pod in `CrashLoopBackOff`

```bash
kubectl logs <pod-name> -n items-app --previous
```

**Common causes**:
- Application error on startup (bad config, database not reachable).
- Missing environment variables.
- Port conflict.

### Pod in `ImagePullBackOff`

```bash
kubectl describe pod <pod-name> -n items-app | grep -A 5 Events
```

**Common causes**:
- Wrong image name or tag.
- Registry not reachable from the Talos node.
- Registry requires authentication (for Harbor in Phase 4).

**Fix**: Verify the image is in the registry:
```bash
curl http://localhost:5050/v2/_catalog
curl http://localhost:5050/v2/items-api/tags/list
```

### Service Not Reachable

```bash
# Verify endpoints exist (pods behind the service)
kubectl get endpoints -n items-app

# If empty, the selector doesn't match any pod labels
kubectl get pods -n items-app --show-labels
```

### DNS Resolution Issues

```bash
# Test DNS from inside the cluster
kubectl run dns-test --rm -it \
  --namespace items-app \
  --image busybox:latest \
  -- nslookup backend-service.items-app.svc.cluster.local
```

---

## 12. Cleanup

### Stop Port Forwards

```bash
# If running in the background
kill %1 %2
# Or find and kill them
pkill -f "kubectl port-forward"
```

### Delete the Application (Keep Cluster)

```bash
kubectl delete namespace items-app
```

This deletes everything in the namespace (Deployments, Services, Pods, PVCs, Secrets, ConfigMaps).

### Destroy the Entire Cluster

```bash
talosctl cluster destroy --name k8s-lab
```

### Stop the Local Registry

```bash
docker stop local-registry
docker rm local-registry
```

---

## Summary of What You've Learned

| Concept                    | What You Did                                              |
|----------------------------|-----------------------------------------------------------|
| Talos cluster creation     | Created a single-node K8s cluster with `talosctl`         |
| Namespaces                 | Organized resources in the `items-app` namespace          |
| Secrets                    | Stored database credentials securely                      |
| PersistentVolumeClaim      | Gave PostgreSQL durable storage that survives pod restarts|
| Deployments                | Deployed postgres (1 replica), backend (2), frontend (1)  |
| Services (ClusterIP)       | Created stable internal endpoints for each component      |
| ConfigMaps                 | Injected non-sensitive config into pods                   |
| Health probes              | Configured readiness and liveness checks                  |
| Port forwarding            | Accessed cluster-internal services from your laptop       |
| Self-healing               | Observed K8s recreating deleted pods automatically        |
| Scaling                    | Scaled the backend up and down                            |
| Troubleshooting            | Used logs, describe, events to debug issues               |

---

**Next**: [Phase 4 — Advanced Deployment](04-advanced-deployment.md)
