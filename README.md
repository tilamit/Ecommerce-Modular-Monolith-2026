# ShopHub

A .NET 10 **modular monolith** e-commerce application with a React 19 single-page frontend. One process, one deployable, one SQL Server database, split into four modules whose boundaries are enforced by the compiler and by tests rather than by convention.

A solution with folders named "Modules" that freely reference each other is a layered monolith with extra steps. In ShopHub a module can only be reached through its `Contracts` project, every `DbContext` is `internal` to its own module and owns its own database schema and 52 architecture tests fail the build the moment any of that stops being true. The frontend applies the same rule to its feature folders.

```
   Identity            Catalog             Ordering            Auditing
   schema: identity    schema: catalog     schema: ordering    schema: audit
       |                   |                   |                   |
       +------ reachable only through Contracts projects and events ------+
                                   |
                          ShopHub.Api (the host)
                                   |
                        React SPA (Frontend/)
```

---

## Contents

- [What the application does](#what-the-application-does)
- [Screenshots](#screenshots)
- [How the features work](#how-the-features-work)
  - [Sign-in and sessions](#sign-in-and-sessions)
  - [Roles, permissions and menus](#roles-permissions-and-menus)
  - [Access management](#access-management)
  - [User and role management](#user-and-role-management)
  - [Admin dashboard](#admin-dashboard)
  - [Customer dashboard](#customer-dashboard)
  - [Storefront and search](#storefront-and-search)
  - [Cart](#cart)
  - [Checkout](#checkout)
  - [Orders and cancellation](#orders-and-cancellation)
  - [Catalog administration](#catalog-administration)
  - [Offers](#offers)
  - [Deleting records](#deleting-records)
  - [Audit trail](#audit-trail)
  - [AI assistant](#ai-assistant)
- [Why a modular monolith](#why-a-modular-monolith)
- [Modular monolith vs microservices](#modular-monolith-vs-microservices)
- [Backend architecture](#backend-architecture)
  - [The four modules](#the-four-modules)
  - [Anatomy of a module](#anatomy-of-a-module)
  - [Which files follow the pattern](#which-files-follow-the-pattern)
  - [How the host composes modules](#how-the-host-composes-modules)
  - [Talking across modules](#talking-across-modules)
  - [Data ownership](#data-ownership)
  - [Cross-module reads](#cross-module-reads)
  - [The shared projects](#the-shared-projects)
  - [How the boundaries are enforced](#how-the-boundaries-are-enforced)
  - [Request lifecycle](#request-lifecycle)
  - [Backend conventions](#backend-conventions)
- [Frontend architecture](#frontend-architecture)
- [HTTPS end to end](#https-end-to-end)
  - [Both ends run on TLS](#both-ends-run-on-tls)
  - [How the frontend gets a certificate](#how-the-frontend-gets-a-certificate)
  - [Why the proxy still sets `secure: false`](#why-the-proxy-still-sets-secure-false)
  - [What TLS buys on the backend](#what-tls-buys-on-the-backend)
  - [If the certificate is missing](#if-the-certificate-is-missing)
- [Tech stack](#tech-stack)
- [Getting started](#getting-started)
- [Repository layout](#repository-layout)
- [Testing](#testing)
- [API surface](#api-surface)
- [Adding a fifth module](#adding-a-fifth-module)

---

## What the application does

**Storefront.** Anonymous product browsing with category, price and stock filters. Every
filter lives in the URL query string, so a filtered view survives a refresh, a share and the
back button. Search has a debounced typeahead that cancels superseded requests.

**Cart and checkout.** A guest cart is kept in `localStorage` and holds only product ids and
quantities, never prices. Every cart render and every checkout re-prices on the server. When
a guest signs in, the local cart is merged into their server cart through an idempotent
request. Guest checkout is supported. A guest order is never attached to an account after the
fact: if that email later registers, a `UserRegistered` event links the guest profile to the
new user without rewriting historical orders.

**Customer account.** Personal dashboard, purchase history with date filters, order detail
and cancellation while an order is still `Pending` or `Confirmed`.

**Administration.** A dashboard that spans all four modules, user management with role
assignment, product, category and offer management with image upload, order management, the
audit trail and access management, where an admin grants permissions and menu items to a role.
Every delete is a soft delete.

**Audit trail.** Every create, update and delete in every module, every change to roles,
permissions and menus, every sign-in and every record opened by a signed-in user is recorded
with its old and new values. Entries are queued and bulk-inserted by a background service, so
auditing never sits on the request path. The table is append-only: no update endpoint, no
delete endpoint and no admin override.

**API reference.** Generated by the first-party `Microsoft.AspNetCore.OpenApi` package with
Scalar as the UI, at `https://localhost:7003/scalar/v1` in Development.

---

## Screenshots

Captured against the seeded Development data. The files live in
[`assets/screenshots/`](assets/screenshots).

### Storefront

Anonymous browsing: the product grid with the category, price and stock filters and a
product page. Every filter is in the URL, so the view in the first image is shareable as it
stands.

| | |
|---|---|
| ![Storefront product grid with the filter rail expanded](assets/screenshots/storefront.png) | ![Product detail page](assets/screenshots/product-detail.png) |
| Storefront and filters | Product detail |

### Cart and checkout

The guest cart holds ids and quantities only; both screens re-price on the server.

| | |
|---|---|
| ![Cart with several line items](assets/screenshots/cart.png) | ![Checkout with the order summary](assets/screenshots/checkout.png) |
| Cart | Checkout |

### Customer account

| | |
|---|---|
| ![Customer dashboard with recent orders](assets/screenshots/customer-dashboard.png) | ![Purchase history with date filters](assets/screenshots/purchase-history.png) |
| Customer dashboard with recent orders | Purchase history with date filters |

### Admin dashboard and charts

| | |
|---|---|
| ![Admin dashboard with revenue and order charts](assets/screenshots/admin-dashboard.png) | ![Offer details](assets/screenshots/offers.png) |
| Admin dashboard with revenue and order charts | Offer details |

### Catalog administration

Product and category management with multi-file image upload. Every list here is paged, the
admin screens included.

| | |
|---|---|
| ![Admin product list](assets/screenshots/admin-products.png) | ![Product form with image upload](assets/screenshots/admin-product-form.png) |
| Products | Create and edit |

### Access management

Permissions and menu items are granted to a **role**, never to a role name checked in code,
so adding or changing a role is a data change rather than a deploy. The sidebar a user sees
is whatever `/api/v1/auth/me` returns for them.

| | |
|---|---|
| ![Access management: permissions and menus per role](assets/screenshots/access-management.png) | ![User management with role assignment](assets/screenshots/admin-users.png) |
| Permissions and menus per role | Users and role assignment |

### Audit trail

Every create, update and delete, with old and new values, expanded under the row it belongs
to. Append-only: there is no update endpoint and no delete endpoint.

![Audit trail with an entry expanded](assets/screenshots/audit-trail.png)

### AI assistant chat

The **AI Assistant** menu item and a chat in progress. Each answer is built from live store
data through read-only tools and shows how long it took and which tools it came from. The
thread is kept for the browser session, so follow-up questions build on earlier ones.

![AI assistant chat with the admin sidebar, a question about revenue by category and a follow-up about the top products in each category](assets/screenshots/ai-assistant.png)

### API reference

Scalar over the first-party OpenAPI document, Development only.

![Scalar API reference](assets/screenshots/api-reference.png)

---

## How the features work

### Sign-in and sessions

1. `POST /api/v1/auth/login` checks the password and returns a **15 minute access token** in
   the response body. A **7 day refresh token** is set as an `HttpOnly` cookie that JavaScript
   cannot read.
2. The SPA keeps the access token in memory only, then calls `GET /api/v1/auth/me` to load
   the user's profile, permissions and sidebar menu.
3. Shortly before the access token expires, the SPA calls `POST /api/v1/auth/refresh`. The
   server rotates the refresh token: the old one is revoked and a new one is issued. If an
   already-rotated token is ever presented again, the whole token family is revoked and every
   session that came from that sign-in ends.
4. On a page reload the in-memory token is gone, so the SPA silently calls `/refresh` once
   with the cookie to restore the session.

Protection built into sign-in:

| Rule | Behaviour |
|---|---|
| Wrong password or unknown email | Same response and the same time taken, so an attacker cannot tell which emails exist |
| 5 failed attempts | The account is locked for 15 minutes |
| Rate limit | Login, register and refresh allow 5 requests per minute per IP address |
| Device cap | At most 5 active sessions per user; signing in on a sixth device revokes the oldest |
| Absolute limit | A session cannot be kept alive by refreshing for more than 30 days |
| Signing out | Revokes the refresh token on the server and clears the session in the browser |

### Roles, permissions and menus

Access is built from three pieces of data, all stored in the `identity` schema:

| Piece | Decides | Checked by |
|---|---|---|
| **Role** | Which permissions and menus a group of users gets | - |
| **Permission** | What the user is **allowed to do** | Every API endpoint and the SPA route guards |
| **Menu item** | What the user **sees in the sidebar** | The sidebar only |

A user holds one or more roles and their effective permissions are the union of those roles'
permissions. Endpoints never check a role name - they check a permission such as
`catalog.products.write` - so adding a role is a data change through the roles API rather
than a code change or a deploy.

The two seeded roles:

| Role | Permissions | Menus |
|---|---|---|
| **Admin** | All 19 permissions | All 11 menu items |
| **Customer** | `catalog.products.read`, `catalog.categories.read`, `catalog.offers.read`, `orders.read.own`, `cart.own`, `checkout.own`, `dashboard.own` | My Dashboard, Purchase History, My Profile |

All 19 permissions:

| Group | Permissions |
|---|---|
| Catalog | `catalog.products.read`, `catalog.products.write`, `catalog.categories.read`, `catalog.categories.write`, `catalog.offers.read`, `catalog.offers.write` |
| Identity | `identity.users.read`, `identity.users.manage`, `identity.roles.read`, `identity.roles.manage`, `identity.access.manage` |
| Ordering | `orders.read.all`, `orders.read.own`, `orders.manage`, `cart.own`, `checkout.own` |
| Auditing | `audit.read` |
| Dashboards | `dashboard.admin`, `dashboard.own` |

**Menus and permissions are deliberately independent.** A menu item is a link and nothing
more. Showing a link never grants access and hiding a link never removes it. Access is decided
by permissions alone, at three layers:

1. **The sidebar** shows exactly the menu items granted to the user's roles.
2. **Route guards in the SPA** keep a user out of a whole area they cannot use. The
   administration area (`/admin/*`) requires `dashboard.admin` or `identity.users.read`;
   anyone else is sent to a "You do not have access to that page" screen. Inside a page,
   buttons such as **New product** only appear with the matching write permission.
3. **The API** checks the permission on every request and answers `403` when it is missing.
   This is the real security boundary. The first two layers only save the user from clicking
   into something that would fail anyway.

### Access management

**Administration > Access Management** (`/admin/access`) edits both grants for a role side by
side: permissions on the left, menu visibility on the right. Choose a role, tick or untick
boxes and press **Save changes**.

- The API applies the change **immediately**. The server-side permission and menu caches
  are cleared on save, so the very next request from an affected user is checked against the
  new permissions.
- The affected user's **browser** picks up the new sidebar and the new permission list the
  next time they sign in or reload the page.
- Using the screen needs `identity.roles.read` to list roles and permissions and
  `identity.access.manage` to load the menu tree and to save.

**Example: a menu granted without its permissions.** Suppose an admin ticks the
**Access Management** menu for the **Customer** role but leaves **Admin dashboard**
(`dashboard.admin`) and the other admin permissions unticked. This should never be done on
purpose, but it shows how the layers behave:

1. After signing in again, a customer sees an **Access Management** link in their sidebar
   under an "Administration" heading, next to their usual "Your account" links, because the
   menu item was granted.
2. Clicking it opens `/admin/access`. The route guard finds neither `dashboard.admin` nor
   `identity.users.read` in the customer's permissions and redirects to the
   "You do not have access to that page" screen.
3. Calling the API directly does not help either: `GET /api/v1/menus` and
   `PUT /api/v1/roles/{id}/permissions` answer `403` because the customer lacks
   `identity.access.manage`.

The customer can see the link but cannot use any part of the screen or change any
permission. Other combinations behave the same way:

| Menu ticked | Permissions ticked | Result |
|---|---|---|
| Access Management | none of the admin permissions | Link visible, page redirects to the access-denied screen, API answers `403` |
| Access Management | `dashboard.admin` only | The admin area opens, but the page cannot load roles, permissions or menus (`403`) and shows an error with **Try again**; saving is refused |
| Access Management | `dashboard.admin`, `identity.roles.read`, `identity.access.manage` | The page works fully |
| not ticked | `dashboard.admin`, `identity.roles.read`, `identity.access.manage` | No sidebar link, but typing `/admin/access` in the address bar opens a fully working page |

The last row is the reason permissions and menus are separate: hiding a menu is presentation.
To take access away, untick the **permission**.

### User and role management

**Administration > Users** (`/admin/users`, needs `identity.users.read`) lists users with
search, sorting and paging. With `identity.users.manage` each row has **Change role** and
**Activate / Deactivate** buttons and the toolbar has a **Change role** button.

**Changing a user's role**

1. Open **Change role** from a user's row, which preselects that user or from the toolbar.
2. Choose the **User** from a dropdown that names every user by full name and email, for
   example `Grace Hopper (grace@example.com)`. The search box above it narrows the list by
   name or email.
3. Choose the **Role** from a dropdown of every role that exists. The user's current role is
   preselected and shown under the dropdown.
4. Press **Save role**. The user's roles are replaced by the chosen role.

The new permissions apply to the user's very next request. Their sidebar and buttons follow on
their next sign-in or page reload. The change is recorded in the audit trail with the role
names before and after. A user can hold several roles through the API
(`PUT /api/v1/users/{id}/roles`); the screen assigns one.

- **Deactivating** a user revokes all their refresh tokens and clears their cached
  permissions. They cannot sign in or refresh again and their current access token stops
  working when it expires, within 15 minutes at most.
- **Creating, editing and deleting** users is available through the API with
  `identity.users.manage`: `POST /api/v1/users`, `PUT /api/v1/users/{id}` and
  `DELETE /api/v1/users/{id}`. Deleting is a soft delete.
- Any signed-in user can view and update their own first name, last name and phone number
  under **Your account > My Profile**. Opening the page and saving it are both recorded in the
  audit trail.

**Roles** are managed through `/api/v1/roles` (`identity.roles.read` to list,
`identity.roles.manage` to create, rename and delete). Role names are unique, the seeded
system roles cannot be deleted and a role that is still assigned to users is refused with
`409` until those users are moved to another role.

### Admin dashboard

**Administration > Dashboard** (`/admin/dashboard`, needs `dashboard.admin`) is one API call,
`GET /api/v1/dashboard/admin`, which returns:

| Area | Contents | Source module |
|---|---|---|
| Counts | Active and inactive users | Identity |
| Counts | Active and inactive products, active categories | Catalog |
| Counts | Orders and revenue in the last 30 days | Ordering |
| Charts | Users registered per day | Identity |
| Charts | Orders per day and revenue per day | Ordering |
| Charts | Top products by revenue | Ordering |
| Recent activity | Latest audit entries: who did what, in which module and on which screen | Auditing |

The service behind it lives in the API host and asks each module through its `Contracts`
interface, then stitches the answers together. Every day in a chart's window is present, so
a day with no orders is drawn as zero instead of the line jumping straight over it.

### Customer dashboard

**Your account > My Dashboard** (`/account/dashboard`, needs `dashboard.own`) calls
`GET /api/v1/dashboard/customer`:

- Total orders and total spent, plus orders and spend in the last 30 days.
- Number of orders still pending.
- Spend per day and orders per day charts.
- The most recent orders with their status, total and item count.

The endpoint takes no user id. The server reads the caller's id from the access token, so a
customer can only ever see their own numbers.

### Storefront and search

- The home page lists active products with paging, sorting and filters for category, price
  range and stock. Every filter is kept in the URL, so a filtered page can be bookmarked,
  shared and restored with the back button.
- **Search** suggests up to 10 products as the user types. Requests are debounced and a
  newer keystroke cancels the older request. It matches the start of product names, which lets
  SQL Server use the name index instead of scanning the table.
- **New arrivals** shows products added in the last 30 days.
- Anonymous visitors never see inactive products. Anonymous product and category responses
  are cached and the cache is cleared by any admin write.

### Cart

The cart works differently for guests and signed-in users:

| | Guest | Signed in |
|---|---|---|
| Stored in | The browser (`localStorage`) | The `ordering.Carts` table |
| Holds | Product ids and quantities only | Product ids and quantities |
| Expires | 1 hour after the last change, swept every 60 seconds | Does not expire |
| Prices | Fetched from the server on every render | Fetched from the server on every render |
| Needs | Nothing | `cart.own` |

- Prices are never stored in the browser or trusted from it. Changing a price in
  `localStorage` has no effect because the server prices every line from the catalog.
- **When a guest signs in**, the local cart is merged into their server cart. Quantities of
  the same product are added together, each line is clamped to the stock available, inactive
  or deleted products are dropped and reported back and the local cart is cleared once the
  merge succeeds. The merge request carries a token, so a retry within 5 minutes cannot add the
  items twice.
- A line whose quantity was reduced to match stock is flagged so the page can explain why.

### Checkout

1. **Re-price.** The server prices every line again from the catalog. If a product has been
   deleted, deactivated or has too little stock, the checkout is refused with `409` and a
   reason for each affected line. Nothing is silently removed and the customer never pays a
   total they did not see.
2. **Reserve stock.** Ordering asks Catalog to reserve all lines through
   `ICatalogModuleApi`. The reservation is all-or-nothing: either every line is reserved or
   none is.
3. **Create the order.** Product names, SKUs, unit prices and the shipping address are copied
   onto the order, so it stays correct if the product is renamed or repriced later. The order
   gets a unique number such as `ORD-20260823-000147` and starts as `Pending`.
4. **Payment.** The chosen method (cash on delivery, card or bank transfer) is recorded. No
   payment gateway is connected yet. The step still exists, so a declined payment would
   release the reserved stock.
5. **Finish.** The signed-in user's cart is marked as converted, an `OrderPlaced` event is
   published after the database commit and the confirmation page shows the order number.

**Guest checkout** (`POST /api/v1/checkout/guest`, no sign-in) sends the cart lines with the
order and saves the guest's name, email, phone and address as a guest profile keyed on email.
If that email already belongs to an account, the confirmation page suggests signing in, but
the order is **not** linked to the account: the guest's email was never verified, so linking
would let anyone attach orders to someone else's account. If the guest registers later, a
`UserRegistered` event links the guest profile to the new account.

Signed-in checkout needs `checkout.own`.

### Orders and cancellation

Every order moves through a fixed set of statuses. The rules live on the `Order` entity, so
the admin screen and the customer's cancel button obey the same table:

```
Pending -> Confirmed -> Processing -> Shipped -> Delivered -> Refunded
   |           |            |
   +-----------+------------+-------> Cancelled
```

| Who | Can do | Needs |
|---|---|---|
| Customer | View their own orders with date filters and open the detail page | `orders.read.own` |
| Customer | Cancel their own order while it is `Pending` or `Confirmed` | `orders.read.own` |
| Admin | View every order | `orders.read.all` |
| Admin | Move an order to any status the table allows, including cancelling up to `Processing` | `orders.manage` |

- Every change writes a status history row with who made it, when and why.
- Cancelling releases the reserved stock back to the catalog.
- A move the table does not allow, such as `Delivered` back to `Pending`, is refused.
- The customer endpoints never take a user id. The server filters by the signed-in user, so
  requesting another customer's order id returns "not found".

### Catalog administration

**Administration > Products** and **Categories** list every row, including inactive ones.
The **New**, **Edit** and **Delete** buttons appear only with `catalog.products.write` or
`catalog.categories.write`. **Edit** loads the record fresh from the API, so the form always
shows what is stored and opening it is recorded in the audit trail as a read.

- **Products** have a name, slug, SKU, short and long description, price and optional
  compare-at price with a currency, stock, category, a featured flag and images. Deactivating
  a product hides it from the storefront. Deleting is a soft delete.
- **Images** can be uploaded (several at once) or added as external addresses and one image
  is marked as primary. Uploaded files are stored by the API in a `ProductImages` folder under
  generated file names and served back through the API.
- **Categories** form a tree (the seed data uses two levels). A category cannot be moved
  under itself or under one of its own descendants. Deleting a category that still holds
  products is refused with `409` unless another category is chosen to receive them.
- Stock can never go negative: a reservation larger than the stock is refused rather than
  reduced.

### Offers

**Administration > Offers** (`/admin/offers`, needs `catalog.offers.read`) lists the discount
offers with their code, name, discount, validity window, how many times each was used and
whether it can currently be redeemed. With `catalog.offers.write` the screen has
**New offer**, **Edit** and **Delete**.

| Field | Rules |
|---|---|
| Code | Required, unique among offers that are not deleted, stored in capitals |
| Name | Required |
| Discount type and value | A percentage up to 100 or a fixed amount, always above zero |
| Starts and Ends | Dates; the offer runs from the start of the first day to the end of the last day in the administrator's time zone |
| Minimum order amount | Optional |
| Maximum redemptions | Optional; blank means no limit |
| Active | Shown when editing; an inactive offer cannot be redeemed |

The discount maths lives on the `Offer` entity and a fixed discount can never push a total
below zero. An offer code entered at checkout is recorded on the order. Discounts, tax and
shipping are computed in one method, `Order.ApplyTotals`, which currently applies zero for
all three.

### Deleting records

Every delete in the application is a **soft delete**: products, categories, offers and users.
The row is kept with `IsDeleted` set and `DeletedUtc` stamped, while a global EF Core query
filter hides it from every screen, list, lookup and storefront page.

- Orders, the audit trail and anything else that points at the record keep a valid reference.
- Unique values are unique among live records only, so a deleted product's SKU, a deleted
  offer's code or a deleted user's email can be used again.
- A soft delete is recorded in the audit trail as a **Delete**, not as an update.
- The development seed data counts deleted rows as existing, so a seeded record that was
  deleted stays deleted when the API restarts.
- A category that still holds products cannot be deleted until they are moved elsewhere.

Roles are the exception. They are removed through the API only, only when no user holds them
and the seeded system roles can never be removed.

### Audit trail

**Administration > Audit Trails** (`/admin/audit-trails`, needs `audit.read`) is the complete,
append-only record of what happened in the application: who did what, to which record, from
which screen and what the values were before and after.

#### What is recorded

| Area | Action | Recorded when | Values stored |
|---|---|---|---|
| Products | `Insert` | A product is created | Every column |
| Products | `Read` | A signed-in user opens a product, from the storefront or the edit form | None |
| Products | `Update` | A product is edited, activated or deactivated | Changed columns, old and new |
| Products | `Update` (Images) | The product's image list changes | Whole list before and after, primary image marked |
| Products | `Delete` | A product is deleted | `IsDeleted` and `DeletedUtc` |
| Categories | `Insert`, `Read`, `Update`, `Delete` | Created, opened for editing, edited, deleted | As for products |
| Offers | `Insert`, `Read`, `Update`, `Delete` | Created, opened for editing, edited, deleted | As for products |
| Offers | `Update` (Products) | The products an offer is limited to change | Product names before and after |
| Profile | `Read` | A user opens **My Profile** | None |
| Profile | `Update` | A user saves **My Profile** | Changed fields, old and new |
| Users | `Insert`, `Update`, `Delete` | Created, edited, activated or deactivated, deleted | Changed columns, never the password hash |
| Users | `PermissionChange` (Roles) | A user's roles change, including at creation | Role names before and after, with the user's name and email |
| Roles | `PermissionChange` (Permissions) | A role's permissions are saved on the access page | Permission codes before and after |
| Roles | `PermissionChange` (Menus) | A role's menus are saved on the access page | Visible menu titles before and after |
| Roles | `Insert`, `Update`, `Delete` | Created, renamed, deactivated, deleted | Changed columns |
| Orders | `Insert`, `Update` | An order is placed, its status changes | Changed columns |
| Sign-in | `Login`, `LoginFailed`, `Logout` | Every sign-in attempt and sign-out | The user or attempted identity |

**Reads** are recorded when a signed-in user opens a single record. Lists, searches and
dashboards are not recorded as reads. Anonymous storefront browsing is not recorded because
there is no user to attribute it to. A request the browser abandons before the answer arrives
is not recorded either, so a record opened once appears once.

**List changes** - a user's roles, a role's permissions or menus, a product's images and an
offer's products - are stored in link or child rows. Each save that changes one of these lists
writes a single entry holding the complete list before and after, named by something a reader
recognises: the role name, the user's name and email, the product name or the offer code. A
save that leaves the list as it was writes nothing.

#### What every entry holds

| Field | Contents |
|---|---|
| When | UTC timestamp, shown in the viewer's time zone |
| Action | `Insert`, `Read`, `Update`, `Delete`, `PermissionChange`, `Login`, `LoginFailed`, `Logout` |
| Module and entity | The owning module (`identity`, `catalog`, `ordering`, `audit`), the entity type and its id |
| User | Id, name and roles of whoever acted, copied at the time so the entry survives a rename or delete |
| Screen | The SPA route the action came from, sent in the `X-Client-Page` header |
| Request | HTTP method, path, IP address, browser and correlation id |
| Values | Changed column names with their old and new values |

#### Using the screen

- Filter by **Action**, **Module** and **User**. The user dropdown names every user by full
  name and email and has its own search box. The API also filters by text, entity, screen and
  date range.
- **View** opens the detail directly under its row: the request details and a **Before** and
  **After** table. Lists are shown one item per line; on the Before side removed items are
  struck through and on the After side added items are highlighted.
- The trail is keyset-paginated with **Previous** and **Next**, so it stays fast however large
  it grows.

#### Guarantees

- **Append-only.** There is no endpoint to edit or delete an entry, not even for an admin.
- **Secrets never reach it.** Properties marked `[NoAudit]`, such as password hashes and token
  hashes, are skipped when values are captured.
- **It never slows or breaks a request.** Changes are captured by a `SaveChanges`
  interceptor on every module's `DbContext`, queued in memory and written in batches by a
  background service. A failure to write an entry is logged and cannot roll back the business
  change.
- **Only committed changes are recorded.** Entries are queued after a save succeeds; a failed
  save records nothing.

### AI assistant

![AI assistant chat with the admin sidebar](assets/screenshots/ai-assistant.png)

**AI Assistant** in the admin sidebar opens a chat where an administrator asks questions in
plain English, such as "which products are running low on stock", "show me order SH-1042" or
"how much revenue did we make last month" and gets an answer built from live store data.

#### How an answer is built

The model never sees SQL, a table or a connection string. It is given a short list of tools,
each one a read-only call to a module's `Contracts` interface and decides which to call:

| Tool | Answers | Source |
|---|---|---|
| Store overview | Product, category and user counts, last 30 days of sales | Catalog, Identity, Ordering |
| Products | Price, stock and category by name, SKU or category | Catalog |
| Inventory stock | Active products at or below a stock threshold, emptiest first | Catalog |
| Categories | Every category with its product counts | Catalog |
| Order details | One order by number, with its lines and customer | Ordering, Identity |
| Recent orders | Newest orders across all customers, optionally by status | Ordering, Identity |
| Sales | Orders, revenue and top products between two dates | Ordering |
| Customer | A customer by email with their order totals and recent orders | Identity, Ordering |
| Top customers | Registered customers ranked by spend or by number of orders, with units, average order value, first and last order and average days between orders | Ordering, Identity |
| Customer purchases | Every product one customer bought, with units, amount and how many orders it was in | Ordering, Identity |
| Customer segments | One-time, repeat and frequent (5+ orders) buyers, repeat rate, average orders and spend per customer | Ordering |
| Guest orders | Guest checkouts against registered ones, guest share of revenue, the top guest buyers and what guests buy | Ordering |
| Product sales | Products ranked by revenue or units, for all, guest or registered buyers, with current stock and price | Ordering, Catalog |
| Sales by category | Revenue, units and products sold per category | Ordering, Catalog |
| Top products by category | The most-purchased products in each category (or one category), by units or revenue, with current stock | Ordering, Catalog |
| Top products by category (customers) | The same, counting only orders from registered customers | Ordering, Catalog |
| Top products by category (guests) | The same, counting only guest checkouts (no account) | Ordering, Catalog |
| Customers vs guests by category | Units and revenue from registered customers and from guests per category, each group's top product and which group buys more | Ordering, Catalog |
| Order statuses | Order count and amount per status, cancelled and refunded included | Ordering |

Every analytics tool takes an optional date range; the model turns "last month" or "this year"
into dates itself and no range means all time. Revenue counts every order that was not
cancelled or refunded.

The server runs the tools the model asks for, hands the results back and loops until the
model answers, with a cap of five rounds and a 120-second limit per question. Each answer shows
which tools it came from.

#### Questions it can answer

A single question often needs more than one tool and the model chains them on its own:

| Question | Tools it uses |
|---|---|
| Which customer has the highest purchases and what did they buy? | Top customers, then Customer purchases for that customer's email |
| Who are our most frequent buyers and how often do they order? | Top customers ranked by orders, with a minimum order count |
| How many guest orders do we have and how much did guests spend compared with members? | Guest orders |
| What do guests buy most? | Guest orders or Product sales for guest buyers |
| What are our best sellers by units this year and how much stock is left? | Product sales (stock comes from Catalog) |
| Which category brings in the most revenue? | Sales by category |
| Which products are purchased the most in each category? | Top products by category |
| What sells best in Laptops this year? | Top products by category, narrowed to one category |
| Which products do registered customers buy most in each category and which do guests buy? | Top products by category (customers), then Top products by category (guests) |
| In which categories do guests buy more than registered customers? | Customers vs guests by category |
| How many orders were cancelled last month and what were they worth? | Order statuses |
| What share of our customers come back to buy again? | Customer segments |
| Show me order SH-1042 and tell me about the customer who placed it | Order details, then Customer |
| Which products are out of stock? | Inventory stock with a threshold of 0 |

Follow-up questions work too ("and what about last month?", "how much does the first one
cost?"), because each question is sent with the earlier turns of the chat.

None of this needs new HTTP endpoints. The tools call the modules in-process through their
`Contracts` interfaces, the same way the dashboards do, so the analytics queries are
`Contracts` methods (`GetTopCustomersAsync`, `GetGuestOrderSummaryAsync`,
`GetProductSalesAsync` and so on) that aggregate in SQL inside the module that owns the data.

#### Guarantees

- **It cannot see more than the admin screens show.** Each tool requires the same permission
  as the screen holding that data and the tool list is filtered by the caller's permissions
  before the model sees it.
- **It cannot change anything.** Every tool is read-only, so text planted in a product name or
  an address can at worst produce a wrong answer, never a write.
- **Admins only by default.** The route requires `assistant.use`, which the seeder grants to
  Admin. Giving it to another role is a change in **Access Management**, not a deploy.
- **Every question is audited** as a `Read` in the audit trail, with the question and the
  tools used.
- **The chat lasts for the browser session.** The thread is kept in the tab's session storage,
  so it survives navigation and a refresh and is gone when the tab closes, the user signs out
  or another user signs in. The server stores no conversation; each question carries the
  earlier turns with it.

The model is any OpenAI-compatible chat endpoint and defaults to Groq. The API key is a
user-secret, never in `appsettings.json` (see [Getting started](#getting-started)). Without a
key the page says so and the endpoint answers `503` with the code `assistant_not_configured`.

---

## Why a modular monolith

Most applications start as one deployable and most should stay that way for a long time.
The problem is not the single deployable. The problem is that without enforced boundaries
every part of the code gradually learns about every other part: an order handler joins the
users table, a product service reads the audit table, one transaction spans three areas of
the business. At that point the system cannot be split, cannot be reasoned about in pieces
and every change risks breaking something far away.

A modular monolith keeps the operational simplicity of one process while designing the
code as if the modules were separate services:

- **Each module owns its data.** Its tables sit in its own schema and no other module can
  query them.
- **Each module has a public contract.** Other modules call an interface and receive DTOs.
  They never see entities, the `DbContext` or internal services.
- **Communication is explicit.** A synchronous question goes through a `Contracts`
  interface. A notification goes through an integration event.
- **The rules are checked by machines.** C# `internal` visibility makes most violations
  impossible to compile and the architecture test suite catches the rest.

The design goal is one question that every change is measured against: *could this module
be extracted into its own service by swapping its `Contracts` implementation for an HTTP
client, moving its schema to its own database and replacing in-process events with a
broker?* If extraction would require untangling a query or a transaction, a boundary has been
crossed.

---

## Modular monolith vs microservices

| Concern | Modular monolith (ShopHub) | Microservices |
|---|---|---|
| Deployment | One artifact, one pipeline | One pipeline per service, plus orchestration |
| Cross-module call | In-process method call, no serialization, no network failure | HTTP or gRPC call that can time out, retry or partially fail |
| Transactions | Local to a module, never shared across modules | Distributed; needs sagas or compensation |
| Data consistency | Immediate inside a module, events for the rest | Eventual almost everywhere |
| Debugging | One process, one stack trace, one log stream | Distributed tracing across services |
| Local development | `dotnet run` plus `npm run dev` | Many services, containers and a message broker |
| Refactoring a boundary | Compiler finds every call site | Versioned API changes coordinated across teams |
| Infrastructure cost | One host, one database | Many hosts, many databases, gateway, broker, service discovery |
| Independent scaling | The whole app scales together | Each service scales on its own |
| Independent deployment | Not possible | Each service ships on its own schedule |
| Technology per service | One stack | Free choice per service |

**What ShopHub gains by staying a monolith**

- No network hop between modules, so no retries, timeouts, circuit breakers or partial
  failures to design for.
- Checkout reserves stock in Catalog and writes the order in Ordering inside one request.
  In microservices that becomes a distributed operation with a third outcome - *unknown* -
  when a response is lost after the reservation committed.
- Integration tests run the real host against a real database in a single process.
- One deployment and one database to operate, back up and monitor.

**What it keeps from microservices**

- Clear ownership: each module owns its schema, its migrations and its public contract.
- Low coupling: a module can be rewritten internally without touching any other module.
- A tested extraction path: the `Contracts` interfaces are already the only way in, so
  replacing one with an HTTP client does not change a single call site.

**What extraction would actually cost here**

| Module | Cost | Why |
|---|---|---|
| Auditing | Low | Writes are already fire-and-forget onto a queue; only the drain changes |
| Catalog | Moderate | Reads are batched and id-based; stock reservation needs an idempotency key or a saga |
| Identity | Moderate, disruptive | Permission resolution runs on every authorized request and would become a network hop |
| Ordering | Highest | Checkout is the one business operation that genuinely spans two modules |

There are no cross-module joins to remove, because the type system made them impossible to
write. That is usually the largest cost of an extraction and here it is zero. The remaining
cost is essential to the business operations rather than accidental to the code, which is
exactly what the modular design is meant to leave behind. The sensible moment to extract a
module is when it develops a genuinely different scaling or availability profile from the
rest - and none currently does.

---

## Backend architecture

### The four modules

| Module | Schema | Owns | Public contract |
|---|---|---|---|
| **Identity** | `identity` | Users, roles, permissions, refresh-token families, role-driven menus | `IIdentityModuleApi` |
| **Catalog** | `catalog` | Products, categories, images, offers, storefront browse and search | `ICatalogModuleApi` |
| **Ordering** | `ordering` | Carts, checkout, orders, order status history, guest-checkout profiles | `IOrderingModuleApi` |
| **Auditing** | `audit` | The append-only audit trail written for every module | `IAuditWriter`, `IAuditModuleApi` |

Each module is two assemblies:

- `ShopHub.Modules.<Name>` - the implementation. Everything in it is `internal` except one
  registration type that implements `IModule`.
- `ShopHub.Modules.<Name>.Contracts` - the public surface. One interface and its DTOs, with
  no reference back to the implementation assembly.

Splitting a module into two projects is what makes the boundary checkable. "Does Ordering
reference Catalog's implementation?" has an exact answer in the assembly reference table, so
the question never depends on someone reading imports carefully.

### Anatomy of a module

Every module has the same shape, so moving between modules costs nothing. Catalog as the
example:

```
src/Modules/Catalog/
  ShopHub.Modules.Catalog.Contracts/
    ICatalogModuleApi.cs            the only thing other modules may use

  ShopHub.Modules.Catalog/
    CatalogModule.cs                the only public type: RegisterModule + MapEndpoints

    Domain/                         behaviour lives on the entities, not in handlers
      Product.cs                    stock rules: Reserve refuses rather than clamping
      Category.cs                   self-referencing tree, cycle-checked
      Offer.cs                      percentage or fixed discounts

    Features/                       one vertical slice per use case
      Products/
        ProductEndpoints.cs         internal static class, Map...Endpoints over a route group
        ProductService.cs           the use case logic
        ProductContracts.cs         request and response DTOs for this slice
        ProductValidators.cs        FluentValidation rules
        ProductImageStorage.cs      slice-specific infrastructure
      Categories/
      Offers/

    Persistence/
      CatalogDbContext.cs           internal, mapped to the catalog schema
      Configurations/               EF Core entity configurations
      Migrations/                   own history table: __EFMigrationsHistory_catalog
      CatalogSeeder.cs              deterministic Development seed data
      CatalogInitializer.cs         applies migrations and seeds on startup

    Infrastructure/
      CatalogModuleApi.cs           implements ICatalogModuleApi
      CatalogCacheInvalidator.cs    evicts cache entries by tag after writes

    EventHandlers/                  (Ordering) consumes other modules' integration events
```

**Why vertical slices.** A feature such as "browse products" touches an endpoint, a service,
DTOs and validation. Keeping them in one folder means a change to one use case is a change
to one folder, rather than a walk through `Controllers/`, `Services/`, `Models/` and
`Validators/` layers that each hold a fragment of every feature.

**Why behaviour sits in `Domain/`.** Rules such as "a reservation larger than the stock is
refused" or "a customer may only cancel before Processing" live on the entity (`Product`,
`Order`). They hold no matter which endpoint, service or future caller reaches them.

### Which files follow the pattern

| Role | Identity | Catalog | Ordering | Auditing |
|---|---|---|---|---|
| Module registration | `IdentityModule.cs` | `CatalogModule.cs` | `OrderingModule.cs` | `AuditingModule.cs` |
| Public contract | `IIdentityModuleApi.cs` | `ICatalogModuleApi.cs` | `IOrderingModuleApi.cs` | `IAuditWriter.cs` |
| Contract implementation | `Infrastructure/IdentityModuleApi.cs` | `Infrastructure/CatalogModuleApi.cs` | `Infrastructure/OrderingModuleApi.cs` | `Infrastructure/AuditTrailWriter.cs` |
| Internal `DbContext` | `IdentityDbContext` | `CatalogDbContext` | `OrderingDbContext` | `AuditingDbContext` |
| Feature slices | `Auth`, `Users`, `Roles`, `Access` | `Products`, `Categories`, `Offers` | `Carts`, `Checkout`, `Orders` | `AuditTrails` |
| Event handlers | - | - | `EventHandlers/UserRegisteredHandler.cs` | - |

Outside the modules:

| File | Role |
|---|---|
| `src/Api/ShopHub.Api/Program.cs` | Lists the four modules explicitly and composes them |
| `src/Shared/ShopHub.Shared.Infrastructure/Modules/IModule.cs` | The contract every module registration implements |
| `src/Shared/ShopHub.Shared.Infrastructure/Events/IEventBus.cs` | Publishing integration events |
| `src/Shared/ShopHub.Shared.Infrastructure/Events/InProcessEventBus.cs` | The in-process implementation |
| `src/Shared/ShopHub.Shared.Contracts/Events/` | Integration event types shared by producer and consumer |
| `src/Api/ShopHub.Api/Dashboards/DashboardService.cs` | Cross-module read composition |
| `tests/ShopHub.ArchitectureTests/ModuleCatalog.cs` | The list of modules the boundary tests check |

### How the host composes modules

`ShopHub.Api` is the only executable. It knows about modules through one interface:

```csharp
public interface IModule
{
    string Name { get; }
    IServiceCollection RegisterModule(IServiceCollection services, IConfiguration configuration);
    IEndpointRouteBuilder MapEndpoints(IEndpointRouteBuilder endpoints);
}
```

`Program.cs` lists the modules explicitly rather than scanning assemblies:

```csharp
IModule[] modules =
[
    new IdentityModule(),
    new CatalogModule(),
    new OrderingModule(),
    new AuditingModule(),
];
```

Each module registers its own `DbContext`, services, validators, `Contracts` implementation
and event handlers in `RegisterModule` and maps its own route group in `MapEndpoints`. The
host never reaches inside. An explicit list was chosen over assembly scanning because it is
readable, it fails at compile time when a module is renamed and adding a module is a one-line
change that shows up plainly in review.

### Talking across modules

There are exactly two mechanisms and the choice between them is deliberate.

| Need | Mechanism | Example |
|---|---|---|
| An answer now | Call the other module's `Contracts` interface | Ordering prices a cart through `ICatalogModuleApi` |
| Tell others something happened | Publish an integration event on `IEventBus` after the transaction commits | Identity publishes `UserRegisteredIntegrationEvent` |

**Synchronous calls.** `CheckoutService` and `CartPricer` in Ordering depend on
`ICatalogModuleApi` to re-price lines and reserve stock and on `IIdentityModuleApi` to check
whether a guest email belongs to a registered user. They never join to `catalog.Products` or
`identity.Users`. The calls return `Contracts` DTOs, never entities. Today each call is a
normal method call; after an extraction the implementation behind the interface would become
an HTTP client and no call site would change. The interfaces are designed for that future:
calls are batched and id-based, so a checkout of ten lines is one call rather than ten.

**Integration events.** When a user registers, `AuthService` in Identity publishes
`UserRegisteredIntegrationEvent`. Ordering's `UserRegisteredHandler` consumes it and links any
guest checkout profile with that email to the new account. Identity does not know Ordering
exists. The event types live in `ShopHub.Shared.Contracts`, so the consumer never references
the producer. Events are published only **after** the publisher's transaction commits, so no
module ever reacts to a change that was rolled back and each handler runs in its own DI
scope so it never joins the publisher's transaction.

**A known trade-off.** Delivery is in-process and a failing handler is logged and swallowed,
which is at-most-once delivery. The upgrade path is a transactional outbox behind the same
`IEventBus` interface, so publishers would not change. Nothing that needs guaranteed delivery
is built on the bus until that exists.

### Data ownership

- One SQL Server database, four schemas: `identity`, `catalog`, `ordering`, `audit`.
- Every entity maps to its own module's schema. An architecture test asserts it against the
  real EF Core model.
- **No foreign keys across schemas.** A reference to another module's row is a plain indexed
  `Guid` column validated in application code, so each schema can move to its own database
  without a constraint blocking it.
- **No cross-schema JOINs.** What a module needs from another module at write time is
  snapshotted. An order line stores the product name and unit price it was sold at, so the
  order history stays correct when the product is renamed or repriced later.
- Each module has its own migrations and its own history table
  (`__EFMigrationsHistory_identity` and so on), so one module's pending migration never blocks
  another's deploy.

### Cross-module reads

The admin dashboard needs numbers from all four modules. It is composed in
`src/Api/ShopHub.Api/Dashboards/DashboardService.cs` from four `Contracts` calls
(`IIdentityModuleApi`, `ICatalogModuleApi`, `IOrderingModuleApi`, `IAuditModuleApi`), never
from a SQL query across schemas.

That is why `Dashboards/` lives in the host and not in a module: it belongs to no single
module and it cannot open any module's `DbContext` because every `DbContext` is `internal`.
It costs a few extra round trips to the database and buys the property that makes the whole
design worthwhile - any module can be lifted out without rewriting its consumers.

### The shared projects

| Project | May reference | Contains |
|---|---|---|
| `ShopHub.Shared.Kernel` | Nothing but the BCL | `Result`, `Entity`, `PagedRequest` / `PagedResult`, `IClock`, `ICurrentUser`, domain exceptions |
| `ShopHub.Shared.Contracts` | Kernel | Integration event types |
| `ShopHub.Shared.Infrastructure` | Kernel, Contracts | `IModule`, `IEventBus`, error handling, auth, rate limiting, caching, correlation, audit capture |

None of them may reference a module. Audit **capture** (the `SaveChanges` interceptor) lives
in `Shared.Infrastructure` because it runs inside every module's `DbContext`, while audit
**storage** lives in the Auditing module. If capture lived in Auditing, every other module
would have to reference Auditing's implementation, which the boundary rules forbid.

### How the boundaries are enforced

Enforcement happens at two levels.

**The compiler.** Each implementation assembly exposes exactly one public type - its
`IModule`. The `DbContext`, entities, endpoints, services and handlers are all `internal`, so
reaching into another module does not compile. When a type is added, `internal` is the
default and `public` is a decision that has to be justified.

**The architecture tests.** `tests/ShopHub.ArchitectureTests` uses NetArchTest and EF Core
model inspection:

| Test | What it prevents |
|---|---|
| `Module_DoesNotDependOn_AnotherModulesImplementation` | Ordering referencing Catalog's implementation assembly |
| `Module_ReachesOtherModules_OnlyThroughContracts` | Any cross-module path other than a `Contracts` project |
| `ControllersAndRepositories_DoNotReach_AcrossModules` | A naming convention being used as an excuse to cross a boundary |
| `EveryEntity_MapsToItsOwnModuleSchema` | An entity leaking into another module's schema |
| `ModuleDbContexts_AreDiscoverable` | The schema test passing vacuously because it found nothing to check |
| `DbContexts_AreNotPublic` | Another module opening this module's `DbContext` |
| `Endpoints_AreInternal` | Endpoint types becoming an accidental public API |
| `OnlyTheModuleRegistrationType_IsPublic` | The public surface of a module growing by accident |
| `Api_SeesOnlyPublicModuleRegistrationSurface` | The host depending on module internals |
| `SharedKernel_DependsOnNoShopHubAssembly` | The kernel picking up a dependency on anything above it |
| `SharedContracts_DependsOnNoModuleAssembly` | Event contracts coupling to a producer |
| `SharedInfrastructure_DependsOnNoModuleAssembly` | Cross-cutting code coupling to a module |

The rules run against every module listed in `ModuleCatalog.cs` (52 test cases in total).
They assert on **assembly references** rather than namespace strings, so a violation hidden
inside a method body cannot slip past. The suite was verified by deliberately adding a
Catalog to Ordering project reference and watching it fail.

### Request lifecycle

```
HTTP request
  -> UseExceptionHandler      RFC 9457 ProblemDetails with a stable "code"
  -> UseCorrelationId         X-Correlation-Id in and out, pushed into the log context
  -> Serilog request logging  one line per request: user, page, status, elapsed
  -> ResponseCompression      Brotli / Gzip
  -> CORS                     explicit origins with AllowCredentials
  -> RateLimiter              auth | anonymous | authenticated | write | checkout
  -> OutputCache              anonymous storefront GETs only
  -> module endpoint          internal, permission-checked
       -> service -> own DbContext (own schema only)
       -> needs another module now?     that module's Contracts interface
       -> something happened?           IEventBus, after the commit
```

### Backend conventions

- **Permission-based authorization.** Every route declares `.RequireAuthorization(permission)`
  or `.AllowAnonymous()`. Roles are data, so adding a role is a database change rather than a
  deploy. Menus are granted per role in the same way.
- **Every list endpoint is paged**, including admin screens and dropdowns. `PageSize` clamps
  to `[1, 100]`.
- **Reads project, they do not materialize**: `AsNoTracking()` plus `.Select(...)` into a DTO.
- **Sorting is whitelisted per endpoint** and every sort has a tiebreaker, so paging never
  skips or duplicates rows.
- **Errors are ProblemDetails** with a machine-readable `code`. Clients branch on the code,
  never on the message. Outside Development, 5xx bodies are sanitized.
- **Caching** uses `HybridCache` for DTOs (never entities, never per-user data) and output
  caching for anonymous storefront responses. Writes invalidate both by tag.
- **UTC everywhere**, with column names ending in `Utc`. Money is `decimal(18,2)` with an
  explicit `CurrencyCode`.
- **Central Package Management** in `Backend/Directory.Packages.props`. The build runs with
  warnings as errors and code style enforced.

---

## Frontend architecture

The SPA mirrors the backend's modular design. Where the backend has modules with a
`Contracts` project, the frontend has feature folders with an `index.ts` public surface.

### Feature folders

```
Frontend/src/
  app/                     the shell: router, layouts, route guards, providers
  features/
    auth/                  sign-in, registration, session loading
    catalog/               storefront grid, product detail, search, filter panel
    cart/                  local cart, server cart, merge on sign-in
    checkout/              checkout and order confirmation
    orders/                purchase history and order management
    account/               customer dashboard and profile
    admin/                 admin dashboard, catalog CRUD, users, roles, audit, access
  shared/
    api/                   httpClient.ts, authStore.ts, shared API types
    components/ui/         Button, Field, Modal, DataTable, Pagination, Charts, Toast, States
    hooks/                 useListParams, useDebounce, useTheme
    lib/                   formatting, permissions, class name helpers
  styles/index.css         Tailwind v4 design tokens, CSS-first
  test/                    test setup, accessibility and import-boundary tests
```

Each feature keeps its own `api/`, `components/` and `pages/` folders.

### The feature boundary

- A feature may import from `shared/` and from its own folder.
- A feature may reach another feature **only through that feature's `index.ts`**. For
  example `features/cart/index.ts` exports the cart store and the cart API functions, while
  `localCart.ts` internals stay private and free to change.
- `src/app/` is the composition root. It is the only place that wires feature pages into the
  router, the same way `Program.cs` wires modules into the host.

This is enforced twice:

1. `no-restricted-imports` in `Frontend/.oxlintrc.json` rejects the common deep-import shapes
   such as `@/features/*/api`.
2. `src/test/boundaries.test.ts` resolves every relative import in every feature to an
   absolute path and fails if it lands inside another feature below its `index.ts`. Resolving
   the path means an extra `../` cannot sidestep the rule.

### State and data flow

| Concern | Where it lives | Why |
|---|---|---|
| Server state | React Query | Caching, retries and background refetching without hand-written effects |
| Auth session | zustand store in `shared/api/authStore.ts` | The access token is held **in memory only**, never in `localStorage` |
| Refresh token | `HttpOnly` cookie set by the API | JavaScript cannot read it at all, so an XSS flaw cannot steal it |
| Guest cart | zustand plus `localStorage` | Survives a reload; stores ids and quantities, never prices |
| List filters | URL query string (`useListParams`) | Shareable, refresh-safe and back-button friendly |
| Sidebar menu | Returned by `/api/v1/auth/me` | Menu access is data; revoking a menu needs no deploy |

### The HTTP client

All HTTP goes through `shared/api/httpClient.ts`. Features never call `fetch` directly. The
client:

- attaches the bearer token, a correlation id and the current page for the audit trail
- refreshes the access token shortly before it expires and again on a `401`, with a single
  in-flight refresh shared by every concurrent request, so a burst of requests never rotates
  the refresh token twice
- decodes ProblemDetails into a typed `ApiError` so the UI branches on `code`
- tells "the API did not answer" apart from "the API failed", so a backend that is still
  starting shows a waiting state instead of an error

### Access control in the UI

Route guards in `app/guards.tsx` and permission checks in `shared/lib/permissions.ts` hide
screens and buttons the user cannot use. This is presentation only: every endpoint checks the
same permission on the server, which is what actually refuses a request.

### Quality gates

- TypeScript strict mode across the app, node and test projects (`npm run typecheck`).
- oxlint, with `console.log` treated as an error (`npm run lint`).
- Vitest and Testing Library for components, the HTTP client, the retry policy and the
  feature boundary.
- axe-core runs inside the test suite (`src/test/a11y.test.tsx`), so accessibility is asserted
  rather than assumed.

---

## HTTPS end to end

Both halves of the application speak TLS, in development as well as in production. This
matters more here than in a typical SPA, because two of the security decisions above assume
a secure origin: the access token lives **in memory only** and the refresh token travels in
a `Secure; HttpOnly` cookie. An origin that is not TLS is a different arrangement from the
deployed one and testing the wrong one is the usual way a cookie flag is discovered to be
broken after release.

### Both ends run on TLS

| | URL | Certificate |
|---|---|---|
| API (Kestrel) | `https://localhost:7003` | ASP.NET development certificate, `CN=localhost` |
| SPA (Vite) | `https://localhost:5173` | The same certificate, exported to PEM |

The API binds one port and one scheme (`launchSettings.json`), so there is no plain-HTTP
binding for a half-configured client to find. The SPA proxies `/api` to the API, which keeps
the browser same-site with it and is what lets the refresh cookie travel normally.

### How the frontend gets a certificate

Serving TLS from Vite is one config field. Serving TLS the **browser accepts** is the part
worth explaining, because the obvious answer is the wrong one: a freshly generated
self-signed certificate puts a warning interstitial in front of every session and a warning
that developers train themselves to click through is a security control switched off by hand.

So the SPA does not generate a certificate. It reuses the ASP.NET development certificate the
API already runs on, which `dotnet dev-certs https --trust` has placed in the machine's
trusted root store. The browser trusts `https://localhost:5173` for exactly the reason it
trusts `https://localhost:7003`.

Node does not read the Windows certificate store, so the store copy is invisible to Vite.
`Frontend/vite.https.ts` bridges that gap:

1. It looks for `shophub.pem` and `shophub.key` in `%APPDATA%\ASP.NET\https`
   (`~/.aspnet/https` on Linux and macOS), the folder the .NET SPA templates use. Keeping the
   private key outside the working tree means there is no `.gitignore` entry that has to be
   right for it to stay unpublished.
2. If either file is missing, unreadable or outside its validity window when parsed with
   `node:crypto`'s `X509Certificate`, it re-exports the pair with
   `dotnet dev-certs https --export-path … --format Pem --no-password`. The development
   certificate is valid for a year, so checking the dates rather than only the filenames is
   what stops a stale export from failing a year later for a reason unrelated to the app.
3. `vite.config.ts` calls it only when `command === 'serve'`, so `npm run dev` and
   `npm run preview` get a certificate and `npm run build` never launches a subprocess.

The result is that HTTPS needs no setup step of its own. `npm run dev` on a machine that can
already run the API produces a trusted origin on the first run.

### Why the proxy still sets `secure: false`

The dev-server proxy keeps this and it is easy to misread now that both ends share a
certificate:

```ts
proxy: { '/api': { target: 'https://localhost:7003', changeOrigin: false, secure: false } }
```

That flag governs how **Node** treats the API's certificate on the hop it makes itself and
Node still does not consult the Windows trusted root store. Without it the proxy rejects the
upstream handshake and every `/api` call fails with a TLS error, on a machine where the
browser considers the very same certificate perfectly valid. It says nothing about the
certificate the browser sees.

### What TLS buys on the backend

- **The refresh cookie is `Secure` on every hop.** `AuthEndpoints.SetRefreshCookie` derives
  the flag from the request scheme (`http.Request.IsHttps || !IsDevelopment(http)`). Browsers
  exempt `localhost` from the `Secure` rule, so this worked before the SPA was on TLS - but
  the exemption disappears the moment the dev server is reached by any other name, such as a
  phone on the LAN through `--host` or a tunnelled URL for a demo.
- **Secure-context APIs behave as they will in production.** `crypto.subtle`, service workers
  and the clipboard API are available on a secure context; on `http://` they exist on
  localhost and nowhere else.
- **HSTS outside Development.** `app.UseHsts()` is registered for every environment except
  Development, where a cached HSTS policy for `localhost` would be an awkward thing to have
  pinned into a browser.
- **The response security headers assume TLS is already there.** `SecurityHeadersMiddleware`
  sends `nosniff`, `X-Frame-Options: DENY`, a `default-src 'none'; sandbox` CSP,
  `Referrer-Policy: strict-origin-when-cross-origin` and the two cross-origin isolation
  headers on every response, including ones short-circuited by the rate limiter.
- **CORS names one origin.** `Cors:AllowedOrigins` is `https://localhost:5173` in
  Development. `AllowCredentials` is on because of the refresh cookie, which makes an explicit
  origin list mandatory - `AllowAnyOrigin` with credentials is refused by the framework and by
  the browser.

There is no `UseHttpsRedirection` in the pipeline. Nothing listens on plain HTTP to redirect
from and in a deployment TLS termination belongs to whatever sits in front of Kestrel.

### If the certificate is missing

`vite.https.ts` warns and falls back to HTTP rather than refusing to start, so a machine
without the .NET SDK can still run the SPA. To get the trusted origin back:

```bash
dotnet dev-certs https --trust        # creates and trusts it; Windows shows a prompt
dotnet dev-certs https --check --trust # confirms
```

Then start the dev server again. If the certificate is ever regenerated, the export refreshes
itself on the next run.

---

## Tech stack

### Backend

| Package | Version | Used for |
|---|---|---|
| .NET SDK | 10.0.301 | Pinned in `global.json` with `rollForward: latestFeature` |
| `Microsoft.EntityFrameworkCore.SqlServer` | 10.0.11 | Persistence, one `DbContext` per module |
| `Microsoft.AspNetCore.Authentication.JwtBearer` | 10.0.11 | Access-token validation |
| `Microsoft.AspNetCore.OpenApi` | 10.0.11 | OpenAPI 3.1.1 document generation |
| `Microsoft.Extensions.Caching.Hybrid` | 10.9.0 | Query-result cache with tag invalidation |
| `Scalar.AspNetCore` | 2.17.1 | API reference UI over the generated document |
| `FluentValidation` | 12.1.1 | Request validation |
| `Serilog.AspNetCore` | 10.0.0 | Structured logging to console and rolling file |
| `AspNetCore.HealthChecks.SqlServer` | 9.0.0 | Readiness probe |
| `xunit` | 2.9.3 | Test framework |
| `NetArchTest.Rules` | 1.3.2 | The architecture tests that enforce the boundaries |
| `Microsoft.AspNetCore.Mvc.Testing` | 10.0.11 | In-process integration tests against the real host |

Password hashing uses `PasswordHasher<T>` from the shared framework, so no ASP.NET Core
Identity package is referenced. There is no MediatR and no AutoMapper: services are plain
classes resolved from DI and mapping is done with EF Core projections.

### Frontend

| Package | Version | Used for |
|---|---|---|
| `react` / `react-dom` | 19.2 | UI |
| `vite` | 8.2 | Dev server and build |
| `typescript` | 6.0 | Types, with `erasableSyntaxOnly` |
| `tailwindcss` | 4.3 | Styling, CSS-first with no `tailwind.config.js` |
| `@tanstack/react-query` | 5.102 | Server state, caching and retries |
| `react-router` | 8.3 | Routing, lazy-loaded pages and protected routes |
| `zustand` | 5.0 | Auth session and local cart |
| `react-hook-form` + `zod` | 7.86 / 4.4 | Forms and schema validation |
| `recharts` | 3.10 | Dashboard charts |
| `vitest` + `@testing-library/react` | 4.1 / 16.3 | Tests |
| `axe-core` | 4.13 | Accessibility assertions in tests |
| `oxlint` | 1.75 | Linting |

### Cross-cutting behaviour

- **Auth** - a short-lived JWT access token held in memory, with a 7-day refresh token in an
  `HttpOnly` cookie scoped to the auth routes. Refresh tokens rotate on every use and replaying
  an already-rotated token revokes the whole token family.
- **Rate limiting** - login, register and refresh share a strict per-IP policy against
  password guessing. Signed-in traffic is limited per user. Writes and checkout have their own
  policies.
- **Logging** - Serilog with a correlation id per request, echoed to the client and carried
  onto every audit row.

---

## Getting started

### Prerequisites

| Tool | Version used | Check |
|---|---|---|
| .NET SDK | 10.0.301 | `dotnet --list-sdks` |
| SQL Server LocalDB | `MSSQLLocalDB` | `sqllocaldb info` |
| Node.js / npm | 26.4 / 11.17 | `node -v` |

### 1. Secrets

Three values are required and none of them are in source. Startup fails with a clear message
if any is missing, rather than falling back to something guessable.

```bash
cd Backend
dotnet user-secrets --project src/Api/ShopHub.Api set "Jwt:SigningKey"        "<at least 32 characters>"
dotnet user-secrets --project src/Api/ShopHub.Api set "Seed:AdminPassword"    "<your password>"
dotnet user-secrets --project src/Api/ShopHub.Api set "Seed:CustomerPassword" "<your password>"
```

The AI assistant is optional and needs a fourth value, an API key. Without it everything else
works and the assistant page explains that it is not configured. See
[Setting up the AI assistant](#setting-up-the-ai-assistant) below.

#### Setting up the AI assistant

The assistant uses [Groq](https://groq.com), which runs open models behind an
OpenAI-compatible API and has a free tier that is enough for development.

**1. Create a Groq account**

1. Open [console.groq.com](https://console.groq.com).
2. Sign up with Google, GitHub or an email address. With email, open the link Groq sends to
   confirm it.
3. You land in the Groq console. No payment details are needed for the free tier.

**2. Generate an API key**

1. In the console, open **API Keys** ([console.groq.com/keys](https://console.groq.com/keys)).
2. Select **Create API Key**, give it a name such as `shophub-dev` and create it.
3. Copy the key straight away. It starts with `gsk_` and is shown only once; if you lose it,
   delete it and create another.

**3. Add the key to this project**

Store it as a user-secret, like the other three values. Never put it in `appsettings.json`:
that file is committed and a key pushed to a public repository is found and revoked within
minutes.

```bash
cd Backend
dotnet user-secrets --project src/Api/ShopHub.Api set "Assistant:ApiKey" "gsk_your_key_here"
```

Outside Development, set the environment variable `Assistant__ApiKey` instead.

**4. Check it works**

1. Start the API and the frontend (see [Run the API](#3-run-the-api) and
   [Run the frontend](#4-run-the-frontend)).
2. Sign in as the admin and open **AI Assistant** in the sidebar.
3. The header shows the model name and no "not configured" warning. Ask one of the suggested
   questions.

**Changing the model or provider**

Everything except the key is in the `Assistant` section of `appsettings.json`:

| Setting | Default | Meaning |
|---|---|---|
| `BaseUrl` | `https://api.groq.com/openai/v1/` | Any OpenAI-compatible endpoint |
| `Model` | `openai/gpt-oss-120b` | Must support tool calling. The models your key can use are listed under **Models** in the Groq console |
| `MaxToolRounds` | `5` | Rounds of tool calls before an answer is forced |
| `MaxHistoryMessages` | `20` | Earlier chat turns sent with each question |
| `MaxAnswerTokens` | `1536` | Upper bound on the length of an answer, reasoning included. An answer that reaches it ends with a note asking for fewer items |
| `ReasoningEffort` | `low` | Sent as `reasoning_effort` to models that reason (gpt-oss, Qwen3). Low saves tokens and rate limit; leave empty for models that do not accept it |
| `TimeoutSeconds` | `120` | Wall-clock limit for one question, rate-limit waits included |

#### Groq free tier: limits and what they mean

The free tier needs no payment details and is enough to develop and demo the assistant, but
its limits shape how the assistant behaves.

**The limits.** Read from Groq's rate-limit response headers on a free key on 04/12/2026. They
were the same for every tool-capable model on that key (`openai/gpt-oss-120b`,
`openai/gpt-oss-20b` and `qwen/qwen3.8-27b`), so switching models does not raise them. Groq can
change them at any time; see [Checking your allowance](#checking-your-allowance) for the
current values on your own key.

| Limit | Free tier | Resets |
|---|---|---|
| Tokens per minute | 8,000 | Continuously, within about a minute |
| Requests per day | 1,000 | Over the day |

**How tokens are counted.** A token is roughly three quarters of a word. Every call to the
model counts:

- **What is sent:** the system prompt, the description of every tool (all 19 go with every
  call so the model can choose), the earlier turns of the chat and the results of any tools
  already called. The tool descriptions alone are a large, fixed part of every call.
- **What comes back:** the answer, plus the model's hidden reasoning before it.
- **Reserved up front:** Groq counts the maximum answer length (`MaxAnswerTokens`) against the
  minute's allowance when the call starts, not just what is actually used. That is why
  `MaxAnswerTokens` is 1,536 rather than higher.

**What one question costs.** A question is one model call per round:

| Question | Model calls |
|---|---|
| Needs no tool ("hello") | 1 |
| Needs one tool ("which category earns most?") | 2: choose the tool, then answer |
| Needs two tools ("top customer and what they bought") | 3 |

Because every call carries the tool list, one or two questions can use most of a minute's
8,000 tokens. Requests per day count calls, not questions, so 1,000 requests is roughly 300 to
500 questions a day.

**What happens at the limit.** Groq answers `429 Too Many Requests` with a `Retry-After` time.
The server waits that long (up to 60 seconds), tries again up to three times and keeps the
whole question within `TimeoutSeconds` (120). The page keeps showing the thinking indicator
meanwhile. In practice:

- A single question answers in 1 to 3 seconds.
- A question asked straight after another can take 20 to 40 seconds while the allowance
  refills.
- Only if the limit is still hit after the retries does the page show "busy"; wait a minute
  and ask again.

**Getting the most from the free tier.**

- Ask one question at a time and wait for the answer.
- Narrow the question: one category, a date range or "top 3" rather than everything.
- Start a **New chat** when changing subject. Earlier turns travel with every question, so a
  long thread costs more on each call.
- Keep `ReasoningEffort` at `low`. In testing it cut the hidden reasoning from about 200 tokens
  to about 45 per answer.
- Lower `MaxHistoryMessages` if long threads keep hitting the limit.

#### Checking your allowance

Groq reports the limits and what is left on every response. This sends a five-token request and
prints them (it uses about 10 tokens of the minute's allowance):

```bash
curl -s -D - -o /dev/null https://api.groq.com/openai/v1/chat/completions \
  -H "Authorization: Bearer gsk_your_key_here" \
  -H "Content-Type: application/json" \
  -d '{"model":"openai/gpt-oss-120b","max_tokens":5,"messages":[{"role":"user","content":"hi"}]}' \
  | grep -i ratelimit
```

| Header | Meaning |
|---|---|
| `x-ratelimit-limit-tokens` | Tokens per minute on this key |
| `x-ratelimit-remaining-tokens` | Tokens left in the current minute |
| `x-ratelimit-reset-tokens` | Time until the token allowance is full again |
| `x-ratelimit-limit-requests` | Requests per day |
| `x-ratelimit-remaining-requests` | Requests left today |

The Groq console also shows limits and usage per model.

#### Moving beyond the free tier

For more than development and demos, upgrade the account to a paid plan from the billing
settings in the Groq console. Paid plans raise the per-minute and per-day limits and are
charged per token; prices are on Groq's pricing page. Nothing in this project changes: the
same key keeps working with higher limits.

**Data sent to Groq.** Tool results go to Groq with each question and they can include
customer names, email addresses and order details. That is fine for the seeded development
data. Before using the assistant with real customers, check that Groq's data terms are
acceptable or swap `IAssistantChatModel` for a model you host yourself (see
`Backend/src/Api/ShopHub.Api/Assistant/`).

#### When a question fails

The page says why: `assistant_not_configured` means the key is missing or
was rejected, `assistant_busy` means Groq's rate limit was still hit after the retries (wait a minute) and
`assistant_timeout` means the question took longer than `TimeoutSeconds`.

### 2. Database

The Development connection string is in `Backend/src/Api/ShopHub.Api/appsettings.Development.json`
and points at LocalDB with `Trusted_Connection=True`, so it holds no credentials.

```bash
sqlcmd -S "(localdb)\MSSQLLocalDB" -E -C -Q "IF DB_ID('ShopHub') IS NULL CREATE DATABASE ShopHub;"
```

In Development the host applies every module's migrations and seeds on startup. Running
`dotnet ef` by hand is only needed to inspect or stage a migration and always needs
`--context`, because the solution has four `DbContext` types:

```bash
cd Backend
dotnet ef database update --context IdentityDbContext --project src/Modules/Identity/ShopHub.Modules.Identity --startup-project src/Api/ShopHub.Api
dotnet ef database update --context CatalogDbContext  --project src/Modules/Catalog/ShopHub.Modules.Catalog   --startup-project src/Api/ShopHub.Api
dotnet ef database update --context OrderingDbContext --project src/Modules/Ordering/ShopHub.Modules.Ordering --startup-project src/Api/ShopHub.Api
dotnet ef database update --context AuditingDbContext --project src/Modules/Auditing/ShopHub.Modules.Auditing --startup-project src/Api/ShopHub.Api
```

### 3. Run the API

```bash
cd Backend
dotnet run --project src/Api/ShopHub.Api
```

| URL | What |
|---|---|
| `https://localhost:7003/scalar/v1` | API reference UI, Development only |
| `https://localhost:7003/openapi/v1.json` | OpenAPI 3.1.1 document |
| `https://localhost:7003/health/live` | Liveness, runs no checks by design |
| `https://localhost:7003/health/ready` | Readiness, includes the SQL Server probe |

### 4. Run the frontend

In a second terminal, with the API running:

```bash
cd Frontend
npm install
npm run dev          # https://localhost:5173
```

The dev server listens over TLS on the same ASP.NET development certificate the API uses. It
is exported from the certificate store on the first run, to
`%APPDATA%\ASP.NET\https\shophub.pem` (`~/.aspnet/https` elsewhere), so nothing is written
into the working tree and the browser trusts the origin without a warning. If the export
fails the server falls back to HTTP and says so; `dotnet dev-certs https --trust` fixes it.

Vite proxies `/api` to `https://localhost:7003`, which keeps the SPA same-site with the API so
the refresh cookie travels correctly. With both ends on TLS the refresh cookie is `Secure` on
every hop in development as well as in production.

| Script | What |
|---|---|
| `npm run dev` | Dev server with hot reload |
| `npm run build` | Type-check and production build |
| `npm test` | Vitest, including the accessibility and boundary tests |
| `npm run lint` | oxlint |
| `npm run typecheck` | `tsc -b` across the app, node and test projects |

### Seeded accounts

| Account | Role |
|---|---|
| `admin@shophub.local` | Admin |
| `ada@example.com`, `grace@example.com`, `alan@example.com` | Customer |

Passwords are whatever you set in step 1. The seed data is deterministic - 120 products
across a two-level category tree, three offers and a realistic order history for the seeded
customers - so a screenshot or a failing test is reproducible.

---

## Repository layout

```
Backend/
  ShopHub.slnx
  Directory.Build.props            net10.0, C# 14, nullable, warnings as errors
  Directory.Packages.props         every package version pinned in one place
  src/
    Api/ShopHub.Api/               the only executable: pipeline, auth, dashboards, health
    Modules/
      Identity/                    ShopHub.Modules.Identity + .Contracts
      Catalog/                     ShopHub.Modules.Catalog + .Contracts
      Ordering/                    ShopHub.Modules.Ordering + .Contracts
      Auditing/                    ShopHub.Modules.Auditing + .Contracts
    Shared/
      ShopHub.Shared.Kernel/       primitives; depends on nothing
      ShopHub.Shared.Contracts/    integration events
      ShopHub.Shared.Infrastructure/  IModule, IEventBus and cross-cutting concerns
  tests/
    ShopHub.UnitTests/
    ShopHub.ArchitectureTests/     the boundary rules
    ShopHub.IntegrationTests/      the real host against a per-run database

Frontend/
  src/
    app/                           router, layouts, guards, providers
    features/                      auth, catalog, cart, checkout, orders, account, admin
    shared/                        HTTP client, auth store, UI kit, hooks
    styles/                        Tailwind v4 tokens
    test/                          setup, accessibility and import-boundary tests
```

---

## Testing

```bash
cd Backend  && dotnet test          # 260 tests
cd Frontend && npm test             # 93 tests
```

| Suite | Count | Scope |
|---|---|---|
| `ShopHub.UnitTests` | 118 | Domain rules, services, error mapping |
| `ShopHub.ArchitectureTests` | 52 | Module boundaries, schema ownership, visibility |
| `ShopHub.IntegrationTests` | 90 | The real host against a real database: auth lifecycle, rate limits, checkout, ownership, caching, audit coverage |
| Frontend | 93 | Components, HTTP client, retry policy, sign-in flow, role and offer forms, accessibility, import boundaries |

Integration tests create and drop their own LocalDB database per run, so they never share
state with each other or with the Development database. They run sequentially because
Serilog's logger is process-global.

---

## API surface

All routes are versioned under `/api/v1`.

| Group | Module | Notes |
|---|---|---|
| `/auth` | Identity | Register, login, refresh, logout, current user and menu |
| `/users`, `/roles` | Identity | Admin user management, role assignment and role management; `/users/me/profile` for the signed-in user |
| `/menus`, `/roles/{id}/menus` | Identity | Access management: which menus each role sees |
| `/catalog/products` | Catalog | Storefront browse, search, typeahead, admin writes, image upload |
| `/catalog/categories` | Catalog | Category tree, single category read and admin writes |
| `/catalog/offers` | Catalog | Offer list, single offer read, create, edit and soft delete |
| `/carts` | Ordering | Server cart for signed-in shoppers, local cart merge |
| `/checkout` | Ordering | Place an order, guest or signed in |
| `/orders` | Ordering | Customer order history, admin order management |
| `/audit-trails` | Auditing | Read-only, keyset-paginated, filterable by action, module, entity, user, screen, text and date |
| `/dashboard` | Host | Cross-module composition over Contracts |
| `/assistant` | Host | Admin AI assistant: status and ask, answered through read-only tools over Contracts |

---

## Adding a fifth module

Adding a module such as `Shipping` follows the same shape as the existing four:

1. Create `ShopHub.Modules.Shipping` and `ShopHub.Modules.Shipping.Contracts`. The
   implementation references its own Contracts project and the shared projects, never another
   module's implementation.
2. Add `ShippingModule : IModule` as the only public type. Register the module's services in
   `RegisterModule` and its route group in `MapEndpoints`.
3. Give it an `internal` `ShippingDbContext` mapped to a `shipping` schema, with its own
   migrations history table `__EFMigrationsHistory_shipping`.
4. Expose what other modules need through `IShippingModuleApi` in the Contracts project and
   consume other modules only through theirs or through integration events.
5. Add `new ShippingModule()` to the module list in `Program.cs`.
6. Register it in `tests/ShopHub.ArchitectureTests/ModuleCatalog.cs` so every boundary rule
   applies to it from the first build.
