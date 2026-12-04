namespace ShopHub.Modules.Ordering.Contracts;

/// <summary>
/// Ordering's public surface to other modules and to the dashboard composition
/// (spec §9.3, §10).
/// </summary>
public interface IOrderingModuleApi
{
    /// <summary>Totals for one customer's dashboard (spec §10.2).</summary>
    Task<CustomerOrderSummaryDto> GetCustomerSummaryAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Order and revenue aggregates over a window, for the admin dashboard (spec §10.1).
    /// <para>
    /// Returns only days that have data. The caller zero-fills the gaps, because a chart
    /// that silently omits quiet days lies about them.
    /// </para>
    /// </summary>
    Task<SalesAggregatesDto> GetSalesAggregatesAsync(
        DateOnly fromInclusive,
        DateOnly toInclusive,
        CancellationToken cancellationToken = default);

    /// <summary>One customer's daily order count and spend, for their dashboard chart (spec §10.2).</summary>
    Task<IReadOnlyList<DailySalesDto>> GetCustomerDailyAsync(
        Guid userId,
        DateOnly fromInclusive,
        DateOnly toInclusive,
        CancellationToken cancellationToken = default);

    /// <summary>The customer's most recent orders, bounded (spec §10.2).</summary>
    Task<IReadOnlyList<RecentOrderDto>> GetCustomerRecentOrdersAsync(
        Guid userId,
        int take,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// One order with its lines, by the customer-facing order number (<c>SH-…</c>), or null.
    /// The shipping address is reduced to name, city and country on purpose: the assistant
    /// that reads this has no use for a street address or a phone number.
    /// </summary>
    Task<OrderDetailDto?> GetOrderByNumberAsync(string orderNumber, CancellationToken cancellationToken = default);

    /// <summary>
    /// The most recent orders across every customer, newest first, optionally narrowed to one
    /// status, capped at <paramref name="take"/>. An unknown status returns no rows rather
    /// than ignoring the filter.
    /// </summary>
    Task<IReadOnlyList<OrderListItemDto>> GetRecentOrdersAsync(
        string? status,
        int take,
        CancellationToken cancellationToken = default);

    // --- Sales analytics -------------------------------------------------
    // Every method below counts revenue orders only (cancelled and refunded are not sales),
    // aggregates in SQL, takes an optional inclusive UTC date window (null = all time) and
    // returns a bounded list. Customer names are Identity's: callers resolve the user ids.

    /// <summary>Registered customers ranked by spend or by number of orders.</summary>
    Task<IReadOnlyList<CustomerRankingDto>> GetTopCustomersAsync(
        CustomerRankingQuery query,
        CancellationToken cancellationToken = default);

    /// <summary>What one customer bought, product by product, biggest spend first.</summary>
    Task<IReadOnlyList<ProductSalesDto>> GetCustomerProductPurchasesAsync(
        Guid userId,
        SalesWindow window,
        int take,
        CancellationToken cancellationToken = default);

    /// <summary>How registered customers split into one-time, repeat and frequent buyers.</summary>
    Task<CustomerSegmentsDto> GetCustomerSegmentsAsync(
        SalesWindow window,
        CancellationToken cancellationToken = default);

    /// <summary>Guest checkouts against registered ones, the top guest buyers and what guests buy.</summary>
    Task<GuestOrderSummaryDto> GetGuestOrderSummaryAsync(
        SalesWindow window,
        int take,
        CancellationToken cancellationToken = default);

    /// <summary>Products ranked by revenue or by units sold.</summary>
    Task<IReadOnlyList<ProductSalesDto>> GetProductSalesAsync(
        ProductSalesQuery query,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Order count and amount per status, cancelled and refunded included, because this one
    /// answers "how many were cancelled" rather than "how much did we sell".
    /// </summary>
    Task<IReadOnlyList<OrderStatusCountDto>> GetOrderStatusBreakdownAsync(
        SalesWindow window,
        CancellationToken cancellationToken = default);
}

/// <summary>An inclusive UTC date range; either end may be open.</summary>
public sealed record SalesWindow(DateOnly? From, DateOnly? To)
{
    public static SalesWindow AllTime { get; } = new(null, null);
}

/// <summary>Who to count: everyone, registered customers only or guest checkouts only.</summary>
public enum BuyerType
{
    All = 1,
    Registered = 2,
    Guest = 3,
}

/// <summary>
/// <see cref="RankBy"/> is <c>spend</c> or <c>orders</c>. <see cref="MinOrders"/> keeps only
/// customers with at least that many orders, which is how "frequent buyers" is asked.
/// </summary>
public sealed record CustomerRankingQuery(SalesWindow Window, string RankBy, int MinOrders, int Take);

public sealed record CustomerRankingDto(
    Guid UserId,
    int OrderCount,
    int UnitsBought,
    decimal TotalSpent,
    decimal AverageOrderValue,
    DateTime FirstOrderUtc,
    DateTime LastOrderUtc,
    string CurrencyCode);

/// <summary><see cref="RankBy"/> is <c>revenue</c> or <c>units</c>.</summary>
public sealed record ProductSalesQuery(SalesWindow Window, string RankBy, BuyerType Buyers, int Take);

/// <summary>One product's sales: how many orders it was in, units sold and revenue.</summary>
public sealed record ProductSalesDto(
    Guid ProductId,
    string ProductName,
    string Sku,
    int OrderCount,
    int UnitsSold,
    decimal Revenue);

public sealed record CustomerSegmentsDto(
    int CustomersWithOrders,
    int OneTimeCustomers,
    int RepeatCustomers,
    int FrequentCustomers,
    int FrequentThreshold,
    decimal RepeatRatePercent,
    decimal AverageOrdersPerCustomer,
    decimal AverageSpendPerCustomer,
    string CurrencyCode);

public sealed record GuestOrderSummaryDto(
    int GuestOrders,
    int DistinctGuests,
    decimal GuestRevenue,
    decimal GuestAverageOrderValue,
    int GuestUnits,
    int RegisteredOrders,
    decimal RegisteredRevenue,
    decimal GuestShareOfRevenuePercent,
    string CurrencyCode,
    IReadOnlyList<GuestBuyerDto> TopGuests,
    IReadOnlyList<ProductSalesDto> TopGuestProducts);

/// <summary>A guest buyer, from the guest checkout profile their orders were placed with.</summary>
public sealed record GuestBuyerDto(
    string FullName,
    string Email,
    int OrderCount,
    decimal TotalSpent,
    DateTime LastOrderUtc,
    bool HasSinceRegistered);

public sealed record OrderStatusCountDto(string Status, int OrderCount, decimal Amount);

/// <summary>An order as a list row. <see cref="UserId"/> is null for a guest checkout.</summary>
public sealed record OrderListItemDto(
    Guid Id,
    string OrderNumber,
    Guid? UserId,
    DateTime PlacedUtc,
    string Status,
    decimal GrandTotal,
    string CurrencyCode,
    int ItemCount);

/// <summary>One order in full, with its snapshotted lines.</summary>
public sealed record OrderDetailDto(
    Guid Id,
    string OrderNumber,
    Guid? UserId,
    DateTime PlacedUtc,
    string Status,
    string PaymentMethod,
    string PaymentStatus,
    decimal SubTotal,
    decimal DiscountTotal,
    decimal TaxTotal,
    decimal ShippingTotal,
    decimal GrandTotal,
    string CurrencyCode,
    string? AppliedOfferCode,
    string ShipToName,
    string ShipToCity,
    string ShipToCountry,
    IReadOnlyList<OrderLineDto> Lines);

/// <summary>One line of an order, as snapshotted when it was placed.</summary>
public sealed record OrderLineDto(
    Guid ProductId,
    string ProductName,
    string Sku,
    decimal UnitPrice,
    int Quantity,
    decimal LineTotal);

public sealed record RecentOrderDto(
    Guid Id,
    string OrderNumber,
    DateTime PlacedUtc,
    string Status,
    decimal GrandTotal,
    string CurrencyCode,
    int ItemCount);

public sealed record CustomerOrderSummaryDto(
    int TotalOrders,
    decimal TotalSpent,
    int OrdersLast30Days,
    decimal SpentLast30Days,
    int PendingOrders,
    string CurrencyCode);

/// <summary>Aggregates for the admin dashboard, all computed in SQL rather than in memory.</summary>
public sealed record SalesAggregatesDto(
    int OrderCount,
    decimal Revenue,
    IReadOnlyList<DailySalesDto> PerDay,
    IReadOnlyList<CategoryRevenueDto> TopProductsByRevenue);

public sealed record DailySalesDto(DateOnly Day, int OrderCount, decimal Revenue);

/// <summary>
/// Revenue grouped by product. Named by product id because Ordering cannot resolve a
/// category - that is Catalog's schema and there is no join across it (spec §4.2).
/// The dashboard maps ids to names through Catalog's Contracts.
/// </summary>
public sealed record CategoryRevenueDto(Guid ProductId, string ProductName, decimal Revenue, int UnitsSold);
