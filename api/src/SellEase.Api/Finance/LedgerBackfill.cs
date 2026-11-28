using Microsoft.EntityFrameworkCore;
using SellEase.Api.Common;
using SellEase.Api.Data;
using SellEase.Api.Domain;

namespace SellEase.Api.Finance;

/// <summary>
/// Posts journal entries for customer payments, goods received and deliveries recorded before the
/// ledger existed (Phase 3 data), so the books are complete. Runs with the database setup; safe to run
/// again: anything already posted is skipped.
/// </summary>
public static class LedgerBackfill
{
    public static async Task RunAsync(AppDbContext db, Ledger ledger, CancellationToken ct = default)
    {
        var posted = (await db.JournalEntries.Select(e => new { e.SourceType, e.SourceId }).ToListAsync(ct))
            .Select(x => (x.SourceType, x.SourceId)).ToHashSet();
        var deliveredAt = await db.Deliveries.Where(d => d.Status == DeliveryStatus.Delivered)
            .ToDictionaryAsync(d => d.SaleOrderId, d => d.DeliveredAt!.Value, ct);

        // Customer money, oldest first (a reversal needs the entry it reverses).
        var payments = await db.SalePayments.Where(p => true).OrderBy(p => p.At).ThenBy(p => p.Number).ToListAsync(ct);
        var orders = await db.SaleOrders.ToDictionaryAsync(o => o.Id, ct);
        foreach (var p in payments.Where(p => !posted.Contains((nameof(SalePayment), p.Id))))
        {
            var delivered = deliveredAt.TryGetValue(p.SaleOrderId, out var at) && p.At > at;
            await ledger.PostCustomerMoneyAsync(p, orders[p.SaleOrderId], delivered, checkDayOpen: false);
            await db.SaveChangesAsync(ct);
        }

        foreach (var r in await db.GoodsReceipts.Include(g => g.Lines).OrderBy(g => g.CreatedAt).ToListAsync(ct))
        {
            if (posted.Contains((nameof(GoodsReceipt), r.Id))) continue;
            var po = await db.PurchaseOrders.Include(x => x.Lines).FirstAsync(x => x.Id == r.PurchaseOrderId, ct);
            var cost = r.Lines.Sum(l => po.Lines.First(x => x.Id == l.PurchaseOrderLineId) is var x ? (x.UnitCost ?? 0) * x.Quantity : 0);
            await ledger.PostGoodsReceivedAsync(r, po, cost);
        }

        foreach (var d in await db.Deliveries.Where(d => d.Status == DeliveryStatus.Delivered).OrderBy(d => d.DeliveredAt).ToListAsync(ct))
        {
            if (posted.Contains((nameof(Delivery), d.Id))) continue;
            var order = orders[d.SaleOrderId];
            var paidBefore = payments.Where(p => p.SaleOrderId == order.Id && p.At <= d.DeliveredAt).Sum(p => p.Direction * p.Amount);
            var date = DateOnly.FromDateTime(d.DeliveredAt!.Value.ToOffset(BusinessTime.Offset).DateTime);
            await ledger.PostDeliveredAsync(d, order, paidBefore, await ledger.CostOfOrderAsync(order.Id), date, d.DeliveredAt.Value);
        }
        await db.SaveChangesAsync(ct);
    }
}
