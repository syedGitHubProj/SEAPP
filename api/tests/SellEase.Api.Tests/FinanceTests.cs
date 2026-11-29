using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SellEase.Api.Domain;
using SellEase.Api.Finance;

namespace SellEase.Api.Tests;

public sealed record CategoryDto2(Guid Id, string Code, string Name);
public sealed record ExpenseDto(
    Guid Id, string Number, DateOnly Date, Guid CategoryId, string Category, string Description, decimal Amount, string Method,
    string EnteredBy, Guid? WorkerId, string? WorkerName, DateOnly? SalaryMonth, bool IsReversed, string? ReversedReason,
    string? SaleOrderNumber = null);
public sealed record FactoryPaymentDto(
    Guid Id, string Number, DateOnly Date, Guid FactoryId, string FactoryName, string? PurchaseOrderNumber, decimal Amount,
    string Method, string? Note, string PaidBy, bool IsReversed, string? ReversedReason);
public sealed record FactoryBalanceDto(Guid FactoryId, string Number, string Name, decimal OrderedCost, decimal Received, decimal Paid, decimal Owed);
public sealed record MoneyAccountDto(string Key, string Name, decimal Opening, decimal In, decimal Out, decimal Closing);
public sealed record MovementDto(string EntryNumber, DateTimeOffset At, string Description, string Account, decimal In, decimal Out, string SourceType);
public sealed record DayClosingDto(Guid Id, DateOnly Date, decimal BookCash, decimal CountedCash, decimal Difference, string? Reason, string ClosedBy, DateTimeOffset ClosedAt);
public sealed record CashBookDto(DateOnly Date, bool IsToday, MoneyAccountDto[] Accounts, MovementDto[] Movements, DayClosingDto? Closing);
public sealed record TrialBalanceRow(string Code, string Name, string Type, decimal Debit, decimal Credit, decimal Balance);

[Collection(ApiCollection.Name)]
public class FinanceTests(ApiFixture api)
{
    private OperationsTests Ops => new(api);

    /// <summary>Net (debit − credit) per account key for one Sale Order's ledger lines.</summary>
    private Task<Dictionary<string, decimal>> OrderLedgerAsync(Guid saleOrderId) => api.WithDbAsync(async db =>
        await db.JournalLines.Where(l => l.SaleOrderId == saleOrderId)
            .Join(db.Accounts, l => l.AccountId, a => a.Id, (l, a) => new { a.SystemKey, Net = l.Debit - l.Credit })
            .GroupBy(x => x.SystemKey!).Select(g => new { g.Key, Net = g.Sum(x => x.Net) })
            .ToDictionaryAsync(x => x.Key, x => x.Net));

    private async Task AssertBooksBalanceAsync()
    {
        var manager = await api.SignInAsync(ApiFixture.ManagerUser);
        var rows = await manager.GetFromJsonAsync<List<TrialBalanceRow>>("/api/finance/trial-balance");
        Assert.Equal(rows!.Sum(r => r.Debit), rows.Sum(r => r.Credit));
        // And every single entry balances.
        var unbalanced = await api.WithDbAsync(db => db.JournalLines.GroupBy(l => l.JournalEntryId)
            .Where(g => g.Sum(l => l.Debit) != g.Sum(l => l.Credit)).CountAsync());
        Assert.Equal(0, unbalanced);
    }

    [Fact]
    public async Task A_sale_from_advance_to_delivery_posts_balanced_entries()
    {
        var manager = await api.SignInAsync(ApiFixture.ManagerUser);
        var (so, po) = await Ops.OrderedAsync(manager); // 110,000 sold, 50,000 cash advance, cost 3 × 30,000

        var afterAdvance = await OrderLedgerAsync(so.Id);
        Assert.Equal(-50_000m, afterAdvance[Accounts.CustomerAdvances]); // we owe the customer furniture

        await OperationsTests.ReadAsync<GoodsReceiptDto>(await OperationsTests.ReceiveAsync(manager, po,
            po.Lines.Select(l => new { purchaseOrderLineId = l.Id, condition = "good" })), HttpStatusCode.Created);
        var balances = await manager.GetFromJsonAsync<List<FactoryBalanceDto>>("/api/finance/factories");
        var factory = Assert.Single(balances!, b => b.FactoryId == po.FactoryId);
        Assert.Equal(90_000m, factory.OrderedCost);
        Assert.Equal(90_000m, factory.Received);
        Assert.Equal(90_000m, factory.Owed);

        // Part of the factory bill paid from the bank.
        await OperationsTests.ReadAsync<FactoryPaymentDto>(await manager.PostAsJsonAsync("/api/finance/factory-payments",
            new { purchaseOrderNumber = po.Number, amount = 40_000m, method = "bank" }), HttpStatusCode.Created);
        factory = (await manager.GetFromJsonAsync<List<FactoryBalanceDto>>("/api/finance/factories"))!.Single(b => b.FactoryId == po.FactoryId);
        Assert.Equal(40_000m, factory.Paid);
        Assert.Equal(50_000m, factory.Owed);

        // Delivered, collecting the 60,000 balance by card.
        var delivery = await OperationsTests.ReadAsync<DeliveryDto>(await manager.PostAsJsonAsync("/api/deliveries",
            new { saleOrderNumber = so.Number, scheduledFor = DateTime.UtcNow.AddDays(1).ToString("yyyy-MM-dd"), address = "DHA" }), HttpStatusCode.Created);
        await OperationsTests.ReadAsync<DeliveryDto>(await manager.PostAsJsonAsync($"/api/deliveries/{delivery.Number}/delivered", new
        {
            receivedBy = "Mr. Khan", proofPhotoId = await OperationsTests.UploadPhotoAsync(manager),
            payment = new { method = "card", amount = 60_000m }, delivery.Version,
        }));

        var ledger = await OrderLedgerAsync(so.Id);
        Assert.Equal(0m, ledger[Accounts.CustomerAdvances]); // the advances became the sale
        Assert.Equal(0m, ledger.GetValueOrDefault(Accounts.Receivables));
        Assert.Equal(-110_000m, ledger[Accounts.Sales]);
        Assert.Equal(90_000m, ledger[Accounts.CostOfSales]);
        Assert.Equal(-90_000m, ledger[Accounts.Stock]); // stock went in on receipt (no order link) and out on delivery
        await AssertBooksBalanceAsync();
    }

    [Fact]
    public async Task Delivered_with_money_owing_leaves_the_customer_owing_until_paid()
    {
        var manager = await api.SignInAsync(ApiFixture.ManagerUser);
        var (so, po) = await Ops.OrderedAsync(manager);
        await OperationsTests.ReceiveAsync(manager, po, po.Lines.Select(l => new { purchaseOrderLineId = l.Id, condition = "good" }));
        var delivery = await OperationsTests.ReadAsync<DeliveryDto>(await manager.PostAsJsonAsync("/api/deliveries",
            new { saleOrderNumber = so.Number, scheduledFor = DateTime.UtcNow.AddDays(1).ToString("yyyy-MM-dd"), address = "DHA" }), HttpStatusCode.Created);
        await OperationsTests.ReadAsync<DeliveryDto>(await manager.PostAsJsonAsync($"/api/deliveries/{delivery.Number}/delivered", new
        {
            receivedBy = "Mr. Khan", proofPhotoId = await OperationsTests.UploadPhotoAsync(manager), owingReason = "Pays Friday", delivery.Version,
        }));
        Assert.Equal(60_000m, (await OrderLedgerAsync(so.Id))[Accounts.Receivables]);

        await OperationsTests.ReadAsync<SaleOrderDto>(await manager.PostAsJsonAsync($"/api/sale-orders/{so.Number}/payments", new { method = "cash", amount = 60_000m }));
        Assert.Equal(0m, (await OrderLedgerAsync(so.Id))[Accounts.Receivables]);
        await AssertBooksBalanceAsync();
    }

    [Fact]
    public async Task Refunds_and_reversals_undo_their_entries()
    {
        var manager = await api.SignInAsync(ApiFixture.ManagerUser);
        var so = await new SaleOrderTests(api).PlacedSofaOrderAsync(manager);
        var reversed = await OperationsTests.ReadAsync<SaleOrderDto>(await manager.PostAsJsonAsync(
            $"/api/sale-orders/{so.Number}/payments/{so.Payments[0].Id}/reverse", new { reason = "Wrong amount" }));
        Assert.Equal(0m, (await OrderLedgerAsync(so.Id))[Accounts.CustomerAdvances]);

        await OperationsTests.ReadAsync<SaleOrderDto>(await manager.PostAsJsonAsync($"/api/sale-orders/{so.Number}/payments", new { method = "bank", amount = 20_000m }));
        await OperationsTests.ReadAsync<SaleOrderDto>(await manager.PostAsJsonAsync($"/api/sale-orders/{so.Number}/refunds", new { method = "bank", amount = 20_000m, note = "Cancelled" }));
        Assert.Equal(0m, (await OrderLedgerAsync(so.Id))[Accounts.CustomerAdvances]);
        Assert.Equal(4, await api.WithDbAsync(db => db.JournalEntries.CountAsync(e => e.SourceType == nameof(SalePayment)
            && db.SalePayments.Any(p => p.Id == e.SourceId && p.SaleOrderId == so.Id))));
        _ = reversed;
        await AssertBooksBalanceAsync();
    }

    [Fact]
    public async Task Expenses_are_entered_by_a_manager_and_reversed_not_deleted()
    {
        var manager = await api.SignInAsync(ApiFixture.ManagerUser);
        var categories = await manager.GetFromJsonAsync<List<CategoryDto2>>("/api/finance/expense-categories");
        Assert.DoesNotContain(categories!, c => c.Name == "Salaries"); // salaries are paid per worker
        var tea = categories!.Single(c => c.Name.StartsWith("Refreshments"));

        var bad = await manager.PostAsJsonAsync("/api/finance/expenses", new { categoryId = tea.Id, description = "", amount = 0m, method = "card" });
        var errors = await bad.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Contains("description", errors);
        Assert.Contains("amount", errors);
        Assert.Contains("method", errors);

        var expense = await OperationsTests.ReadAsync<ExpenseDto>(await manager.PostAsJsonAsync("/api/finance/expenses",
            new { categoryId = tea.Id, description = "Guest tea", amount = 800m, method = "cash" }), HttpStatusCode.Created);
        Assert.Matches(@"^EX-\d{6}$", expense.Number);
        Assert.Equal("Test Manager", expense.EnteredBy);
        var today = DateTime.UtcNow.AddHours(5).ToString("yyyy-MM-dd");
        Assert.Contains((await manager.GetFromJsonAsync<List<ExpenseDto>>($"/api/finance/expenses?from={today}&to={today}"))!, e => e.Id == expense.Id);

        var book = await manager.GetFromJsonAsync<CashBookDto>("/api/finance/cash-book");
        Assert.Contains(book!.Movements, m => m.Description.Contains(expense.Number) && m.Out == 800m && m.Account == "cash");

        var undone = await OperationsTests.ReadAsync<ExpenseDto>(await manager.PostAsJsonAsync($"/api/finance/expenses/{expense.Id}/reverse", new { reason = "Entered twice" }));
        Assert.True(undone.IsReversed);
        Assert.Equal(HttpStatusCode.Conflict, (await manager.PostAsJsonAsync($"/api/finance/expenses/{expense.Id}/reverse", new { reason = "again" })).StatusCode);

        var salesman = await api.SignInAsync(ApiFixture.SalesmanUser);
        Assert.Equal(HttpStatusCode.Forbidden, (await salesman.PostAsJsonAsync("/api/finance/expenses", new { categoryId = tea.Id, description = "x", amount = 1m, method = "cash" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await salesman.GetAsync("/api/finance/cash-book")).StatusCode);
        await AssertBooksBalanceAsync();
    }

    [Fact]
    public async Task A_workers_salary_is_paid_per_month_and_listed_on_the_worker()
    {
        var manager = await api.SignInAsync(ApiFixture.ManagerUser);
        var worker = await OperationsTests.NewWorkerAsync(manager);
        var paid = await OperationsTests.ReadAsync<ExpenseDto>(await manager.PostAsJsonAsync($"/api/workers/{worker.Id}/salary",
            new { month = "2026-11-15", amount = 35_000m, method = "bank" }), HttpStatusCode.Created);
        Assert.Equal("Salaries", paid.Category);
        Assert.Equal(new DateOnly(2026, 11, 1), paid.SalaryMonth);
        Assert.Equal(worker.Name, paid.WorkerName);

        var history = await manager.GetFromJsonAsync<List<ExpenseDto>>($"/api/workers/{worker.Id}/salaries");
        Assert.Equal(paid.Id, Assert.Single(history!).Id);
    }

    [Fact]
    public async Task A_factory_is_paid_in_advance_but_never_more_than_the_order()
    {
        var manager = await api.SignInAsync(ApiFixture.ManagerUser);
        var (_, po) = await Ops.OrderedAsync(manager); // cost 90,000

        var advance = await OperationsTests.ReadAsync<FactoryPaymentDto>(await manager.PostAsJsonAsync("/api/finance/factory-payments",
            new { purchaseOrderNumber = po.Number, amount = 30_000m, method = "cash", note = "Advance" }), HttpStatusCode.Created);
        Assert.Matches(@"^FP-\d{6}$", advance.Number);
        var balance = (await manager.GetFromJsonAsync<List<FactoryBalanceDto>>("/api/finance/factories"))!.Single(b => b.FactoryId == po.FactoryId);
        Assert.Equal(-30_000m, balance.Owed); // paid ahead of the goods

        var tooMuch = await manager.PostAsJsonAsync("/api/finance/factory-payments", new { purchaseOrderNumber = po.Number, amount = 60_001m, method = "cash" });
        Assert.Contains("moreThanOrder", await tooMuch.Content.ReadAsStringAsync());

        await OperationsTests.ReadAsync<FactoryPaymentDto>(await manager.PostAsJsonAsync($"/api/finance/factory-payments/{advance.Id}/reverse", new { reason = "Wrong factory" }));
        balance = (await manager.GetFromJsonAsync<List<FactoryBalanceDto>>("/api/finance/factories"))!.Single(b => b.FactoryId == po.FactoryId);
        Assert.Equal(0m, balance.Owed);
        var list = await manager.GetFromJsonAsync<List<FactoryPaymentDto>>($"/api/finance/factory-payments?purchaseOrder={po.Number}");
        Assert.True(Assert.Single(list!).IsReversed);
    }

    [Fact]
    public async Task Closing_the_day_records_the_cash_difference_and_stops_money_until_an_admin_reopens()
    {
        var manager = await api.SignInAsync(ApiFixture.ManagerUser);
        var admin = await api.SignInAsync(ApiFixture.AdminUser);
        await OperationsTests.ReadAsync<object>(await manager.PostAsJsonAsync("/api/finance/transfers", new { from = "cash", to = "bank", amount = 1m }), HttpStatusCode.Created);
        var book = await manager.GetFromJsonAsync<CashBookDto>("/api/finance/cash-book");
        var cash = book!.Accounts.Single(a => a.Key == "cash").Closing;

        // Counted 500 short: a reason is needed.
        var noReason = await manager.PostAsJsonAsync("/api/finance/day-close", new { countedCash = cash - 500m });
        Assert.Equal(HttpStatusCode.BadRequest, noReason.StatusCode);
        var closed = await manager.PostAsJsonAsync("/api/finance/day-close", new { countedCash = cash - 500m, reason = "Change given twice" });
        Assert.Equal(HttpStatusCode.OK, closed.StatusCode);
        try
        {
            var after = await manager.GetFromJsonAsync<CashBookDto>("/api/finance/cash-book");
            Assert.Equal(-500m, after!.Closing!.Difference);
            Assert.Equal(cash - 500m, after.Accounts.Single(a => a.Key == "cash").Closing);

            var refused = await manager.PostAsJsonAsync("/api/finance/transfers", new { from = "cash", to = "bank", amount = 1m });
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.Contains("dayClosed", await refused.Content.ReadAsStringAsync());
            Assert.Equal(HttpStatusCode.Forbidden, (await manager.PostAsJsonAsync($"/api/finance/day-close/{after.Closing.Id}/reopen", new { reason = "x" })).StatusCode);
        }
        finally
        {
            var current = await manager.GetFromJsonAsync<CashBookDto>("/api/finance/cash-book");
            var reopened = await admin.PostAsJsonAsync($"/api/finance/day-close/{current!.Closing!.Id}/reopen", new { reason = "Recount" });
            Assert.Equal(HttpStatusCode.NoContent, reopened.StatusCode);
        }
        var back = await manager.GetFromJsonAsync<CashBookDto>("/api/finance/cash-book");
        Assert.Null(back!.Closing);
        Assert.Equal(cash, back.Accounts.Single(a => a.Key == "cash").Closing); // the shortfall entry was undone
        await AssertBooksBalanceAsync();
    }

    [Fact]
    public async Task The_catch_up_posting_is_safe_to_run_again()
    {
        var before = await api.WithDbAsync(db => db.JournalEntries.CountAsync());
        using (var scope = api.Factory.Services.CreateScope())
        {
            var sp = scope.ServiceProvider;
            await LedgerBackfill.RunAsync(sp.GetRequiredService<Data.AppDbContext>(), sp.GetRequiredService<Ledger>());
        }
        Assert.Equal(before, await api.WithDbAsync(db => db.JournalEntries.CountAsync()));
    }
}
