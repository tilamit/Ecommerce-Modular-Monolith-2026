using Microsoft.EntityFrameworkCore;
using ShopHub.Modules.Ordering.Contracts;
using ShopHub.Modules.Ordering.Domain;
using ShopHub.Modules.Ordering.Persistence;
using ShopHub.Shared.Kernel.Abstractions;

namespace ShopHub.Modules.Ordering.Infrastructure;

/// <summary>
/// Ordering's implementation of its own Contracts interface (spec §4.3). Every method
/// aggregates in SQL and projects to a DTO - no entity leaves this class.
/// </summary>
internal sealed class OrderingModuleApi(OrderingDbContext db, IClock clock) : IOrderingModuleApi
{
    /// <summary>Statuses that count as revenue. A cancelled order is not a sale.</summary>
    private static readonly OrderStatus[] RevenueStatuses =
    [
        OrderStatus.Pending,
        OrderStatus.Confirmed,
        OrderStatus.Processing,
        OrderStatus.Shipped,
        OrderStatus.Delivered,
    ];

    private const int TopProductCount = 5;

    /// <summary>Orders at or above which a customer counts as a frequent buyer.</summary>
    private const int FrequentThreshold = 5;

    /// <summary>Every order in this store is in USD (see <see cref="GetCustomerSummaryAsync"/>).</summary>
    private const string Currency = "USD";

    public async Task<CustomerOrderSummaryDto> GetCustomerSummaryAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var since = clock.UtcNow.AddDays(-30);

        var totals = await db.Orders
            .Where(o => o.UserId == userId && RevenueStatuses.Contains(o.Status))
            .GroupBy(_ => 1)
            .Select(g => new
            {
                TotalOrders = g.Count(),
                TotalSpent = g.Sum(o => o.GrandTotal),
                OrdersLast30Days = g.Count(o => o.PlacedUtc >= since),
                SpentLast30Days = g.Where(o => o.PlacedUtc >= since).Sum(o => o.GrandTotal),
                PendingOrders = g.Count(o => o.Status == OrderStatus.Pending),
            })
            .FirstOrDefaultAsync(cancellationToken);

        return totals is null
            ? new CustomerOrderSummaryDto(0, 0m, 0, 0m, 0, "USD")
            : new CustomerOrderSummaryDto(
                totals.TotalOrders,
                totals.TotalSpent,
                totals.OrdersLast30Days,
                totals.SpentLast30Days,
                totals.PendingOrders,
                "USD");
    }

    public async Task<IReadOnlyList<DailySalesDto>> GetCustomerDailyAsync(
        Guid userId,
        DateOnly fromInclusive,
        DateOnly toInclusive,
        CancellationToken cancellationToken = default)
    {
        var from = fromInclusive.ToDateTime(TimeOnly.MinValue);
        var to = toInclusive.ToDateTime(TimeOnly.MaxValue);

        var rows = await db.Orders
            .Where(o => o.UserId == userId
                && o.PlacedUtc >= from
                && o.PlacedUtc <= to
                && RevenueStatuses.Contains(o.Status))
            .GroupBy(o => o.PlacedUtc.Date)
            .Select(g => new { Day = g.Key, OrderCount = g.Count(), Revenue = g.Sum(o => o.GrandTotal) })
            .ToListAsync(cancellationToken);

        return [.. rows
            .Select(r => new DailySalesDto(DateOnly.FromDateTime(r.Day), r.OrderCount, r.Revenue))
            .OrderBy(r => r.Day)];
    }

    public async Task<IReadOnlyList<RecentOrderDto>> GetCustomerRecentOrdersAsync(
        Guid userId,
        int take,
        CancellationToken cancellationToken = default) =>
        await db.Orders
            .Where(o => o.UserId == userId)
            .OrderByDescending(o => o.PlacedUtc)
            .ThenBy(o => o.Id)
            .Take(Math.Clamp(take, 1, 50))
            .Select(o => new RecentOrderDto(
                o.Id,
                o.OrderNumber,
                o.PlacedUtc,
                o.Status.ToString(),
                o.GrandTotal,
                o.CurrencyCode,
                o.Items.Count))
            .ToListAsync(cancellationToken);

    public async Task<OrderDetailDto?> GetOrderByNumberAsync(
        string orderNumber,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(orderNumber))
        {
            return null;
        }

        var number = orderNumber.Trim().ToUpperInvariant();

        return await db.Orders
            .Where(o => o.OrderNumber == number)
            .Select(o => new OrderDetailDto(
                o.Id,
                o.OrderNumber,
                o.UserId,
                o.PlacedUtc,
                o.Status.ToString(),
                o.PaymentMethod.ToString(),
                o.PaymentStatus.ToString(),
                o.SubTotal,
                o.DiscountTotal,
                o.TaxTotal,
                o.ShippingTotal,
                o.GrandTotal,
                o.CurrencyCode,
                o.AppliedOfferCode,
                o.ShippingAddress.FullName,
                o.ShippingAddress.City,
                o.ShippingAddress.Country,
                o.Items
                    .OrderBy(i => i.ProductNameSnapshot)
                    .ThenBy(i => i.Id)
                    .Select(i => new OrderLineDto(
                        i.ProductId,
                        i.ProductNameSnapshot,
                        i.SkuSnapshot,
                        i.UnitPrice,
                        i.Quantity,
                        i.LineTotal))
                    .ToList()))
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<OrderListItemDto>> GetRecentOrdersAsync(
        string? status,
        int take,
        CancellationToken cancellationToken = default)
    {
        var orders = db.Orders.AsQueryable();

        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<OrderStatus>(status.Trim(), ignoreCase: true, out var parsed)
                || !Enum.IsDefined(parsed))
            {
                return [];
            }

            orders = orders.Where(o => o.Status == parsed);
        }

        return await orders
            .OrderByDescending(o => o.PlacedUtc)
            .ThenBy(o => o.Id)
            .Take(Math.Clamp(take, 1, 50))
            .Select(o => new OrderListItemDto(
                o.Id,
                o.OrderNumber,
                o.UserId,
                o.PlacedUtc,
                o.Status.ToString(),
                o.GrandTotal,
                o.CurrencyCode,
                o.Items.Count))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<CustomerRankingDto>> GetTopCustomersAsync(
        CustomerRankingQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        var orders = SalesIn(query.Window).Where(o => o.UserId != null);
        var minOrders = Math.Max(1, query.MinOrders);

        var perCustomer = orders
            .GroupBy(o => o.UserId)
            .Select(g => new
            {
                UserId = g.Key,
                OrderCount = g.Count(),
                TotalSpent = g.Sum(o => o.GrandTotal),
                FirstOrderUtc = g.Min(o => o.PlacedUtc),
                LastOrderUtc = g.Max(o => o.PlacedUtc),
            })
            .Where(c => c.OrderCount >= minOrders);

        var ranked = string.Equals(query.RankBy, "orders", StringComparison.OrdinalIgnoreCase)
            ? perCustomer.OrderByDescending(c => c.OrderCount).ThenByDescending(c => c.TotalSpent).ThenBy(c => c.UserId)
            : perCustomer.OrderByDescending(c => c.TotalSpent).ThenByDescending(c => c.OrderCount).ThenBy(c => c.UserId);

        var rows = await ranked.Take(Math.Clamp(query.Take, 1, 50)).ToListAsync(cancellationToken);

        var ids = rows.Select(r => r.UserId).ToArray();
        var units = await (
                from item in db.OrderItems
                join order in orders on item.OrderId equals order.Id
                where ids.Contains(order.UserId)
                group item.Quantity by order.UserId into g
                select new { UserId = g.Key, Units = g.Sum() })
            .ToDictionaryAsync(u => u.UserId!.Value, u => u.Units, cancellationToken);

        return [.. rows.Select(r => new CustomerRankingDto(
            r.UserId!.Value,
            r.OrderCount,
            units.GetValueOrDefault(r.UserId!.Value),
            r.TotalSpent,
            Math.Round(r.TotalSpent / r.OrderCount, 2),
            r.FirstOrderUtc,
            r.LastOrderUtc,
            Currency))];
    }

    public async Task<IReadOnlyList<ProductSalesDto>> GetCustomerProductPurchasesAsync(
        Guid userId,
        SalesWindow window,
        int take,
        CancellationToken cancellationToken = default) =>
        await ProductSalesAsync(
            SalesIn(window).Where(o => o.UserId == userId),
            byUnits: false,
            Math.Clamp(take, 1, 50),
            cancellationToken);

    public async Task<CustomerSegmentsDto> GetCustomerSegmentsAsync(
        SalesWindow window,
        CancellationToken cancellationToken = default)
    {
        var registered = SalesIn(window).Where(o => o.UserId != null);

        // Counted over a per-customer subquery, so the counting happens in SQL rather than by
        // pulling one row per customer into memory (spec §10.1).
        var perCustomer = registered.GroupBy(o => o.UserId).Select(g => g.Count());

        var customers = await perCustomer.CountAsync(cancellationToken);
        var oneTime = await perCustomer.CountAsync(orders => orders == 1, cancellationToken);
        var frequent = await perCustomer.CountAsync(orders => orders >= FrequentThreshold, cancellationToken);

        var totals = await registered
            .GroupBy(_ => 1)
            .Select(g => new { Orders = g.Count(), Spent = g.Sum(o => o.GrandTotal) })
            .FirstOrDefaultAsync(cancellationToken);

        return new CustomerSegmentsDto(
            customers,
            oneTime,
            customers - oneTime,
            frequent,
            FrequentThreshold,
            Percent(customers - oneTime, customers),
            customers == 0 ? 0m : Math.Round((decimal)(totals?.Orders ?? 0) / customers, 2),
            customers == 0 ? 0m : Math.Round((totals?.Spent ?? 0m) / customers, 2),
            Currency);
    }

    public async Task<GuestOrderSummaryDto> GetGuestOrderSummaryAsync(
        SalesWindow window,
        int take,
        CancellationToken cancellationToken = default)
    {
        var limit = Math.Clamp(take, 1, 20);
        var sales = SalesIn(window);
        var guests = sales.Where(o => o.UserId == null);

        var guestTotals = await guests
            .GroupBy(_ => 1)
            .Select(g => new { Orders = g.Count(), Revenue = g.Sum(o => o.GrandTotal) })
            .FirstOrDefaultAsync(cancellationToken);

        var registeredTotals = await sales
            .Where(o => o.UserId != null)
            .GroupBy(_ => 1)
            .Select(g => new { Orders = g.Count(), Revenue = g.Sum(o => o.GrandTotal) })
            .FirstOrDefaultAsync(cancellationToken);

        var distinctGuests = await guests
            .Where(o => o.GuestCheckoutProfileId != null)
            .Select(o => o.GuestCheckoutProfileId)
            .Distinct()
            .CountAsync(cancellationToken);

        var guestUnits = await (
                from item in db.OrderItems
                join order in guests on item.OrderId equals order.Id
                select item.Quantity)
            .SumAsync(cancellationToken);

        var topGuestRows = await guests
            .Where(o => o.GuestCheckoutProfileId != null)
            .GroupBy(o => o.GuestCheckoutProfileId)
            .Select(g => new
            {
                ProfileId = g.Key,
                OrderCount = g.Count(),
                TotalSpent = g.Sum(o => o.GrandTotal),
                LastOrderUtc = g.Max(o => o.PlacedUtc),
            })
            .OrderByDescending(g => g.TotalSpent)
            .ThenByDescending(g => g.OrderCount)
            .ThenBy(g => g.ProfileId)
            .Take(limit)
            .ToListAsync(cancellationToken);

        var profileIds = topGuestRows.Select(r => r.ProfileId!.Value).ToArray();
        var profiles = await db.GuestCheckoutProfiles
            .Where(p => profileIds.Contains(p.Id))
            .Select(p => new { p.Id, p.FullName, p.Email, p.LinkedUserId })
            .ToDictionaryAsync(p => p.Id, cancellationToken);

        var topGuests = topGuestRows
            .Where(r => profiles.ContainsKey(r.ProfileId!.Value))
            .Select(r =>
            {
                var profile = profiles[r.ProfileId!.Value];
                return new GuestBuyerDto(
                    profile.FullName,
                    profile.Email,
                    r.OrderCount,
                    r.TotalSpent,
                    r.LastOrderUtc,
                    profile.LinkedUserId is not null);
            })
            .ToList();

        var guestRevenue = guestTotals?.Revenue ?? 0m;
        var registeredRevenue = registeredTotals?.Revenue ?? 0m;
        var guestOrders = guestTotals?.Orders ?? 0;

        return new GuestOrderSummaryDto(
            guestOrders,
            distinctGuests,
            guestRevenue,
            guestOrders == 0 ? 0m : Math.Round(guestRevenue / guestOrders, 2),
            guestUnits,
            registeredTotals?.Orders ?? 0,
            registeredRevenue,
            Percent(guestRevenue, guestRevenue + registeredRevenue),
            Currency,
            topGuests,
            await ProductSalesAsync(guests, byUnits: false, limit, cancellationToken));
    }

    public async Task<IReadOnlyList<ProductSalesDto>> GetProductSalesAsync(
        ProductSalesQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        var orders = query.Buyers switch
        {
            BuyerType.Registered => SalesIn(query.Window).Where(o => o.UserId != null),
            BuyerType.Guest => SalesIn(query.Window).Where(o => o.UserId == null),
            _ => SalesIn(query.Window),
        };

        // Up to 500 so a caller can roll products up by category; a ranked list asks for less.
        return await ProductSalesAsync(
            orders,
            string.Equals(query.RankBy, "units", StringComparison.OrdinalIgnoreCase),
            Math.Clamp(query.Take, 1, 500),
            cancellationToken);
    }

    public async Task<IReadOnlyList<OrderStatusCountDto>> GetOrderStatusBreakdownAsync(
        SalesWindow window,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(window);

        var rows = await InWindow(db.Orders, window)
            .GroupBy(o => o.Status)
            .Select(g => new { Status = g.Key, OrderCount = g.Count(), Amount = g.Sum(o => o.GrandTotal) })
            .ToListAsync(cancellationToken);

        return [.. rows
            .OrderBy(r => r.Status)
            .Select(r => new OrderStatusCountDto(r.Status.ToString(), r.OrderCount, r.Amount))];
    }

    /// <summary>Line-level sales for a set of orders, grouped by product. Names are the snapshots taken at sale time.</summary>
    private async Task<List<ProductSalesDto>> ProductSalesAsync(
        IQueryable<Order> orders,
        bool byUnits,
        int take,
        CancellationToken cancellationToken)
    {
        var perProduct =
            from item in db.OrderItems
            join order in orders on item.OrderId equals order.Id
            group item by item.ProductId into g
            select new
            {
                ProductId = g.Key,
                ProductName = g.Max(i => i.ProductNameSnapshot),
                Sku = g.Max(i => i.SkuSnapshot),
                OrderCount = g.Select(i => i.OrderId).Distinct().Count(),
                UnitsSold = g.Sum(i => i.Quantity),
                Revenue = g.Sum(i => i.LineTotal),
            };

        var ranked = byUnits
            ? perProduct.OrderByDescending(p => p.UnitsSold).ThenByDescending(p => p.Revenue).ThenBy(p => p.ProductId)
            : perProduct.OrderByDescending(p => p.Revenue).ThenByDescending(p => p.UnitsSold).ThenBy(p => p.ProductId);

        var rows = await ranked.Take(take).ToListAsync(cancellationToken);

        return [.. rows.Select(r => new ProductSalesDto(
            r.ProductId,
            r.ProductName ?? string.Empty,
            r.Sku ?? string.Empty,
            r.OrderCount,
            r.UnitsSold,
            r.Revenue))];
    }

    /// <summary>Revenue orders in a window. A cancelled or refunded order is not a sale.</summary>
    private IQueryable<Order> SalesIn(SalesWindow window)
    {
        ArgumentNullException.ThrowIfNull(window);
        return InWindow(db.Orders.Where(o => RevenueStatuses.Contains(o.Status)), window);
    }

    private static IQueryable<Order> InWindow(IQueryable<Order> orders, SalesWindow window)
    {
        if (window.From is { } from)
        {
            var start = from.ToDateTime(TimeOnly.MinValue);
            orders = orders.Where(o => o.PlacedUtc >= start);
        }

        if (window.To is { } to)
        {
            var end = to.ToDateTime(TimeOnly.MaxValue);
            orders = orders.Where(o => o.PlacedUtc <= end);
        }

        return orders;
    }

    private static decimal Percent(decimal part, decimal whole) =>
        whole == 0 ? 0m : Math.Round(part * 100 / whole, 1);

    public async Task<SalesAggregatesDto> GetSalesAggregatesAsync(
        DateOnly fromInclusive,
        DateOnly toInclusive,
        CancellationToken cancellationToken = default)
    {
        var from = fromInclusive.ToDateTime(TimeOnly.MinValue);
        var to = toInclusive.ToDateTime(TimeOnly.MaxValue);

        var inWindow = db.Orders.Where(o =>
            o.PlacedUtc >= from
            && o.PlacedUtc <= to
            && RevenueStatuses.Contains(o.Status));

        // GROUP BY CAST(PlacedUtc AS date) in SQL, never by pulling rows into memory
        // (spec §10.1).
        var perDay = await inWindow
            .GroupBy(o => o.PlacedUtc.Date)
            .Select(g => new { Day = g.Key, OrderCount = g.Count(), Revenue = g.Sum(o => o.GrandTotal) })
            .ToListAsync(cancellationToken);

        // Projected to an anonymous type first: EF cannot translate a GroupBy whose
        // Select constructs a record with aggregate arguments, so the DTO is built after
        // materialisation. The grouping and the SUMs still run in SQL.
        var topRows = await db.OrderItems
            .Where(i => db.Orders.Any(o => o.Id == i.OrderId
                && o.PlacedUtc >= from
                && o.PlacedUtc <= to
                && RevenueStatuses.Contains(o.Status)))
            .GroupBy(i => new { i.ProductId, i.ProductNameSnapshot })
            .Select(g => new
            {
                g.Key.ProductId,
                g.Key.ProductNameSnapshot,
                Revenue = g.Sum(i => i.LineTotal),
                UnitsSold = g.Sum(i => i.Quantity),
            })
            .OrderByDescending(r => r.Revenue)
            .Take(TopProductCount)
            .ToListAsync(cancellationToken);

        var topProducts = topRows
            .Select(r => new CategoryRevenueDto(r.ProductId, r.ProductNameSnapshot, r.Revenue, r.UnitsSold))
            .ToList();

        return new SalesAggregatesDto(
            perDay.Sum(d => d.OrderCount),
            perDay.Sum(d => d.Revenue),
            // Only days with data. The caller zero-fills, because a chart that omits quiet
            // days lies about them (spec §10.1).
            [.. perDay
                .Select(d => new DailySalesDto(DateOnly.FromDateTime(d.Day), d.OrderCount, d.Revenue))
                .OrderBy(d => d.Day)],
            topProducts);
    }
}
