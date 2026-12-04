using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using ShopHub.Modules.Catalog.Contracts;
using ShopHub.Modules.Identity.Contracts;
using ShopHub.Modules.Ordering.Contracts;
using ShopHub.Shared.Infrastructure.Security;
using ShopHub.Shared.Kernel.Abstractions;

namespace ShopHub.Api.Assistant;

/// <summary>
/// The tools the model may call. This list is the assistant's whole reach into the data:
/// it cannot read anything a tool here does not return.
/// <para>
/// Every tool is read-only, bounded and backed by a module's Contracts interface - never a
/// DbContext, never SQL - so the assistant obeys the same boundaries as the dashboards and
/// a module extracted to its own service changes nothing here. Each tool names the
/// permissions it needs and the catalogue is filtered by the caller's permissions before the
/// model sees it, so the assistant cannot answer what the caller could not look up by hand.
/// </para>
/// </summary>
internal sealed class AssistantToolbox
{
    private const int DefaultTake = 10;

    private static readonly string[] OrderStatuses =
        ["Pending", "Confirmed", "Processing", "Shipped", "Delivered", "Cancelled", "Refunded"];

    private readonly ICatalogModuleApi _catalog;
    private readonly IOrderingModuleApi _ordering;
    private readonly IIdentityModuleApi _identity;
    private readonly IClock _clock;

    public AssistantToolbox(
        ICatalogModuleApi catalog,
        IOrderingModuleApi ordering,
        IIdentityModuleApi identity,
        IClock clock)
    {
        _catalog = catalog;
        _ordering = ordering;
        _identity = identity;
        _clock = clock;

        All =
        [
            new(
                "get_store_overview",
                "Headline numbers for the whole store: active and inactive products, active categories, " +
                "active and inactive users, and orders and revenue over the last 30 days with the top products.",
                [Permissions.DashboardAdmin],
                """{"type":"object","properties":{}}""",
                GetStoreOverviewAsync),
            new(
                "search_products",
                "Find products by name or SKU and/or category name. Returns price, stock quantity, category " +
                "and whether the product is active. Use for 'is X in stock', 'how much is X', 'products in category Y'.",
                [Permissions.ProductsRead],
                """
                {"type":"object","properties":{
                  "search":{"type":"string","description":"Part of the product name or SKU."},
                  "category":{"type":"string","description":"Part of the category name."},
                  "include_inactive":{"type":"boolean","description":"Also return deactivated products. Default false."},
                  "limit":{"type":"integer","minimum":1,"maximum":50,"description":"Default 10."}}}
                """,
                SearchProductsAsync),
            new(
                "get_low_stock_products",
                "Active products whose stock is at or below a threshold, emptiest first. Use for inventory " +
                "questions such as 'what is running low' or 'what is out of stock' (threshold 0).",
                [Permissions.ProductsRead],
                """
                {"type":"object","properties":{
                  "threshold":{"type":"integer","minimum":0,"maximum":1000,"description":"Default 10."},
                  "limit":{"type":"integer","minimum":1,"maximum":50,"description":"Default 20."}}}
                """,
                GetLowStockProductsAsync),
            new(
                "list_categories",
                "Every category with its parent, whether it is active and how many products (and active products) it holds.",
                [Permissions.CategoriesRead],
                """{"type":"object","properties":{"limit":{"type":"integer","minimum":1,"maximum":100,"description":"Default 50."}}}""",
                ListCategoriesAsync),
            new(
                "get_order_details",
                "One order in full by its order number (for example SH-1042): status, payment, totals, " +
                "the customer, the ship-to city and country, and every line with quantity and price.",
                [Permissions.OrdersReadAll],
                """{"type":"object","properties":{"order_number":{"type":"string"}},"required":["order_number"]}""",
                GetOrderDetailsAsync),
            new(
                "get_recent_orders",
                "The most recent orders across all customers, newest first, optionally only one status.",
                [Permissions.OrdersReadAll],
                """
                {"type":"object","properties":{
                  "status":{"type":"string","enum":["Pending","Confirmed","Processing","Shipped","Delivered","Cancelled","Refunded"]},
                  "limit":{"type":"integer","minimum":1,"maximum":50,"description":"Default 10."}}}
                """,
                GetRecentOrdersAsync),
            new(
                "get_sales_summary",
                "Order count, revenue, revenue per day and the top five products by revenue between two dates " +
                "(inclusive, UTC). Cancelled and refunded orders are excluded. Use for any revenue or best-seller question.",
                [Permissions.DashboardAdmin],
                """
                {"type":"object","properties":{
                  "from":{"type":"string","description":"yyyy-MM-dd. Default 30 days ago."},
                  "to":{"type":"string","description":"yyyy-MM-dd. Default today."}}}
                """,
                GetSalesSummaryAsync),
            new(
                "find_customer",
                "A customer by email address: name, whether the account is active, lifetime and last-30-day " +
                "order totals, pending orders and their five most recent orders.",
                [Permissions.UsersRead, Permissions.OrdersReadAll],
                """{"type":"object","properties":{"email":{"type":"string"}},"required":["email"]}""",
                FindCustomerAsync),
            new(
                "get_top_customers",
                "Registered customers ranked by total spend or by number of orders, with order count, units bought, " +
                "total and average order value, first and last order dates and the average days between orders. " +
                "Use for 'best customer', 'highest purchases', 'who buys most often', 'frequent buyers' (rank_by orders, " +
                "min_orders 2 or more). Guests are not included; use get_guest_order_summary for them.",
                [Permissions.UsersRead, Permissions.OrdersReadAll],
                """
                {"type":"object","properties":{
                  "rank_by":{"type":"string","enum":["spend","orders"],"description":"Default spend."},
                  "min_orders":{"type":"integer","minimum":1,"maximum":1000,"description":"Only customers with at least this many orders. Default 1."},
                  "from":{"type":"string","description":"yyyy-MM-dd, inclusive. Omit for all time."},
                  "to":{"type":"string","description":"yyyy-MM-dd, inclusive. Omit for up to today."},
                  "limit":{"type":"integer","minimum":1,"maximum":50,"description":"Default 10."}}}
                """,
                GetTopCustomersAsync),
            new(
                "get_customer_purchase_details",
                "Everything one customer (by email) has bought: each product with units, amount and number of orders, " +
                "plus their totals. Use after get_top_customers to show what the top customer bought.",
                [Permissions.UsersRead, Permissions.OrdersReadAll],
                """
                {"type":"object","properties":{
                  "email":{"type":"string"},
                  "from":{"type":"string","description":"yyyy-MM-dd, inclusive. Omit for all time."},
                  "to":{"type":"string","description":"yyyy-MM-dd, inclusive. Omit for up to today."},
                  "limit":{"type":"integer","minimum":1,"maximum":50,"description":"Products to list. Default 10."}},
                 "required":["email"]}
                """,
                GetCustomerPurchaseDetailsAsync),
            new(
                "get_customer_segments",
                "How registered customers split by buying frequency: customers with orders, one-time buyers, repeat " +
                "buyers, frequent buyers (5 or more orders), repeat rate and average orders and spend per customer.",
                [Permissions.OrdersReadAll],
                """
                {"type":"object","properties":{
                  "from":{"type":"string","description":"yyyy-MM-dd, inclusive. Omit for all time."},
                  "to":{"type":"string","description":"yyyy-MM-dd, inclusive. Omit for up to today."}}}
                """,
                GetCustomerSegmentsAsync),
            new(
                "get_guest_order_summary",
                "Guest checkouts (orders placed without an account): guest orders, distinct guests, revenue, average " +
                "order value, units, the comparison with registered customers and guest share of revenue, the top guest " +
                "buyers by spend and the products guests buy most.",
                [Permissions.OrdersReadAll],
                """
                {"type":"object","properties":{
                  "from":{"type":"string","description":"yyyy-MM-dd, inclusive. Omit for all time."},
                  "to":{"type":"string","description":"yyyy-MM-dd, inclusive. Omit for up to today."},
                  "limit":{"type":"integer","minimum":1,"maximum":20,"description":"Top guests and products to list. Default 5."}}}
                """,
                GetGuestOrderSummaryAsync),
            new(
                "get_product_sales",
                "Products ranked by revenue or by units sold, with order count and current stock and price. Can be " +
                "limited to guest or registered buyers. Use for best sellers, most popular products and slow movers.",
                [Permissions.OrdersReadAll, Permissions.ProductsRead],
                """
                {"type":"object","properties":{
                  "rank_by":{"type":"string","enum":["revenue","units"],"description":"Default revenue."},
                  "buyers":{"type":"string","enum":["all","registered","guest"],"description":"Default all."},
                  "from":{"type":"string","description":"yyyy-MM-dd, inclusive. Omit for all time."},
                  "to":{"type":"string","description":"yyyy-MM-dd, inclusive. Omit for up to today."},
                  "limit":{"type":"integer","minimum":1,"maximum":50,"description":"Default 10."}}}
                """,
                GetProductSalesAsync),
            new(
                "get_sales_by_category",
                "Revenue, units sold and number of products sold per category, highest revenue first, with the total.",
                [Permissions.OrdersReadAll, Permissions.CategoriesRead],
                """
                {"type":"object","properties":{
                  "from":{"type":"string","description":"yyyy-MM-dd, inclusive. Omit for all time."},
                  "to":{"type":"string","description":"yyyy-MM-dd, inclusive. Omit for up to today."}}}
                """,
                GetSalesByCategoryAsync),
            new(
                "get_top_products_by_category",
                "For each category, the products bought the most, ranked by units sold (or revenue), with units, " +
                "revenue, order count and current stock. Optionally only one category. Use for 'most purchased " +
                "products in each category', 'category-wise best sellers', 'what sells best in Laptops'.",
                [Permissions.OrdersReadAll, Permissions.CategoriesRead],
                """
                {"type":"object","properties":{
                  "category":{"type":"string","description":"Part of a category name. Omit for every category."},
                  "rank_by":{"type":"string","enum":["units","revenue"],"description":"Default units."},
                  "per_category":{"type":"integer","minimum":1,"maximum":20,"description":"Products per category. Default 3."},
                  "from":{"type":"string","description":"yyyy-MM-dd, inclusive. Omit for all time."},
                  "to":{"type":"string","description":"yyyy-MM-dd, inclusive. Omit for up to today."}}}
                """,
                GetTopProductsByCategoryAsync),
            new(
                "get_top_products_by_category_registered",
                "Like get_top_products_by_category, but counting only orders placed by registered customers " +
                "(signed-in accounts). Per category it returns the total units and revenue from registered " +
                "customers (categoryUnits, categoryRevenue) and their top products. Use for 'what do our customers " +
                "buy most in each category', and with the guests version to compare customers and guests by category.",
                [Permissions.OrdersReadAll, Permissions.CategoriesRead],
                """
                {"type":"object","properties":{
                  "category":{"type":"string","description":"Part of a category name. Omit for every category."},
                  "rank_by":{"type":"string","enum":["units","revenue"],"description":"Default units."},
                  "per_category":{"type":"integer","minimum":1,"maximum":20,"description":"Products per category. Default 3."},
                  "from":{"type":"string","description":"yyyy-MM-dd, inclusive. Omit for all time."},
                  "to":{"type":"string","description":"yyyy-MM-dd, inclusive. Omit for up to today."}}}
                """,
                (args, ct) => TopProductsByCategoryAsync(args, BuyerType.Registered, ct)),
            new(
                "get_top_products_by_category_guests",
                "Like get_top_products_by_category, but counting only guest checkouts (orders placed without an " +
                "account). Per category it returns the total units and revenue from guests (categoryUnits, " +
                "categoryRevenue) and their top products. Use for 'what do guests buy most in each category'. To " +
                "compare guests with registered customers category by category, call this and " +
                "get_top_products_by_category_registered and compare the categoryUnits or categoryRevenue totals.",
                [Permissions.OrdersReadAll, Permissions.CategoriesRead],
                """
                {"type":"object","properties":{
                  "category":{"type":"string","description":"Part of a category name. Omit for every category."},
                  "rank_by":{"type":"string","enum":["units","revenue"],"description":"Default units."},
                  "per_category":{"type":"integer","minimum":1,"maximum":20,"description":"Products per category. Default 3."},
                  "from":{"type":"string","description":"yyyy-MM-dd, inclusive. Omit for all time."},
                  "to":{"type":"string","description":"yyyy-MM-dd, inclusive. Omit for up to today."}}}
                """,
                (args, ct) => TopProductsByCategoryAsync(args, BuyerType.Guest, ct)),
            new(
                "compare_category_purchases",
                "Registered customers against guests, category by category: units and revenue from each, each " +
                "group's most-bought product and which group buys more. Use for any customers-versus-guests " +
                "comparison by category, such as 'where do guests buy more than customers'.",
                [Permissions.OrdersReadAll, Permissions.CategoriesRead],
                """
                {"type":"object","properties":{
                  "from":{"type":"string","description":"yyyy-MM-dd, inclusive. Omit for all time."},
                  "to":{"type":"string","description":"yyyy-MM-dd, inclusive. Omit for up to today."}}}
                """,
                CompareCategoryPurchasesAsync),
            new(
                "get_order_status_breakdown",
                "Number of orders and their amount per status (Pending, Confirmed, Processing, Shipped, Delivered, " +
                "Cancelled, Refunded), including cancelled and refunded. Use for 'how many orders were cancelled'.",
                [Permissions.OrdersReadAll],
                """
                {"type":"object","properties":{
                  "from":{"type":"string","description":"yyyy-MM-dd, inclusive. Omit for all time."},
                  "to":{"type":"string","description":"yyyy-MM-dd, inclusive. Omit for up to today."}}}
                """,
                GetOrderStatusBreakdownAsync),
        ];
    }

    public IReadOnlyList<AssistantTool> All { get; }

    /// <summary>The tools a caller holding <paramref name="permissions"/> may use.</summary>
    public IReadOnlyList<AssistantTool> AvailableTo(IReadOnlySet<string> permissions) =>
        [.. All.Where(tool => tool.RequiredPermissions.All(permissions.Contains))];

    private async Task<object?> GetStoreOverviewAsync(JsonElement args, CancellationToken cancellationToken)
    {
        var today = _clock.Today;
        var catalog = await _catalog.GetActiveCountsAsync(cancellationToken);
        var users = await _identity.GetUserCountsAsync(cancellationToken);
        var sales = await _ordering.GetSalesAggregatesAsync(today.AddDays(-29), today, cancellationToken);

        return new
        {
            catalog.ActiveProducts,
            catalog.InactiveProducts,
            catalog.ActiveCategories,
            ActiveUsers = users.Active,
            InactiveUsers = users.Inactive,
            Last30Days = new
            {
                From = today.AddDays(-29),
                To = today,
                sales.OrderCount,
                sales.Revenue,
                CurrencyCode = "USD",
                TopProducts = sales.TopProductsByRevenue.Select(p => new { p.ProductName, p.Revenue, p.UnitsSold }),
            },
        };
    }

    private async Task<object?> SearchProductsAsync(JsonElement args, CancellationToken cancellationToken)
    {
        var products = await _catalog.SearchProductsAsync(
            new ProductQuery(
                Text(args, "search"),
                Text(args, "category"),
                MaxStock: null,
                Flag(args, "include_inactive"),
                Number(args, "limit", DefaultTake, 1, 50)),
            cancellationToken);

        return new { Count = products.Count, Products = products };
    }

    private async Task<object?> GetLowStockProductsAsync(JsonElement args, CancellationToken cancellationToken)
    {
        var threshold = Number(args, "threshold", 10, 0, 1000);
        var products = await _catalog.SearchProductsAsync(
            new ProductQuery(null, null, threshold, IncludeInactive: false, Number(args, "limit", 20, 1, 50)),
            cancellationToken);

        return new { Threshold = threshold, Count = products.Count, Products = products };
    }

    private async Task<object?> ListCategoriesAsync(JsonElement args, CancellationToken cancellationToken)
    {
        var categories = await _catalog.GetCategorySummariesAsync(Number(args, "limit", 50, 1, 100), cancellationToken);

        return new { Count = categories.Count, Categories = categories };
    }

    private async Task<object?> GetOrderDetailsAsync(JsonElement args, CancellationToken cancellationToken)
    {
        var number = Text(args, "order_number")
            ?? throw new ToolArgumentException("order_number is required.");

        var order = await _ordering.GetOrderByNumberAsync(number, cancellationToken);

        if (order is null)
        {
            return new { Found = false, OrderNumber = number };
        }

        var customer = order.UserId is { } userId
            && await _identity.GetUserSummariesAsync([userId], cancellationToken) is [var found, ..]
                ? found
                : null;

        return new
        {
            Found = true,
            Order = order,
            Customer = customer is null
                ? (object)new { Guest = true, Name = order.ShipToName }
                : new { Guest = false, customer.FullName, customer.Email, customer.IsActive },
        };
    }

    private async Task<object?> GetRecentOrdersAsync(JsonElement args, CancellationToken cancellationToken)
    {
        var status = Text(args, "status");

        if (status is not null && !OrderStatuses.Contains(status, StringComparer.OrdinalIgnoreCase))
        {
            throw new ToolArgumentException($"status must be one of {string.Join(", ", OrderStatuses)}.");
        }

        var orders = await _ordering.GetRecentOrdersAsync(status, Number(args, "limit", DefaultTake, 1, 50), cancellationToken);

        // One batched lookup for every customer on the page, not one per row.
        var userIds = orders.Where(o => o.UserId is not null).Select(o => o.UserId!.Value).Distinct().ToArray();
        var customers = userIds.Length == 0
            ? new Dictionary<Guid, UserSummaryDto>()
            : (await _identity.GetUserSummariesAsync(userIds, cancellationToken)).ToDictionary(u => u.Id);

        return new
        {
            Count = orders.Count,
            Orders = orders.Select(o => new
            {
                o.OrderNumber,
                o.PlacedUtc,
                o.Status,
                o.GrandTotal,
                o.CurrencyCode,
                o.ItemCount,
                Customer = o.UserId is { } id && customers.TryGetValue(id, out var c) ? c.FullName : "Guest",
            }),
        };
    }

    private async Task<object?> GetSalesSummaryAsync(JsonElement args, CancellationToken cancellationToken)
    {
        var today = _clock.Today;
        var to = Date(args, "to") ?? today;
        var from = Date(args, "from") ?? to.AddDays(-29);

        if (from > to)
        {
            throw new ToolArgumentException("from must be on or before to.");
        }

        if (to.DayNumber - from.DayNumber > 366)
        {
            throw new ToolArgumentException("The window can be at most 366 days.");
        }

        var sales = await _ordering.GetSalesAggregatesAsync(from, to, cancellationToken);

        return new
        {
            From = from,
            To = to,
            sales.OrderCount,
            sales.Revenue,
            CurrencyCode = "USD",
            DaysWithOrders = sales.PerDay,
            TopProducts = sales.TopProductsByRevenue.Select(p => new { p.ProductName, p.Revenue, p.UnitsSold }),
        };
    }

    private async Task<object?> FindCustomerAsync(JsonElement args, CancellationToken cancellationToken)
    {
        var email = Text(args, "email")
            ?? throw new ToolArgumentException("email is required.");

        var userId = await _identity.FindUserIdByEmailAsync(email, cancellationToken);

        if (userId is null)
        {
            return new { Found = false, Email = email };
        }

        var user = await _identity.GetUserSummariesAsync([userId.Value], cancellationToken) is [var found, ..]
            ? found
            : null;
        var summary = await _ordering.GetCustomerSummaryAsync(userId.Value, cancellationToken);
        var recent = await _ordering.GetCustomerRecentOrdersAsync(userId.Value, 5, cancellationToken);

        return new
        {
            Found = true,
            user?.FullName,
            user?.Email,
            user?.IsActive,
            Orders = summary,
            RecentOrders = recent.Select(o => new { o.OrderNumber, o.PlacedUtc, o.Status, o.GrandTotal, o.CurrencyCode, o.ItemCount }),
        };
    }

    private async Task<object?> GetTopCustomersAsync(JsonElement args, CancellationToken cancellationToken)
    {
        var window = Window(args);
        var rankBy = Choice(args, "rank_by", "spend", "spend", "orders");

        var rows = await _ordering.GetTopCustomersAsync(
            new CustomerRankingQuery(window, rankBy, Number(args, "min_orders", 1, 1, 1000), Number(args, "limit", DefaultTake, 1, 50)),
            cancellationToken);

        var users = await UsersByIdAsync(rows.Select(r => r.UserId), cancellationToken);

        return new
        {
            Period = Describe(window),
            RankedBy = rankBy,
            Count = rows.Count,
            Customers = rows.Select((r, index) => new
            {
                Rank = index + 1,
                Name = users.TryGetValue(r.UserId, out var u) ? u.FullName : "(unknown)",
                Email = u?.Email,
                AccountActive = u?.IsActive,
                r.OrderCount,
                r.UnitsBought,
                r.TotalSpent,
                r.AverageOrderValue,
                r.FirstOrderUtc,
                r.LastOrderUtc,
                AverageDaysBetweenOrders = r.OrderCount > 1
                    ? Math.Round((r.LastOrderUtc - r.FirstOrderUtc).TotalDays / (r.OrderCount - 1), 1)
                    : (double?)null,
                r.CurrencyCode,
            }),
        };
    }

    private async Task<object?> GetCustomerPurchaseDetailsAsync(JsonElement args, CancellationToken cancellationToken)
    {
        var email = Text(args, "email")
            ?? throw new ToolArgumentException("email is required.");
        var window = Window(args);

        var userId = await _identity.FindUserIdByEmailAsync(email, cancellationToken);

        if (userId is null)
        {
            return new { Found = false, Email = email };
        }

        var users = await UsersByIdAsync([userId.Value], cancellationToken);
        var products = await _ordering.GetCustomerProductPurchasesAsync(
            userId.Value,
            window,
            Number(args, "limit", 10, 1, 50),
            cancellationToken);

        return new
        {
            Found = true,
            Period = Describe(window),
            Name = users.TryGetValue(userId.Value, out var user) ? user.FullName : null,
            user?.Email,
            // Totals over the products listed, computed here so the model never adds them up.
            ProductsListed = products.Count,
            UnitsAcrossListedProducts = products.Sum(p => p.UnitsSold),
            AmountAcrossListedProducts = products.Sum(p => p.Revenue),
            CurrencyCode = "USD",
            Products = products.Select(p => new { p.ProductName, p.Sku, p.UnitsSold, Amount = p.Revenue, OrdersContaining = p.OrderCount }),
        };
    }

    private async Task<object?> GetCustomerSegmentsAsync(JsonElement args, CancellationToken cancellationToken)
    {
        var window = Window(args);
        var segments = await _ordering.GetCustomerSegmentsAsync(window, cancellationToken);

        return new { Period = Describe(window), Segments = segments };
    }

    private async Task<object?> GetGuestOrderSummaryAsync(JsonElement args, CancellationToken cancellationToken)
    {
        var window = Window(args);
        var summary = await _ordering.GetGuestOrderSummaryAsync(window, Number(args, "limit", 5, 1, 20), cancellationToken);

        return new { Period = Describe(window), Summary = summary };
    }

    private async Task<object?> GetProductSalesAsync(JsonElement args, CancellationToken cancellationToken)
    {
        var window = Window(args);
        var rankBy = Choice(args, "rank_by", "revenue", "revenue", "units");
        var buyers = Choice(args, "buyers", "all", "all", "registered", "guest") switch
        {
            "registered" => BuyerType.Registered,
            "guest" => BuyerType.Guest,
            _ => BuyerType.All,
        };

        var sales = await _ordering.GetProductSalesAsync(
            new ProductSalesQuery(window, rankBy, buyers, Number(args, "limit", DefaultTake, 1, 50)),
            cancellationToken);

        // Stock and price now come from Catalog; what was sold comes from Ordering's snapshots.
        var current = (await _catalog.GetProductSnapshotsAsync([.. sales.Select(s => s.ProductId)], cancellationToken))
            .ToDictionary(p => p.Id);

        return new
        {
            Period = Describe(window),
            RankedBy = rankBy,
            Buyers = buyers.ToString(),
            Count = sales.Count,
            CurrencyCode = "USD",
            Products = sales.Select((s, index) => new
            {
                Rank = index + 1,
                s.ProductName,
                s.Sku,
                s.UnitsSold,
                s.Revenue,
                s.OrderCount,
                CurrentStock = current.TryGetValue(s.ProductId, out var p) ? p.StockQuantity : (int?)null,
                CurrentPrice = p?.Price,
                StillActive = p?.IsActive,
            }),
        };
    }

    private async Task<object?> GetSalesByCategoryAsync(JsonElement args, CancellationToken cancellationToken)
    {
        const int MaxProducts = 500;

        var window = Window(args);
        var sales = await _ordering.GetProductSalesAsync(
            new ProductSalesQuery(window, "revenue", BuyerType.All, MaxProducts),
            cancellationToken);

        var categories = (await _catalog.GetProductCategoriesAsync([.. sales.Select(s => s.ProductId)], cancellationToken))
            .ToDictionary(c => c.ProductId, c => c.CategoryName);

        var perCategory = sales
            .GroupBy(s => categories.GetValueOrDefault(s.ProductId, "(unknown)"))
            .Select(g => new
            {
                Category = g.Key,
                Revenue = g.Sum(s => s.Revenue),
                UnitsSold = g.Sum(s => s.UnitsSold),
                ProductsSold = g.Count(),
                TopProduct = g.OrderByDescending(s => s.Revenue).First().ProductName,
            })
            .OrderByDescending(c => c.Revenue)
            .ThenBy(c => c.Category, StringComparer.Ordinal)
            .ToList();

        return new
        {
            Period = Describe(window),
            CurrencyCode = "USD",
            TotalRevenue = perCategory.Sum(c => c.Revenue),
            TotalUnits = perCategory.Sum(c => c.UnitsSold),
            // Only the 500 best-selling products are rolled up; say so if that cut anything off.
            Partial = sales.Count == MaxProducts,
            Categories = perCategory,
        };
    }

    /// <summary>
    /// Both buyer groups side by side per category, compared here so the model reads a result
    /// rather than lining up two tool outputs itself, which it does unreliably.
    /// </summary>
    private async Task<object?> CompareCategoryPurchasesAsync(JsonElement args, CancellationToken cancellationToken)
    {
        const int MaxProducts = 500;

        var window = Window(args);
        var registered = await _ordering.GetProductSalesAsync(
            new ProductSalesQuery(window, "units", BuyerType.Registered, MaxProducts), cancellationToken);
        var guests = await _ordering.GetProductSalesAsync(
            new ProductSalesQuery(window, "units", BuyerType.Guest, MaxProducts), cancellationToken);

        var categories = (await _catalog.GetProductCategoriesAsync(
                [.. registered.Concat(guests).Select(s => s.ProductId).Distinct()], cancellationToken))
            .ToDictionary(c => c.ProductId, c => c.CategoryName);

        string CategoryOf(ProductSalesDto sale) => categories.GetValueOrDefault(sale.ProductId, "(unknown)");

        var byCategoryRegistered = registered.GroupBy(CategoryOf).ToDictionary(g => g.Key, g => g.ToList());
        var byCategoryGuests = guests.GroupBy(CategoryOf).ToDictionary(g => g.Key, g => g.ToList());

        var rows = byCategoryRegistered.Keys.Union(byCategoryGuests.Keys)
            .Select(category =>
            {
                var r = byCategoryRegistered.GetValueOrDefault(category) ?? [];
                var g = byCategoryGuests.GetValueOrDefault(category) ?? [];
                var registeredUnits = r.Sum(s => s.UnitsSold);
                var guestUnits = g.Sum(s => s.UnitsSold);

                return new
                {
                    Category = category,
                    RegisteredUnits = registeredUnits,
                    RegisteredRevenue = r.Sum(s => s.Revenue),
                    GuestUnits = guestUnits,
                    GuestRevenue = g.Sum(s => s.Revenue),
                    // Lists arrive ranked by units, so the first is the most bought.
                    TopRegisteredProduct = r.Count > 0 ? $"{r[0].ProductName} ({r[0].UnitsSold} units)" : null,
                    TopGuestProduct = g.Count > 0 ? $"{g[0].ProductName} ({g[0].UnitsSold} units)" : null,
                    BuysMoreUnits = guestUnits > registeredUnits ? "guests" : guestUnits < registeredUnits ? "registered" : "equal",
                };
            })
            .OrderByDescending(c => c.RegisteredUnits + c.GuestUnits)
            .ThenBy(c => c.Category, StringComparer.Ordinal)
            .ToList();

        return new
        {
            Period = Describe(window),
            CurrencyCode = "USD",
            CategoriesWhereGuestsBuyMore = rows.Where(c => c.BuysMoreUnits == "guests").Select(c => c.Category),
            CategoriesWhereRegisteredBuyMore = rows.Where(c => c.BuysMoreUnits == "registered").Select(c => c.Category),
            Partial = registered.Count == MaxProducts || guests.Count == MaxProducts,
            Categories = rows,
        };
    }

    private Task<object?> GetTopProductsByCategoryAsync(JsonElement args, CancellationToken cancellationToken) =>
        TopProductsByCategoryAsync(args, BuyerType.All, cancellationToken);

    /// <summary>
    /// The top products per category, counting all buyers, registered customers only or guests
    /// only. One implementation behind three tools: a separate tool per buyer type is easier for
    /// the model to pick correctly than a parameter it has to remember to set.
    /// </summary>
    private async Task<object?> TopProductsByCategoryAsync(
        JsonElement args,
        BuyerType buyers,
        CancellationToken cancellationToken)
    {
        const int MaxProducts = 500;

        var window = Window(args);
        var rankBy = Choice(args, "rank_by", "units", "units", "revenue");
        var perCategory = Number(args, "per_category", 3, 1, 20);
        var categoryFilter = Text(args, "category");

        // Every sold product, ranked once in SQL; grouping by category happens here because
        // the category lives in Catalog and the sales in Ordering.
        var sales = await _ordering.GetProductSalesAsync(
            new ProductSalesQuery(window, rankBy, buyers, MaxProducts),
            cancellationToken);

        var ids = sales.Select(s => s.ProductId).ToArray();
        var categories = (await _catalog.GetProductCategoriesAsync(ids, cancellationToken))
            .ToDictionary(c => c.ProductId, c => c.CategoryName);
        var current = (await _catalog.GetProductSnapshotsAsync(ids, cancellationToken))
            .ToDictionary(p => p.Id);

        var groups = sales
            .GroupBy(s => categories.GetValueOrDefault(s.ProductId, "(unknown)"))
            .Where(g => categoryFilter is null || g.Key.Contains(categoryFilter, StringComparison.OrdinalIgnoreCase))
            .Select(g => new
            {
                Category = g.Key,
                CategoryUnits = g.Sum(s => s.UnitsSold),
                CategoryRevenue = g.Sum(s => s.Revenue),
                ProductsSold = g.Count(),
                // Already ranked by the query, so the first N in each group are its top N.
                TopProducts = g.Take(perCategory).Select((s, index) => new
                {
                    Rank = index + 1,
                    s.ProductName,
                    s.Sku,
                    s.UnitsSold,
                    s.Revenue,
                    s.OrderCount,
                    CurrentStock = current.TryGetValue(s.ProductId, out var p) ? p.StockQuantity : (int?)null,
                }),
            })
            .OrderByDescending(g => rankBy == "units" ? g.CategoryUnits : g.CategoryRevenue)
            .ThenBy(g => g.Category, StringComparer.Ordinal)
            .ToList();

        return new
        {
            Period = Describe(window),
            Buyers = buyers switch
            {
                BuyerType.Registered => "registered customers only",
                BuyerType.Guest => "guest checkouts only",
                _ => "all buyers",
            },
            RankedBy = rankBy,
            CurrencyCode = "USD",
            CategoryFilter = categoryFilter,
            Count = groups.Count,
            Partial = sales.Count == MaxProducts,
            Categories = groups,
        };
    }

    private async Task<object?> GetOrderStatusBreakdownAsync(JsonElement args, CancellationToken cancellationToken)
    {
        var window = Window(args);
        var rows = await _ordering.GetOrderStatusBreakdownAsync(window, cancellationToken);

        return new
        {
            Period = Describe(window),
            CurrencyCode = "USD",
            TotalOrders = rows.Sum(r => r.OrderCount),
            TotalAmount = rows.Sum(r => r.Amount),
            Statuses = rows,
        };
    }

    private async Task<Dictionary<Guid, UserSummaryDto>> UsersByIdAsync(
        IEnumerable<Guid> ids,
        CancellationToken cancellationToken)
    {
        var distinct = ids.Distinct().ToArray();

        return distinct.Length == 0
            ? []
            : (await _identity.GetUserSummariesAsync(distinct, cancellationToken)).ToDictionary(u => u.Id);
    }

    /// <summary>The optional <c>from</c> / <c>to</c> pair every analytics tool takes.</summary>
    private static SalesWindow Window(JsonElement args)
    {
        var from = Date(args, "from");
        var to = Date(args, "to");

        if (from is not null && to is not null && from > to)
        {
            throw new ToolArgumentException("from must be on or before to.");
        }

        return new SalesWindow(from, to);
    }

    private static object Describe(SalesWindow window) => new
    {
        From = window.From?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "beginning",
        To = window.To?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "today",
    };

    /// <summary>One of a fixed set of values, case-insensitive; anything else is reported to the model.</summary>
    private static string Choice(JsonElement args, string name, string fallback, params string[] allowed)
    {
        var value = Text(args, name)?.ToLowerInvariant();

        if (value is null)
        {
            return fallback;
        }

        return allowed.Contains(value, StringComparer.Ordinal)
            ? value
            : throw new ToolArgumentException($"{name} must be one of {string.Join(", ", allowed)}.");
    }

    private static string? Text(JsonElement args, string name) =>
        args.ValueKind == JsonValueKind.Object
        && args.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.String
        && !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()!.Trim()
            : null;

    private static bool Flag(JsonElement args, string name) =>
        args.ValueKind == JsonValueKind.Object
        && args.TryGetProperty(name, out var value)
        && (value.ValueKind == JsonValueKind.True
            || (value.ValueKind == JsonValueKind.String && bool.TryParse(value.GetString(), out var parsed) && parsed));

    /// <summary>Models send numbers as numbers or as strings; accept both and clamp.</summary>
    private static int Number(JsonElement args, string name, int fallback, int min, int max)
    {
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty(name, out var value))
        {
            return fallback;
        }

        int? parsed = value.ValueKind switch
        {
            JsonValueKind.Number when value.TryGetInt32(out var n) => n,
            JsonValueKind.String when int.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) => n,
            _ => null,
        };

        return Math.Clamp(parsed ?? fallback, min, max);
    }

    private static DateOnly? Date(JsonElement args, string name)
    {
        var text = Text(args, name);

        if (text is null)
        {
            return null;
        }

        return DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : throw new ToolArgumentException($"{name} must be a date written yyyy-MM-dd.");
    }
}

/// <summary>One callable tool: what the model is told about it, who may use it and what it runs.</summary>
internal sealed record AssistantTool(
    string Name,
    string Description,
    IReadOnlyList<string> RequiredPermissions,
    string ParametersSchema,
    Func<JsonElement, CancellationToken, Task<object?>> InvokeAsync)
{
    /// <summary>
    /// The schema as the model sees it, with every optional argument also allowed to be null.
    /// Models write <c>"from": null</c> to mean "not given", and a provider that validates
    /// tool calls against the schema (Groq does) rejects the whole call otherwise. The
    /// argument readers already treat null as absent.
    /// </summary>
    public AssistantToolDefinition ToDefinition()
    {
        var schema = JsonNode.Parse(ParametersSchema)!.AsObject();
        var required = schema["required"]?.AsArray().Select(r => r!.GetValue<string>()).ToHashSet(StringComparer.Ordinal) ?? [];

        if (schema["properties"] is JsonObject properties)
        {
            foreach (var (name, node) in properties)
            {
                if (required.Contains(name) || node is not JsonObject property || property["type"] is not JsonValue type)
                {
                    continue;
                }

                property["type"] = new JsonArray(type.GetValue<string>(), "null");

                if (property["enum"] is JsonArray values)
                {
                    values.Add(null);
                }
            }
        }

        using var document = JsonDocument.Parse(schema.ToJsonString());
        return new AssistantToolDefinition(Name, Description, document.RootElement.Clone());
    }
}

/// <summary>The model passed an argument a tool cannot use. Reported back to the model, not to the caller.</summary>
internal sealed class ToolArgumentException(string message) : Exception(message);
