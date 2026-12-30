# PolyglotShop

A full-stack **ASP.NET Core MVC** e-commerce platform built with a **polyglot persistence** architecture combining **MongoDB** (transactional document store) and **Neo4j** (real-time graph recommendation engine).

---

## Architecture Overview

PolyglotShop separates transactional operations from multi-hop recommendation queries across two complementary NoSQL databases:

| Layer / Component | Technology | Responsibility |
| :--- | :--- | :--- |
| **Web Framework** | ASP.NET Core MVC (C# / .NET) | Routing, Razor Views, Cookie Auth, RBAC, Anti-CSRF |
| **Document Store** | MongoDB (`MongoDB.Driver`) | Source of truth for `Users`, `Categories`, `Products` (`Decimal128` pricing), 1-to-1 `Carts`, and immutable `Orders` |
| **Graph Engine** | Neo4j (`Neo4j.Driver`) | Lightweight projections (`:User`, `:Product`, `:Category`) and weighted edges (`BELONGS_TO`, `PURCHASED`, `BOUGHT_TOGETHER`, `VIEWED`) |
| **Security** | `BCrypt.Net-Next` + Cookie Auth | Salted password hashing, `HttpOnly` cookies, `Customer` / `Admin` RBAC, safe `ReturnUrl` validation |
| **Frontend & Charts** | Bootstrap, Bootstrap Icons, Chart.js | Responsive Dark/Light theme UI, confirmation modals, and interactive back-office analytics charts |
| **Infrastructure** | Docker Compose | One-command local provisioning for MongoDB and Neo4j with health checks and persistent volumes |

For a deep dive into the schemas, synchronization pipeline, and Cypher queries, see [DOCS_ARCHITECTURE.md](DOCS_ARCHITECTURE.md).

---

## Key Features

### Storefront & Customer Experience
- **Paginated Catalog & Filtering:** 10 categories and 100 seeded products with real photography, keyword search, category filter, min/max price range, in-stock filter, and dynamic sorting.
- **Real-Time Graph Recommendations:** Three-tier Neo4j Cypher pipeline (`BOUGHT_TOGETHER` → collaborative filtering → same-category fallback) hydrated with live MongoDB prices and stock, with automatic fail-open fallback if Neo4j is unreachable.
- **1-to-1 Persistent Cart & Atomic Checkout:** Unique per-user cart (`ux_carts_userId`), conditional atomic stock decrements with compensating rollback on contention, immutable order receipts, and automatic Neo4j graph sync on checkout.
- **Order History & Profile Management:** Full order timeline (`Pending` → `Paid` → `Shipped` / `Cancelled`), customer cancellation for `Pending` orders (restoring stock), and full Profile CRUD (view, edit synced with MongoDB/Neo4j/cookie claims, change password, delete account).
- **Dark / Light Theme & UX Polish:** Flicker-free theme toggle persisted in `localStorage`, round profile avatar dropdown, unified confirmation modals for critical actions, and custom `403` / `404` / `500` error pages.

### Back-Office & Analytics Dashboard (`/Admin`)
- **Interactive Analytics Dashboard:** Filter by time range (`All time`, `90d`, `30d`, `7d`), order status, and category.
- **Executive KPI Cards:** Gross Revenue (with Average Order Value & units sold), Orders (with fulfillment progress bar), Catalog & Stock health, and Customers & sync status.
- **Theme-Aware Chart.js Visualizations:**
  - *Revenue & Order Activity* (combined line/bar chart with series switcher)
  - *Order Status Mix* (doughnut chart with itemized revenue legend)
  - *Category Breakdown* (horizontal bar chart toggleable between Revenue, Units Sold, and Stock)
- **Catalog, Order & Sync Operations:** Full CRUD for products (with live image preview) and categories, order status management, live MongoDB/Neo4j parity monitoring, and one-click `TriggerFullSync` batch reconciliation (`UNWIND`).

---

## Project Structure

```text
PolyglotShop/
├── Configuration/        # Strongly typed MongoDbSettings & Neo4jSettings
├── Controllers/          # Home, Account, Cart, Orders, Profile, Admin, Error
├── Data/                 # MongoDbContext (indexes/stats) & idempotent DatabaseSeeder
├── Logging/              # Thread-safe FileLoggerProvider (logs/app-sync.log)
├── Models/
│   ├── Mongo/            # User, Category, Product, Cart/CartItem, Order/OrderItem
│   └── Graph/            # Neo4j projection records & GraphStats
├── Repositories/         # MongoDB repository interfaces & implementations
├── Services/             # Auth, Cart, Order, GraphSync, Recommendation services
├── ViewComponents/       # CartBadgeViewComponent
├── ViewModels/           # Strongly typed MVC view models
├── Views/                # Razor views (Home, Account, Cart, Orders, Profile, Admin, Error, Shared)
├── wwwroot/              # site.css (Dark/Light tokens), site.js, static assets
├── appsettings.json      # Local MongoDB, Neo4j, and sync log settings
├── docker-compose.yml    # MongoDB + Neo4j container definitions
└── DOCS_ARCHITECTURE.md  # Detailed architecture & demo documentation
```

---

## Getting Started

### Prerequisites
- [.NET SDK](https://dotnet.microsoft.com/download)
- [Docker & Docker Compose](https://docs.docker.com/compose/)

### 1. Start MongoDB & Neo4j
```bash
docker compose up -d
```
Verify both containers are healthy:
```bash
docker compose ps
```

### 2. Run the Application
```bash
dotnet run
```
On first startup, `DatabaseSeeder` automatically creates MongoDB indexes, verifies Neo4j uniqueness constraints, seeds 10 categories, 100 products, demo accounts, and initial orders, and syncs everything into Neo4j.

### 3. Open in Browser
- **Storefront:** http://localhost:5080 (HTTPS: https://localhost:7080 with `dotnet run --launch-profile https`)
- **Admin Dashboard:** http://localhost:5080/Admin
- **Neo4j Browser (optional):** http://localhost:7474 (`neo4j` / `password123`)

### Seeded Test Accounts
*(Also available as one-click fill buttons on `/Account/Login`)*

| Role | Email | Password |
| :--- | :--- | :--- |
| **Admin** | `admin@shop.local` | `Admin123!` |
| **Customer** | `student@shop.local` | `Student123!` |

### Stopping the Project
Stop the web app with `Ctrl + C`, then shut down the containers:
```bash
docker compose down
```
*(Run `docker compose down -v` to remove database volumes and re-seed from scratch.)*

---

## Observability & Logs

All MongoDB operations, Neo4j sync events, Cypher recommendation queries, and HTTP errors are logged to both the console and `logs/app-sync.log`.
