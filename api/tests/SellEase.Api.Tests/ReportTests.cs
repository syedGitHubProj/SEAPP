using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using SellEase.Api.Domain;
using SellEase.Api.Finance;

namespace SellEase.Api.Tests;

public sealed record AmountRow(string Name, decimal Amount);
public sealed record ProfitLossDto(
    DateOnly From, DateOnly To, decimal Sales, decimal CostOfSales, decimal GrossProfit, decimal GrossMarginPct,
    AmountRow[] Expenses, decimal TotalExpenses, decimal NetOperatingProfit, decimal OperatingMarginPct);
public sealed record BalanceSheetDto(DateOnly Date, AmountRow[] Assets, decimal TotalAssets, AmountRow[] Liabilities, decimal TotalLiabilities, AmountRow[] Equity, decimal TotalEquity, bool Balanced);
public sealed record OrderProfitRow(string Number, DateOnly DeliveredOn, string Customer, decimal Selling, decimal FactoryCost, decimal DirectExpenses, decimal Profit, decimal MarginPct);
public sealed record OrderProfitDto(DateOnly From, DateOnly To, OrderProfitRow[] Rows, decimal Selling, decimal FactoryCost, decimal DirectExpenses, decimal Profit);
public sealed record ReceivableRow(string Number, string Customer, string Phone, DateOnly OrderDate, string Status, bool Delivered, decimal Total, decimal Paid, decimal Balance);
public sealed record ReceivablesDto(ReceivableRow[] Rows, decimal Total, decimal DueNow);
public sealed record SummaryDto(decimal SalesThisWeek, decimal CollectionsThisWeek, decimal NetProfitThisMonth, decimal Receivables, decimal Payables, decimal CashToday, decimal CommissionOwed = 0);

/// <summary>Builds orders and money through the API, for the report tests.</summary>
public sealed class Books(ApiFixture api)
{
    public static readonly string Soon = DateTime.UtcNow.AddDays(3).ToString("yyyy-MM-dd");

    public async Task<HttpClient> ManagerAsync() => await api.SignInAsync(ApiFixture.ManagerUser);

    /// <summary>A one-line Sale Order at <paramref name="price"/>, with an optional cash advance.</summary>
    public async Task<SaleOrderDto> OrderAsync(HttpClient client, decimal price, decimal advance = 0)
    {
        var manager = await ManagerAsync();
        var design = await TestCatalog.NewDesignAsync(manager);
        var customer = await SaleOrderTests.NewCustomerAsync(client);
        return await SaleOrderTests.PlaceAsync(client, new
        {
            customerId = customer.Id, deliveryDate = Soon,
            lines = new[] { new { group = 1, designId = design.Id, designItemId = design.Items[0].Id, quantity = 1, agreedUnitPrice = price } },
            advance = advance > 0 ? new { method = "cash", amount = advance } : null,
        });
    }

    /// <summary>A factory order for the whole Sale Order at <paramref name="cost"/>.</summary>
    public async Task<PurchaseOrderDto> FactoryOrderAsync(HttpClient manager, SaleOrderDto so, decimal cost)
    {
        var factory = await PurchaseOrderTests.NewFactoryAsync(manager);
        return await PurchaseOrderTests.PlaceAsync(manager, new
        {
            saleOrderNumber = so.Number, factoryId = factory.Id, expectedDate = Soon,
            lines = new[] { new { saleOrderLineId = so.Lines[0].Id, unitCost = cost } },
        });
    }

    /// <summary>Receives everything and delivers it, collecting nothing.</summary>
    public async Task DeliverAsync(HttpClient manager, SaleOrderDto so, PurchaseOrderDto po)
    {
        await OperationsTests.ReadAsync<GoodsReceiptDto>(await OperationsTests.ReceiveAsync(manager, po,
            po.Lines.Select(l => new { purchaseOrderLineId = l.Id, condition = "good" })), HttpStatusCode.Created);
        var d = await OperationsTests.ReadAsync<DeliveryDto>(await manager.PostAsJsonAsync("/api/deliveries",
            new { saleOrderNumber = so.Number, scheduledFor = Soon, address = "DHA" }), HttpStatusCode.Created);
        var current = await manager.GetFromJsonAsync<SaleOrderDto>($"/api/sale-orders/{so.Number}");
        await OperationsTests.ReadAsync<DeliveryDto>(await manager.PostAsJsonAsync($"/api/deliveries/{d.Number}/delivered", new
        {
            receivedBy = "Customer", proofPhotoId = await OperationsTests.UploadPhotoAsync(manager),
            owingReason = current!.Balance > 0 ? "Pays later" : null, d.Version,
        }));
    }

    public async Task ExpenseAsync(HttpClient manager, string category, decimal amount, string method = "cash", string? saleOrder = null)
    {
        var categories = await manager.GetFromJsonAsync<List<CategoryDto2>>("/api/finance/expense-categories");
        var id = categories!.Single(c => c.Name.StartsWith(category)).Id;
        await OperationsTests.ReadAsync<ExpenseDto>(await manager.PostAsJsonAsync("/api/finance/expenses",
            new { categoryId = id, description = category, amount, method, saleOrderNumber = saleOrder }), HttpStatusCode.Created);
    }

    public async Task SalaryAsync(HttpClient manager, decimal amount, string method = "cash")
    {
        var worker = await OperationsTests.NewWorkerAsync(manager);
        await OperationsTests.ReadAsync<ExpenseDto>(await manager.PostAsJsonAsync($"/api/workers/{worker.Id}/salary",
            new { month = DateTime.UtcNow.ToString("yyyy-MM-01"), amount, method }), HttpStatusCode.Created);
    }
}

[Collection(ApiCollection.Name)]
public class ReportTests(ApiFixture api)
{
    private Books Books => new(api);

    [Fact]
    public async Task The_balance_sheet_always_balances_and_reports_need_a_manager()
    {
        var manager = await Books.ManagerAsync();
        var sheet = await manager.GetFromJsonAsync<BalanceSheetDto>("/api/reports/balance-sheet");
        Assert.True(sheet!.Balanced);
        Assert.Equal(sheet.TotalAssets, sheet.TotalLiabilities + sheet.TotalEquity);
        Assert.Contains(sheet.Equity, e => e.Name == "Profit to date");

        var salesman = await api.SignInAsync(ApiFixture.SalesmanUser);
        foreach (var path in new[] { "profit-loss", "balance-sheet", "sales", "purchases", "receivables", "payables", "order-profit", "commission", "summary" })
            Assert.Equal(HttpStatusCode.Forbidden, (await salesman.GetAsync($"/api/reports/{path}")).StatusCode);
    }

    [Fact]
    public async Task Every_report_downloads_as_excel_and_pdf()
    {
        var manager = await Books.ManagerAsync();
        foreach (var name in new[] { "profit-loss", "balance-sheet", "sales", "purchases", "receivables", "payables", "order-profit", "commission" })
        {
            var xlsx = await manager.GetAsync($"/api/reports/{name}/export?format=xlsx");
            Assert.Equal(HttpStatusCode.OK, xlsx.StatusCode);
            Assert.Equal("PK", System.Text.Encoding.ASCII.GetString((await xlsx.Content.ReadAsByteArrayAsync())[..2])); // a zip, as Excel files are
            var pdf = await manager.GetAsync($"/api/reports/{name}/export?format=pdf");
            Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString((await pdf.Content.ReadAsByteArrayAsync())[..4]));
        }
        Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync("/api/reports/nothing/export")).StatusCode);
    }

    [Fact]
    public async Task A_salesman_prints_the_invoice_for_their_own_order_only()
    {
        var salesman = await api.SignInAsync(ApiFixture.SalesmanUser);
        var mine = await Books.OrderAsync(salesman, 75_000, advance: 20_000);
        var response = await salesman.GetAsync($"/api/sale-orders/{mine.Number}/invoice");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/pdf", response.Content.Headers.ContentType!.MediaType);
        // Shown in the browser first; saved only when asked.
        Assert.Equal("inline", response.Content.Headers.ContentDisposition!.DispositionType);
        var saved = await salesman.GetAsync($"/api/sale-orders/{mine.Number}/invoice?download=true");
        Assert.Equal("attachment", saved.Content.Headers.ContentDisposition!.DispositionType);
        Assert.Equal($"Invoice-{mine.Number}.pdf", saved.Content.Headers.ContentDisposition.FileNameStar ?? saved.Content.Headers.ContentDisposition.FileName?.Trim('"'));
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString((await response.Content.ReadAsByteArrayAsync())[..4]));

        var manager = await Books.ManagerAsync();
        var theirs = await Books.OrderAsync(manager, 10_000);
        Assert.Equal(HttpStatusCode.NotFound, (await salesman.GetAsync($"/api/sale-orders/{theirs.Number}/invoice")).StatusCode);
    }

    [Fact]
    public async Task Receivables_list_open_balances_and_mark_delivered_ones_due()
    {
        var manager = await Books.ManagerAsync();
        var so = await Books.OrderAsync(manager, 40_000, advance: 10_000);
        var po = await Books.FactoryOrderAsync(manager, so, 25_000);
        await Books.DeliverAsync(manager, so, po);

        var report = await manager.GetFromJsonAsync<ReceivablesDto>("/api/reports/receivables");
        var row = Assert.Single(report!.Rows, r => r.Number == so.Number);
        Assert.True(row.Delivered);
        Assert.Equal(30_000m, row.Balance);

        var summary = await manager.GetFromJsonAsync<SummaryDto>("/api/reports/summary");
        Assert.True(summary!.Receivables >= 30_000m);
    }

    [Fact]
    public async Task An_expense_can_be_charged_to_a_sale_order()
    {
        var manager = await Books.ManagerAsync();
        var categories = await manager.GetFromJsonAsync<List<CategoryDto2>>("/api/finance/expense-categories");
        var transport = categories!.Single(c => c.Name.StartsWith("Transport")).Id;
        var bad = await manager.PostAsJsonAsync("/api/finance/expenses", new { categoryId = transport, description = "Loader", amount = 3_000m, method = "cash", saleOrderNumber = "SO-999999" });
        Assert.Contains("saleOrderNumber", await bad.Content.ReadAsStringAsync());

        var so = await Books.OrderAsync(manager, 20_000);
        var ok = await OperationsTests.ReadAsync<ExpenseDto>(await manager.PostAsJsonAsync("/api/finance/expenses",
            new { categoryId = transport, description = "Loader", amount = 3_000m, method = "cash", saleOrderNumber = so.Number.ToLowerInvariant() }), HttpStatusCode.Created);
        Assert.Equal(so.Number, ok.SaleOrderNumber);
    }
}

/// <summary>The brief's worked cash book example, on a database of its own so nothing else moves the cash.</summary>
public class BriefCashBookExample(ApiFixture api) : IClassFixture<ApiFixture>
{
    private Books Books => new(api);

    [Fact]
    public async Task Closing_cash_is_178000()
    {
        // Opening cash 100,000 (yesterday, the owner's money).
        using (var scope = api.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Data.AppDbContext>();
            var ledger = scope.ServiceProvider.GetRequiredService<Ledger>();
            var yesterday = Common.BusinessTime.Today.AddDays(-1);
            await ledger.PostAsync(new Ledger.Entry("Opening", Guid.NewGuid(), "Opening cash", yesterday)
                .Debit(await ledger.IdOfAsync(Accounts.Cash), 100_000m)
                .Credit(await ledger.IdOfAsync(Accounts.OwnerCapital), 100_000m), checkDayOpen: false);
            await db.SaveChangesAsync();
        }
        var manager = await Books.ManagerAsync();

        var withAdvance = await Books.OrderAsync(manager, 200_000, advance: 80_000);           // advances +80,000
        var collected = await Books.OrderAsync(manager, 150_000);
        await OperationsTests.ReadAsync<SaleOrderDto>(await manager.PostAsJsonAsync($"/api/sale-orders/{collected.Number}/payments",
            new { method = "cash", amount = 120_000m }));                                       // balance collection +120,000
        var po = await Books.FactoryOrderAsync(manager, withAdvance, 150_000);
        await OperationsTests.ReadAsync<FactoryPaymentDto>(await manager.PostAsJsonAsync("/api/finance/factory-payments",
            new { purchaseOrderNumber = po.Number, amount = 95_000m, method = "cash" }), HttpStatusCode.Created); // factory payment −95,000
        await Books.ExpenseAsync(manager, "Refreshments", 3_000);
        await Books.ExpenseAsync(manager, "Transport", 4_000);                                  // daily expenses −7,000
        await Books.SalaryAsync(manager, 20_000);                                               // salaries −20,000

        var book = await manager.GetFromJsonAsync<CashBookDto>("/api/finance/cash-book");
        var cash = book!.Accounts.Single(a => a.Key == "cash");
        Assert.Equal(100_000m, cash.Opening);
        Assert.Equal(200_000m, cash.In);
        Assert.Equal(122_000m, cash.Out);
        Assert.Equal(178_000m, cash.Closing);
        Assert.True((await manager.GetFromJsonAsync<BalanceSheetDto>("/api/reports/balance-sheet"))!.Balanced);
    }

    [Fact]
    public async Task Order_profit_is_48000()
    {
        // Sold for 150,000; factory cost 95,000; delivery 5,000 and other direct costs 2,000 (paid from the bank).
        var manager = await Books.ManagerAsync();
        var so = await Books.OrderAsync(manager, 150_000);
        var po = await Books.FactoryOrderAsync(manager, so, 95_000);
        await Books.DeliverAsync(manager, so, po);
        await Books.ExpenseAsync(manager, "Transport", 5_000, "bank", so.Number);
        await Books.ExpenseAsync(manager, "Other", 2_000, "bank", so.Number);

        var report = await manager.GetFromJsonAsync<OrderProfitDto>("/api/reports/order-profit");
        var row = Assert.Single(report!.Rows, r => r.Number == so.Number);
        Assert.Equal(7_000m, row.DirectExpenses);
        Assert.Equal(48_000m, row.Profit);
        Assert.Equal(32.0m, row.MarginPct);
    }
}

/// <summary>The brief's worked monthly profit and loss, on a database of its own.</summary>
public class BriefProfitLossExample(ApiFixture api) : IClassFixture<ApiFixture>
{
    private Books Books => new(api);

    [Fact]
    public async Task Net_operating_profit_is_300000()
    {
        var manager = await Books.ManagerAsync();
        var so = await Books.OrderAsync(manager, 1_500_000);
        var po = await Books.FactoryOrderAsync(manager, so, 950_000);
        await Books.DeliverAsync(manager, so, po);
        await Books.SalaryAsync(manager, 120_000, "bank");
        await Books.ExpenseAsync(manager, "Rent", 60_000, "bank");
        await Books.ExpenseAsync(manager, "Utilities", 20_000, "bank");
        await Books.ExpenseAsync(manager, "Transport", 35_000, "bank");
        await Books.ExpenseAsync(manager, "Refreshments", 15_000, "bank");

        var pnl = await manager.GetFromJsonAsync<ProfitLossDto>("/api/reports/profit-loss");
        Assert.Equal(1_500_000m, pnl!.Sales);
        Assert.Equal(950_000m, pnl.CostOfSales);
        Assert.Equal(550_000m, pnl.GrossProfit);
        Assert.Equal(36.7m, pnl.GrossMarginPct);
        Assert.Equal(250_000m, pnl.TotalExpenses);
        Assert.Equal(300_000m, pnl.NetOperatingProfit);
        Assert.Equal(20.0m, pnl.OperatingMarginPct);
        Assert.True((await manager.GetFromJsonAsync<BalanceSheetDto>("/api/reports/balance-sheet"))!.Balanced);
    }
}
