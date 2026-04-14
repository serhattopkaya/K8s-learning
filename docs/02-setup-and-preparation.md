# Phase 2: Setup and Preparation

This phase installs all required tools, creates the sample applications, writes Dockerfiles, and tests everything locally with Docker Compose before touching Kubernetes.

---

## Table of Contents

1. [Install Homebrew and Core Tools](#1-install-homebrew-and-core-tools)
2. [Install Docker Desktop](#2-install-docker-desktop)
3. [Install Kubernetes CLI Tools](#3-install-kubernetes-cli-tools)
4. [Install Application SDKs](#4-install-application-sdks)
5. [Create the .NET Backend API](#5-create-the-net-backend-api)
6. [Create the Angular Frontend](#6-create-the-angular-frontend)
7. [Write Dockerfiles](#7-write-dockerfiles)
8. [Local Testing with Docker Compose](#8-local-testing-with-docker-compose)
9. [Verification Checklist](#9-verification-checklist)

---

## 1. Install Homebrew and Core Tools

If you don't have Homebrew installed:

```bash
/bin/bash -c "$(curl -fsSL https://raw.githubusercontent.com/Homebrew/install/HEAD/install.sh)"
```

Verify:
```bash
brew --version
```

---

## 2. Install Docker Desktop

### 2.1 Download and Install

Download Docker Desktop for Mac (Apple Silicon) from: https://www.docker.com/products/docker-desktop/

Or install via Homebrew:
```bash
brew install --cask docker
```

### 2.2 Configure Resources

Open Docker Desktop → Settings → Resources and set:
- **CPUs**: 6 (minimum 4)
- **Memory**: 16 GB (we have 48 GB total — this leaves plenty for the host)
- **Disk**: 60 GB minimum

> **Why 16 GB?** Talos node + all our workloads (app, Harbor, ArgoCD, OpenBao, Kyverno, Cilium) will need significant memory. 16 GB is comfortable for single-node learning.

### 2.3 Enable Kubernetes (Optional — Skip for Talos)

**Do NOT enable** Docker Desktop's built-in Kubernetes. We'll use Talos Linux instead. If it's already enabled, go to Settings → Kubernetes → uncheck "Enable Kubernetes."

### 2.4 Verify Docker

```bash
docker version
docker run --rm hello-world
```

Expected output should show the Docker client and server info, then "Hello from Docker!"

---

## 3. Install Kubernetes CLI Tools

Install all tools at once:

```bash
brew install kubectl helm talosctl argocd cilium-cli hubble
```

### Verify Each Tool

```bash
kubectl version --client
helm version
talosctl version --client
argocd version --client
cilium version --client
hubble version --client
```

### What Each Tool Does

| Tool        | Purpose                                              |
|-------------|------------------------------------------------------|
| `kubectl`   | Interact with Kubernetes API                         |
| `helm`      | Install/manage Helm charts                           |
| `talosctl`  | Manage Talos Linux nodes                             |
| `argocd`    | Interact with ArgoCD server                          |
| `cilium`    | Install/manage Cilium CNI                            |
| `hubble`    | Observe network flows (Cilium observability)         |

---

## 4. Install Application SDKs

### 4.1 Install .NET SDK

```bash
brew install dotnet
```

Verify:
```bash
dotnet --version
```

Should show 10.x.x or later.

### 4.2 Install Node.js and Angular CLI

```bash
brew install node
```

Verify:
```bash
node --version
npm --version
```

Install Angular CLI globally:
```bash
npm install -g @angular/cli
```

Verify:
```bash
ng version
```

---

## 5. Create the .NET Backend API

### 5.1 Create Project Structure

```bash
# From the K8s project root
mkdir -p src/backend
cd src/backend

# Create a new Web API project
dotnet new webapi -n ItemsApi --no-https --use-controllers false


cd ItemsApi
```

> **Note**: `--no-https` simplifies local development. TLS will be handled by the ingress controller in K8s. `--use-controllers false` creates a minimal API (no controllers — uses top-level route handlers).

### 5.2 Add PostgreSQL Package

```bash
cd src/backend/ItemsApi
dotnet add package Npgsql.EntityFrameworkCore.PostgreSQL
```

### 5.3 Replace Program.cs

Replace the contents of `src/backend/ItemsApi/Program.cs` with:

```csharp
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// Configure database connection
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? "Host=localhost;Database=itemsdb;Username=postgres;Password=postgres";

builder.Services.AddDbContext<ItemsDb>(options =>
    options.UseNpgsql(connectionString));

// Add CORS for Angular frontend
builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        policy.AllowAnyOrigin()
              .AllowAnyMethod()
              .AllowAnyHeader();
    });
});

var app = builder.Build();

// Apply migrations on startup
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<ItemsDb>();
    db.Database.EnsureCreated();
}

app.UseCors();

// Health check endpoint
app.MapGet("/health", () => Results.Ok(new { status = "healthy" }));

// GET /items - List all items
app.MapGet("/items", async (ItemsDb db) =>
    await db.Items.ToListAsync());

// GET /items/{id} - Get single item
app.MapGet("/items/{id:int}", async (int id, ItemsDb db) =>
    await db.Items.FindAsync(id) is Item item
        ? Results.Ok(item)
        : Results.NotFound());

// POST /items - Create new item
app.MapPost("/items", async (CreateItemRequest request, ItemsDb db) =>
{
    var item = new Item
    {
        Name = request.Name,
        Description = request.Description,
        CreatedAt = DateTime.UtcNow
    };

    db.Items.Add(item);
    await db.SaveChangesAsync();

    return Results.Created($"/items/{item.Id}", item);
});

app.Run();

// === Models ===

public class Item
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public string? Description { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class CreateItemRequest
{
    public required string Name { get; set; }
    public string? Description { get; set; }
}

// === Database Context ===

public class ItemsDb : DbContext
{
    public ItemsDb(DbContextOptions<ItemsDb> options) : base(options) { }
    public DbSet<Item> Items => Set<Item>();
}
```

### 5.4 Configure appsettings.json

Replace `src/backend/ItemsApi/appsettings.json`:

```json
{
  "Logging": {
    "LogLevel": {
      "Default": "Information",
      "Microsoft.AspNetCore": "Warning"
    }
  },
  "AllowedHosts": "*",
  "ConnectionStrings": {
    "DefaultConnection": "Host=localhost;Database=itemsdb;Username=postgres;Password=postgres"
  }
}
```

### 5.5 Update launchSettings (Optional — for local dev)

In `src/backend/ItemsApi/Properties/launchSettings.json`, make sure the `http` profile uses port 5000:

```json
{
  "profiles": {
    "http": {
      "commandName": "Project",
      "dotnetRunMessages": true,
      "launchBrowser": false,
      "applicationUrl": "http://localhost:5000",
      "environmentVariables": {
        "ASPNETCORE_ENVIRONMENT": "Development"
      }
    }
  }
}
```

### 5.6 Test the API Locally (Quick Smoke Test)

You can't test against PostgreSQL yet (we'll do that in Docker Compose), but verify the project builds:

```bash
cd src/backend/ItemsApi
dotnet build
```

Expected: `Build succeeded.`

---

## 6. Create the Angular Frontend

### 6.1 Create Project

```bash
# From the K8s project root
cd src
ng new frontend --style=css --ssr=false --routing=false
cd frontend
```

> **Note**: `--ssr=false` disables server-side rendering (keeps things simple). `--routing=false` skips the router (single page is enough for learning).

### 6.2 Create the Items Service

```bash
cd src/frontend
ng generate service services/items --skip-tests
```

Replace `src/frontend/src/app/services/items.ts`:

```typescript
import { Injectable } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable } from 'rxjs';

export interface Item {
  id: number;
  name: string;
  description: string | null;
  createdAt: string;
}

export interface CreateItemRequest {
  name: string;
  description: string | null;
}

@Injectable({
  providedIn: 'root',
})
export class ItemsService {
  // In K8s, this will be proxied through the ingress controller
  // For local dev with Docker Compose, the Angular proxy config handles this
  private apiUrl = '/api/items';

  constructor(private http: HttpClient) {}

  getItems(): Observable<Item[]> {
    return this.http.get<Item[]>(this.apiUrl);
  }

  createItem(item: CreateItemRequest): Observable<Item> {
    return this.http.post<Item>(this.apiUrl, item);
  }
}
```

### 6.3 Configure HttpClient

Update `src/frontend/src/app/app.config.ts` to provide `HttpClient`:

```typescript
import { ApplicationConfig, provideBrowserGlobalErrorListeners } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideHttpClient(),
  ],
};
```

### 6.4 Update App Component

Angular 21 uses simplified file names: `app.ts`, `app.html`, `app.css`.

Replace `src/frontend/src/app/app.ts`:

```typescript
import { Component, OnInit } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ItemsService, Item } from './services/items';

@Component({
  selector: 'app-root',
  imports: [CommonModule, FormsModule],
  templateUrl: './app.html',
  styleUrl: './app.css',
})
export class App implements OnInit {
  items: Item[] = [];
  loading = false;
  error: string | null = null;

  newItem = {
    name: '',
    description: '',
  };

  constructor(private itemsService: ItemsService) {}

  ngOnInit(): void {
    this.loadItems();
  }

  loadItems(): void {
    this.loading = true;
    this.error = null;
    this.itemsService.getItems().subscribe({
      next: (items) => {
        this.items = items;
        this.loading = false;
      },
      error: (err) => {
        this.error = 'Failed to load items. Is the API running?';
        this.loading = false;
        console.error('Error loading items:', err);
      },
    });
  }

  addItem(): void {
    if (!this.newItem.name) return;

    this.itemsService
      .createItem({
        name: this.newItem.name,
        description: this.newItem.description || null,
      })
      .subscribe({
        next: () => {
          this.newItem = { name: '', description: '' };
          this.loadItems();
        },
        error: (err) => {
          this.error = 'Failed to add item.';
          console.error('Error adding item:', err);
        },
      });
  }
}
```

Replace `src/frontend/src/app/app.html`:

```html
<div class="container">
  <h1>Items App</h1>
  <p class="subtitle">Kubernetes Learning Project</p>

  <div class="form-section">
    <h2>Add New Item</h2>
    <form (ngSubmit)="addItem()">
      <div class="form-group">
        <label for="name">Name:</label>
        <input id="name" type="text" [(ngModel)]="newItem.name"
               name="name" required placeholder="Enter item name" />
      </div>
      <div class="form-group">
        <label for="description">Description:</label>
        <input id="description" type="text" [(ngModel)]="newItem.description"
               name="description" placeholder="Enter description (optional)" />
      </div>
      <button type="submit" [disabled]="!newItem.name">Add Item</button>
    </form>
  </div>

  <div class="list-section">
    <h2>Items ({{ items.length }})</h2>

    @if (loading) {
      <div class="loading">Loading...</div>
    }
    @if (error) {
      <div class="error">{{ error }}</div>
    }
    @if (items.length === 0 && !loading) {
      <div class="empty">No items yet. Add one above!</div>
    }

    <div class="items-list">
      @for (item of items; track item.id) {
        <div class="item-card">
          <div class="item-name">{{ item.name }}</div>
          @if (item.description) {
            <div class="item-description">{{ item.description }}</div>
          }
          <div class="item-date">Created: {{ item.createdAt | date:'medium' }}</div>
        </div>
      }
    </div>
  </div>
</div>
```

Add styles to `src/frontend/src/app/app.css` — see the project source for the full CSS (Kubernetes-blue theme with card layout).

### 6.5 Create Nginx Configuration for Production

This config serves the Angular build and proxies `/api` calls to the backend. Create `src/frontend/nginx.conf`:

```nginx
server {
    listen 80;
    server_name _;

    root /usr/share/nginx/html;
    index index.html;

    # Serve Angular app — fall back to index.html for client-side routing
    location / {
        try_files $uri $uri/ /index.html;
    }

    # Proxy API calls to the backend service (in Kubernetes)
    # This will be overridden in K8s by the ingress controller
    location /api/ {
        proxy_pass http://backend-service:5000/;
        proxy_set_header Host $host;
        proxy_set_header X-Real-IP $remote_addr;
    }
}
```

### 6.6 Create Angular Proxy Config (for local Docker Compose dev)

Create `src/frontend/proxy.conf.json`:

```json
{
  "/api": {
    "target": "http://localhost:5000",
    "secure": false,
    "pathRewrite": {
      "^/api": ""
    }
  }
}
```

### 6.7 Verify the Frontend Builds

```bash
cd src/frontend
npm install
ng build
```

Expected: Build should complete with output in `dist/frontend/`.

---

## 7. Write Dockerfiles

### 7.1 Backend Dockerfile

Create `src/backend/ItemsApi/Dockerfile`:

```dockerfile
# Stage 1: Build
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Copy project file and restore dependencies (cached layer)
COPY ItemsApi.csproj .
RUN dotnet restore

# Copy everything else and build
COPY . .
RUN dotnet publish -c Release -o /app/publish

# Stage 2: Runtime
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

# Create non-root user
RUN adduser --disabled-password --gecos "" appuser
USER appuser

COPY --from=build /app/publish .

# Expose port
EXPOSE 5000

# Set environment variable for ASP.NET to listen on port 5000
ENV ASPNETCORE_URLS=http://+:5000

ENTRYPOINT ["dotnet", "ItemsApi.dll"]
```

### 7.2 Frontend Dockerfile

Create `src/frontend/Dockerfile`:

```dockerfile
# Stage 1: Build
FROM node:24-alpine AS build
WORKDIR /app

# Copy package files and install dependencies (cached layer)
COPY package*.json ./
RUN npm ci

# Copy source and build
COPY . .
RUN npx ng build --configuration=production

# Stage 2: Serve with Nginx
FROM nginx:alpine AS runtime

# Remove default nginx config
RUN rm /etc/nginx/conf.d/default.conf

# Copy custom nginx config
COPY nginx.conf /etc/nginx/conf.d/default.conf

# Copy built Angular app
COPY --from=build /app/dist/frontend/browser /usr/share/nginx/html

EXPOSE 80

CMD ["nginx", "-g", "daemon off;"]
```

### 7.3 Add .dockerignore Files

Create `src/backend/ItemsApi/.dockerignore`:

```
bin/
obj/
.vs/
*.user
```

Create `src/frontend/.dockerignore`:

```
node_modules/
dist/
.angular/
.git/
```

### 7.4 Build and Test Images Locally

```bash
# Build backend image
cd src/backend/ItemsApi
docker build -t items-api:local .

# Build frontend image
cd src/frontend
docker build -t items-frontend:local .
```

Both should complete successfully.

---

## 8. Local Testing with Docker Compose

Before deploying to Kubernetes, verify everything works together locally.

### 8.1 Create docker-compose.yaml

Create `docker-compose.yaml` in the project root (`K8s/`):

```yaml
services:
  # PostgreSQL Database
  postgres:
    image: postgres:16-alpine
    container_name: items-postgres
    environment:
      POSTGRES_DB: itemsdb
      POSTGRES_USER: postgres
      POSTGRES_PASSWORD: postgres
    ports:
      - "5432:5432"
    volumes:
      - postgres-data:/var/lib/postgresql/data
    healthcheck:
      test: ["CMD-SHELL", "pg_isready -U postgres"]
      interval: 5s
      timeout: 5s
      retries: 5

  # .NET Backend API
  backend:
    build:
      context: ./src/backend/ItemsApi
      dockerfile: Dockerfile
    container_name: items-backend
    ports:
      - "5000:5000"
    environment:
      - ConnectionStrings__DefaultConnection=Host=postgres;Database=itemsdb;Username=postgres;Password=postgres
      - ASPNETCORE_ENVIRONMENT=Development
    depends_on:
      postgres:
        condition: service_healthy

  # Angular Frontend
  frontend:
    build:
      context: ./src/frontend
      dockerfile: Dockerfile
    container_name: items-frontend
    ports:
      - "4200:80"
    depends_on:
      - backend

volumes:
  postgres-data:
```

### 8.2 Update Frontend Nginx for Docker Compose

The `nginx.conf` references `backend-service` (the Kubernetes service name). For Docker Compose, the backend hostname is `backend`. We have two options:

**Option A**: Update `nginx.conf` to use `backend` as the upstream, then change it back for K8s.

**Option B (Recommended)**: Use environment variables. But for simplicity in this learning guide, we'll handle this differently in K8s using the Ingress controller, so the `nginx.conf` proxy won't be used in K8s.

For Docker Compose, update the proxy target in `nginx.conf`:

```nginx
server {
    listen 80;
    server_name _;

    root /usr/share/nginx/html;
    index index.html;

    location / {
        try_files $uri $uri/ /index.html;
    }

    # In Docker Compose, "backend" is the service name
    # In Kubernetes, the Ingress controller handles /api routing
    location /api/ {
        proxy_pass http://backend:5000/;
        proxy_set_header Host $host;
        proxy_set_header X-Real-IP $remote_addr;
    }
}
```

### 8.3 Start Everything

```bash
# From the K8s project root
docker compose up --build
```

Wait for all services to start. You should see:
- `items-postgres` — "database system is ready to accept connections"
- `items-backend` — "Now listening on: http://+:5000"
- `items-frontend` — nginx started

### 8.4 Test the Stack

**Test the API directly:**
```bash
# Health check
curl http://localhost:5000/health

# Create an item
curl -X POST http://localhost:5000/items \
  -H "Content-Type: application/json" \
  -d '{"name": "Test Item", "description": "My first item"}'

# List items
curl http://localhost:5000/items
```

**Test through the frontend:**
1. Open http://localhost:4200 in your browser.
2. You should see the "Items App" page.
3. Add an item using the form.
4. The item should appear in the list.

**Test API through frontend proxy:**
```bash
curl http://localhost:4200/api/items
```

### 8.5 Stop and Clean Up

```bash
# Stop all services
docker compose down

# Stop and remove volumes (deletes database data)
docker compose down -v
```

---

## 9. Verification Checklist

Before moving to Phase 3, confirm everything below:

| Check                                         | Command                                      | Expected Result              |
|-----------------------------------------------|----------------------------------------------|------------------------------|
| Docker running                                | `docker version`                             | Client + Server info         |
| kubectl installed                             | `kubectl version --client`                   | Version info                 |
| talosctl installed                            | `talosctl version --client`                  | Version info                 |
| helm installed                                | `helm version`                               | Version info                 |
| argocd CLI installed                          | `argocd version --client`                    | Version info                 |
| cilium CLI installed                          | `cilium version --client`                    | Version info                 |
| .NET SDK installed                            | `dotnet --version`                           | 10.x.x or later             |
| Node.js installed                             | `node --version`                             | v24.x or later               |
| Angular CLI installed                         | `ng version`                                 | Angular CLI version          |
| Backend builds                                | `cd src/backend/ItemsApi && dotnet build`    | Build succeeded              |
| Frontend builds                               | `cd src/frontend && ng build`                | Build successful             |
| Backend Docker image builds                   | `docker build -t items-api:local .`          | Successfully built           |
| Frontend Docker image builds                  | `docker build -t items-frontend:local .`     | Successfully built           |
| Docker Compose stack works                    | `docker compose up --build`                  | All 3 services healthy       |
| API responds                                  | `curl http://localhost:5000/items`           | `[]` (empty array)           |
| Frontend loads                                | Open http://localhost:4200                   | Items App page               |
| Can create items                              | POST via curl or UI                          | Item created successfully    |

---

## File Structure After Phase 2

```
K8s/
├── docs/
│   ├── 00-overview.md
│   ├── 01-terminology-and-basics.md
│   └── 02-setup-and-preparation.md
├── src/
│   ├── backend/
│   │   └── ItemsApi/
│   │       ├── Program.cs
│   │       ├── ItemsApi.csproj
│   │       ├── appsettings.json
│   │       ├── Properties/
│   │       │   └── launchSettings.json
│   │       ├── Dockerfile
│   │       └── .dockerignore
│   └── frontend/
│       ├── src/
│       │   └── app/
│       │       ├── app.ts
│       │       ├── app.html
│       │       ├── app.css
│       │       ├── app.config.ts
│       │       └── services/
│       │           └── items.ts
│       ├── angular.json
│       ├── package.json
│       ├── nginx.conf
│       ├── proxy.conf.json
│       ├── Dockerfile
│       └── .dockerignore
├── docker-compose.yaml
└── notes.txt
```

---

**Next**: [Phase 3 — Basic Deployment](03-basic-deployment.md)
