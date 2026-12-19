# PolyglotShop — Architecture & Technical Documentation

**PolyglotShop** is an academic ASP.NET Core MVC (.NET 8) E-Commerce web application demonstrating **Polyglot Persistence**: combining **MongoDB** (document database, transactional source of truth) with **Neo4j** (property graph database, real-time recommendation engine) connected through an automatic, traceable synchronization layer (`IGraphSyncService`).

---

## 1. Why Polyglot Persistence?

Modern e-commerce workloads exhibit two fundamentally different data access patterns that rarely fit optimally into a single database engine:

| Concern | Access Pattern | Optimal Engine | Role in PolyglotShop |
| :--- | :--- | :--- | :--- |
| **Catalog, Users, Carts, Orders** | High-throughput CRUD on self-contained aggregates (`Cart` with embedded `CartItems`, `Order` with immutable `OrderItem` snapshots), atomic stock decrements, flexible product attributes. | **MongoDB** (Document Store) | **Source of Truth** — owns authoritative prices, inventory counts, user credentials, 1-to-1 shopping carts, and historical order receipts. |
| **Product Recommendations & Behavioral Analytics** | Multi-hop relationship traversals (*"products bought together with X"*, *"users who viewed/bought X also bought Y"*, *"products sharing category C"*), weighted co-occurrence edges. | **Neo4j** (Native Property Graph) | **Recommendation Engine** — stores lightweight entity projections (`mongoId`, `name`) and rich typed relationships (`BELONGS_TO`, `PURCHASED`, `BOUGHT_TOGETHER`, `VIEWED`). |

### Key Architectural Advantages
1. **Document Aggregates Without Expensive Joins (MongoDB):** Reading a user's `Cart` or an `Order` receipt fetches the entire aggregate in a single disk read because line items (`CartItem`, `OrderItem`) are embedded directly inside the parent document.
2. **Index-Free Adjacency for Multi-Hop Recommendations (Neo4j):** Finding co-purchased items or collaborative recommendations (`Product <- User -> Product`) traverses direct pointer edges in $O(\text{degree})$ time instead of performing costly self-joins or multi-stage aggregation pipelines across an entire `Orders` collection.
3. **Clear Ownership & Hydration Pattern:** Neo4j stores only the minimal attributes needed for graph traversal (`mongoId`, `name`, `categoryId`)—never duplicating volatile fields like `Price` or `Stock`. When recommendations are queried, Neo4j returns ranked `mongoId` values, which are immediately **hydrated** with live prices, stock, and active status from MongoDB.

```mermaid
flowchart LR
    Browser["Browser (Razor Views + Bootstrap 5)"] --> MVC["ASP.NET Core MVC (.NET 8)"]
    MVC --> Repos["MongoDB Repositories"]
    MVC --> Sync["IGraphSyncService"]
    MVC --> Rec["IRecommendationService"]

    Repos -->|"CRUD, Stock, Carts, Orders"| Mongo[("MongoDB\nSource of Truth")]
    Sync -->|"Auto Upsert Nodes & Edges\n(Seed, Product, View, Checkout)"| Neo4j[("Neo4j\nGraph Engine")]
    Rec -->|"1. Cypher Traversal -> Product IDs"| Neo4j
    Rec -->|"2. Hydrate Live Product Docs"| Mongo
    MVC -.->|"Structured Audit Trail"| Log["Console + logs/app-sync.log"]
```

---

## 2. Complete Data Schemas

### A. MongoDB Collections (`PolyglotShopDb`)

#### 1. `Users`
Stores authentication credentials (BCrypt hashed), profile details, and role authorization (`Customer` | `Admin`). Enforces a **unique index** on `email` (`ux_users_email`).

```json
{
  "_id": ObjectId("6758a1..."),
  "fullName": "Sam Student",
  "email": "student@shop.local",
  "passwordHash": "$2a$11$...",
  "role": "Customer",
  "createdAt": ISODate("2026-01-15T10:00:00Z")
}
```

#### 2. `Categories`
Product taxonomy documents.

```json
{
  "_id": ObjectId("6758a2..."),
  "name": "Laptops & Computing",
  "description": "High-performance ultrabooks, workstations, and portable computers."
}
```

#### 3. `Products`
Authoritative catalog and inventory documents. Indexed on `categoryId` (`ix_products_categoryId`). `price` uses `Decimal128` for exact monetary precision.

```json
{
  "_id": ObjectId("6758a3..."),
  "name": "DevBook Pro 14\" Ultrabook",
  "description": "Lightweight aluminum developer laptop...",
  "price": NumberDecimal("1299.00"),
  "stock": 18,
  "categoryId": ObjectId("6758a2..."),
  "imageUrl": "/images/products/laptop.svg",
  "isActive": true
}
```

#### 4. `Carts` (1-to-1 with `Users`)
Each user owns **exactly one** active cart enforced by a **unique index** on `userId` (`ux_carts_userId`). Line items are embedded as `CartItem` subdocuments.

```json
{
  "_id": ObjectId("6758a4..."),
  "userId": ObjectId("6758a1..."),
  "updatedAt": ISODate("2026-01-16T14:22:10Z"),
  "items": [
    {
      "productId": ObjectId("6758a3..."),
      "productName": "DevBook Pro 14\" Ultrabook",
      "unitPrice": NumberDecimal("1299.00"),
      "quantity": 1
    }
  ]
}
```

#### 5. `Orders`
Immutable checkout records with embedded `OrderItem` snapshot subdocuments (preserving historical price and name even if the product is later edited). Indexed on `{ userId: 1, orderDate: -1 }` (`ix_orders_userId_orderDate`).

```json
{
  "_id": ObjectId("6758a5..."),
  "userId": ObjectId("6758a1..."),
  "orderDate": ISODate("2026-01-16T14:25:00Z"),
  "status": "Pending",
  "totalAmount": NumberDecimal("1353.00"),
  "items": [
    {
      "productId": ObjectId("6758a3..."),
      "productName": "DevBook Pro 14\" Ultrabook",
      "unitPrice": NumberDecimal("1299.00"),
      "quantity": 1
    },
    {
      "productId": ObjectId("6758a6..."),
      "productName": "7-in-1 Aluminum USB-C Hub",
      "unitPrice": NumberDecimal("54.00"),
      "quantity": 1
    }
  ]
}
```

Allowed `status` values: `Pending`, `Paid`, `Shipped`, `Cancelled`.

---

### B. Neo4j Graph Schema (`neo4j` database)

#### Uniqueness Constraints (created automatically on startup)
```cypher
CREATE CONSTRAINT user_mongo_id IF NOT EXISTS FOR (u:User) REQUIRE u.mongoId IS UNIQUE;
CREATE CONSTRAINT product_mongo_id IF NOT EXISTS FOR (p:Product) REQUIRE p.mongoId IS UNIQUE;
CREATE CONSTRAINT category_mongo_id IF NOT EXISTS FOR (c:Category) REQUIRE c.mongoId IS UNIQUE;
```

#### Nodes
| Label | Properties | Source |
| :--- | :--- | :--- |
| `:User` | `mongoId`, `fullName`, `email` | `Users` collection |
| `:Product` | `mongoId`, `name`, `categoryId` | `Products` collection |
| `:Category` | `mongoId`, `name` | `Categories` collection |

#### Relationships
| Relationship | Properties | Semantics |
| :--- | :--- | :--- |
| `(:Product)-[:BELONGS_TO]->(:Category)` | *(none)* | Catalog taxonomy linkage; stale edge removed if Admin reassigns category. |
| `(:User)-[:PURCHASED]->(:Product)` | `totalQuantity`, `orderCount`, `lastPurchasedAt` | Aggregated purchase history incremented on every checkout. |
| `(:Product)-[:BOUGHT_TOGETHER]->(:Product)` | `weight` | Co-purchase strength incremented for every distinct product pair $(p_i, p_j)$ with $p_i < p_j$ in a multi-item order; queried undirected. |
| `(:User)-[:VIEWED]->(:Product)` | `viewCount`, `lastViewedAt` | Behavioral browsing signal incremented when a logged-in user opens Product Details. |

```mermaid
graph LR
    U((":User\nmongoId, fullName, email"))
    P1((":Product\nmongoId, name, categoryId"))
    P2((":Product\nmongoId, name, categoryId"))
    C((":Category\nmongoId, name"))

    U -->|"PURCHASED {totalQuantity, orderCount, lastPurchasedAt}"| P1
    U -->|"VIEWED {viewCount, lastViewedAt}"| P2
    P1 -->|"BOUGHT_TOGETHER {weight}"| P2
    P1 -->|"BELONGS_TO"| C
    P2 -->|"BELONGS_TO"| C
```

---

## 3. Automatic Synchronization Pipeline & Cypher Queries

Every write in MongoDB that affects graph topology automatically invokes `IGraphSyncService`, logging both the MongoDB operation and the corresponding Neo4j Cypher sync event to the console and `logs/app-sync.log`.

### Event 1: Startup Seeding (`DatabaseSeeder.SeedAndSyncAsync`)
1. Ensures MongoDB unique/lookup indexes (`ux_users_email`, `ux_carts_userId`, etc.).
2. Idempotently seeds 5 demo users (`admin@shop.local`, `student@shop.local`, `alex@shop.local`, `maya@shop.local`, `liam@shop.local`), **10 categories**, **100 varied tech products** (10 per category, including low-stock and out-of-stock items), and **18 multi-item historical orders** spanning every category.
3. Automatically triggers `IGraphSyncService.FullSyncFromMongoAsync()`, creating Neo4j uniqueness constraints and batch-syncing (`UNWIND`) all `:Category`, `:Product`, `:User` nodes and `BELONGS_TO`, `PURCHASED`, and `BOUGHT_TOGETHER` relationships.

### Event 2: Admin Product Create / Update (`SyncProductAsync`)
After saving the `Product` document in MongoDB, `AdminController` immediately calls `SyncProductAsync`:

```cypher
MERGE (p:Product {mongoId: $productId})
SET p.name = $productName,
    p.categoryId = $categoryId
WITH p
OPTIONAL MATCH (p)-[oldRel:BELONGS_TO]->(oldCat:Category)
WHERE oldCat.mongoId <> $categoryId
DELETE oldRel
WITH p
MERGE (c:Category {mongoId: $categoryId})
ON CREATE SET c.name = $categoryName
SET c.name = CASE WHEN $categoryName <> '' THEN $categoryName ELSE c.name END
MERGE (p)-[:BELONGS_TO]->(c)
```

### Event 3: Customer Views Product Details (`RecordProductViewAsync`)
When an authenticated user visits `/Home/Details/{id}`, `HomeController` records the view edge in Neo4j:

```cypher
MERGE (u:User {mongoId: $userId})
SET u.fullName = $fullName,
    u.email = $email
MERGE (p:Product {mongoId: $productId})
SET p.name = $productName,
    p.categoryId = $categoryId
MERGE (u)-[r:VIEWED]->(p)
SET r.viewCount = coalesce(r.viewCount, 0) + 1,
    r.lastViewedAt = datetime($viewedAt)
RETURN r.viewCount AS viewCount
```

### Event 4: Customer Checkout (`OrderService.CheckoutAsync` → `SyncOrderToGraphAsync`)
1. **Validate Stock (MongoDB):** Verifies every cart item is active and has `Stock >= Quantity`.
2. **Atomic Stock Decrement (MongoDB):** Uses conditional `UpdateOneAsync` (`Stock >= Quantity`, `$inc: { stock: -qty }`) with compensating rollback if any item fails.
3. **Create Order & Clear Cart (MongoDB):** Inserts the `Order` snapshot document and empties `Cart.Items`.
4. **Graph Sync (Neo4j):** Runs two parameterized Cypher statements inside a single write transaction:

```cypher
-- 1. Upsert User, Products, and PURCHASED edges
MERGE (u:User {mongoId: $userId})
SET u.fullName = CASE WHEN $fullName <> '' THEN $fullName ELSE coalesce(u.fullName, '') END,
    u.email = CASE WHEN $email <> '' THEN $email ELSE coalesce(u.email, '') END
WITH u
UNWIND $items AS item
MERGE (p:Product {mongoId: item.productId})
SET p.name = item.productName,
    p.categoryId = CASE WHEN item.categoryId <> '' THEN item.categoryId ELSE coalesce(p.categoryId, '') END
MERGE (u)-[r:PURCHASED]->(p)
SET r.totalQuantity = coalesce(r.totalQuantity, 0) + item.quantity,
    r.orderCount = coalesce(r.orderCount, 0) + 1,
    r.lastPurchasedAt = datetime($orderDate)
```

```cypher
-- 2. For orders with >= 2 distinct products, increment canonical BOUGHT_TOGETHER pairs (p1 < p2)
UNWIND $pairs AS pair
MATCH (a:Product {mongoId: pair.p1})
MATCH (b:Product {mongoId: pair.p2})
MERGE (a)-[bt:BOUGHT_TOGETHER]->(b)
SET bt.weight = coalesce(bt.weight, 0) + 1
```

---

### Recommendation Engine Cypher Queries (`RecommendationService`)

When rendering **Recommended For You / Frequently Bought Together** on `/Home/Details/{id}`, `RecommendationService` executes up to three ranked Cypher queries in priority order, deduplicates results, and hydrates full product documents from MongoDB:

#### Tier 1 — Frequently Bought Together (`BOUGHT_TOGETHER`)
```cypher
MATCH (p:Product {mongoId: $productId})-[r:BOUGHT_TOGETHER]-(rec:Product)
WHERE rec.mongoId <> $productId
RETURN rec.mongoId AS productId, r.weight AS score, 'Frequently Bought Together' AS reason
ORDER BY r.weight DESC
LIMIT $limit
```

#### Tier 2 — Collaborative Filtering (`PURCHASED|VIEWED` → `PURCHASED`)
```cypher
MATCH (target:Product {mongoId: $productId})<-[:PURCHASED|VIEWED]-(other:User)-[rel:PURCHASED]->(rec:Product)
WHERE rec.mongoId <> $productId
  AND NOT rec.mongoId IN $excludeIds
  AND ($userId IS NULL OR other.mongoId <> $userId)
RETURN rec.mongoId AS productId,
       sum(coalesce(rel.orderCount, 1)) AS score,
       'Customers Also Bought' AS reason
ORDER BY score DESC
LIMIT $limit
```

#### Tier 3 — Same-Category Graph Traversal (+ MongoDB Fallback)
```cypher
MATCH (p:Product {mongoId: $productId})-[:BELONGS_TO]->(c:Category)<-[:BELONGS_TO]-(rec:Product)
WHERE rec.mongoId <> $productId
  AND NOT rec.mongoId IN $excludeIds
RETURN rec.mongoId AS productId,
       1 AS score,
       'More in ' + c.name AS reason
LIMIT $limit
```

If Neo4j has no matching graph edges yet (for example, a newly created product in a new category) or is temporarily offline, `RecommendationService` gracefully falls back to MongoDB's `Products` collection filtered by the same `CategoryId`.

---

## 4. How to Run & Academic Demo Script

### Prerequisites
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- [Docker & Docker Compose](https://docs.docker.com/compose/)

### Step 1: Start MongoDB and Neo4j
From the project root directory:
```bash
docker-compose up -d
```
Wait ~15 seconds for Neo4j to finish initializing. You can verify container health with:
```bash
docker-compose ps
```
- **MongoDB:** `mongodb://localhost:27017` (Database: `PolyglotShopDb`)
- **Neo4j Browser:** `http://localhost:7474` (Username: `neo4j`, Password: `password123`)
- **Neo4j Bolt URI:** `bolt://localhost:7687`

### Step 2: Run the ASP.NET Core MVC Application
```bash
dotnet run
```
Open your browser at `http://localhost:5080`.

On first launch, `DatabaseSeeder` automatically populates MongoDB and syncs all nodes and relationships into Neo4j. Check the console output or `logs/app-sync.log` to observe every step.

### Seeded Accounts
| Role | Email | Password |
| :--- | :--- | :--- |
| **Admin** | `admin@shop.local` | `Admin123!` |
| **Customer** | `student@shop.local` | `Student123!` |
| **Customer (Peer)** | `alex@shop.local` | `Student123!` |

---

### Step-by-Step Live Demo Script (For Academic Presentation)

1. **Inspect Live Polyglot Metrics (Admin Dashboard)**
   - Open `/Account/Login` and click the **Admin** demo preset (`admin@shop.local` / `Admin123!`) to sign in.
   - Open **Admin** (`/Admin`) from the sticky top navbar.
   - Point out the **Graph & Sync Status** card comparing MongoDB document counts (`Users`, `Categories`, `Products`, `Carts`, `Orders`) directly against Neo4j node counts (`:User`, `:Category`, `:Product`), relationship counts (`BELONGS_TO`, `PURCHASED`, `BOUGHT_TOGETHER`, `VIEWED`), and the live **In Sync** badge.

2. **Demonstrate Admin Product Creation → Auto Graph Sync**
   - Switch to the **Products** tab in the Admin sub-navigation and click **New Product**.
   - Create a product (e.g., *"USB-C GaN 100W Charger"* under *Accessories & Peripherals*) — the live image preview card updates as you enter `ImageUrl`.
   - Immediately open `logs/app-sync.log` (or the terminal) to show:
     - `[MongoDB] Inserted Product ...`
     - `[Neo4j Sync] Upserted (:Product ...)-[:BELONGS_TO]->(:Category ...)`
   - Return to **Overview & Graph Sync** to see both MongoDB `Products` and Neo4j `:Product` + `BELONGS_TO` increment by 1.

3. **Demonstrate Behavioral Tracking (`VIEWED`) & Recommendations**
   - Log out and log in as Customer `student@shop.local` / `Student123!`.
   - Click on **DevBook Pro 14" Ultrabook** (`/Home/Details/{id}`).
   - Observe the **Recommended / Frequently Bought Together** cards showing the **Graph-Based Recommendations** badge, Neo4j co-purchase weights (`w=2` for *7-in-1 Aluminum USB-C Hub*), and live MongoDB prices/stock.
   - Check `logs/app-sync.log` to show the `VIEWED` edge increment and exact Cypher recommendation query executed.

4. **Demonstrate Multi-Item Checkout → Real-Time `PURCHASED` & `BOUGHT_TOGETHER` Creation**
   - Add **Compact Mini-PC Workstation** and **USB-C GaN 100W Charger** (the newly created product) to the Cart.
   - Open **Cart** (`/Cart`) and click **Checkout** in the sticky Order Summary card.
   - Verify:
     1. MongoDB created the immutable `Order`, decremented `Product.Stock`, and cleared the 1-to-1 `Cart`.
     2. `logs/app-sync.log` shows `[Neo4j Sync] Synced Order ... upserted 2 PURCHASED edges and incremented 1 BOUGHT_TOGETHER pairs.`
   - Now open **Compact Mini-PC Workstation**'s details page: **USB-C GaN 100W Charger** immediately appears as **"Frequently Bought Together (w=1)"**!

5. **Visualize the Live Graph in Neo4j Browser**
   - Open `http://localhost:7474` and sign in (`neo4j` / `password123`).
   - Run:
     ```cypher
     MATCH (n)-[r]->(m)
     RETURN n, r, m
     LIMIT 60
     ```
   - Showcase the live visual graph of `:User`, `:Product`, and `:Category` nodes connected by `BELONGS_TO`, `VIEWED`, `PURCHASED`, and `BOUGHT_TOGETHER` edges!
