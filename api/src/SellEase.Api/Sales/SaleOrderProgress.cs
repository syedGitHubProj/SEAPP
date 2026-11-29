using Microsoft.EntityFrameworkCore;
using SellEase.Api.Data;
using SellEase.Api.Domain;

namespace SellEase.Api.Sales;

/// <summary>
/// Keeps a Sale Order's status in line with its factory orders, goods received and delivery:
/// Confirmed → Factory ordered (any line on an approved factory order) → In production (every line) →
/// Received (every line arrived) → Ready for delivery (a delivery is scheduled) → Delivered → Closed
/// (delivered and fully paid). Cancelled orders are left alone.
/// </summary>
public static class SaleOrderProgress
{
    /// <param name="ledger">When given, a newly completed order records its salesman's commission.</param>
    public static async Task SyncAsync(AppDbContext db, Guid saleOrderId, Finance.Ledger? ledger = null)
    {
        var order = await db.SaleOrders.Include(o => o.Lines).Include(o => o.Payments).FirstAsync(o => o.Id == saleOrderId);
        if (order.Status == SaleOrderStatus.Cancelled) return;

        var status = await WorkOutAsync(db, order);
        if (status != order.Status)
        {
            order.Status = status;
            order.UpdatedAt = DateTimeOffset.UtcNow;
        }
        if (ledger is not null) await Finance.Commissions.EarnIfCompletedAsync(db, ledger, order);
    }

    private static async Task<SaleOrderStatus> WorkOutAsync(AppDbContext db, SaleOrder order)
    {
        var deliveries = await db.Deliveries.Where(d => d.SaleOrderId == order.Id && d.Status != DeliveryStatus.Cancelled)
            .Select(d => d.Status).ToListAsync();
        if (deliveries.Contains(DeliveryStatus.Delivered))
            return SaleOrderEndpoints.PaidOf(order.Payments) >= order.Total ? SaleOrderStatus.Closed : SaleOrderStatus.Delivered;
        if (deliveries.Contains(DeliveryStatus.Scheduled)) return SaleOrderStatus.ReadyForDelivery;

        var lineIds = order.Lines.Select(l => l.Id).ToArray();
        var placed = await db.PurchaseOrderLines.Where(l => l.IsActive && lineIds.Contains(l.SaleOrderLineId))
            .Join(db.PurchaseOrders, l => l.PurchaseOrderId, p => p.Id, (l, p) => new
            {
                l.SaleOrderLineId,
                p.Status,
                Received = db.GoodsReceiptLines.Any(r => r.PurchaseOrderLineId == l.Id),
            })
            .ToListAsync();
        var approved = placed.Where(x => x.Status is PurchaseOrderStatus.Ordered or PurchaseOrderStatus.InProduction
            or PurchaseOrderStatus.PartlyReceived or PurchaseOrderStatus.Received).ToList();

        if (lineIds.All(id => approved.Any(x => x.SaleOrderLineId == id && x.Received))) return SaleOrderStatus.Received;
        var started = approved.Where(x => x.Status != PurchaseOrderStatus.Ordered || x.Received).Select(x => x.SaleOrderLineId).ToHashSet();
        if (lineIds.All(started.Contains)) return SaleOrderStatus.InProduction;
        return approved.Count > 0 ? SaleOrderStatus.FactoryOrdered : SaleOrderStatus.Confirmed;
    }
}
