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
}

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
