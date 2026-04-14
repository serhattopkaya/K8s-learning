# Kubernetes Hands-On Learning Guide

## Project Overview

This guide walks you through learning Kubernetes from scratch using a real-world application stack, culminating in a production-like setup with GitOps, policy enforcement, secrets management, and eBPF networking — all running on your MacBook.

## Architecture

```
┌─────────────────────────────────────────────────────────────────┐
│                        MacBook (M-series, 48GB RAM)             │
│                                                                 │
│  ┌───────────────────────────────────────────────────────────┐  │
│  │                     Docker Desktop                        │  │
│  │                                                           │  │
│  │  ┌─────────────────────────────────────────────────────┐  │  │
│  │  │            Talos Linux (Single Node)                 │  │  │
│  │  │            Control Plane + Worker                    │  │  │
│  │  │                                                     │  │  │
│  │  │  ┌──────────┐  ┌──────────┐  ┌───────────────────┐ │  │  │
│  │  │  │ Angular  │  │ .NET API │  │   PostgreSQL      │ │  │  │
│  │  │  │ Frontend │──│ Backend  │──│   Database        │ │  │  │
│  │  │  │ (Nginx)  │  │ (Kestrel)│  │                   │ │  │  │
│  │  │  └──────────┘  └──────────┘  └───────────────────┘ │  │  │
│  │  │                                                     │  │  │
│  │  │  ┌──────────┐  ┌──────────┐  ┌──────────┐         │  │  │
│  │  │  │  ArgoCD  │  │ Kyverno  │  │ OpenBao  │         │  │  │
│  │  │  │  GitOps  │  │ Policies │  │ Secrets  │         │  │  │
│  │  │  └──────────┘  └──────────┘  └──────────┘         │  │  │
│  │  │                                                     │  │  │
│  │  │  ┌──────────┐  ┌───────────────────────────────┐   │  │  │
│  │  │  │  Harbor  │  │ Cilium CNI + eBPF Networking  │   │  │  │
│  │  │  │ Registry │  │ + Built-in Ingress Controller │   │  │  │
│  │  │  └──────────┘  └───────────────────────────────┘   │  │  │
│  │  └─────────────────────────────────────────────────────┘  │  │
│  └───────────────────────────────────────────────────────────┘  │
└─────────────────────────────────────────────────────────────────┘
```

## Tech Stack

| Component        | Technology         | Purpose                              |
|------------------|--------------------|--------------------------------------|
| OS / K8s Distro  | Talos Linux        | Immutable, API-driven Kubernetes OS  |
| Backend API      | .NET 10 (C#)      | REST API — `GET/POST /items`         |
| Frontend         | Angular 21         | Web UI consuming the API             |
| Database         | PostgreSQL 16      | Persistent data storage              |
| Container Runtime| Docker Desktop     | Local container runtime              |
| Package Manager  | Helm 3             | Kubernetes package management        |
| GitOps           | ArgoCD             | Declarative continuous delivery      |
| Policy Engine    | Kyverno            | Kubernetes-native policy management  |
| CNI / Networking | Cilium (eBPF)      | Networking, observability, ingress   |
| Container Registry| Harbor            | Private container image registry     |
| Secrets          | OpenBao            | Secrets management (Vault fork)      |

## Phases

| Phase | Title                  | Description                                                      |
|-------|------------------------|------------------------------------------------------------------|
| 1     | Terminology & Basics   | Learn core Kubernetes concepts and understand each tool's role   |
| 2     | Setup & Preparation    | Install tools, create sample apps, write Dockerfiles             |
| 3     | Basic Deployment       | Deploy the 3-tier app on Talos (no advanced tooling)             |
| 4     | Advanced Deployment    | Add Harbor, ArgoCD, Kyverno, Cilium Ingress, OpenBao             |

## Prerequisites Summary

- **Hardware**: MacBook with Apple Silicon (M-series), 48GB RAM
- **OS**: macOS
- **Software** (installed in Phase 2):
  - Docker Desktop
  - Homebrew
  - kubectl, talosctl, helm, argocd CLI, cilium CLI
  - .NET SDK 9, Node.js LTS, Angular CLI

## Monorepo Structure

By Phase 4 completion, your repository will look like this:

```
K8s/
├── docs/                          # This documentation
│   ├── 00-overview.md
│   ├── 01-terminology-and-basics.md
│   ├── 02-setup-and-preparation.md
│   ├── 03-basic-deployment.md
│   └── 04-advanced-deployment.md
├── src/
│   ├── backend/                   # .NET 9 Web API
│   │   ├── ItemsApi/
│   │   │   ├── Program.cs
│   │   │   ├── ItemsApi.csproj
│   │   │   ├── Models/
│   │   │   └── Dockerfile
│   │   └── ItemsApi.sln
│   └── frontend/                  # Angular app
│       ├── src/
│       ├── angular.json
│       ├── Dockerfile
│       └── nginx.conf
├── k8s/
│   ├── base/                      # Plain K8s manifests (Phase 3)
│   │   ├── namespace.yaml
│   │   ├── postgres/
│   │   ├── backend/
│   │   └── frontend/
│   └── helm/                      # Helm charts (Phase 4)
│       └── items-app/
├── argocd/                        # ArgoCD application definitions
│   └── applications/
├── policies/                      # Kyverno policies
│   ├── require-labels.yaml
│   ├── disallow-privileged.yaml
│   └── require-resource-limits.yaml
├── talos/                         # Talos machine configs
│   └── patches/
├── docker-compose.yaml            # Local dev (Phase 2)
└── notes.txt
```

## How to Use This Guide

1. **Read Phase 1** fully before touching any tools — understanding concepts first prevents confusion later.
2. **Follow Phase 2** step by step — each command is meant to be run in order.
3. **Phase 3** is your first "real" deployment — take your time, verify each step.
4. **Phase 4** layers on complexity one tool at a time — each section is independent, so you can tackle them in any order.

Each phase includes:
- Step-by-step commands with explanations
- Verification steps (how to confirm each step worked)
- Troubleshooting tips for common issues
- Cleanup instructions where applicable

---

**Next**: [Phase 1 — Terminology and Basics](01-terminology-and-basics.md)
