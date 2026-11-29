using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SellEase.Api.Auth;
using SellEase.Api.Common;
using SellEase.Api.Data;
using SellEase.Api.Domain;

namespace SellEase.Api.Finance;

/// <summary>
/// Money that isn't a customer payment: expenses (entered by Manager/Admin, approved as entered),
/// salaries per worker, payments to factories, moving money between cash, bank and card, the daily
/// cash book and the end-of-day cash count. Everything posts to the ledger; nothing is deleted.
/// </summary>
public static class FinanceEndpoints
{
    public sealed record CategoryDto(Guid Id, string Code, string Name);
    public sealed record ExpenseDto(
        Guid Id, string Number, DateOnly Date, Guid CategoryId, string Category, string Description, decimal Amount, string Method,
        string EnteredBy, Guid? WorkerId, string? WorkerName, DateOnly? SalaryMonth, bool IsReversed, string? ReversedReason,
        string? SaleOrderNumber);
    /// <summary><c>SaleOrderNumber</c> (optional): the Sale Order this is a direct cost of, e.g. its delivery transport.</summary>
    /// <summary><c>WorkerId</c> (optional): the staff member it is for, e.g. an advance or a bonus.</summary>
    public sealed record ExpenseInput(Guid CategoryId, string? Description, decimal Amount, string? Method, string? SaleOrderNumber = null, Guid? WorkerId = null);
    public sealed record SalaryInput(DateOnly? Month, decimal Amount, string? Method, string? Note);
    public sealed record ReasonInput(string? Reason);

    public sealed record FactoryPaymentDto(
        Guid Id, string Number, DateOnly Date, Guid FactoryId, string FactoryName, string? PurchaseOrderNumber, decimal Amount,
        string Method, string? Note, string PaidBy, bool IsReversed, string? ReversedReason);
    public sealed record FactoryPaymentInput(Guid? FactoryId, string? PurchaseOrderNumber, decimal Amount, string? Method, string? Note);
    public sealed record FactoryBalanceDto(Guid FactoryId, string Number, string Name, decimal OrderedCost, decimal Received, decimal Paid, decimal Owed);

    public sealed record TransferInput(string? From, string? To, decimal Amount, string? Note);
    public sealed record MoneyAccountDto(string Key, string Name, decimal Opening, decimal In, decimal Out, decimal Closing);
    public sealed record MovementDto(string EntryNumber, DateTimeOffset At, string Description, string Account, decimal In, decimal Out, string SourceType);
    public sealed record DayClosingDto(Guid Id, DateOnly Date, decimal BookCash, decimal CountedCash, decimal Difference, string? Reason, string ClosedBy, DateTimeOffset ClosedAt);
    public sealed record CashBookDto(DateOnly Date, bool IsToday, MoneyAccountDto[] Accounts, MovementDto[] Movements, DayClosingDto? Closing);
    public sealed record DayCloseInput(decimal CountedCash, string? Reason);
    public sealed record TrialBalanceRow(string Code, string Name, string Type, decimal Debit, decimal Credit, decimal Balance);

    private static string Camel(Enum value) => JsonNamingPolicy.CamelCase.ConvertName(value.ToString());

    public static void MapFinanceEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/finance").RequireAuthorization(Permissions.OperationsManage);

        group.MapGet("/expense-categories", async (AppDbContext db) =>
            (await db.Accounts.AsNoTracking().Where(a => a.IsExpenseCategory && a.IsActive && a.SystemKey != Accounts.Salaries)
                .OrderBy(a => a.SortOrder).ToListAsync()).Select(a => new CategoryDto(a.Id, a.Code, a.Name)));

        group.MapGet("/expenses", ListExpensesAsync);
        group.MapPost("/expenses", AddExpenseAsync);
        group.MapPost("/expenses/{id:guid}/reverse", ReverseExpenseAsync);

        app.MapPost("/api/workers/{id:guid}/salary", PaySalaryAsync).RequireAuthorization(Permissions.OperationsManage);
        app.MapGet("/api/workers/{id:guid}/salaries", async (Guid id, AppDbContext db) =>
            await ExpenseDtosAsync(db, db.Expenses.Where(e => e.WorkerId == id).OrderByDescending(e => e.SalaryMonth).ThenByDescending(e => e.CreatedAt)))
            .RequireAuthorization(Permissions.OperationsManage);

        group.MapGet("/factory-payments", ListFactoryPaymentsAsync);
        group.MapPost("/factory-payments", PayFactoryAsync);
        group.MapPost("/factory-payments/{id:guid}/reverse", ReverseFactoryPaymentAsync);
        group.MapGet("/factories", FactoryBalancesAsync);

        group.MapPost("/transfers", TransferAsync);
        group.MapGet("/cash-book", CashBookAsync);
        group.MapPost("/day-close", CloseDayAsync);
        app.MapPost("/api/finance/day-close/{id:guid}/reopen", ReopenDayAsync).RequireAuthorization(Permissions.FinanceCorrections);
        group.MapGet("/trial-balance", TrialBalanceAsync);
    }

    private static PaymentMethod? MethodOf(string? text, bool cardAllowed = false) =>
        Enum.TryParse<PaymentMethod>(text, ignoreCase: true, out var m) && !int.TryParse(text, out _) && (cardAllowed || m != PaymentMethod.Card) ? m : null;

    private static Validator CheckAmount(Validator v, string field, decimal amount) =>
        amount <= 0 ? v.Add(field, "invalidAmount") : v.Money(field, amount);

    // ── Expenses and salaries ─────────────────────────────────────────────────

    private static async Task<List<ExpenseDto>> ExpenseDtosAsync(AppDbContext db, IQueryable<Expense> query)
    {
        var list = await query.AsNoTracking().Take(500).ToListAsync();
        var accountIds = list.Select(e => e.AccountId).Distinct().ToArray();
        var accounts = await db.Accounts.AsNoTracking().Where(a => accountIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.Name);
        var userIds = list.Select(e => e.EnteredById).Distinct().ToArray();
        var users = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);
        var workerIds = list.Where(e => e.WorkerId is not null).Select(e => e.WorkerId!.Value).Distinct().ToArray();
        var workers = await db.Workers.AsNoTracking().Where(w => workerIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, w => w.Name);
        var orderIds = list.Where(e => e.SaleOrderId is not null).Select(e => e.SaleOrderId!.Value).Distinct().ToArray();
        var orders = await db.SaleOrders.AsNoTracking().Where(o => orderIds.Contains(o.Id)).ToDictionaryAsync(o => o.Id, o => o.Number);
        return list.Select(e => new ExpenseDto(e.Id, e.Number, e.Date, e.AccountId, accounts.GetValueOrDefault(e.AccountId, "?"), e.Description,
            e.Amount, Camel(e.Method), users.GetValueOrDefault(e.EnteredById, "?"), e.WorkerId,
            e.WorkerId is { } w ? workers.GetValueOrDefault(w) : null, e.SalaryMonth, e.ReversedAt is not null, e.ReversedReason,
            e.SaleOrderId is { } o ? orders.GetValueOrDefault(o) : null)).ToList();
    }

    private static async Task<List<ExpenseDto>> ListExpensesAsync(AppDbContext db, DateOnly? from, DateOnly? to, Guid? categoryId)
    {
        var query = db.Expenses.AsQueryable();
        if (from is not null) query = query.Where(e => e.Date >= from);
        if (to is not null) query = query.Where(e => e.Date <= to);
        if (categoryId is not null) query = query.Where(e => e.AccountId == categoryId);
        return await ExpenseDtosAsync(db, query.OrderByDescending(e => e.Date).ThenByDescending(e => e.CreatedAt));
    }

    private static async Task<IResult> SaveExpenseAsync(AppDbContext db, Ledger ledger, Expense expense, string description)
    {
        var entry = new Ledger.Entry(nameof(Expense), expense.Id, $"{expense.Number} {description}", expense.Date)
            .Debit(expense.AccountId, expense.Amount, saleOrderId: expense.SaleOrderId, workerId: expense.WorkerId)
            .Credit(await ledger.IdOfAsync(Ledger.KeyOf(expense.Method)), expense.Amount);
        await ledger.PostAsync(entry);
        db.Expenses.Add(expense);
        return await db.SaveOrConflictAsync()
            ?? Results.Created($"/api/finance/expenses/{expense.Id}", (await ExpenseDtosAsync(db, db.Expenses.Where(e => e.Id == expense.Id)))[0]);
    }

    private static async Task<IResult> AddExpenseAsync(ExpenseInput input, AppDbContext db, NumberSequences numbers, Ledger ledger, ICurrentUser me)
    {
        var v = new Validator().Required("description", input.Description, 300);
        CheckAmount(v, "amount", input.Amount);
        var method = MethodOf(input.Method);
        if (method is null) v.Add("method", "required");
        // Salaries are paid from the worker, so they're linked to who was paid.
        if (!await db.Accounts.AnyAsync(a => a.Id == input.CategoryId && a.IsExpenseCategory && a.IsActive && a.SystemKey != Accounts.Salaries))
            v.Add("categoryId", "required");
        Guid? saleOrderId = null;
        if (!string.IsNullOrWhiteSpace(input.SaleOrderNumber))
        {
            saleOrderId = await db.SaleOrders.Where(o => o.Number == input.SaleOrderNumber.Trim().ToUpper()).Select(o => (Guid?)o.Id).FirstOrDefaultAsync();
            if (saleOrderId is null) v.Add("saleOrderNumber", "required");
        }
        if (input.WorkerId is { } staffId && !await db.Workers.AnyAsync(w => w.Id == staffId)) v.Add("workerId", "required");
        if (!v.IsValid) return v.Problem();

        var expense = new Expense
        {
            Id = Guid.CreateVersion7(),
            Number = await numbers.NextAsync(NumberSequences.Expense),
            Date = BusinessTime.Today,
            AccountId = input.CategoryId,
            Description = input.Description!.Trim(),
            Amount = input.Amount,
            Method = method!.Value,
            EnteredById = me.Id!.Value,
            SaleOrderId = saleOrderId,
            WorkerId = input.WorkerId,
        };
        return await SaveExpenseAsync(db, ledger, expense, expense.Description);
    }

    private static async Task<IResult> PaySalaryAsync(Guid id, SalaryInput input, AppDbContext db, NumberSequences numbers, Ledger ledger, ICurrentUser me)
    {
        var worker = await db.Workers.FindAsync(id);
        if (worker is null) return Results.NotFound();
        var v = new Validator().Optional("note", input.Note, 200);
        CheckAmount(v, "amount", input.Amount);
        var method = MethodOf(input.Method);
        if (method is null) v.Add("method", "required");
        if (input.Month is null) v.Add("month", "required");
        if (!v.IsValid) return v.Problem();

        var expense = await AddSalaryAsync(db, numbers, ledger, worker, input.Month!.Value, input.Amount, method!.Value, input.Note, me.Id!.Value);
        return await db.SaveOrConflictAsync()
            ?? Results.Created($"/api/finance/expenses/{expense.Id}", (await ExpenseDtosAsync(db, db.Expenses.Where(e => e.Id == expense.Id)))[0]);
    }

    /// <summary>A salary payment for a month (an expense under Salaries), added to the save in progress with its journal entry.</summary>
    public static async Task<Expense> AddSalaryAsync(
        AppDbContext db, NumberSequences numbers, Ledger ledger, Worker worker, DateOnly anyDayOfMonth, decimal amount, PaymentMethod method, string? note, Guid by)
    {
        var month = new DateOnly(anyDayOfMonth.Year, anyDayOfMonth.Month, 1);
        var cleanNote = Validator.Clean(note);
        var expense = new Expense
        {
            Id = Guid.CreateVersion7(),
            Number = await numbers.NextAsync(NumberSequences.Expense),
            Date = BusinessTime.Today,
            AccountId = await ledger.IdOfAsync(Accounts.Salaries),
            Description = $"Salary {month:MMMM yyyy}: {worker.Name}" + (cleanNote is null ? "" : $" ({cleanNote})"),
            Amount = amount,
            Method = method,
            EnteredById = by,
            WorkerId = worker.Id,
            SalaryMonth = month,
        };
        var entry = new Ledger.Entry(nameof(Expense), expense.Id, $"{expense.Number} {expense.Description}", expense.Date)
            .Debit(expense.AccountId, expense.Amount, workerId: worker.Id)
            .Credit(await ledger.IdOfAsync(Ledger.KeyOf(method)), expense.Amount);
        await ledger.PostAsync(entry);
        db.Expenses.Add(expense);
        return expense;
    }

    private static async Task<IResult> ReverseExpenseAsync(Guid id, ReasonInput input, AppDbContext db, Ledger ledger)
    {
        var expense = await db.Expenses.FindAsync(id);
        if (expense is null) return Results.NotFound();
        var v = new Validator().Required("reason", input.Reason, 500);
        if (!v.IsValid) return v.Problem();
        if (expense.ReversedAt is not null) return Results.Conflict(new { error = "alreadyReversed" });

        var original = await ledger.EntryForAsync(nameof(Expense), expense.Id)
            ?? throw new InvalidOperationException("The expense has no journal entry.");
        await ledger.PostAsync(Ledger.ReverseOf(original, "ExpenseReversal", expense.Id, $"{expense.Number} reversed: {input.Reason!.Trim()}"));
        expense.ReversedAt = DateTimeOffset.UtcNow;
        expense.ReversedReason = input.Reason!.Trim();
        return await db.SaveOrConflictAsync() ?? Results.Ok((await ExpenseDtosAsync(db, db.Expenses.Where(e => e.Id == id)))[0]);
    }

    // ── Factory payments and balances ─────────────────────────────────────────

    private static async Task<List<FactoryPaymentDto>> FactoryPaymentDtosAsync(AppDbContext db, IQueryable<FactoryPayment> query)
    {
        var list = await query.AsNoTracking().Take(500).ToListAsync();
        var factoryIds = list.Select(p => p.FactoryId).Distinct().ToArray();
        var factories = await db.Factories.AsNoTracking().Where(f => factoryIds.Contains(f.Id)).ToDictionaryAsync(f => f.Id, f => f.Name);
        var poIds = list.Where(p => p.PurchaseOrderId is not null).Select(p => p.PurchaseOrderId!.Value).Distinct().ToArray();
        var pos = await db.PurchaseOrders.AsNoTracking().Where(p => poIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Number);
        var userIds = list.Select(p => p.PaidById).Distinct().ToArray();
        var users = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);
        return list.Select(p => new FactoryPaymentDto(p.Id, p.Number, p.Date, p.FactoryId, factories.GetValueOrDefault(p.FactoryId, "?"),
            p.PurchaseOrderId is { } po ? pos.GetValueOrDefault(po) : null, p.Amount, Camel(p.Method), p.Note,
            users.GetValueOrDefault(p.PaidById, "?"), p.ReversedAt is not null, p.ReversedReason)).ToList();
    }

    private static async Task<List<FactoryPaymentDto>> ListFactoryPaymentsAsync(AppDbContext db, Guid? factoryId, string? purchaseOrder)
    {
        var query = db.FactoryPayments.AsQueryable();
        if (factoryId is not null) query = query.Where(p => p.FactoryId == factoryId);
        if (!string.IsNullOrWhiteSpace(purchaseOrder))
        {
            var number = purchaseOrder.Trim().ToUpper();
            query = query.Where(p => db.PurchaseOrders.Any(o => o.Id == p.PurchaseOrderId && o.Number == number));
        }
        return await FactoryPaymentDtosAsync(db, query.OrderByDescending(p => p.CreatedAt));
    }

    private static async Task<IResult> PayFactoryAsync(FactoryPaymentInput input, AppDbContext db, NumberSequences numbers, Ledger ledger, ICurrentUser me)
    {
        var v = new Validator().Optional("note", input.Note, 500);
        CheckAmount(v, "amount", input.Amount);
        var method = MethodOf(input.Method);
        if (method is null) v.Add("method", "required");

        PurchaseOrder? po = null;
        Guid? factoryId = input.FactoryId;
        if (!string.IsNullOrWhiteSpace(input.PurchaseOrderNumber))
        {
            po = await db.PurchaseOrders.Include(p => p.Lines).FirstOrDefaultAsync(p => p.Number == input.PurchaseOrderNumber.Trim().ToUpper());
            // Only approved factory orders are paid (before goods arrive is allowed).
            if (po is null || po.Status is PurchaseOrderStatus.PendingApproval or PurchaseOrderStatus.Rejected or PurchaseOrderStatus.Cancelled)
                v.Add("purchaseOrderNumber", "required");
            else factoryId = po.FactoryId;
        }
        if (factoryId is null || !await db.Factories.AnyAsync(f => f.Id == factoryId)) v.Add("factoryId", "required");
        if (v.IsValid && po is not null)
        {
            // Never more than the factory order's cost.
            var cost = po.Lines.Where(l => l.IsActive).Sum(l => (l.UnitCost ?? 0) * l.Quantity);
            var paid = await db.FactoryPayments.Where(p => p.PurchaseOrderId == po.Id && p.ReversedAt == null).SumAsync(p => p.Amount);
            if (paid + input.Amount > cost) v.Add("amount", "moreThanOrder");
        }
        if (!v.IsValid) return v.Problem();

        var payment = new FactoryPayment
        {
            Id = Guid.CreateVersion7(),
            Number = await numbers.NextAsync(NumberSequences.FactoryPayment),
            FactoryId = factoryId!.Value,
            PurchaseOrderId = po?.Id,
            Date = BusinessTime.Today,
            Amount = input.Amount,
            Method = method!.Value,
            Note = Validator.Clean(input.Note),
            PaidById = me.Id!.Value,
        };
        var entry = new Ledger.Entry(nameof(FactoryPayment), payment.Id, $"{payment.Number} paid to factory{(po is null ? "" : $" for {po.Number}")}")
            .Debit(await ledger.IdOfAsync(Accounts.FactoryPayables), payment.Amount, factoryId: payment.FactoryId)
            .Credit(await ledger.IdOfAsync(Ledger.KeyOf(payment.Method)), payment.Amount);
        await ledger.PostAsync(entry);
        db.FactoryPayments.Add(payment);
        return await db.SaveOrConflictAsync()
            ?? Results.Created($"/api/finance/factory-payments/{payment.Id}", (await FactoryPaymentDtosAsync(db, db.FactoryPayments.Where(p => p.Id == payment.Id)))[0]);
    }

    private static async Task<IResult> ReverseFactoryPaymentAsync(Guid id, ReasonInput input, AppDbContext db, Ledger ledger)
    {
        var payment = await db.FactoryPayments.FindAsync(id);
        if (payment is null) return Results.NotFound();
        var v = new Validator().Required("reason", input.Reason, 500);
        if (!v.IsValid) return v.Problem();
        if (payment.ReversedAt is not null) return Results.Conflict(new { error = "alreadyReversed" });

        var original = await ledger.EntryForAsync(nameof(FactoryPayment), payment.Id)
            ?? throw new InvalidOperationException("The factory payment has no journal entry.");
        await ledger.PostAsync(Ledger.ReverseOf(original, "FactoryPaymentReversal", payment.Id, $"{payment.Number} reversed: {input.Reason!.Trim()}"));
        payment.ReversedAt = DateTimeOffset.UtcNow;
        payment.ReversedReason = input.Reason!.Trim();
        return await db.SaveOrConflictAsync() ?? Results.Ok((await FactoryPaymentDtosAsync(db, db.FactoryPayments.Where(p => p.Id == id)))[0]);
    }

    /// <summary>
    /// Per factory: cost of approved factory orders, value of goods received, paid, and owed
    /// (received minus paid; below zero means we paid in advance).
    /// </summary>
    public static async Task<List<FactoryBalanceDto>> FactoryBalancesAsync(AppDbContext db, Ledger ledger)
    {
        var payables = await ledger.IdOfAsync(Accounts.FactoryPayables);
        var ledgerRows = await db.JournalLines.AsNoTracking().Where(l => l.AccountId == payables && l.FactoryId != null)
            .Join(db.JournalEntries, l => l.JournalEntryId, e => e.Id, (l, e) => new { l.FactoryId, l.Debit, l.Credit, e.SourceType })
            .ToListAsync();
        var ordered = await db.PurchaseOrderLines.AsNoTracking().Where(l => l.IsActive)
            .Join(db.PurchaseOrders.Where(p => p.Status != PurchaseOrderStatus.PendingApproval && p.Status != PurchaseOrderStatus.Rejected && p.Status != PurchaseOrderStatus.Cancelled),
                l => l.PurchaseOrderId, p => p.Id, (l, p) => new { p.FactoryId, Cost = (l.UnitCost ?? 0) * l.Quantity })
            .ToListAsync();
        var factories = await db.Factories.AsNoTracking().OrderBy(f => f.Name).ToListAsync();
        return factories.Select(f =>
        {
            var rows = ledgerRows.Where(r => r.FactoryId == f.Id).ToList();
            var received = rows.Where(r => r.SourceType == nameof(GoodsReceipt)).Sum(r => r.Credit - r.Debit);
            var owed = rows.Sum(r => r.Credit - r.Debit);
            return new FactoryBalanceDto(f.Id, f.Number, f.Name, ordered.Where(o => o.FactoryId == f.Id).Sum(o => o.Cost), received, received - owed, owed);
        }).Where(b => b.OrderedCost != 0 || b.Received != 0 || b.Paid != 0 || factories.Any(x => x.Id == b.FactoryId && x.IsActive)).ToList();
    }

    // ── Money moves, cash book and day close ─────────────────────────────────

    private static async Task<IResult> TransferAsync(TransferInput input, AppDbContext db, NumberSequences numbers, Ledger ledger, ICurrentUser me)
    {
        var v = new Validator().Optional("note", input.Note, 500);
        CheckAmount(v, "amount", input.Amount);
        var from = MethodOf(input.From, cardAllowed: true);
        var to = MethodOf(input.To, cardAllowed: true);
        if (from is null) v.Add("from", "required");
        if (to is null || to == from) v.Add("to", "required");
        if (!v.IsValid) return v.Problem();

        var transfer = new MoneyTransfer
        {
            Id = Guid.CreateVersion7(),
            Number = await numbers.NextAsync(NumberSequences.Transfer),
            Date = BusinessTime.Today,
            From = from!.Value,
            To = to!.Value,
            Amount = input.Amount,
            Note = Validator.Clean(input.Note),
            ById = me.Id!.Value,
        };
        var entry = new Ledger.Entry(nameof(MoneyTransfer), transfer.Id, $"{transfer.Number} {transfer.From} to {transfer.To}{(transfer.Note is null ? "" : $": {transfer.Note}")}")
            .Debit(await ledger.IdOfAsync(Ledger.KeyOf(transfer.To)), transfer.Amount)
            .Credit(await ledger.IdOfAsync(Ledger.KeyOf(transfer.From)), transfer.Amount);
        await ledger.PostAsync(entry);
        db.MoneyTransfers.Add(transfer);
        return await db.SaveOrConflictAsync() ?? Results.Created($"/api/finance/transfers/{transfer.Id}", new { transfer.Id, transfer.Number });
    }

    /// <summary>The balance of an account at the end of a day (debits minus credits).</summary>
    private static Task<decimal> BalanceAsync(AppDbContext db, Guid accountId, DateOnly through) =>
        db.JournalLines.Where(l => l.AccountId == accountId)
            .Join(db.JournalEntries.Where(e => e.Date <= through), l => l.JournalEntryId, e => e.Id, (l, e) => l.Debit - l.Credit)
            .SumAsync();

    private static async Task<IResult> CashBookAsync(AppDbContext db, Ledger ledger, DateOnly? date)
    {
        var day = date ?? BusinessTime.Today;
        var keys = await ledger.KeysAsync();
        var money = Accounts.Money.Select(k => keys[k]).ToList();
        var ids = money.Select(a => a.Id).ToArray();

        var movements = await db.JournalLines.AsNoTracking().Where(l => ids.Contains(l.AccountId))
            .Join(db.JournalEntries.Where(e => e.Date == day), l => l.JournalEntryId, e => e.Id,
                (l, e) => new { e.Number, e.At, e.Description, e.SourceType, l.AccountId, l.Debit, l.Credit })
            .OrderBy(x => x.At).ThenBy(x => x.Number).ToListAsync();

        var accounts = new List<MoneyAccountDto>();
        foreach (var a in money)
        {
            var opening = await BalanceAsync(db, a.Id, day.AddDays(-1));
            var mine = movements.Where(m => m.AccountId == a.Id).ToList();
            var inn = mine.Sum(m => m.Debit);
            var outt = mine.Sum(m => m.Credit);
            accounts.Add(new MoneyAccountDto(a.SystemKey!, a.Name, opening, inn, outt, opening + inn - outt));
        }

        var closing = await db.DayClosings.AsNoTracking().FirstOrDefaultAsync(c => c.Date == day && c.ReopenedAt == null);
        DayClosingDto? closingDto = null;
        if (closing is not null)
        {
            var by = await db.Users.Where(u => u.Id == closing.ClosedById).Select(u => u.FullName).FirstOrDefaultAsync() ?? "?";
            closingDto = new DayClosingDto(closing.Id, closing.Date, closing.BookCash, closing.CountedCash, closing.Difference, closing.Reason, by, closing.ClosedAt);
        }
        var keyOf = money.ToDictionary(a => a.Id, a => a.SystemKey!);
        return Results.Ok(new CashBookDto(day, day == BusinessTime.Today, accounts.ToArray(),
            movements.Select(m => new MovementDto(m.Number, m.At, m.Description, keyOf[m.AccountId], m.Debit, m.Credit, m.SourceType)).ToArray(),
            closingDto));
    }

    /// <summary>
    /// Today's cash count. A difference from the book goes to "Cash over / short" (a reason is required).
    /// After this, no money moves today unless an Admin reopens the day.
    /// </summary>
    private static async Task<IResult> CloseDayAsync(DayCloseInput input, AppDbContext db, Ledger ledger, ICurrentUser me)
    {
        var today = BusinessTime.Today;
        var v = new Validator().Optional("reason", input.Reason, 500);
        if (input.CountedCash < 0) v.Add("countedCash", "invalidAmount");
        else v.Money("countedCash", input.CountedCash);
        if (!v.IsValid) return v.Problem();
        if (await ledger.IsClosedAsync(today)) return Results.Conflict(new { error = "dayClosed" });

        var cash = await ledger.IdOfAsync(Accounts.Cash);
        var book = await BalanceAsync(db, cash, today);
        var difference = input.CountedCash - book;
        if (difference != 0 && string.IsNullOrWhiteSpace(input.Reason)) return v.Add("reason", "required").Problem();

        var closing = new DayClosing
        {
            Id = Guid.CreateVersion7(),
            Date = today,
            BookCash = book,
            CountedCash = input.CountedCash,
            Reason = Validator.Clean(input.Reason),
            ClosedById = me.Id!.Value,
        };
        var overShort = await ledger.IdOfAsync(Accounts.CashOverShort);
        var entry = new Ledger.Entry(nameof(DayClosing), closing.Id, $"Cash count {today:yyyy-MM-dd}: {(difference > 0 ? "over" : "short")} by {Math.Abs(difference):N0}", today);
        if (difference > 0) entry.Debit(cash, difference).Credit(overShort, difference);
        else entry.Debit(overShort, -difference).Credit(cash, -difference);
        await ledger.PostAsync(entry, checkDayOpen: false);
        db.DayClosings.Add(closing);
        return await db.SaveOrConflictAsync() ?? Results.Ok(new { closing.Id, closing.Date, closing.BookCash, closing.CountedCash, Difference = difference });
    }

    /// <summary>Admin only: reopens a closed day, undoing its cash over/short entry. It can then be closed again.</summary>
    private static async Task<IResult> ReopenDayAsync(Guid id, ReasonInput input, AppDbContext db, Ledger ledger, ICurrentUser me)
    {
        var closing = await db.DayClosings.FindAsync(id);
        if (closing is null) return Results.NotFound();
        var v = new Validator().Required("reason", input.Reason, 500);
        if (!v.IsValid) return v.Problem();
        if (closing.ReopenedAt is not null) return Results.Conflict(new { error = "cannotChange" });

        if (await ledger.EntryForAsync(nameof(DayClosing), closing.Id) is { } original)
            await ledger.PostAsync(Ledger.ReverseOf(original, "DayClosingReopened", closing.Id, $"Cash count {closing.Date:yyyy-MM-dd} reopened: {input.Reason!.Trim()}", closing.Date), checkDayOpen: false);
        closing.ReopenedAt = DateTimeOffset.UtcNow;
        closing.ReopenedById = me.Id;
        closing.ReopenReason = input.Reason!.Trim();
        return await db.SaveOrConflictAsync() ?? Results.NoContent();
    }

    /// <summary>Every account's total debits and credits up to a date. Debits always equal credits.</summary>
    private static async Task<List<TrialBalanceRow>> TrialBalanceAsync(AppDbContext db, DateOnly? date)
    {
        var through = date ?? BusinessTime.Today;
        var totals = await db.JournalLines.AsNoTracking()
            .Join(db.JournalEntries.Where(e => e.Date <= through), l => l.JournalEntryId, e => e.Id, (l, e) => l)
            .GroupBy(l => l.AccountId)
            .Select(g => new { AccountId = g.Key, Debit = g.Sum(l => l.Debit), Credit = g.Sum(l => l.Credit) })
            .ToDictionaryAsync(x => x.AccountId);
        var accounts = await db.Accounts.AsNoTracking().OrderBy(a => a.SortOrder).ToListAsync();
        return accounts.Select(a =>
        {
            var t = totals.GetValueOrDefault(a.Id);
            return new TrialBalanceRow(a.Code, a.Name, Camel(a.Type), t?.Debit ?? 0, t?.Credit ?? 0, (t?.Debit ?? 0) - (t?.Credit ?? 0));
        }).ToList();
    }
}
