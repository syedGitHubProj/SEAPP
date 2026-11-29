using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SellEase.Api.Auth;
using SellEase.Api.Common;
using SellEase.Api.Data;
using SellEase.Api.Domain;
using SellEase.Api.Finance;
using SellEase.Api.Sales;

namespace SellEase.Api.Reports;

/// <summary>
/// Reports for any dates (Manager and Admin), worked out from the ledger and the records:
/// profit and loss, balance sheet, sales, purchases, what customers owe, what is owed to factories,
/// and profit per order. Each can be downloaded as Excel or PDF.
/// </summary>
public static class ReportEndpoints
{
    public sealed record AmountRow(string Name, decimal Amount);

    public sealed record ProfitLossDto(
        DateOnly From, DateOnly To, decimal Sales, decimal CostOfSales, decimal GrossProfit, decimal GrossMarginPct,
        AmountRow[] Expenses, decimal TotalExpenses, decimal NetOperatingProfit, decimal OperatingMarginPct);

    public sealed record BalanceSheetDto(
        DateOnly Date, AmountRow[] Assets, decimal TotalAssets, AmountRow[] Liabilities, decimal TotalLiabilities,
        AmountRow[] Equity, decimal TotalEquity, bool Balanced);

    public sealed record SalesRow(string Number, DateOnly OrderDate, string Customer, string Salesman, string Status, decimal Total, decimal Paid, decimal Balance);
    public sealed record SalesReportDto(DateOnly From, DateOnly To, SalesRow[] Orders, decimal OrdersTotal, decimal DeliveredSales, decimal Collections);

    public sealed record PurchaseRow(string Number, DateOnly OrderDate, string Factory, string SaleOrder, string Status, decimal Cost);
    public sealed record PurchasesReportDto(DateOnly From, DateOnly To, PurchaseRow[] Orders, decimal OrderedTotal, decimal ReceivedValue, decimal PaidToFactories);

    public sealed record ReceivableRow(string Number, string Customer, string Phone, DateOnly OrderDate, string Status, bool Delivered, decimal Total, decimal Paid, decimal Balance);
    public sealed record ReceivablesDto(ReceivableRow[] Rows, decimal Total, decimal DueNow);

    public sealed record PayablesDto(FinanceEndpoints.FactoryBalanceDto[] Rows, decimal TotalOwed, decimal TotalAdvances);

    public sealed record OrderProfitRow(string Number, DateOnly DeliveredOn, string Customer, decimal Selling, decimal FactoryCost, decimal DirectExpenses, decimal Profit, decimal MarginPct);
    public sealed record OrderProfitDto(DateOnly From, DateOnly To, OrderProfitRow[] Rows, decimal Selling, decimal FactoryCost, decimal DirectExpenses, decimal Profit);

    public sealed record SummaryDto(decimal SalesThisWeek, decimal CollectionsThisWeek, decimal NetProfitThisMonth, decimal Receivables, decimal Payables, decimal CashToday,
        decimal CommissionOwed = 0);

    public sealed record CommissionOrderRow(string SaleOrderNumber, DateOnly EarnedOn, decimal OrderTotal, decimal Percent, decimal Amount, decimal Outstanding, bool IsFixed = false);
    public sealed record CommissionSalesmanRow(
        Guid StaffId, string Name, decimal? Percent, decimal? Fixed, decimal EarnedInPeriod, decimal PaidInPeriod, decimal OwedNow, CommissionOrderRow[] Orders);
    public sealed record CommissionReportDto(DateOnly From, DateOnly To, CommissionSalesmanRow[] Rows, decimal EarnedInPeriod, decimal PaidInPeriod, decimal OwedNow);

    private static string Camel(Enum value) => JsonNamingPolicy.CamelCase.ConvertName(value.ToString());

    /// <summary>The dates asked for, or this month so far.</summary>
    public static (DateOnly From, DateOnly To) PeriodOf(DateOnly? from, DateOnly? to)
    {
        var today = BusinessTime.Today;
        var end = to ?? today;
        var start = from ?? new DateOnly(end.Year, end.Month, 1);
        return start <= end ? (start, end) : (end, start);
    }

    public static decimal Pct(decimal part, decimal whole) => whole == 0 ? 0 : Math.Round(part * 100 / whole, 1);

    public static void MapReportEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/reports").RequireAuthorization(Permissions.OperationsManage);
        group.MapGet("/profit-loss", (AppDbContext db, DateOnly? from, DateOnly? to) => ProfitLossAsync(db, from, to));
        group.MapGet("/balance-sheet", (AppDbContext db, DateOnly? date) => BalanceSheetAsync(db, date));
        group.MapGet("/sales", (AppDbContext db, DateOnly? from, DateOnly? to) => SalesAsync(db, from, to));
        group.MapGet("/purchases", (AppDbContext db, DateOnly? from, DateOnly? to) => PurchasesAsync(db, from, to));
        group.MapGet("/receivables", (AppDbContext db) => ReceivablesAsync(db));
        group.MapGet("/payables", (AppDbContext db, Ledger ledger) => PayablesAsync(db, ledger));
        group.MapGet("/order-profit", (AppDbContext db, DateOnly? from, DateOnly? to) => OrderProfitAsync(db, from, to));
        group.MapGet("/commission", (AppDbContext db, DateOnly? from, DateOnly? to) => CommissionAsync(db, from, to));
        group.MapGet("/summary", SummaryAsync);
        group.MapGet("/{name}/export", ReportExports.ExportAsync);
    }

    /// <summary>Debits minus credits per account for entries dated in [from, to].</summary>
    private static async Task<Dictionary<Guid, decimal>> NetByAccountAsync(AppDbContext db, DateOnly? from, DateOnly to) =>
        await db.JournalLines.AsNoTracking()
            .Join(db.JournalEntries.Where(e => (from == null || e.Date >= from) && e.Date <= to), l => l.JournalEntryId, e => e.Id, (l, e) => l)
            .GroupBy(l => l.AccountId)
            .Select(g => new { g.Key, Net = g.Sum(l => l.Debit - l.Credit) })
            .ToDictionaryAsync(x => x.Key, x => x.Net);

    public static async Task<ProfitLossDto> ProfitLossAsync(AppDbContext db, DateOnly? from, DateOnly? to)
    {
        var (start, end) = PeriodOf(from, to);
        var net = await NetByAccountAsync(db, start, end);
        var accounts = await db.Accounts.AsNoTracking().OrderBy(a => a.SortOrder).ToListAsync();
        decimal Of(Account a) => net.GetValueOrDefault(a.Id);

        // Income is a credit balance; expenses are debits.
        var sales = -accounts.Where(a => a.Type == AccountType.Income).Sum(Of);
        var cost = accounts.Where(a => a.SystemKey == Accounts.CostOfSales).Sum(Of);
        var expenses = accounts.Where(a => a.Type == AccountType.Expense && a.SystemKey != Accounts.CostOfSales && Of(a) != 0)
            .Select(a => new AmountRow(a.Name, Of(a))).ToArray();
        var gross = sales - cost;
        var totalExpenses = expenses.Sum(e => e.Amount);
        var netProfit = gross - totalExpenses;
        return new ProfitLossDto(start, end, sales, cost, gross, Pct(gross, sales), expenses, totalExpenses, netProfit, Pct(netProfit, sales));
    }

    /// <summary>What the business owns and owes on a date. Profit to date is part of equity, so both sides always match.</summary>
    public static async Task<BalanceSheetDto> BalanceSheetAsync(AppDbContext db, DateOnly? date)
    {
        var day = date ?? BusinessTime.Today;
        var net = await NetByAccountAsync(db, null, day);
        var accounts = await db.Accounts.AsNoTracking().OrderBy(a => a.SortOrder).ToListAsync();
        decimal Of(Account a) => net.GetValueOrDefault(a.Id);
        AmountRow[] Rows(AccountType type, int sign) =>
            accounts.Where(a => a.Type == type && (Of(a) != 0 || a.SystemKey is not null)).Select(a => new AmountRow(a.Name, sign * Of(a))).ToArray();

        var assets = Rows(AccountType.Asset, 1);
        var liabilities = Rows(AccountType.Liability, -1);
        var profitToDate = -accounts.Where(a => a.Type is AccountType.Income or AccountType.Expense).Sum(Of);
        var equity = Rows(AccountType.Equity, -1).Append(new AmountRow("Profit to date", profitToDate)).ToArray();
        var totalAssets = assets.Sum(r => r.Amount);
        var totalLiabilities = liabilities.Sum(r => r.Amount);
        var totalEquity = equity.Sum(r => r.Amount);
        return new BalanceSheetDto(day, assets, totalAssets, liabilities, totalLiabilities, equity, totalEquity, totalAssets == totalLiabilities + totalEquity);
    }

    /// <summary>Sale Orders taken in the period, plus the sales made (delivered) and money collected in it.</summary>
    public static async Task<SalesReportDto> SalesAsync(AppDbContext db, DateOnly? from, DateOnly? to)
    {
        var (start, end) = PeriodOf(from, to);
        var orders = await db.SaleOrders.AsNoTracking().Include(o => o.Payments)
            .Where(o => o.OrderDate >= start && o.OrderDate <= end && o.Status != SaleOrderStatus.Cancelled)
            .OrderBy(o => o.OrderDate).ThenBy(o => o.Number).ToListAsync();
        var customerIds = orders.Select(o => o.CustomerId).Distinct().ToArray();
        var customers = await db.Customers.AsNoTracking().Where(c => customerIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name);
        var userIds = orders.Select(o => o.SalesmanId).Distinct().ToArray();
        var users = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);
        var rows = orders.Select(o =>
        {
            var paid = SaleOrderEndpoints.PaidOf(o.Payments);
            return new SalesRow(o.Number, o.OrderDate, customers.GetValueOrDefault(o.CustomerId, "?"), users.GetValueOrDefault(o.SalesmanId, "?"),
                Camel(o.Status), o.Total, paid, Math.Max(0, o.Total - paid));
        }).ToArray();

        var net = await NetByAccountAsync(db, start, end);
        var keys = await db.Accounts.AsNoTracking().Where(a => a.SystemKey != null).ToDictionaryAsync(a => a.SystemKey!, a => a.Id);
        // Customer money in, less refunds: the money accounts' side of customer payment entries.
        var money = Accounts.Money.Select(k => keys[k]).ToArray();
        var collections = await db.JournalLines.AsNoTracking().Where(l => money.Contains(l.AccountId))
            .Join(db.JournalEntries.Where(e => e.Date >= start && e.Date <= end && e.SourceType == nameof(SalePayment)), l => l.JournalEntryId, e => e.Id, (l, e) => l.Debit - l.Credit)
            .SumAsync();
        return new SalesReportDto(start, end, rows, rows.Sum(r => r.Total), -net.GetValueOrDefault(keys[Accounts.Sales]), collections);
    }

    /// <summary>Factory orders approved in the period, and goods received and factory payments in it.</summary>
    public static async Task<PurchasesReportDto> PurchasesAsync(AppDbContext db, DateOnly? from, DateOnly? to)
    {
        var (start, end) = PeriodOf(from, to);
        var pos = await db.PurchaseOrders.AsNoTracking().Include(p => p.Lines)
            .Where(p => p.OrderDate >= start && p.OrderDate <= end
                && p.Status != PurchaseOrderStatus.PendingApproval && p.Status != PurchaseOrderStatus.Rejected && p.Status != PurchaseOrderStatus.Cancelled)
            .OrderBy(p => p.OrderDate).ThenBy(p => p.Number).ToListAsync();
        var factoryIds = pos.Select(p => p.FactoryId).Distinct().ToArray();
        var factories = await db.Factories.AsNoTracking().Where(f => factoryIds.Contains(f.Id)).ToDictionaryAsync(f => f.Id, f => f.Name);
        var orderIds = pos.Select(p => p.SaleOrderId).Distinct().ToArray();
        var orders = await db.SaleOrders.AsNoTracking().Where(o => orderIds.Contains(o.Id)).ToDictionaryAsync(o => o.Id, o => o.Number);
        var rows = pos.Select(p => new PurchaseRow(p.Number, p.OrderDate, factories.GetValueOrDefault(p.FactoryId, "?"), orders.GetValueOrDefault(p.SaleOrderId, "?"),
            Camel(p.Status), p.Lines.Where(l => l.IsActive).Sum(l => (l.UnitCost ?? 0) * l.Quantity))).ToArray();

        var payables = await db.Accounts.Where(a => a.SystemKey == Accounts.FactoryPayables).Select(a => a.Id).SingleAsync();
        var lines = await db.JournalLines.AsNoTracking().Where(l => l.AccountId == payables)
            .Join(db.JournalEntries.Where(e => e.Date >= start && e.Date <= end), l => l.JournalEntryId, e => e.Id, (l, e) => new { e.SourceType, l.Debit, l.Credit })
            .ToListAsync();
        var received = lines.Where(x => x.SourceType == nameof(GoodsReceipt)).Sum(x => x.Credit - x.Debit);
        var paid = lines.Where(x => x.SourceType is nameof(FactoryPayment) or "FactoryPaymentReversal").Sum(x => x.Debit - x.Credit);
        return new PurchasesReportDto(start, end, rows, rows.Sum(r => r.Cost), received, paid);
    }

    /// <summary>Every open Sale Order with money still to collect. Delivered ones are due now.</summary>
    public static async Task<ReceivablesDto> ReceivablesAsync(AppDbContext db)
    {
        var orders = await db.SaleOrders.AsNoTracking().Include(o => o.Payments)
            .Where(o => o.Status != SaleOrderStatus.Cancelled).OrderBy(o => o.OrderDate).ThenBy(o => o.Number).ToListAsync();
        var open = orders.Select(o => (o, paid: SaleOrderEndpoints.PaidOf(o.Payments))).Where(x => x.o.Total - x.paid > 0).ToList();
        var customerIds = open.Select(x => x.o.CustomerId).Distinct().ToArray();
        var customers = await db.Customers.AsNoTracking().Where(c => customerIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id);
        var rows = open.Select(x => new ReceivableRow(x.o.Number, customers[x.o.CustomerId].Name, customers[x.o.CustomerId].Phone, x.o.OrderDate,
            Camel(x.o.Status), SaleOrderEndpoints.IsDelivered(x.o), x.o.Total, x.paid, x.o.Total - x.paid)).ToArray();
        return new ReceivablesDto(rows, rows.Sum(r => r.Balance), rows.Where(r => r.Delivered).Sum(r => r.Balance));
    }

    public static async Task<PayablesDto> PayablesAsync(AppDbContext db, Ledger ledger)
    {
        var rows = (await FinanceEndpoints.FactoryBalancesAsync(db, ledger)).Where(r => r.OrderedCost != 0 || r.Received != 0 || r.Paid != 0).ToArray();
        return new PayablesDto(rows, rows.Where(r => r.Owed > 0).Sum(r => r.Owed), -rows.Where(r => r.Owed < 0).Sum(r => r.Owed));
    }

    /// <summary>
    /// For each Sale Order delivered in the period: selling price, factory cost, its direct expenses
    /// (expenses linked to it, e.g. delivery transport) and what's left. Overheads are not shared out.
    /// </summary>
    public static async Task<OrderProfitDto> OrderProfitAsync(AppDbContext db, DateOnly? from, DateOnly? to)
    {
        var (start, end) = PeriodOf(from, to);
        // Pakistan-time days, given to the database in UTC.
        var startAt = new DateTimeOffset(start.ToDateTime(TimeOnly.MinValue), BusinessTime.Offset).ToUniversalTime();
        var endAt = new DateTimeOffset(end.AddDays(1).ToDateTime(TimeOnly.MinValue), BusinessTime.Offset).ToUniversalTime();
        var deliveries = await db.Deliveries.AsNoTracking()
            .Where(d => d.Status == DeliveryStatus.Delivered && d.DeliveredAt >= startAt && d.DeliveredAt < endAt)
            .OrderBy(d => d.DeliveredAt).ToListAsync();
        var orderIds = deliveries.Select(d => d.SaleOrderId).ToArray();
        var orders = await db.SaleOrders.AsNoTracking().Where(o => orderIds.Contains(o.Id)).ToDictionaryAsync(o => o.Id);
        var customerIds = orders.Values.Select(o => o.CustomerId).Distinct().ToArray();
        var customers = await db.Customers.AsNoTracking().Where(c => customerIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name);
        var costs = await db.PurchaseOrderLines.AsNoTracking().Where(l => l.IsActive)
            .Join(db.SaleOrderLines.Where(s => orderIds.Contains(s.SaleOrderId)), l => l.SaleOrderLineId, s => s.Id, (l, s) => new { s.SaleOrderId, Cost = (l.UnitCost ?? 0) * l.Quantity })
            .GroupBy(x => x.SaleOrderId).Select(g => new { g.Key, Cost = g.Sum(x => x.Cost) }).ToDictionaryAsync(x => x.Key, x => x.Cost);
        var direct = await db.Expenses.AsNoTracking().Where(e => e.SaleOrderId != null && orderIds.Contains(e.SaleOrderId.Value) && e.ReversedAt == null)
            .GroupBy(e => e.SaleOrderId!.Value).Select(g => new { g.Key, Amount = g.Sum(e => e.Amount) }).ToDictionaryAsync(x => x.Key, x => x.Amount);

        var rows = deliveries.Select(d =>
        {
            var o = orders[d.SaleOrderId];
            var cost = costs.GetValueOrDefault(o.Id);
            var expenses = direct.GetValueOrDefault(o.Id);
            var profit = o.Total - cost - expenses;
            return new OrderProfitRow(o.Number, DateOnly.FromDateTime(d.DeliveredAt!.Value.ToOffset(BusinessTime.Offset).DateTime),
                customers.GetValueOrDefault(o.CustomerId, "?"), o.Total, cost, expenses, profit, Pct(profit, o.Total));
        }).ToArray();
        return new OrderProfitDto(start, end, rows, rows.Sum(r => r.Selling), rows.Sum(r => r.FactoryCost), rows.Sum(r => r.DirectExpenses), rows.Sum(r => r.Profit));
    }

    /// <summary>
    /// Salesmen's commission: per salesman, what was earned and paid in the period, and what is owed now
    /// (whatever the dates), with each order earned in the period and what is still outstanding on it.
    /// Payments settle the oldest orders first.
    /// </summary>
    public static async Task<CommissionReportDto> CommissionAsync(AppDbContext db, DateOnly? from, DateOnly? to)
    {
        var (start, end) = PeriodOf(from, to);
        var earned = await db.SalesCommissions.AsNoTracking()
            .Join(db.SaleOrders, c => c.SaleOrderId, o => o.Id, (c, o) => new { c.WorkerId, o.Number, c.EarnedOn, c.BaseAmount, c.Percent, c.IsFixed, c.Amount, c.CreatedAt })
            .OrderBy(c => c.CreatedAt).ToListAsync();
        var payments = await db.CommissionPayments.AsNoTracking().Where(p => p.ReversedAt == null).ToListAsync();
        var staffIds = earned.Select(e => e.WorkerId).Concat(payments.Select(p => p.WorkerId)).Distinct().ToArray();
        var staff = await db.Workers.AsNoTracking().Where(w => staffIds.Contains(w.Id) || w.CommissionPercent != null || w.CommissionFixed != null).OrderBy(w => w.Name).ToListAsync();

        var rows = staff.Select(w =>
        {
            var mine = earned.Where(e => e.WorkerId == w.Id).ToList();
            var paid = payments.Where(p => p.WorkerId == w.Id).ToList();
            var toSettle = paid.Sum(p => p.Amount);
            var orders = new List<CommissionOrderRow>();
            foreach (var e in mine)
            {
                var settled = Math.Min(toSettle, e.Amount);
                toSettle -= settled;
                if (e.EarnedOn >= start && e.EarnedOn <= end)
                    orders.Add(new CommissionOrderRow(e.Number, e.EarnedOn, e.BaseAmount, e.Percent, e.Amount, e.Amount - settled, e.IsFixed));
            }
            return new CommissionSalesmanRow(w.Id, w.Name, w.CommissionPercent, w.CommissionFixed,
                orders.Sum(o => o.Amount), paid.Where(p => p.Date >= start && p.Date <= end).Sum(p => p.Amount),
                mine.Sum(e => e.Amount) - paid.Sum(p => p.Amount), orders.AsEnumerable().Reverse().ToArray());
        }).ToArray();
        return new CommissionReportDto(start, end, rows, rows.Sum(r => r.EarnedInPeriod), rows.Sum(r => r.PaidInPeriod), rows.Sum(r => r.OwedNow));
    }

    /// <summary>The dashboards' figures: this week (Monday to Sunday), this month, and now.</summary>
    private static async Task<SummaryDto> SummaryAsync(AppDbContext db, Ledger ledger)
    {
        var today = BusinessTime.Today;
        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        var sales = await SalesAsync(db, monday, today);
        var pnl = await ProfitLossAsync(db, new DateOnly(today.Year, today.Month, 1), today);
        var receivables = await ReceivablesAsync(db);
        var payables = await PayablesAsync(db, ledger);
        var cashId = await ledger.IdOfAsync(Accounts.Cash);
        var cash = await db.JournalLines.Where(l => l.AccountId == cashId)
            .Join(db.JournalEntries.Where(e => e.Date <= today), l => l.JournalEntryId, e => e.Id, (l, e) => l.Debit - l.Credit).SumAsync();
        var commission = await CommissionAsync(db, today, today);
        return new SummaryDto(sales.OrdersTotal, sales.Collections, pnl.NetOperatingProfit, receivables.Total, payables.TotalOwed, cash, commission.OwedNow);
    }
}
