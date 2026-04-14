# Phase 4: Advanced Deployment

This phase layers production-grade tooling onto the basic deployment from Phase 3. Each section is mostly independent — you can tackle them in the order presented or jump to a specific tool.

**Recommended order** (builds on previous sections):
1. Cilium (replaces default CNI — do this first)
2. Harbor (private registry — images need a home)
3. Kyverno (policies — enforce rules before deploying apps)
4. ArgoCD (GitOps — automate deployments)
5. OpenBao (secrets — replace plain K8s Secrets)

---

## Table of Contents

1. [Cilium and eBPF Networking](#1-cilium-and-ebpf-networking)
2. [Harbor Container Registry](#2-harbor-container-registry)
3. [Kyverno Policies](#3-kyverno-policies)
4. [ArgoCD and GitOps](#4-argocd-and-gitops)
5. [OpenBao Secrets Management](#5-openbao-secrets-management)
6. [Putting It All Together](#6-putting-it-all-together)
7. [Full Cleanup](#7-full-cleanup)

---

## 1. Cilium and eBPF Networking

### 1.1 Why Replace the Default CNI?

Talos ships with Flannel as the default CNI. Cilium provides:
- eBPF-based networking (faster, more observable).
- Built-in Ingress Controller (no need for Nginx Ingress).
- L7 Network Policies (filter by HTTP path, method, headers).
- Hubble observability (see all network flows).

### 1.2 Recreate the Cluster Without Default CNI

To use Cilium, we must create the Talos cluster **without** the default CNI and **without** kube-proxy (Cilium replaces both).

First, destroy the existing cluster:

```bash
talosctl cluster destroy --name k8s-lab
```

Create a patch file to disable the default CNI. Create `talos/patches/cilium-patch.yaml`:

```yaml
cluster:
  network:
    cni:
      name: none                 # Don't install default CNI
  proxy:
    disabled: true               # Cilium replaces kube-proxy
```

Create the cluster with the patch (combine with registry patch from Phase 3):

```bash
talosctl cluster create \
  --name k8s-lab \
  --provisioner docker \
  --controlplanes 1 \
  --workers 0 \
  --cpus 4 \
  --memory 8192 \
  --config-patch @talos/patches/cilium-patch.yaml \
  --config-patch @talos/patches/registry-patch.yaml \
  --skip-kubernetes-health \
  --wait-timeout 10m
```

> **Note**: `--skip-kubernetes-health` is needed because the cluster won't be fully healthy until Cilium is installed (pods can't communicate without a CNI).

Get the kubeconfig:

```bash
talosctl kubeconfig --nodes 10.5.0.2 --force
kubectl config use-context admin@k8s-lab
```

### 1.3 Install Cilium

Add the Cilium Helm repository:

```bash
helm repo add cilium https://helm.cilium.io/
helm repo update
```

Install Cilium with the ingress controller enabled:

```bash
helm install cilium cilium/cilium \
  --namespace kube-system \
  --set ipam.mode=kubernetes \
  --set kubeProxyReplacement=true \
  --set securityContext.capabilities.ciliumAgent="{CHOWN,KILL,NET_ADMIN,NET_RAW,IPC_LOCK,SYS_ADMIN,SYS_RESOURCE,DAC_OVERRIDE,FOWNER,SETGID,SETUID}" \
  --set securityContext.capabilities.cleanCiliumState="{NET_ADMIN,SYS_ADMIN,SYS_RESOURCE}" \
  --set cgroup.autoMount.enabled=false \
  --set cgroup.hostRoot=/sys/fs/cgroup \
  --set k8sServiceHost=localhost \
  --set k8sServicePort=7445 \
  --set ingressController.enabled=true \
  --set ingressController.default=true \
  --set ingressController.loadbalancerMode=shared \
  --set hubble.enabled=true \
  --set hubble.relay.enabled=true \
  --set hubble.ui.enabled=true
```

**What these flags do:**
- `kubeProxyReplacement=true`: Cilium takes over from kube-proxy entirely.
- `ingressController.enabled=true`: Activates Cilium's built-in ingress controller.
- `ingressController.default=true`: Makes Cilium the default ingress class.
- `ingressController.loadbalancerMode=shared`: All ingresses share one LoadBalancer.
- `hubble.enabled=true`: Enables network observability.
- `hubble.ui.enabled=true`: Web UI for Hubble.
- The `securityContext` and `cgroup` settings are required for Talos Linux specifically.

### 1.4 Verify Cilium

Wait for Cilium to be ready:

```bash
cilium status --wait
```

Expected output includes:
```
    /¯¯\
 /¯¯\__/¯¯\    Cilium:          OK
 \__/¯¯\__/    Operator:        OK
 /¯¯\__/¯¯\    Hubble Relay:    OK
 \__/¯¯\__/    IngressController: OK
    \__/
```

Run Cilium connectivity test:

```bash
cilium connectivity test
```

> This creates test namespaces, deploys test pods, and validates networking. Takes 5-10 minutes. All tests should pass.

### 1.5 Explore Hubble

Port-forward the Hubble UI:

```bash
cilium hubble ui
```

This opens a browser window with the Hubble UI, showing real-time network flows between pods.

Alternatively, use the Hubble CLI:

```bash
# Observe all flows
hubble observe --follow

# Observe flows in a specific namespace
hubble observe --namespace items-app --follow

# Observe flows to a specific service
hubble observe --to-label app=backend --follow
```

### 1.6 Re-deploy the Application

Now re-deploy the application from Phase 3:

```bash
# Ensure the local registry is connected to the Talos network
docker network connect k8s-lab local-registry

# Apply all base manifests
kubectl apply -f k8s/base/namespace.yaml
kubectl apply -f k8s/base/postgres/
kubectl apply -f k8s/base/backend/
kubectl apply -f k8s/base/frontend/
```

### 1.7 Create an Ingress Resource

Now instead of port-forwarding, we create a proper Ingress. Create `k8s/base/ingress.yaml`:

```yaml
apiVersion: networking.k8s.io/v1
kind: Ingress
metadata:
  name: items-app-ingress
  namespace: items-app
  annotations:
    ingress.cilium.io/loadbalancer-mode: shared
spec:
  ingressClassName: cilium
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
                  number: 5000
          - path: /
            pathType: Prefix
            backend:
              service:
                name: frontend-service
                port:
                  number: 80
```

Apply the ingress:

```bash
kubectl apply -f k8s/base/ingress.yaml
```

### 1.8 Configure Local DNS

Add the ingress IP to your `/etc/hosts`:

```bash
# Get the ingress IP
kubectl get ingress -n items-app

# Add to /etc/hosts (replace <INGRESS-IP> with the actual IP)
echo "<INGRESS-IP> items.local" | sudo tee -a /etc/hosts
```

> If the Ingress IP shows as `<pending>`, you may need to use the Talos node IP (10.5.0.2) or use port-forward on the Cilium ingress service instead:
> ```bash
> kubectl port-forward -n kube-system svc/cilium-ingress 8080:80
> # Then add: 127.0.0.1 items.local (to /etc/hosts)
> # Access: http://items.local:8080
> ```

### 1.9 Test Through Ingress

```bash
# Frontend
curl http://items.local:8080/

# Backend API
curl http://items.local:8080/api/items
curl http://items.local:8080/api/health
```

Open http://items.local:8080 in your browser — both frontend and API are now accessible through a single hostname, routed by path.

### 1.10 Cilium Network Policies (Bonus)

Create a L7 network policy that only allows GET and POST to the backend. Create `k8s/base/backend/network-policy.yaml`:

```yaml
apiVersion: cilium.io/v2
kind: CiliumNetworkPolicy
metadata:
  name: backend-l7-policy
  namespace: items-app
spec:
  endpointSelector:
    matchLabels:
      app: backend
  ingress:
    - fromEndpoints:
        - matchLabels:
            app: frontend
      toPorts:
        - ports:
            - port: "5000"
              protocol: TCP
          rules:
            http:
              - method: GET
              - method: POST
```

This policy:
- Only allows traffic **from** the frontend pods **to** the backend pods.
- Only allows HTTP GET and POST methods.
- All other traffic to the backend is denied.

```bash
kubectl apply -f k8s/base/backend/network-policy.yaml
```

---

## 2. Harbor Container Registry

### 2.1 Add the Harbor Helm Repo

```bash
helm repo add harbor https://helm.goharbor.io
helm repo update
```

### 2.2 Create Harbor Namespace

```bash
kubectl create namespace harbor
```

### 2.3 Install Harbor

```bash
helm install harbor harbor/harbor \
  --namespace harbor \
  --set expose.type=nodePort \
  --set expose.tls.enabled=false \
  --set externalURL=http://harbor.local:30002 \
  --set expose.nodePort.ports.http.nodePort=30002 \
  --set persistence.enabled=true \
  --set persistence.persistentVolumeClaim.registry.size=5Gi \
  --set persistence.persistentVolumeClaim.database.size=1Gi \
  --set persistence.persistentVolumeClaim.redis.size=1Gi \
  --set harborAdminPassword=Harbor12345 \
  --set trivy.enabled=true
```

**What these flags do:**
- `expose.type=nodePort`: Exposes Harbor on a NodePort (accessible without LoadBalancer).
- `expose.tls.enabled=false`: No TLS for local development.
- `externalURL`: The URL Harbor advertises for itself.
- `harborAdminPassword`: Admin password for the Harbor UI.
- `trivy.enabled=true`: Enables vulnerability scanning.

### 2.4 Wait for Harbor to Be Ready

Harbor has many components — this takes 3-5 minutes:

```bash
kubectl get pods -n harbor -w
```

Wait until all pods show `Running` and `Ready`:
- `harbor-core`
- `harbor-database`
- `harbor-jobservice`
- `harbor-portal`
- `harbor-redis`
- `harbor-registry`
- `harbor-trivy`

### 2.5 Configure Local Access

Add to `/etc/hosts`:

```bash
echo "10.5.0.2 harbor.local" | sudo tee -a /etc/hosts
```

### 2.6 Access Harbor UI

Open http://harbor.local:30002 in your browser.
- Username: `admin`
- Password: `Harbor12345`

### 2.7 Create a Project

In the Harbor UI:
1. Click **"New Project"**
2. Name: `items-app`
3. Access Level: Private
4. Click **OK**

Or via the API:

```bash
curl -X POST http://harbor.local:30002/api/v2.0/projects \
  -H "Content-Type: application/json" \
  -u "admin:Harbor12345" \
  -d '{"project_name": "items-app", "public": false}'
```

### 2.8 Configure Docker to Trust Harbor

Since Harbor is using HTTP (no TLS), configure Docker Desktop to trust it:

Docker Desktop → Settings → Docker Engine → add to the JSON:

```json
{
  "insecure-registries": ["harbor.local:30002"]
}
```

Click "Apply & Restart."

### 2.9 Push Images to Harbor

```bash
# Login to Harbor
docker login harbor.local:30002 -u admin -p Harbor12345

# Tag images for Harbor
docker tag localhost:5050/items-api:1.0 harbor.local:30002/items-app/api:1.0
docker tag localhost:5050/items-frontend:1.0 harbor.local:30002/items-app/frontend:1.0

# Push to Harbor
docker push harbor.local:30002/items-app/api:1.0
docker push harbor.local:30002/items-app/frontend:1.0
```

### 2.10 Configure Talos to Pull from Harbor

Add a registry patch for Harbor. Update `talos/patches/registry-patch.yaml`:

```yaml
machine:
  registries:
    mirrors:
      "local-registry:5000":
        endpoints:
          - http://local-registry:5000
      "harbor.local:30002":
        endpoints:
          - http://harbor.local:30002
    config:
      "local-registry:5000":
        tls:
          insecureSkipVerify: true
      "harbor.local:30002":
        tls:
          insecureSkipVerify: true
        auth:
          username: admin
          password: Harbor12345
```

Apply:
```bash
talosctl patch machineconfig \
  --nodes 10.5.0.2 \
  --patch @talos/patches/registry-patch.yaml
```

### 2.11 Update Deployments to Use Harbor Images

Update `k8s/base/backend/deployment.yaml` — change the image:

```yaml
image: harbor.local:30002/items-app/api:1.0
```

Update `k8s/base/frontend/deployment.yaml` — change the image:

```yaml
image: harbor.local:30002/items-app/frontend:1.0
```

Alternatively, create a Kubernetes pull secret:

```bash
kubectl create secret docker-registry harbor-pull-secret \
  --namespace items-app \
  --docker-server=harbor.local:30002 \
  --docker-username=admin \
  --docker-password=Harbor12345
```

Add to your deployment pod spec:
```yaml
spec:
  imagePullSecrets:
    - name: harbor-pull-secret
```

Re-deploy:

```bash
kubectl apply -f k8s/base/backend/deployment.yaml
kubectl apply -f k8s/base/frontend/deployment.yaml
```

### 2.12 Verify in Harbor UI

Go to http://harbor.local:30002 → Projects → items-app. You should see:
- `items-app/api` with tag `1.0`
- `items-app/frontend` with tag `1.0`

Click on an artifact to see the vulnerability scan results (Trivy scans automatically).

---

## 3. Kyverno Policies

### 3.1 Install Kyverno

```bash
helm repo add kyverno https://kyverno.github.io/kyverno/
helm repo update

helm install kyverno kyverno/kyverno \
  --namespace kyverno \
  --create-namespace \
  --set replicaCount=1
```

Wait for Kyverno to be ready:

```bash
kubectl get pods -n kyverno -w
```

### 3.2 Verify Kyverno

```bash
kubectl get crds | grep kyverno

# Should show:
# clusterpolicies.kyverno.io
# clusteradmissionreports.kyverno.io
# policies.kyverno.io
# ...
```

### 3.3 Policy 1: Require Labels

Every Pod must have `app` and `team` labels. Create `policies/require-labels.yaml`:

```yaml
apiVersion: kyverno.io/v1
kind: ClusterPolicy
metadata:
  name: require-labels
  annotations:
    policies.kyverno.io/title: Require Labels
    policies.kyverno.io/description: >-
      All Pods must have 'app' and 'team' labels for identification
      and ownership tracking.
spec:
  validationFailureAction: Enforce
  background: true
  rules:
    - name: require-app-label
      match:
        any:
          - resources:
              kinds:
                - Pod
              namespaces:
                - items-app
      validate:
        message: "Pod must have 'app' and 'team' labels. Found labels: {{request.object.metadata.labels}}"
        pattern:
          metadata:
            labels:
              app: "?*"
              team: "?*"
```

### 3.4 Policy 2: Disallow Privileged Containers

Create `policies/disallow-privileged.yaml`:

```yaml
apiVersion: kyverno.io/v1
kind: ClusterPolicy
metadata:
  name: disallow-privileged
  annotations:
    policies.kyverno.io/title: Disallow Privileged Containers
    policies.kyverno.io/description: >-
      Privileged containers have full access to the host. This must be
      blocked for all application namespaces.
spec:
  validationFailureAction: Enforce
  background: true
  rules:
    - name: deny-privileged
      match:
        any:
          - resources:
              kinds:
                - Pod
              namespaces:
                - items-app
      validate:
        message: "Privileged containers are not allowed."
        pattern:
          spec:
            containers:
              - securityContext:
                  privileged: "false"
    - name: deny-privilege-escalation
      match:
        any:
          - resources:
              kinds:
                - Pod
              namespaces:
                - items-app
      validate:
        message: "Privilege escalation is not allowed."
        pattern:
          spec:
            containers:
              - securityContext:
                  allowPrivilegeEscalation: "false"
```

### 3.5 Policy 3: Require Resource Limits

Create `policies/require-resource-limits.yaml`:

```yaml
apiVersion: kyverno.io/v1
kind: ClusterPolicy
metadata:
  name: require-resource-limits
  annotations:
    policies.kyverno.io/title: Require Resource Limits
    policies.kyverno.io/description: >-
      All containers must specify CPU and memory limits to prevent
      resource starvation on the node.
spec:
  validationFailureAction: Enforce
  background: true
  rules:
    - name: require-limits
      match:
        any:
          - resources:
              kinds:
                - Pod
              namespaces:
                - items-app
      validate:
        message: "All containers must have CPU and memory limits defined."
        pattern:
          spec:
            containers:
              - resources:
                  limits:
                    memory: "?*"
                    cpu: "?*"
```

### 3.6 Apply All Policies

```bash
mkdir -p policies
kubectl apply -f policies/
```

### 3.7 Test the Policies

**Test: Missing labels should be rejected:**

```bash
kubectl run test-no-labels \
  --namespace items-app \
  --image nginx \
  --restart=Never

# Expected: Error — admission webhook denied the request
# "Pod must have 'app' and 'team' labels"
```

**Test: Missing resource limits should be rejected:**

```bash
kubectl run test-no-limits \
  --namespace items-app \
  --image nginx \
  --labels="app=test,team=dev" \
  --restart=Never

# Expected: Error — "All containers must have CPU and memory limits defined"
```

**Test: Valid pod should be accepted:**

```bash
kubectl run test-valid \
  --namespace items-app \
  --image nginx \
  --labels="app=test,team=dev" \
  --restart=Never \
  --overrides='{
    "spec": {
      "containers": [{
        "name": "test-valid",
        "image": "nginx",
        "resources": {
          "limits": {"cpu": "100m", "memory": "128Mi"}
        },
        "securityContext": {
          "privileged": false,
          "allowPrivilegeEscalation": false
        }
      }]
    }
  }'

# Expected: pod/test-valid created
```

Clean up test pod:
```bash
kubectl delete pod test-valid -n items-app
```

### 3.8 Update Application Manifests for Policies

Our Phase 3 manifests need updates to pass Kyverno policies. Add the `team` label and `securityContext` to all deployment templates.

For **each deployment** (`backend`, `frontend`, `postgres`), add to `template.metadata.labels`:

```yaml
team: items-team
```

And add `securityContext` to each container:

```yaml
securityContext:
  privileged: false
  allowPrivilegeEscalation: false
```

Example for the backend deployment template:

```yaml
template:
  metadata:
    labels:
      app: backend
      team: items-team              # <-- Add this
  spec:
    containers:
      - name: backend
        image: harbor.local:30002/items-app/api:1.0
        securityContext:             # <-- Add this block
          privileged: false
          allowPrivilegeEscalation: false
        # ... rest of container spec
```

Re-apply:

```bash
kubectl apply -f k8s/base/backend/
kubectl apply -f k8s/base/frontend/
kubectl apply -f k8s/base/postgres/
```

### 3.9 View Policy Reports

```bash
# See policy reports for the namespace
kubectl get policyreport -n items-app

# Detailed report
kubectl get policyreport -n items-app -o yaml
```

---

## 4. ArgoCD and GitOps

### 4.1 Install ArgoCD

```bash
kubectl create namespace argocd

helm repo add argo https://argoproj.github.io/argo-helm
helm repo update

helm install argocd argo/argo-cd \
  --namespace argocd \
  --set server.service.type=NodePort \
  --set server.service.nodePortHttp=30080 \
  --set configs.params."server\.insecure"=true
```

Wait for ArgoCD to be ready:

```bash
kubectl get pods -n argocd -w
```

### 4.2 Get the Admin Password

```bash
kubectl get secret argocd-initial-admin-secret \
  -n argocd \
  -o jsonpath="{.data.password}" | base64 -d
```

Save this password — you'll need it for the UI and CLI.

### 4.3 Access ArgoCD UI

```bash
# Using port-forward (alternative to NodePort)
kubectl port-forward svc/argocd-server -n argocd 8443:443 &
```

Open https://localhost:8443 (accept the self-signed certificate warning).
- Username: `admin`
- Password: (from step 4.2)

### 4.4 Login with ArgoCD CLI

```bash
argocd login localhost:8443 --insecure --username admin --password <password-from-4.2>
```

### 4.5 Prepare the Git Repository

For ArgoCD to work, your manifests need to be in a Git repository. If you haven't already:

```bash
cd /path/to/K8s
git init
git add .
git commit -m "Initial commit with K8s manifests"
```

For a **local Git repo** (without GitHub), you can use ArgoCD with a local path or set up a local Git server. The simplest approach for learning:

**Option A: Use a local Git repository**

ArgoCD can watch a local Git repo if the ArgoCD repo-server pod can access it. This is complex with Talos-in-Docker. Instead, use Option B.

**Option B: Use GitHub (Recommended for learning GitOps)**

```bash
# Create a GitHub repo and push
git remote add origin https://github.com/<your-username>/K8s.git
git branch -M main
git push -u origin main
```

**Option C: Use a Gitea server in-cluster**

For a fully self-contained setup, you can deploy Gitea (lightweight Git server) in the cluster. This is an advanced option — we'll use Option B for simplicity.

### 4.6 Create an ArgoCD Application

Create `argocd/applications/items-app.yaml`:

```yaml
apiVersion: argoproj.io/v1alpha1
kind: Application
metadata:
  name: items-app
  namespace: argocd
  finalizers:
    - resources-finalizer.argocd.argoproj.io
spec:
  project: default
  source:
    repoURL: https://github.com/<your-username>/K8s.git   # <-- Update this
    targetRevision: main
    path: k8s/base                    # Directory with manifests
  destination:
    server: https://kubernetes.default.svc
    namespace: items-app
  syncPolicy:
    automated:
      selfHeal: true                  # Revert manual changes
      prune: true                     # Delete removed resources
    syncOptions:
      - CreateNamespace=true          # Create namespace if missing
```

Apply:

```bash
kubectl apply -f argocd/applications/items-app.yaml
```

### 4.7 Verify in ArgoCD UI

Open the ArgoCD UI (https://localhost:8443). You should see:
- Application: `items-app`
- Status: `Synced` (green)
- Health: `Healthy` (green heart)

Click on the application to see a visual map of all Kubernetes resources.

### 4.8 Test GitOps Workflow

**Make a change and push:**

```bash
# Edit backend replicas
# In k8s/base/backend/deployment.yaml, change replicas: 2 → replicas: 3

git add k8s/base/backend/deployment.yaml
git commit -m "Scale backend to 3 replicas"
git push
```

**Watch ArgoCD sync:**

Within 3 minutes (default polling interval), ArgoCD detects the change and syncs. You can also force a sync:

```bash
argocd app sync items-app
```

Verify:

```bash
kubectl get pods -n items-app -l app=backend
# Should now show 3 backend pods
```

**Test self-heal:**

Manually scale the backend:

```bash
kubectl scale deployment backend -n items-app --replicas=1
```

Watch ArgoCD revert it back to 3 (the value in Git):

```bash
kubectl get pods -n items-app -l app=backend -w
```

Within a few seconds, ArgoCD detects the drift and scales back to 3.

### 4.9 ArgoCD Useful Commands

```bash
# List applications
argocd app list

# Get application status
argocd app get items-app

# Sync an application
argocd app sync items-app

# View application diff (what would change)
argocd app diff items-app

# View application history
argocd app history items-app

# Delete an application
argocd app delete items-app
```

---

## 5. OpenBao Secrets Management

### 5.1 Install OpenBao

```bash
helm repo add openbao https://openbao.github.io/openbao-helm
helm repo update

kubectl create namespace openbao

helm install openbao openbao/openbao \
  --namespace openbao \
  --set server.dev.enabled=true \
  --set server.dev.devRootToken=root \
  --set injector.enabled=true
```

**What these flags do:**
- `server.dev.enabled=true`: Runs in dev mode (auto-unsealed, in-memory storage). Fine for learning — never use in production.
- `server.dev.devRootToken=root`: Sets the root token to "root" for easy access.
- `injector.enabled=true`: Enables the OpenBao Agent Injector, which automatically injects secrets into pods.

Wait for it to be ready:

```bash
kubectl get pods -n openbao -w
```

### 5.2 Access OpenBao

```bash
# Port-forward the OpenBao UI
kubectl port-forward svc/openbao -n openbao 8200:8200 &
```

Open http://localhost:8200. Sign in with token: `root`.

Or use the CLI:

```bash
# Exec into the OpenBao pod
kubectl exec -it openbao-0 -n openbao -- /bin/sh

# Inside the pod, set the address and token
export BAO_ADDR=http://127.0.0.1:8200
export BAO_TOKEN=root
```

### 5.3 Store Database Credentials

From inside the OpenBao pod:

```bash
# Enable the KV v2 secrets engine
bao secrets enable -path=secret kv-v2

# Store database credentials
bao kv put secret/items-app/db-credentials \
  username=postgres \
  password=postgres \
  host=postgres-service \
  port=5432 \
  database=itemsdb \
  connection_string="Host=postgres-service;Database=itemsdb;Username=postgres;Password=postgres"

# Verify
bao kv get secret/items-app/db-credentials
```

### 5.4 Configure Kubernetes Authentication

Still inside the OpenBao pod:

```bash
# Enable Kubernetes auth
bao auth enable kubernetes

# Configure it to use the in-cluster service account
bao write auth/kubernetes/config \
  kubernetes_host="https://kubernetes.default.svc:443"

# Create a policy for the items-app
bao policy write items-app-policy - <<EOF
path "secret/data/items-app/*" {
  capabilities = ["read"]
}
EOF

# Create a role that maps the items-app service account to the policy
bao write auth/kubernetes/role/items-app \
  bound_service_account_names=items-app-sa \
  bound_service_account_namespaces=items-app \
  policies=items-app-policy \
  ttl=24h

# Exit the pod
exit
```

### 5.5 Create the Service Account

Create `k8s/base/backend/serviceaccount.yaml`:

```yaml
apiVersion: v1
kind: ServiceAccount
metadata:
  name: items-app-sa
  namespace: items-app
```

Apply:

```bash
kubectl apply -f k8s/base/backend/serviceaccount.yaml
```

### 5.6 Update Backend Deployment for OpenBao Injection

The OpenBao Agent Injector uses annotations to inject secrets into pods. Update `k8s/base/backend/deployment.yaml`:

```yaml
apiVersion: apps/v1
kind: Deployment
metadata:
  name: backend
  namespace: items-app
  labels:
    app: backend
    team: items-team
spec:
  replicas: 2
  selector:
    matchLabels:
      app: backend
  template:
    metadata:
      labels:
        app: backend
        team: items-team
      annotations:
        # OpenBao Agent Injector annotations
        openbao.hashicorp.com/agent-inject: "true"
        openbao.hashicorp.com/role: "items-app"
        openbao.hashicorp.com/agent-inject-secret-db-credentials: "secret/data/items-app/db-credentials"
        # Render as an environment-variable-friendly format
        openbao.hashicorp.com/agent-inject-template-db-credentials: |
          {{- with secret "secret/data/items-app/db-credentials" -}}
          export CONNECTION_STRING="{{ .Data.data.connection_string }}"
          {{- end }}
    spec:
      serviceAccountName: items-app-sa
      containers:
        - name: backend
          image: harbor.local:30002/items-app/api:1.0
          command: ["/bin/sh", "-c"]
          args:
            - |
              source /vault/secrets/db-credentials
              exec dotnet ItemsApi.dll
          ports:
            - containerPort: 5000
          envFrom:
            - configMapRef:
                name: backend-config
          env:
            - name: ConnectionStrings__DefaultConnection
              value: "will-be-overridden-by-openbao"
          resources:
            requests:
              cpu: 100m
              memory: 128Mi
            limits:
              cpu: 500m
              memory: 256Mi
          securityContext:
            privileged: false
            allowPrivilegeEscalation: false
          readinessProbe:
            httpGet:
              path: /health
              port: 5000
            initialDelaySeconds: 15
            periodSeconds: 5
          livenessProbe:
            httpGet:
              path: /health
              port: 5000
            initialDelaySeconds: 30
            periodSeconds: 10
```

**How OpenBao injection works:**
1. The Pod has `openbao.hashicorp.com/agent-inject: "true"` annotation.
2. The OpenBao Agent Injector (a mutating webhook) sees this and adds an init container + sidecar to the Pod.
3. The init container authenticates to OpenBao using the Pod's service account token.
4. It fetches the secrets and writes them to `/vault/secrets/db-credentials`.
5. The application reads the secret file on startup.

### 5.7 Apply and Verify

```bash
kubectl apply -f k8s/base/backend/serviceaccount.yaml
kubectl apply -f k8s/base/backend/deployment.yaml

# Check the pod — it should now have 2 containers (app + openbao-agent)
kubectl get pods -n items-app -l app=backend

# Check the injected secret
kubectl exec -n items-app <backend-pod-name> -c backend -- cat /vault/secrets/db-credentials
```

### 5.8 Remove the Plain Kubernetes Secret

Now that OpenBao manages the database credentials, you can remove the connection string from the Kubernetes Secret:

```bash
# The postgres deployment still needs POSTGRES_USER/PASSWORD env vars
# But the backend no longer reads from the K8s secret
# You can remove the CONNECTION_STRING key from the secret if desired
```

> **Note**: In a production setup, you'd also use OpenBao's dynamic database secrets engine to generate unique, short-lived credentials for each pod instance. This is beyond our learning scope but worth knowing about.

---

## 6. Putting It All Together

### 6.1 The Complete Flow

After all Phase 4 components are deployed, here's how a typical development cycle works:

```
1. Developer modifies code
2. Builds new image:
   docker build -t harbor.local:30002/items-app/api:1.1 .
3. Pushes to Harbor:
   docker push harbor.local:30002/items-app/api:1.1
4. Harbor scans the image for vulnerabilities (Trivy)
5. Developer updates k8s/base/backend/deployment.yaml (image: ...api:1.1)
6. Commits and pushes to Git:
   git add . && git commit -m "Update API to 1.1" && git push
7. ArgoCD detects the change in Git
8. ArgoCD applies the new manifest to the cluster
9. Kyverno validates:
   ✓ Labels present (app, team)
   ✓ Resource limits defined
   ✓ Not privileged
   ✓ Image from Harbor registry
10. Kubernetes creates new pods with the updated image
11. OpenBao injects database credentials into the new pods
12. Cilium handles networking, load balancing, and ingress routing
13. Old pods are terminated (rolling update)
14. User sees the new version at http://items.local
```

### 6.2 Verify Everything

```bash
# Cluster health
talosctl health --nodes 10.5.0.2

# All namespaces
kubectl get pods --all-namespaces

# Application
kubectl get all -n items-app

# Cilium
cilium status

# ArgoCD
argocd app list

# Harbor
curl -u admin:Harbor12345 http://harbor.local:30002/api/v2.0/projects

# Kyverno policies
kubectl get clusterpolicies

# OpenBao
kubectl exec -it openbao-0 -n openbao -- bao status
```

### 6.3 Resource Usage Check

```bash
# See how much the cluster is using
kubectl top nodes
kubectl top pods --all-namespaces --sort-by=memory
```

---

## 7. Full Cleanup

To tear everything down:

```bash
# Delete ArgoCD application first (prevents it from re-syncing)
argocd app delete items-app --yes 2>/dev/null

# Destroy the Talos cluster (removes everything)
talosctl cluster destroy --name k8s-lab

# Stop and remove the local registry
docker stop local-registry && docker rm local-registry

# Remove /etc/hosts entries
sudo sed -i '' '/items.local/d' /etc/hosts
sudo sed -i '' '/harbor.local/d' /etc/hosts

# (Optional) Remove Docker images
docker rmi $(docker images --filter "reference=*items*" -q) 2>/dev/null
docker rmi $(docker images --filter "reference=*harbor*" -q) 2>/dev/null
```

To start fresh, go back to Phase 3 Step 1 (or Phase 4 Step 1.2 if you want Cilium from the start).

---

## Summary of What You've Learned

| Tool           | What You Did                                                     |
|----------------|------------------------------------------------------------------|
| **Cilium**     | Replaced default CNI, set up eBPF networking, ingress controller, L7 policies, Hubble observability |
| **Harbor**     | Deployed a private registry, pushed images, vulnerability scanning |
| **Kyverno**    | Enforced label, resource limit, and security policies            |
| **ArgoCD**     | Set up GitOps, auto-sync from Git, observed self-healing         |
| **OpenBao**    | Stored secrets securely, injected them into pods via agent       |

---

## What's Next?

Now that you have a working setup, here are areas to explore further:

1. **Helm Charts**: Convert the `k8s/base/` manifests into a Helm chart with configurable values.
2. **CI/CD Pipeline**: Add GitHub Actions to build images, push to Harbor, and update manifests automatically.
3. **Monitoring**: Deploy Prometheus + Grafana for metrics (Cilium and ArgoCD both expose Prometheus metrics).
4. **Multi-node**: Add worker nodes to the Talos cluster and observe pod scheduling.
5. **OpenBao Dynamic Secrets**: Configure the database secrets engine to generate unique credentials per pod.
6. **Cilium Service Mesh**: Explore sidecar-free mutual TLS between services.
7. **Network Policies**: Write more granular Cilium network policies (L7 filtering by HTTP path).

---

**Back to**: [Overview](00-overview.md)
