# Phase 1: Terminology and Basics

Read this entire phase before installing anything. Understanding these concepts first will make every subsequent phase dramatically easier.

---

## Table of Contents

1. [Kubernetes Core Concepts](#1-kubernetes-core-concepts)
2. [Talos Linux](#2-talos-linux)
3. [Helm](#3-helm)
4. [ArgoCD and GitOps](#4-argocd-and-gitops)
5. [Kyverno](#5-kyverno)
6. [Cilium and eBPF](#6-cilium-and-ebpf)
7. [Harbor](#7-harbor)
8. [OpenBao](#8-openbao)
9. [How It All Fits Together](#9-how-it-all-fits-together)

---

## 1. Kubernetes Core Concepts

Kubernetes (K8s) is a container orchestration platform. It takes your containers and decides where, when, and how to run them across a cluster of machines. Think of it as an operating system for your data center.

### 1.1 Cluster Architecture

```
┌─────────────────────────────────────────────────────────────┐
│                      Kubernetes Cluster                      │
│                                                              │
│  ┌────────────────────────┐    ┌──────────────────────────┐ │
│  │    Control Plane        │    │     Worker Node(s)       │ │
│  │                         │    │                          │ │
│  │  ┌─────────────────┐   │    │  ┌──────────────────┐   │ │
│  │  │   API Server     │◄──┼────┼──│     kubelet       │   │ │
│  │  │ (kube-apiserver) │   │    │  │ (node agent)      │   │ │
│  │  └─────────────────┘   │    │  └──────────────────┘   │ │
│  │                         │    │                          │ │
│  │  ┌─────────────────┐   │    │  ┌──────────────────┐   │ │
│  │  │    Scheduler     │   │    │  │   kube-proxy      │   │ │
│  │  │ (assigns pods    │   │    │  │ (network rules)   │   │ │
│  │  │  to nodes)       │   │    │  └──────────────────┘   │ │
│  │  └─────────────────┘   │    │                          │ │
│  │                         │    │  ┌──────────────────┐   │ │
│  │  ┌─────────────────┐   │    │  │ Container Runtime │   │ │
│  │  │ Controller       │   │    │  │ (containerd)      │   │ │
│  │  │ Manager          │   │    │  └──────────────────┘   │ │
│  │  └─────────────────┘   │    │                          │ │
│  │                         │    │  ┌────┐ ┌────┐ ┌────┐  │ │
│  │  ┌─────────────────┐   │    │  │Pod │ │Pod │ │Pod │  │ │
│  │  │      etcd        │   │    │  │    │ │    │ │    │  │ │
│  │  │ (cluster state)  │   │    │  └────┘ └────┘ └────┘  │ │
│  │  └─────────────────┘   │    │                          │ │
│  └────────────────────────┘    └──────────────────────────┘ │
└─────────────────────────────────────────────────────────────┘
```

**Control Plane** — the brain of the cluster:
- **API Server (`kube-apiserver`)**: The front door. Every command you run with `kubectl` talks to this. It validates and processes all REST requests.
- **Scheduler**: Watches for newly created Pods that have no node assigned and selects a node for them to run on, based on resource availability, constraints, and policies.
- **Controller Manager**: Runs controller loops that watch cluster state and make changes to move the current state toward the desired state (e.g., "there should be 3 replicas of this app").
- **etcd**: A distributed key-value store that holds all cluster state. If etcd dies, the cluster loses its memory.

**Worker Node** — the muscle:
- **kubelet**: Agent running on each node. Receives instructions from the API Server and ensures containers are running in Pods.
- **kube-proxy**: Maintains network rules on the node. Handles routing traffic to the correct Pod. (Note: Cilium replaces kube-proxy with eBPF — more on that later.)
- **Container Runtime**: The software that actually runs containers (e.g., containerd, CRI-O).

> **In our setup**: We use a single-node cluster, meaning the control plane and worker run on the same node. This is common for development and learning.

### 1.2 Core Objects

#### Pod

The smallest deployable unit. A Pod wraps one or more containers that share networking and storage.

```yaml
apiVersion: v1
kind: Pod
metadata:
  name: my-app
  labels:
    app: my-app
spec:
  containers:
    - name: my-app
      image: my-app:1.0
      ports:
        - containerPort: 8080
```

**Key points**:
- Pods are ephemeral — they can be killed and recreated at any time.
- Containers in the same Pod share `localhost` (they can talk to each other on 127.0.0.1).
- You rarely create Pods directly — you use a Deployment instead.

#### Deployment

Manages a set of identical Pods (replicas). If a Pod dies, the Deployment creates a new one.

```yaml
apiVersion: apps/v1
kind: Deployment
metadata:
  name: my-app
spec:
  replicas: 3                    # Run 3 identical pods
  selector:
    matchLabels:
      app: my-app                # Manage pods with this label
  template:                      # Pod template
    metadata:
      labels:
        app: my-app
    spec:
      containers:
        - name: my-app
          image: my-app:1.0
          ports:
            - containerPort: 8080
```

**Key points**:
- Deployments handle rolling updates (swap old version for new without downtime).
- `replicas: 3` means "always keep 3 instances running."
- The `selector` and `template.metadata.labels` must match.

#### Service

Provides a stable network endpoint for a set of Pods. Since Pods come and go (their IPs change), you need a Service to provide a consistent address.

```yaml
apiVersion: v1
kind: Service
metadata:
  name: my-app-service
spec:
  selector:
    app: my-app                  # Route traffic to pods with this label
  ports:
    - port: 80                   # Service listens on port 80
      targetPort: 8080           # Forward to pod port 8080
  type: ClusterIP                # Only accessible within the cluster
```

**Service types**:
- **ClusterIP** (default): Internal only. Other Pods can reach it by name (`my-app-service` or `my-app-service.my-namespace.svc.cluster.local`).
- **NodePort**: Exposes the service on each node's IP at a static port (30000-32767).
- **LoadBalancer**: Provisions an external load balancer (cloud provider feature).

#### Namespace

A virtual partition within a cluster. Used to organize resources and apply access controls.

```yaml
apiVersion: v1
kind: Namespace
metadata:
  name: items-app
```

**Key points**:
- Default namespaces: `default`, `kube-system`, `kube-public`.
- Resources in different namespaces are isolated by default.
- Cross-namespace communication: `service-name.namespace.svc.cluster.local`.

#### ConfigMap

Stores non-sensitive configuration as key-value pairs. Injected into Pods as environment variables or mounted as files.

```yaml
apiVersion: v1
kind: ConfigMap
metadata:
  name: app-config
data:
  DATABASE_HOST: "postgres-service"
  DATABASE_PORT: "5432"
  DATABASE_NAME: "itemsdb"
```

#### Secret

Like ConfigMap but for sensitive data. Values are base64-encoded (not encrypted by default — OpenBao helps with real encryption).

```yaml
apiVersion: v1
kind: Secret
metadata:
  name: db-credentials
type: Opaque
data:
  username: cG9zdGdyZXM=        # base64 of "postgres"
  password: bXlwYXNzd29yZA==    # base64 of "mypassword"
```

> **Warning**: base64 is encoding, not encryption. Anyone with cluster access can decode these. This is why we add OpenBao in Phase 4.

#### PersistentVolume (PV) and PersistentVolumeClaim (PVC)

PV is a piece of storage in the cluster. PVC is a request for storage by a Pod.

```
PersistentVolume (PV)          PersistentVolumeClaim (PVC)          Pod
┌──────────────────┐           ┌──────────────────────┐           ┌──────┐
│ 10Gi disk        │◄──bound──►│ "I need 5Gi"         │◄──uses───│ App  │
│ (actual storage) │           │ (storage request)     │           │      │
└──────────────────┘           └──────────────────────┘           └──────┘
```

```yaml
apiVersion: v1
kind: PersistentVolumeClaim
metadata:
  name: postgres-data
spec:
  accessModes:
    - ReadWriteOnce              # One node can mount read-write
  resources:
    requests:
      storage: 1Gi
```

**Key points**:
- PostgreSQL needs persistent storage so data survives Pod restarts.
- `ReadWriteOnce` — the volume can be mounted by a single node.
- A StorageClass defines how PVs are dynamically provisioned.

#### Ingress

Exposes HTTP/HTTPS routes from outside the cluster to Services inside. Requires an Ingress Controller (we'll use Cilium's).

```yaml
apiVersion: networking.k8s.io/v1
kind: Ingress
metadata:
  name: app-ingress
spec:
  rules:
    - host: items.local
      http:
        paths:
          - path: /api
            pathType: Prefix
            backend:
              service:
                name: backend-service
                port:
                  number: 80
          - path: /
            pathType: Prefix
            backend:
              service:
                name: frontend-service
                port:
                  number: 80
```

### 1.3 Labels and Selectors

Labels are key-value pairs attached to objects. Selectors filter objects by their labels. This is the core mechanism Kubernetes uses to connect things.

```
Deployment (selector: app=my-app)
        │
        ├── finds ──► Pod (labels: app=my-app)  ✓
        ├── finds ──► Pod (labels: app=my-app)  ✓
        └── ignores ► Pod (labels: app=other)   ✗

Service (selector: app=my-app)
        │
        └── routes traffic to ──► all Pods with label app=my-app
```

### 1.4 Declarative vs Imperative

Kubernetes is **declarative**: you tell it the desired state ("I want 3 replicas"), and it figures out how to get there. You don't say "start 2 more Pods" — you say "the replica count should be 3."

```bash
# Imperative (avoid in production)
kubectl run my-app --image=my-app:1.0

# Declarative (preferred — this is what we'll use)
kubectl apply -f deployment.yaml
```

### 1.5 kubectl — Your Primary Tool

`kubectl` is the command-line tool for interacting with the Kubernetes API Server.

| Command                                  | What It Does                            |
|------------------------------------------|-----------------------------------------|
| `kubectl get pods`                       | List all pods in current namespace      |
| `kubectl get pods -n items-app`          | List pods in a specific namespace       |
| `kubectl get all`                        | List all resources                      |
| `kubectl describe pod <name>`            | Detailed info about a pod               |
| `kubectl logs <pod-name>`                | View pod logs                           |
| `kubectl logs <pod-name> -f`             | Stream pod logs (follow)                |
| `kubectl apply -f file.yaml`             | Create/update resources from a file     |
| `kubectl delete -f file.yaml`            | Delete resources defined in a file      |
| `kubectl exec -it <pod> -- /bin/sh`      | Open a shell inside a pod               |
| `kubectl port-forward svc/my-svc 8080:80`| Forward local port to a service         |
| `kubectl get events --sort-by=.metadata.creationTimestamp` | View cluster events |

---

## 2. Talos Linux

### What Is It?

Talos Linux is a minimal, immutable, API-managed operating system designed specifically for running Kubernetes. Unlike traditional Linux distributions (Ubuntu, CentOS), Talos has:

- **No SSH**: You cannot SSH into a Talos node. All management is through the Talos API.
- **No shell**: There is no interactive shell. You cannot install packages or run arbitrary commands on the OS.
- **No package manager**: The OS is a single immutable image.
- **Immutable root filesystem**: The OS disk is read-only. Upgrades replace the entire OS image atomically.

### Why Talos?

| Traditional Linux                          | Talos Linux                              |
|--------------------------------------------|------------------------------------------|
| SSH access, manual config                  | API-only, declarative config             |
| Mutable — packages can drift over time     | Immutable — identical every time         |
| Large attack surface (shell, packages)     | Minimal attack surface                   |
| Manual Kubernetes setup (kubeadm, etc.)    | Kubernetes is built in                   |
| Configuration drift across nodes           | All nodes configured identically via API |

### Key Concepts

- **Machine Config**: A YAML file that defines everything about a Talos node — networking, disk, Kubernetes settings, etc. This is the single source of truth for the node.
- **talosctl**: The CLI tool for managing Talos nodes (analogous to SSH for traditional Linux).
- **Control Plane Node**: Runs Kubernetes control plane components + etcd.
- **Worker Node**: Runs your application workloads. (In our single-node setup, one node does both.)

### talosctl Key Commands

| Command                                    | What It Does                            |
|--------------------------------------------|-----------------------------------------|
| `talosctl cluster create`                  | Create a local Talos cluster            |
| `talosctl cluster destroy`                 | Destroy the cluster                     |
| `talosctl kubeconfig`                      | Get kubeconfig to use with kubectl      |
| `talosctl dashboard`                       | Interactive TUI dashboard               |
| `talosctl get members`                     | List cluster members                    |
| `talosctl services`                        | List system services on a node          |
| `talosctl logs <service>`                  | View logs for a Talos system service    |
| `talosctl dmesg`                           | View kernel messages                    |
| `talosctl health`                          | Check cluster health                    |

### How Talos Boots Kubernetes

```
1. Talos node starts
2. Reads machine config (networking, disks, K8s settings)
3. Starts containerd (container runtime)
4. Starts etcd (on control plane nodes)
5. Starts kubelet
6. kubelet pulls and runs K8s control plane components as static pods
7. Kubernetes API becomes available
8. Cluster is ready
```

---

## 3. Helm

### What Is It?

Helm is the package manager for Kubernetes — think of it as `apt` or `brew` for K8s. Instead of managing dozens of individual YAML files, Helm bundles them into a **chart** that you can install with one command.

### Why Helm?

Without Helm, deploying an application might require:
```
kubectl apply -f namespace.yaml
kubectl apply -f configmap.yaml
kubectl apply -f secret.yaml
kubectl apply -f pvc.yaml
kubectl apply -f deployment.yaml
kubectl apply -f service.yaml
kubectl apply -f ingress.yaml
```

With Helm:
```
helm install my-app ./my-chart --values values.yaml
```

### Key Concepts

- **Chart**: A package of Kubernetes YAML templates + default values. Like a `.deb` or `.rpm` package.
- **Release**: An instance of a chart running in a cluster. You can install the same chart multiple times with different names/configs.
- **Repository**: A place where charts are stored and shared (like a package registry).
- **Values**: Configuration that customizes a chart for your needs.
- **Templates**: YAML files with Go template syntax (`{{ .Values.replicas }}`) that get rendered with your values.

### Chart Structure

```
my-chart/
├── Chart.yaml          # Chart metadata (name, version, description)
├── values.yaml         # Default configuration values
├── templates/          # Kubernetes YAML templates
│   ├── deployment.yaml
│   ├── service.yaml
│   ├── ingress.yaml
│   ├── configmap.yaml
│   └── _helpers.tpl    # Template helper functions
└── charts/             # Sub-chart dependencies
```

### How Values Work

`values.yaml` (defaults):
```yaml
replicaCount: 1
image:
  repository: my-app
  tag: "1.0"
service:
  port: 80
```

`templates/deployment.yaml` (template):
```yaml
spec:
  replicas: {{ .Values.replicaCount }}
  containers:
    - image: "{{ .Values.image.repository }}:{{ .Values.image.tag }}"
```

Override at install time:
```bash
helm install my-app ./my-chart --set replicaCount=3
# or
helm install my-app ./my-chart -f my-custom-values.yaml
```

### Helm Key Commands

| Command                                     | What It Does                           |
|---------------------------------------------|----------------------------------------|
| `helm repo add <name> <url>`                | Add a chart repository                 |
| `helm repo update`                          | Update repo index                      |
| `helm search repo <keyword>`                | Search for charts                      |
| `helm install <release> <chart>`            | Install a chart                        |
| `helm upgrade <release> <chart>`            | Upgrade a release                      |
| `helm uninstall <release>`                  | Remove a release                       |
| `helm list`                                 | List installed releases                |
| `helm status <release>`                     | Show status of a release               |
| `helm template <chart>`                     | Render templates locally (dry run)     |

---

## 4. ArgoCD and GitOps

### What Is GitOps?

GitOps is a practice where **Git is the single source of truth** for your infrastructure and application configuration. Instead of running `kubectl apply` manually, a tool watches your Git repo and automatically applies changes when you commit.

```
Traditional Deployment:
  Developer → kubectl apply → Cluster
  (manual, no audit trail, error-prone)

GitOps Deployment:
  Developer → git push → Git Repo ← ArgoCD watches → Cluster
  (automated, full audit trail in git history, self-healing)
```

### What Is ArgoCD?

ArgoCD is a GitOps continuous delivery tool for Kubernetes. It:
1. Watches a Git repository for changes.
2. Compares the desired state (in Git) with the actual state (in the cluster).
3. Syncs the cluster to match Git (automatically or on approval).

### Key Concepts

- **Application**: An ArgoCD resource that connects a Git repo path to a Kubernetes namespace.
- **Sync**: The process of making the cluster match what's in Git.
- **Sync Status**:
  - `Synced` — cluster matches Git.
  - `OutOfSync` — cluster differs from Git (someone changed something manually, or Git has new commits).
- **Health Status**: Whether the deployed resources are healthy (e.g., all Pods running).
- **Self-Heal**: Automatically revert manual changes in the cluster back to what Git says.
- **Pruning**: Delete resources from the cluster that were removed from Git.

### How ArgoCD Works

```
┌─────────────┐         ┌───────────────┐         ┌──────────────┐
│  Git Repo   │         │    ArgoCD     │         │  K8s Cluster │
│             │  watch  │               │  sync   │              │
│ k8s/base/   │◄────────│  Application  │────────►│  Namespace:  │
│ ├─deploy.yaml│        │  "items-app"  │         │  items-app   │
│ ├─service.yaml│       │               │         │              │
│ └─ingress.yaml│       │  Compares     │         │  Deployments │
│             │         │  desired vs   │         │  Services    │
│             │         │  actual state │         │  Ingresses   │
└─────────────┘         └───────────────┘         └──────────────┘
```

### ArgoCD Application Definition

```yaml
apiVersion: argoproj.io/v1alpha1
kind: Application
metadata:
  name: items-app
  namespace: argocd
spec:
  project: default
  source:
    repoURL: https://github.com/your-user/K8s.git
    targetRevision: main
    path: k8s/base                 # Directory with K8s manifests
  destination:
    server: https://kubernetes.default.svc
    namespace: items-app
  syncPolicy:
    automated:                     # Enable auto-sync
      selfHeal: true               # Revert manual cluster changes
      prune: true                  # Delete removed resources
```

---

## 5. Kyverno

### What Is It?

Kyverno is a **policy engine** for Kubernetes. It intercepts requests to the Kubernetes API and enforces rules — like a bouncer at a club checking IDs.

### How It Works

```
User/ArgoCD                    Kyverno                     Kubernetes
     │                            │                            │
     │  kubectl apply -f pod.yaml │                            │
     │───────────────────────────►│                            │
     │                            │ Check policies:            │
     │                            │ ✓ Has required labels?     │
     │                            │ ✓ Resource limits set?     │
     │                            │ ✗ Privileged container?    │
     │                            │                            │
     │                            │──── ALLOW ────────────────►│ (if all pass)
     │                            │                            │
     │◄─── DENY (with reason) ───│                            │ (if any fail)
```

Kyverno uses **Admission Controllers** — a Kubernetes feature that intercepts API requests before they are persisted. It can:
- **Validate**: Reject resources that violate rules.
- **Mutate**: Automatically modify resources (e.g., add default labels).
- **Generate**: Create additional resources when certain conditions are met.

### Policy Types

**Validate** — block bad resources:
```yaml
apiVersion: kyverno.io/v1
kind: ClusterPolicy
metadata:
  name: require-labels
spec:
  validationFailureAction: Enforce   # Block violations (vs. Audit = warn only)
  rules:
    - name: require-app-label
      match:
        any:
          - resources:
              kinds:
                - Pod
      validate:
        message: "All Pods must have an 'app' label."
        pattern:
          metadata:
            labels:
              app: "?*"              # Must have a non-empty 'app' label
```

**Mutate** — auto-fix resources:
```yaml
apiVersion: kyverno.io/v1
kind: ClusterPolicy
metadata:
  name: add-default-resources
spec:
  rules:
    - name: add-default-requests
      match:
        any:
          - resources:
              kinds:
                - Pod
      mutate:
        patchStrategicMerge:
          spec:
            containers:
              - (name): "*"
                resources:
                  requests:
                    cpu: "100m"
                    memory: "128Mi"
```

### Policies We'll Implement in Phase 4

| Policy                       | Type     | Purpose                                          |
|------------------------------|----------|--------------------------------------------------|
| Require `app` label          | Validate | Ensure all Pods are labeled for service discovery |
| Disallow privileged containers| Validate | Prevent containers running as root/privileged     |
| Require resource limits      | Validate | Every container must declare CPU/memory limits    |
| Require image from Harbor    | Validate | Only allow images from our Harbor registry        |

---

## 6. Cilium and eBPF

### What Is eBPF?

eBPF (extended Berkeley Packet Filter) is a technology that lets you run custom programs inside the Linux kernel without modifying kernel source code. It's like plugins for the kernel.

```
Traditional networking:         eBPF networking:
┌───────────────────┐           ┌───────────────────┐
│    Application    │           │    Application    │
├───────────────────┤           ├───────────────────┤
│   iptables rules  │           │                   │
│   (thousands of   │           │   eBPF programs   │
│    rules to       │           │   (compiled,      │
│    traverse)      │           │    efficient,     │
│                   │           │    programmable)   │
├───────────────────┤           ├───────────────────┤
│     Kernel        │           │     Kernel        │
└───────────────────┘           └───────────────────┘
```

### What Is Cilium?

Cilium is a **CNI (Container Network Interface)** plugin for Kubernetes that uses eBPF. It replaces the default Kubernetes networking (usually flannel or calico + kube-proxy + iptables) with eBPF programs.

### Why Cilium?

| Feature                    | Traditional (kube-proxy + iptables) | Cilium (eBPF)                    |
|----------------------------|--------------------------------------|----------------------------------|
| Performance                | Slower with many services           | O(1) lookups, fast at scale      |
| Observability              | Basic                               | Deep flow visibility (Hubble)    |
| Network Policies           | L3/L4 only (IP + port)             | L3/L4 + L7 (HTTP, gRPC, DNS)    |
| Load Balancing             | Random/round-robin                  | Maglev, consistent hashing       |
| Ingress Controller         | Requires separate install           | Built-in                         |
| Service Mesh               | Requires sidecar (Istio)            | Sidecar-free (kernel-level)      |

### Cilium Components

```
┌──────────────────────────────────────────────┐
│                 Kubernetes Node               │
│                                              │
│  ┌──────────────────┐  ┌─────────────────┐  │
│  │   Cilium Agent   │  │  Hubble         │  │
│  │ (runs on every   │  │  (observability │  │
│  │  node as a       │  │   — flow logs,  │  │
│  │  DaemonSet)      │  │   metrics)      │  │
│  └──────────────────┘  └─────────────────┘  │
│          │                                   │
│          ▼                                   │
│  ┌──────────────────────────────────────┐   │
│  │         eBPF Programs                │   │
│  │  (loaded into kernel, handle         │   │
│  │   networking, load balancing,        │   │
│  │   policy enforcement)                │   │
│  └──────────────────────────────────────┘   │
└──────────────────────────────────────────────┘
```

- **Cilium Agent**: Runs on every node. Translates K8s networking rules into eBPF programs.
- **Cilium Operator**: Cluster-wide operations (IP address management, etc.).
- **Hubble**: Observability layer — think Wireshark for your cluster.
- **Cilium Ingress Controller**: Handles external traffic routing into the cluster (replaces Nginx/Traefik).

### Cilium Ingress (What We'll Use)

Instead of deploying a separate Nginx Ingress Controller, Cilium provides a built-in ingress controller powered by eBPF:

```yaml
apiVersion: networking.k8s.io/v1
kind: Ingress
metadata:
  name: app-ingress
  annotations:
    ingress.cilium.io/loadbalancer-mode: shared
spec:
  ingressClassName: cilium      # <-- Use Cilium as the ingress controller
  rules:
    - host: items.local
      http:
        paths:
          - path: /
            pathType: Prefix
            backend:
              service:
                name: frontend-service
                port:
                  number: 80
```

---

## 7. Harbor

### What Is It?

Harbor is an open-source **container registry** — a private Docker Hub that you run yourself. It stores your container images and adds enterprise features.

### Why Not Just Use Docker Hub?

| Feature                    | Docker Hub (free tier)         | Harbor                           |
|----------------------------|-------------------------------|----------------------------------|
| Private images             | 1 private repo                | Unlimited                        |
| Vulnerability scanning     | Limited                       | Built-in (Trivy)                 |
| Image signing              | No                            | Yes (Cosign/Notary)              |
| Replication                | No                            | Between registries               |
| Access control             | Basic                         | RBAC per project                 |
| Air-gapped environments    | Not possible                  | Fully offline capable            |

### How It Works

```
Developer                    Harbor                       Kubernetes
    │                          │                              │
    │  docker push             │                              │
    │  harbor.local/items/api  │                              │
    │─────────────────────────►│                              │
    │                          │  ┌─────────────────────┐    │
    │                          │  │ Vulnerability Scan   │    │
    │                          │  │ (Trivy)              │    │
    │                          │  └─────────────────────┘    │
    │                          │                              │
    │                          │  kubelet pulls image         │
    │                          │◄─────────────────────────────│
    │                          │  harbor.local/items/api:1.0  │
    │                          │─────────────────────────────►│
```

### Key Concepts

- **Project**: A collection of repositories (like a namespace for images).
- **Repository**: Stores versions (tags) of a single image.
- **Artifact**: A specific image version (identified by tag or digest).
- **Robot Account**: Service accounts for CI/CD systems to push/pull images.

### Image Naming Convention

```
harbor.local/items-app/api:1.0
│            │          │   │
│            │          │   └── Tag (version)
│            │          └────── Repository (image name)
│            └───────────────── Project
└────────────────────────────── Registry hostname
```

---

## 8. OpenBao

### What Is It?

OpenBao is an open-source fork of HashiCorp Vault (created after Vault's license changed from open-source to BSL). It's a **secrets management** tool that securely stores and controls access to tokens, passwords, certificates, and API keys.

### Why Not Just Use Kubernetes Secrets?

| Feature                    | K8s Secrets                    | OpenBao                          |
|----------------------------|-------------------------------|----------------------------------|
| Encryption at rest         | Optional (must configure)     | Always encrypted                 |
| Dynamic secrets            | No                            | Yes (generate on demand)         |
| Secret rotation            | Manual                        | Automatic                        |
| Audit logging              | Basic K8s audit               | Detailed access logs             |
| Lease/TTL                  | No                            | Secrets can auto-expire          |
| Access control             | K8s RBAC only                 | Fine-grained policies            |

### How OpenBao Works with Kubernetes

```
┌────────────────┐     ┌──────────────┐     ┌──────────────┐
│   Application  │     │   OpenBao    │     │   Backend    │
│   Pod          │     │   Server     │     │   (Storage)  │
│                │     │              │     │              │
│  1. Pod starts │     │              │     │              │
│  2. Requests   │────►│ 3. Validates │     │              │
│     secrets    │     │    identity  │     │              │
│                │     │ 4. Checks    │     │              │
│                │     │    policy    │     │              │
│  6. Receives   │◄────│ 5. Returns   │     │              │
│     secrets    │     │    secrets   │     │              │
│  7. Uses them  │     │              │     │              │
└────────────────┘     └──────────────┘     └──────────────┘
```

### Key Concepts

- **Secrets Engine**: A backend that stores, generates, or encrypts secrets. Examples:
  - `kv` (key-value): Simple key-value secret storage.
  - `database`: Generates dynamic database credentials.
- **Auth Method**: How clients prove their identity. We'll use the Kubernetes auth method (Pods authenticate with their service account token).
- **Policy**: Rules defining what secrets a client can access.
- **Path**: Secrets are organized in a file-system-like path structure (e.g., `secret/data/items-app/db-credentials`).

### What We'll Set Up

```
OpenBao
├── Auth Methods
│   └── kubernetes/              # Pods authenticate via service account
├── Secrets Engines
│   └── kv-v2/
│       └── items-app/
│           ├── db-credentials   # PostgreSQL username/password
│           └── api-keys         # Any API keys the app needs
└── Policies
    └── items-app-policy         # Allow items-app pods to read their secrets
```

---

## 9. How It All Fits Together

Here's how all the tools interact in our final Phase 4 setup:

```
┌─ Developer Workflow ──────────────────────────────────────────────────┐
│                                                                       │
│  1. Write code                                                        │
│  2. Build container image                                             │
│  3. Push image to Harbor ──────────────────────┐                      │
│  4. Update K8s manifests in Git                 │                      │
│  5. git push                                    │                      │
│         │                                       │                      │
└─────────┼───────────────────────────────────────┼──────────────────────┘
          │                                       │
          ▼                                       ▼
┌─── Git Repo ───┐                    ┌──── Harbor ─────┐
│  k8s/base/     │                    │  items-app/api  │
│  policies/     │                    │  items-app/web  │
│  argocd/       │                    │  (scanned for   │
│                │                    │   vulnerabilities│
└───────┬────────┘                    └────────┬────────┘
        │                                      │
        │ ArgoCD watches                       │ kubelet pulls
        ▼                                      ▼
┌─── Kubernetes Cluster (Talos Linux) ──────────────────────────────┐
│                                                                    │
│  ┌── ArgoCD ──┐    ┌── Kyverno ──────────────────────────────┐   │
│  │ Detects    │    │ Validates:                               │   │
│  │ changes,   │───►│ • Labels present? ✓                     │   │
│  │ syncs      │    │ • Resource limits? ✓                    │   │
│  │ manifests  │    │ • Image from Harbor? ✓                  │   │
│  └────────────┘    │ • Not privileged? ✓                     │   │
│                    └──────────────────────────────────────────┘   │
│                                                                    │
│  ┌── OpenBao ─────┐    ┌── Application ──────────────────────┐   │
│  │ Provides       │    │                                     │   │
│  │ DB credentials │───►│  Angular ──► .NET API ──► PostgreSQL│   │
│  │ at runtime     │    │                                     │   │
│  └────────────────┘    └──────────────────────────────────────┘   │
│                                                                    │
│  ┌── Cilium (eBPF) ─────────────────────────────────────────────┐│
│  │ • CNI: Pod-to-Pod networking                                  ││
│  │ • Ingress Controller: External traffic → Services             ││
│  │ • Network Policies: L3/L4/L7 enforcement                     ││
│  │ • Hubble: Observability                                       ││
│  └───────────────────────────────────────────────────────────────┘│
└────────────────────────────────────────────────────────────────────┘
```

### Request Flow (Phase 4)

```
1. User → https://items.local
2. Cilium Ingress receives request
3. Route: /       → frontend-service → Angular Pod (serves HTML/JS)
4. Route: /api/*  → backend-service  → .NET API Pod
5. .NET API reads DB credentials from OpenBao (injected as env vars)
6. .NET API queries PostgreSQL
7. Response flows back through Cilium to the user
```

---

## Key Takeaways

| Concept               | One-Liner                                                     |
|-----------------------|---------------------------------------------------------------|
| Pod                   | Smallest deployable unit; wraps one or more containers        |
| Deployment            | Manages Pod replicas and rolling updates                      |
| Service               | Stable network endpoint for a set of Pods                     |
| Namespace             | Virtual cluster partition for organization/isolation          |
| ConfigMap / Secret    | Inject configuration / sensitive data into Pods               |
| PVC                   | Request for persistent storage                                |
| Ingress               | Routes external HTTP traffic to internal Services             |
| Talos Linux           | Immutable, API-managed OS built for Kubernetes                |
| Helm                  | Package manager for K8s; bundles manifests into charts        |
| ArgoCD                | GitOps tool; syncs cluster state from Git                     |
| Kyverno               | Policy engine; validates/mutates K8s resources                |
| Cilium                | eBPF-based CNI; networking, security, and observability       |
| Harbor                | Private container registry with vulnerability scanning        |
| OpenBao               | Secrets management with dynamic credentials and policies      |

---

**Next**: [Phase 2 — Setup and Preparation](02-setup-and-preparation.md)
