using Microsoft.EntityFrameworkCore;
using SellEase.Api.Common;
using SellEase.Api.Data;
using SellEase.Api.Domain;

namespace SellEase.Api.Finance;

/// <summary>Thrown when money would move on a day whose cash has been counted and closed. Answered as 409 "dayClosed".</summary>
public sealed class DayClosedException : Exception;

/// <summary>
/// Double-entry bookkeeping. Every business action that moves money or goods adds one balanced journal
/// entry (debits = credits) in the same save as the action itself. Entries are never changed or
/// deleted; a mistake is undone by a reversing entry.
///
/// What each action posts:
/// - Customer pays before delivery:  Cash/Bank/Card ↑, Customer advances ↑ (we owe them furniture).
/// - Customer pays after delivery:   Cash/Bank/Card ↑, Customers owe us ↓.
/// - Refund: the opposite of the payment.
/// - Goods received from a factory:  Stock ↑ (at factory cost), Owed to factories ↑.
/// - Delivered: Sales ↑ (Customer advances ↓ for what was paid, Customers owe us ↑ for the rest);
///              Cost of goods sold ↑, Stock ↓.
/// - Factory paid: Owed to factories ↓, Cash/Bank ↓ (before goods arrive this leaves an advance to the factory).
/// - Expense (incl. salaries): the expense category ↑, Cash/Bank ↓. Factory purchases are never expenses.
/// - Money moved (e.g. cash to bank): one money account ↑, the other ↓.
/// - Day closed with a cash difference: Cash and "Cash over / short".
/// - Sale Order completed: Sales commission ↑, Commission owed to the salesman ↑. Paid: owed ↓, Cash/Bank ↓.
/// </summary>
public sealed class Ledger(AppDbContext db, NumberSequences numbers, ICurrentUser me)
{
    private Dictionary<string, Account>? _keys;

    /// <summary>The fixed accounts by their key (cash, bank, sales…).</summary>
    public async Task<Dictionary<string, Account>> KeysAsync() =>
        _keys ??= await db.Accounts.AsNoTracking().Where(a => a.SystemKey != null).ToDictionaryAsync(a => a.SystemKey!);

    public async Task<Guid> IdOfAsync(string key) => (await KeysAsync())[key].Id;

    public static string KeyOf(PaymentMethod method) => method switch
    {
        PaymentMethod.Cash => Accounts.Cash,
        PaymentMethod.Bank => Accounts.Bank,
        _ => Accounts.Card,
    };

    /// <summary>Builds an entry line by line.</summary>
    public sealed class Entry(string sourceType, Guid sourceId, string description, DateOnly? date = null)
    {
        public JournalEntry Value { get; } = new()
        {
            Number = "",
            SourceType = sourceType,
            SourceId = sourceId,
            Description = description.Length > 300 ? description[..300] : description,
            Date = date ?? BusinessTime.Today,
        };

        public Entry Debit(Guid account, decimal amount, Guid? factoryId = null, Guid? saleOrderId = null, Guid? workerId = null) =>
            Add(account, amount, 0, factoryId, saleOrderId, workerId);

        public Entry Credit(Guid account, decimal amount, Guid? factoryId = null, Guid? saleOrderId = null, Guid? workerId = null) =>
            Add(account, 0, amount, factoryId, saleOrderId, workerId);

        private Entry Add(Guid account, decimal debit, decimal credit, Guid? factoryId, Guid? saleOrderId, Guid? workerId)
        {
            if (debit != 0 || credit != 0)
                Value.Lines.Add(new JournalLine
                {
                    AccountId = account, Debit = debit, Credit = credit, FactoryId = factoryId, SaleOrderId = saleOrderId, WorkerId = workerId,
                });
            return this;
        }
    }

    /// <summary>
    /// Adds the entry to the save in progress. Refuses an unbalanced entry (a programming error), and
    /// money movements on a closed day unless <paramref name="checkDayOpen"/> is false.
    /// </summary>
    public async Task PostAsync(Entry entry, bool checkDayOpen = true, DateTimeOffset? at = null)
    {
        var e = entry.Value;
        if (e.Lines.Count == 0) return; // nothing to record (e.g. a zero amount)
        var debits = e.Lines.Sum(l => l.Debit);
        if (debits != e.Lines.Sum(l => l.Credit) || debits <= 0)
            throw new InvalidOperationException($"Unbalanced journal entry for {e.SourceType} {e.SourceId}.");

        if (checkDayOpen)
        {
            var keys = await KeysAsync();
            var money = Accounts.Money.Select(k => keys[k].Id).ToHashSet();
            if (e.Lines.Any(l => money.Contains(l.AccountId)) && await IsClosedAsync(e.Date)) throw new DayClosedException();
        }
        e.Number = await numbers.NextAsync(NumberSequences.Journal);
        e.CreatedById = me.Id;
        if (at is not null) e.At = at.Value;
        db.JournalEntries.Add(e);
    }

    public Task<bool> IsClosedAsync(DateOnly date) => db.DayClosings.AnyAsync(c => c.Date == date && c.ReopenedAt == null);

    /// <summary>An entry with every line of <paramref name="original"/> turned the other way.</summary>
    public static Entry ReverseOf(JournalEntry original, string sourceType, Guid sourceId, string description, DateOnly? date = null)
    {
        var entry = new Entry(sourceType, sourceId, description, date);
        foreach (var l in original.Lines)
        {
            if (l.Debit > 0) entry.Credit(l.AccountId, l.Debit, l.FactoryId, l.SaleOrderId, l.WorkerId);
            else entry.Debit(l.AccountId, l.Credit, l.FactoryId, l.SaleOrderId, l.WorkerId);
        }
        return entry;
    }

    public Task<JournalEntry?> EntryForAsync(string sourceType, Guid sourceId) =>
        db.JournalEntries.Include(e => e.Lines).FirstOrDefaultAsync(e => e.SourceType == sourceType && e.SourceId == sourceId);

    // ── The postings for each business action ───────────────────────────────

    /// <summary>A customer payment, refund or reversal. <paramref name="delivered"/>: the order was already delivered.</summary>
    public async Task PostCustomerMoneyAsync(SalePayment p, SaleOrder order, bool delivered, bool checkDayOpen = true)
    {
        var date = DateOnly.FromDateTime(p.At.ToOffset(BusinessTime.Offset).DateTime);
        if (p.Kind == PaymentKind.Reversal)
        {
            var original = await EntryForAsync(nameof(SalePayment), p.ReversesPaymentId!.Value)
                ?? throw new InvalidOperationException("The reversed payment has no journal entry.");
            await PostAsync(ReverseOf(original, nameof(SalePayment), p.Id, $"{order.Number} reversal of {p.Number}", date), checkDayOpen, p.At);
            return;
        }
        var keys = await KeysAsync();
        var money = keys[KeyOf(p.Method)].Id;
        var customer = keys[delivered ? Accounts.Receivables : Accounts.CustomerAdvances].Id;
        var entry = new Entry(nameof(SalePayment), p.Id, $"{order.Number} {(p.Kind == PaymentKind.Refund ? "refund" : "payment")} {p.Number}", date);
        if (p.Direction > 0) entry.Debit(money, p.Amount).Credit(customer, p.Amount, saleOrderId: order.Id);
        else entry.Debit(customer, p.Amount, saleOrderId: order.Id).Credit(money, p.Amount);
        await PostAsync(entry, checkDayOpen, p.At);
    }

    /// <summary>Goods arrived: stock at factory cost, owed to the factory.</summary>
    public async Task PostGoodsReceivedAsync(GoodsReceipt receipt, PurchaseOrder po, decimal cost)
    {
        var keys = await KeysAsync();
        var entry = new Entry(nameof(GoodsReceipt), receipt.Id, $"{receipt.Number} goods from {po.Number}", receipt.ReceivedOn)
            .Debit(keys[Accounts.Stock].Id, cost)
            .Credit(keys[Accounts.FactoryPayables].Id, cost, factoryId: po.FactoryId);
        await PostAsync(entry, checkDayOpen: false, receipt.CreatedAt);
    }

    /// <summary>Delivered: the sale is made, and the furniture's cost leaves stock.</summary>
    public async Task PostDeliveredAsync(Delivery delivery, SaleOrder order, decimal paidBefore, decimal cost, DateOnly date, DateTimeOffset at)
    {
        var keys = await KeysAsync();
        var fromAdvances = Math.Min(Math.Max(paidBefore, 0), order.Total);
        var entry = new Entry(nameof(Delivery), delivery.Id, $"{delivery.Number} delivered {order.Number}", date)
            .Debit(keys[Accounts.CustomerAdvances].Id, fromAdvances, saleOrderId: order.Id)
            .Debit(keys[Accounts.Receivables].Id, order.Total - fromAdvances, saleOrderId: order.Id)
            .Credit(keys[Accounts.Sales].Id, order.Total, saleOrderId: order.Id)
            .Debit(keys[Accounts.CostOfSales].Id, cost, saleOrderId: order.Id)
            .Credit(keys[Accounts.Stock].Id, cost, saleOrderId: order.Id);
        await PostAsync(entry, checkDayOpen: false, at);
    }

    /// <summary>The factory cost of the Sale Order's lines on active factory orders.</summary>
    public Task<decimal> CostOfOrderAsync(Guid saleOrderId) =>
        db.PurchaseOrderLines.Where(l => l.IsActive && db.SaleOrderLines.Any(s => s.Id == l.SaleOrderLineId && s.SaleOrderId == saleOrderId))
            .SumAsync(l => (l.UnitCost ?? 0) * l.Quantity);
}
