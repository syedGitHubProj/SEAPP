using System.Net;
using System.Net.Http.Json;
using SellEase.Api.Auth;

namespace SellEase.Api.Tests;

public sealed record SaleLineDto(
    Guid Id, int LineNo, int Group, Guid? DesignId, string? DesignCode, string? DesignName, string ItemName,
    string? MaterialName, string? ColorName, string? ColorHex, int Quantity, decimal? ListUnitPrice, decimal AgreedUnitPrice, decimal Total,
    string? PurchaseOrderNumber = null, string? PurchaseOrderStatus = null, decimal? UnitCost = null);
public sealed record PaymentDto(
    Guid Id, string Number, string Kind, string Method, decimal Amount, int Direction, DateTimeOffset At,
    string TakenBy, string? Note, Guid? ReversesPaymentId, bool IsReversed);
public sealed record SaleOrderSummaryDto(
    Guid Id, string Number, string CustomerName, string CustomerPhone, DateOnly OrderDate, DateOnly DeliveryDate,
    string SalesmanName, string Status, string PaymentStatus, decimal Total, decimal Paid, decimal Balance, string Items);
public sealed record SaleOrderDto(
    Guid Id, string Number, Guid CustomerId, string CustomerNumber, string CustomerName, string CustomerPhone, string? CustomerAddress,
    DateOnly OrderDate, DateOnly DeliveryDate, Guid SalesmanId, string SalesmanName, string? Note,
    string Status, string PaymentStatus, decimal Total, decimal? ListTotal, decimal Paid, decimal Balance,
    string? CancelReason, DateTimeOffset? CancelledAt, uint Version, SaleLineDto[] Lines, PaymentDto[] Payments,
    decimal? FactoryCost = null, decimal? Margin = null,
    string? DeliveryNumber = null, string? DeliveryStatus = null, DateOnly? DeliveryScheduledFor = null, DateTimeOffset? DeliveredAt = null);

[Collection(ApiCollection.Name)]
public class SaleOrderTests(ApiFixture api)
{
    private static readonly string NextWeek = DateTime.UtcNow.AddDays(7).ToString("yyyy-MM-dd");

    public static async Task<CustomerDto> NewCustomerAsync(HttpClient client)
    {
        var phone = "0300" + Random.Shared.Next(1_000_000, 9_999_999);
        var response = await client.PostAsJsonAsync("/api/customers", new { name = ApiFixture.UniqueName("Customer"), phone });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CustomerDto>())!;
    }

    /// <summary>
    /// A sofa design (3 seater 60,000; centre table 25,000; leather +15,000), sold with leather as
    /// 3 seater ×1 at 70,000 and centre table ×2 at 20,000 each: 110,000 in all.
    /// </summary>
    public async Task<(DesignDto design, object order)> SofaOrderAsync(HttpClient salesman, object? advance = null)
    {
        var manager = await api.SignInAsync(ApiFixture.ManagerUser);
        var design = await TestCatalog.NewDesignAsync(manager);
        var customer = await NewCustomerAsync(salesman);
        var leather = design.Materials.Single(m => m.Name == "Leather").Id;
        var color = design.Colors.Single().Id;
        var order = new
        {
            customerId = customer.Id,
            deliveryDate = NextWeek,
            note = "Deliver after 5 pm",
            lines = new object[]
            {
                new { group = 1, designId = design.Id, designItemId = design.Items[0].Id, materialId = leather, colorId = color, quantity = 1, agreedUnitPrice = 70_000m },
                new { group = 1, designId = design.Id, designItemId = design.Items[1].Id, materialId = leather, colorId = color, quantity = 2, agreedUnitPrice = 20_000m },
            },
            advance,
        };
        return (design, order);
    }

    public static async Task<SaleOrderDto> PlaceAsync(HttpClient client, object order)
    {
        var response = await client.PostAsJsonAsync("/api/sale-orders", order);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<SaleOrderDto>())!;
    }

    public async Task<SaleOrderDto> PlacedSofaOrderAsync(HttpClient salesman, decimal advance = 50_000m)
    {
        var (_, order) = await SofaOrderAsync(salesman, new { method = "cash", amount = advance });
        return await PlaceAsync(salesman, order);
    }

    [Fact]
    public async Task Salesman_takes_an_order_line_per_item_with_an_advance_and_sees_no_catalogue_prices()
    {
        var salesman = await api.SignInAsync(ApiFixture.SalesmanUser);
        var (design, order) = await SofaOrderAsync(salesman, new { method = "cash", amount = 50_000m, note = "Advance" });

        var so = await PlaceAsync(salesman, order);

        Assert.Matches(@"^SO-\d{6}$", so.Number);
        Assert.Equal("confirmed", so.Status);
        Assert.Equal("partial", so.PaymentStatus);
        Assert.Equal(110_000m, so.Total);
        Assert.Equal(50_000m, so.Paid);
        Assert.Equal(60_000m, so.Balance);
        Assert.Null(so.ListTotal);
        Assert.Equal(2, so.Lines.Length);
        Assert.All(so.Lines, l => Assert.Null(l.ListUnitPrice));
        Assert.All(so.Lines, l => Assert.Equal(design.Code, l.DesignCode));
        Assert.All(so.Lines, l => Assert.Equal("Leather", l.MaterialName));
        Assert.Equal([1, 2], so.Lines.Select(l => l.Quantity));
        Assert.Equal([70_000m, 40_000m], so.Lines.Select(l => l.Total));
        var advance = Assert.Single(so.Payments);
        Assert.Matches(@"^RC-\d{6}$", advance.Number);
        Assert.Equal("payment", advance.Kind);
        Assert.Equal("cash", advance.Method);
        Assert.Equal("Test Salesman", advance.TakenBy);

        // The Manager sees the catalogue prices kept on each line: the leather charge is counted once.
        var manager = await api.SignInAsync(ApiFixture.ManagerUser);
        var seen = await manager.GetFromJsonAsync<SaleOrderDto>($"/api/sale-orders/{so.Number}");
        Assert.Equal([75_000m, 25_000m], seen!.Lines.Select(l => l.ListUnitPrice));
        Assert.Equal(125_000m, seen.ListTotal);
    }

    [Fact]
    public async Task Line_prices_are_a_snapshot_that_later_catalogue_changes_do_not_alter()
    {
        var manager = await api.SignInAsync(ApiFixture.ManagerUser);
        var so = await PlacedSofaOrderAsync(manager);
        var design = await manager.GetFromJsonAsync<DesignDto>($"/api/catalog/designs/{so.Lines[0].DesignCode}");

        var response = await manager.PutAsJsonAsync($"/api/catalog/designs/{design!.Id}", new
        {
            code = design.Code,
            name = "Renamed sofa",
            categoryId = design.CategoryId,
            materials = design.Materials.Select(m => new { m.Id, m.Name, surcharge = m.Surcharge }),
            colors = design.Colors,
            items = design.Items.Select(i => new { i.Id, i.CategoryItemId, price = 99_000m, i.IsDefault }),
            isActive = true,
            version = design.Version,
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var again = await manager.GetFromJsonAsync<SaleOrderDto>($"/api/sale-orders/{so.Number}");
        Assert.Equal("Modern Sofa Set", again!.Lines[0].DesignName);
        Assert.Equal(75_000m, again.Lines[0].ListUnitPrice);
    }

    [Fact]
    public async Task An_other_item_is_sold_without_a_design()
    {
        var manager = await api.SignInAsync(ApiFixture.ManagerUser);
        var created = await manager.PostAsJsonAsync("/api/catalog/other-items", new { name = ApiFixture.UniqueName("Mirror"), price = 8_000m, sortOrder = 10 });
        var mirror = (await created.Content.ReadFromJsonAsync<OtherItemDto>())!;
        var salesman = await api.SignInAsync(ApiFixture.SalesmanUser);
        var customer = await NewCustomerAsync(salesman);

        var so = await PlaceAsync(salesman, new
        {
            customerId = customer.Id,
            deliveryDate = NextWeek,
            lines = new[] { new { group = 1, otherItemId = mirror.Id, quantity = 2, agreedUnitPrice = 7_500m } },
        });

        var line = Assert.Single(so.Lines);
        Assert.Equal(mirror.Name, line.ItemName);
        Assert.Null(line.DesignCode);
        Assert.Equal(15_000m, so.Total);
        Assert.Equal("unpaid", so.PaymentStatus); // no advance is required
        Assert.Empty(so.Payments);
    }

    [Fact]
    public async Task A_salesman_sees_only_their_own_orders()
    {
        var other = ApiFixture.UniqueName("0300");
        await api.CreateUserAsync(other, Roles.Salesman);
        var mine = await PlacedSofaOrderAsync(await api.SignInAsync(ApiFixture.SalesmanUser));
        var theirs = await PlacedSofaOrderAsync(await api.SignInAsync(other));

        var salesman = await api.SignInAsync(ApiFixture.SalesmanUser);
        var list = await salesman.GetFromJsonAsync<List<SaleOrderSummaryDto>>("/api/sale-orders?take=300");
        Assert.Contains(list!, o => o.Number == mine.Number);
        Assert.DoesNotContain(list!, o => o.Number == theirs.Number);
        Assert.Equal(HttpStatusCode.NotFound, (await salesman.GetAsync($"/api/sale-orders/{theirs.Number}")).StatusCode);
        var pay = await salesman.PostAsJsonAsync($"/api/sale-orders/{theirs.Number}/payments", new { method = "cash", amount = 1_000m });
        Assert.Equal(HttpStatusCode.NotFound, pay.StatusCode);

        var manager = await api.SignInAsync(ApiFixture.ManagerUser);
        var all = await manager.GetFromJsonAsync<List<SaleOrderSummaryDto>>("/api/sale-orders?take=300");
        Assert.Contains(all!, o => o.Number == mine.Number);
        var row = Assert.Single(all!, o => o.Number == theirs.Number);
        Assert.Equal("Modern Sofa Set", row.Items);
        Assert.Equal(60_000m, row.Balance);
    }

    [Fact]
    public async Task List_finds_orders_by_number_or_customer()
    {
        var manager = await api.SignInAsync(ApiFixture.ManagerUser);
        var so = await PlacedSofaOrderAsync(manager);

        var byNumber = await manager.GetFromJsonAsync<List<SaleOrderSummaryDto>>($"/api/sale-orders?q={so.Number}");
        Assert.Equal(so.Number, Assert.Single(byNumber!).Number);
        var byName = await manager.GetFromJsonAsync<List<SaleOrderSummaryDto>>($"/api/sale-orders?q={Uri.EscapeDataString(so.CustomerName)}");
        Assert.Equal(so.Number, Assert.Single(byName!).Number);
    }

    [Fact]
    public async Task Bad_orders_are_refused_with_field_errors()
    {
        var salesman = await api.SignInAsync(ApiFixture.SalesmanUser);
        var customer = await NewCustomerAsync(salesman);
        var manager = await api.SignInAsync(ApiFixture.ManagerUser);
        var design = await TestCatalog.NewDesignAsync(manager);
        var otherDesign = await TestCatalog.NewDesignAsync(manager);

        async Task<string> ErrorsOf(object body)
        {
            var response = await salesman.PostAsJsonAsync("/api/sale-orders", body);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            return await response.Content.ReadAsStringAsync();
        }

        var noLines = await ErrorsOf(new { customerId = customer.Id, deliveryDate = NextWeek, lines = Array.Empty<object>() });
        Assert.Contains("\"lines\"", noLines);

        var noPrice = await ErrorsOf(new
        {
            customerId = customer.Id, deliveryDate = "2020-01-01",
            lines = new[] { new { group = 1, designId = design.Id, designItemId = design.Items[0].Id, quantity = 1, agreedUnitPrice = 0m } },
        });
        Assert.Contains("invalidAmount", noPrice);
        Assert.Contains("inPast", noPrice);

        // An item from another design can't be sold as part of this one.
        var wrongItem = await ErrorsOf(new
        {
            customerId = customer.Id, deliveryDate = NextWeek,
            lines = new[] { new { group = 1, designId = design.Id, designItemId = otherDesign.Items[0].Id, quantity = 1, agreedUnitPrice = 1_000m } },
        });
        Assert.Contains("unknownItem", wrongItem);

        var tooMuch = await ErrorsOf(new
        {
            customerId = customer.Id, deliveryDate = NextWeek,
            lines = new[] { new { group = 1, designId = design.Id, designItemId = design.Items[0].Id, quantity = 1, agreedUnitPrice = 1_000m } },
            advance = new { method = "cash", amount = 2_000m },
        });
        Assert.Contains("moreThanBalance", tooMuch);

        var noCustomer = await ErrorsOf(new
        {
            customerId = Guid.NewGuid(), deliveryDate = NextWeek,
            lines = new[] { new { group = 1, designId = design.Id, designItemId = design.Items[0].Id, quantity = 1, agreedUnitPrice = 1_000m } },
        });
        Assert.Contains("customerId", noCustomer);
    }

    [Fact]
    public async Task Payments_bring_the_balance_down_but_never_past_zero()
    {
        var salesman = await api.SignInAsync(ApiFixture.SalesmanUser);
        var so = await PlacedSofaOrderAsync(salesman);
        var url = $"/api/sale-orders/{so.Number}/payments";

        var tooMuch = await salesman.PostAsJsonAsync(url, new { method = "bank", amount = 60_001m });
        Assert.Equal(HttpStatusCode.BadRequest, tooMuch.StatusCode);
        var noMethod = await salesman.PostAsJsonAsync(url, new { method = "cheque", amount = 1_000m });
        Assert.Equal(HttpStatusCode.BadRequest, noMethod.StatusCode);

        var response = await salesman.PostAsJsonAsync(url, new { method = "card", amount = 60_000m, note = "Balance on delivery" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var paid = (await response.Content.ReadFromJsonAsync<SaleOrderDto>())!;
        Assert.Equal("paid", paid.PaymentStatus);
        Assert.Equal(0m, paid.Balance);
        Assert.Equal(["cash", "card"], paid.Payments.Select(p => p.Method));
    }

    [Fact]
    public async Task Salesman_cannot_cancel_refund_or_reverse()
    {
        var salesman = await api.SignInAsync(ApiFixture.SalesmanUser);
        var so = await PlacedSofaOrderAsync(salesman);

        Assert.Equal(HttpStatusCode.Forbidden, (await salesman.PostAsJsonAsync($"/api/sale-orders/{so.Number}/cancel", new { reason = "x", version = so.Version })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await salesman.PostAsJsonAsync($"/api/sale-orders/{so.Number}/refunds", new { method = "cash", amount = 1m, note = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await salesman.PostAsJsonAsync($"/api/sale-orders/{so.Number}/payments/{so.Payments[0].Id}/reverse", new { reason = "x" })).StatusCode);
    }

    [Fact]
    public async Task Manager_cancels_with_a_reason_and_refunds_the_advance()
    {
        var salesman = await api.SignInAsync(ApiFixture.SalesmanUser);
        var so = await PlacedSofaOrderAsync(salesman);
        var manager = await api.SignInAsync(ApiFixture.ManagerUser);
        var url = $"/api/sale-orders/{so.Number}";

        Assert.Equal(HttpStatusCode.BadRequest, (await manager.PostAsJsonAsync($"{url}/cancel", new { reason = " ", version = so.Version })).StatusCode);
        var cancelled = await manager.PostAsJsonAsync($"{url}/cancel", new { reason = "Customer changed their mind", version = so.Version });
        Assert.Equal(HttpStatusCode.OK, cancelled.StatusCode);
        var c = (await cancelled.Content.ReadFromJsonAsync<SaleOrderDto>())!;
        Assert.Equal("cancelled", c.Status);
        Assert.Equal("Customer changed their mind", c.CancelReason);

        Assert.Equal(HttpStatusCode.Conflict, (await manager.PostAsJsonAsync($"{url}/cancel", new { reason = "again", version = c.Version })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await salesman.PostAsJsonAsync($"{url}/payments", new { method = "cash", amount = 1_000m })).StatusCode);

        // A refund needs a reason and can't be more than what was paid.
        Assert.Equal(HttpStatusCode.BadRequest, (await manager.PostAsJsonAsync($"{url}/refunds", new { method = "cash", amount = 10_000m })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await manager.PostAsJsonAsync($"{url}/refunds", new { method = "cash", amount = 50_001m, note = "Refund" })).StatusCode);
        var refunded = await manager.PostAsJsonAsync($"{url}/refunds", new { method = "cash", amount = 50_000m, note = "Advance returned" });
        Assert.Equal(HttpStatusCode.OK, refunded.StatusCode);
        var r = (await refunded.Content.ReadFromJsonAsync<SaleOrderDto>())!;
        Assert.Equal("refunded", r.PaymentStatus);
        Assert.Equal(0m, r.Paid);
        Assert.Equal(["payment", "refund"], r.Payments.Select(p => p.Kind));
        Assert.Equal(-1, r.Payments[1].Direction);
    }

    [Fact]
    public async Task A_mistaken_payment_is_reversed_not_deleted()
    {
        var salesman = await api.SignInAsync(ApiFixture.SalesmanUser);
        var so = await PlacedSofaOrderAsync(salesman);
        var manager = await api.SignInAsync(ApiFixture.ManagerUser);
        var advance = so.Payments[0];
        var url = $"/api/sale-orders/{so.Number}/payments/{advance.Id}/reverse";

        Assert.Equal(HttpStatusCode.BadRequest, (await manager.PostAsJsonAsync(url, new { reason = "" })).StatusCode);
        var response = await manager.PostAsJsonAsync(url, new { reason = "Typed the wrong amount" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var after = (await response.Content.ReadFromJsonAsync<SaleOrderDto>())!;

        Assert.Equal(2, after.Payments.Length);
        Assert.True(after.Payments[0].IsReversed);
        Assert.Equal("reversal", after.Payments[1].Kind);
        Assert.Equal(advance.Id, after.Payments[1].ReversesPaymentId);
        Assert.Equal(0m, after.Paid);
        Assert.Equal("unpaid", after.PaymentStatus);

        Assert.Equal(HttpStatusCode.Conflict, (await manager.PostAsJsonAsync(url, new { reason = "again" })).StatusCode);
        var reverseTheReversal = $"/api/sale-orders/{so.Number}/payments/{after.Payments[1].Id}/reverse";
        Assert.Equal(HttpStatusCode.Conflict, (await manager.PostAsJsonAsync(reverseTheReversal, new { reason = "x" })).StatusCode);
    }

    [Fact]
    public async Task A_refunded_payment_cannot_be_reversed_until_the_refund_is()
    {
        var salesman = await api.SignInAsync(ApiFixture.SalesmanUser);
        var so = await PlacedSofaOrderAsync(salesman);
        var manager = await api.SignInAsync(ApiFixture.ManagerUser);
        var url = $"/api/sale-orders/{so.Number}";
        await manager.PostAsJsonAsync($"{url}/refunds", new { method = "cash", amount = 50_000m, note = "Returned" });

        var response = await manager.PostAsJsonAsync($"{url}/payments/{so.Payments[0].Id}/reverse", new { reason = "x" });
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("reverseRefundFirst", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Taking_an_order_is_in_the_audit_log()
    {
        var salesman = await api.SignInAsync(ApiFixture.SalesmanUser);
        var so = await PlacedSofaOrderAsync(salesman);
        var admin = await api.SignInAsync(ApiFixture.AdminUser);

        var rows = await admin.GetStringAsync("/api/admin/audit?entityType=SaleOrder&take=500");
        Assert.Contains($"\"label\":\"{so.Number}\"", rows);
        Assert.Contains($"{so.Number} · RC-", rows);
    }
}
