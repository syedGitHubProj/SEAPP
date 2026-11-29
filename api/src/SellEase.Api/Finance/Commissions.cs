using Microsoft.EntityFrameworkCore;
using SellEase.Api.Common;
using SellEase.Api.Data;
using SellEase.Api.Domain;

namespace SellEase.Api.Finance;

/// <summary>
/// Salesmen's commission. When a Sale Order is completed (delivered and fully paid), the salesman who
/// took it earns their commission percentage of the order total, or their fixed amount per order, if their
/// staff record has one. It is
/// recorded once per order, as an expense owed to them, and paid later.
/// </summary>
public static class Commissions
{
    /// <summary>Records the commission for a completed order, in the save in progress. Safe to call more than once.</summary>
    public static async Task EarnIfCompletedAsync(AppDbContext db, Ledger ledger, SaleOrder order)
    {
        if (order.Status != SaleOrderStatus.Closed) return;
        if (db.SalesCommissions.Local.Any(c => c.SaleOrderId == order.Id) || await db.SalesCommissions.AnyAsync(c => c.SaleOrderId == order.Id)) return;
        var staff = await db.Workers.FirstOrDefaultAsync(w => w.UserId == order.SalesmanId && w.IsActive && (w.CommissionPercent > 0 || w.CommissionFixed > 0));
        if (staff is null) return;

        var isFixed = staff.CommissionFixed > 0;
        var amount = isFixed ? staff.CommissionFixed!.Value : Math.Round(order.Total * staff.CommissionPercent!.Value / 100m, 2, MidpointRounding.AwayFromZero);
        if (amount <= 0) return;
        var commission = new SalesCommission
        {
            Id = Guid.CreateVersion7(),
            SaleOrderId = order.Id,
            WorkerId = staff.Id,
            Percent = isFixed ? 0 : staff.CommissionPercent!.Value,
            IsFixed = isFixed,
            BaseAmount = order.Total,
            Amount = amount,
            EarnedOn = BusinessTime.Today,
        };
        db.SalesCommissions.Add(commission);
        var entry = new Ledger.Entry(nameof(SalesCommission), commission.Id, isFixed ? $"{order.Number} commission (fixed) to {staff.Name}" : $"{order.Number} commission {commission.Percent:0.##}% to {staff.Name}")
            .Debit(await ledger.IdOfAsync(Accounts.Commission), amount, saleOrderId: order.Id, workerId: staff.Id)
            .Credit(await ledger.IdOfAsync(Accounts.CommissionPayable), amount, workerId: staff.Id);
        await ledger.PostAsync(entry, checkDayOpen: false);
    }
}
