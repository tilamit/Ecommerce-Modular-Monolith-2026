using System.Globalization;
using System.Text.Json;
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
    public AssistantToolDefinition ToDefinition()
    {
        using var schema = JsonDocument.Parse(ParametersSchema);
        return new AssistantToolDefinition(Name, Description, schema.RootElement.Clone());
    }
}

/// <summary>The model passed an argument a tool cannot use. Reported back to the model, not to the caller.</summary>
internal sealed class ToolArgumentException(string message) : Exception(message);
