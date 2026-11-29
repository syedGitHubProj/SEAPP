using System.Net;
using System.Net.Http.Json;
using SellEase.Api.Auth;

namespace SellEase.Api.Tests;

public sealed record PoLineDto(
    Guid Id, Guid SaleOrderLineId, int SaleOrderLineNo, string? DesignCode, string? DesignName, string ItemName,
    string? MaterialName, string? ColorName, int Quantity, decimal AgreedUnitPrice, decimal? UnitCost, decimal? TotalCost,
    string? ReceiptNumber = null);
public sealed record PurchaseOrderDto(
    Guid Id, string Number, string SaleOrderNumber, string CustomerName, Guid FactoryId, string FactoryName,
    string CreatedBy, Guid CreatedById, DateOnly OrderDate, DateOnly ExpectedDate, string? Note, string Status, bool IsLate,
    string? RejectReason, string? CancelReason, string? ApprovedBy, decimal? TotalCost, decimal SellingTotal,
    string Items, uint Version, PoLineDto[] Lines);

[Collection(ApiCollection.Name)]
public class PurchaseOrderTests(ApiFixture api)
{
    private static readonly string InTwoWeeks = DateTime.UtcNow.AddDays(14).ToString("yyyy-MM-dd");

    private SaleOrderTests Sales => new(api);

    public static async Task<FactoryDto> NewFactoryAsync(HttpClient manager)
    {
        var response = await manager.PostAsJsonAsync("/api/factories", new { name = ApiFixture.UniqueName("Chiniot Works"), phone = "0300-6611223", city = "Chiniot" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<FactoryDto>())!;
    }

    public static async Task<PurchaseOrderDto> PlaceAsync(HttpClient client, object body)
    {
        var response = await client.PostAsJsonAsync("/api/purchase-orders", body);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<PurchaseOrderDto>())!;
    }

    private static async Task<T> OkAsync<T>(Task<HttpResponseMessage> call)
    {
        var response = await call;
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    [Fact]
    public async Task Manager_places_a_factory_order_with_costs_and_the_sale_order_shows_its_margin()
    {
        var manager = await api.SignInAsync(ApiFixture.ManagerUser);
        var factory = await NewFactoryAsync(manager);
        var so = await Sales.PlacedSofaOrderAsync(await api.SignInAsync(ApiFixture.SalesmanUser));

        var po = await PlaceAsync(manager, new
        {
            saleOrderNumber = so.Number,
            factoryId = factory.Id,
            expectedDate = InTwoWeeks,
            lines = so.Lines.Select(l => new { saleOrderLineId = l.Id, unitCost = 30_000m }),
        });

        Assert.Matches(@"^PO-\d{6}$", po.Number);
        Assert.Equal("ordered", po.Status);
        Assert.Equal("Test Manager", po.ApprovedBy);
        Assert.Equal(90_000m, po.TotalCost); // 30,000 + 2 × 30,000
        Assert.Equal(110_000m, po.SellingTotal);

        var after = await manager.GetFromJsonAsync<SaleOrderDto>($"/api/sale-orders/{so.Number}");
        Assert.Equal("factoryOrdered", after!.Status);
        Assert.All(after.Lines, l => Assert.Equal(po.Number, l.PurchaseOrderNumber));
        Assert.Equal(90_000m, after.FactoryCost);
        Assert.Equal(20_000m, after.Margin);

        // In production once the factory starts on every line.
        await OkAsync<PurchaseOrderDto>(manager.PostAsJsonAsync($"/api/purchase-orders/{po.Number}/production", new { po.Version }));
        Assert.Equal("inProduction", (await manager.GetFromJsonAsync<SaleOrderDto>($"/api/sale-orders/{so.Number}"))!.Status);
    }

    [Fact]
    public async Task One_sale_order_is_split_across_factories_but_a_line_is_on_only_one_active_order()
    {
        var manager = await api.SignInAsync(ApiFixture.ManagerUser);
        var first = await NewFactoryAsync(manager);
        var second = await NewFactoryAsync(manager);
        var so = await Sales.PlacedSofaOrderAsync(manager);

        var po1 = await PlaceAsync(manager, new { saleOrderNumber = so.Number, factoryId = first.Id, expectedDate = InTwoWeeks, lines = new[] { new { saleOrderLineId = so.Lines[0].Id, unitCost = 40_000m } } });
        var again = await manager.PostAsJsonAsync("/api/purchase-orders", new { saleOrderNumber = so.Number, factoryId = second.Id, expectedDate = InTwoWeeks, lines = new[] { new { saleOrderLineId = so.Lines[0].Id, unitCost = 1m } } });
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
        Assert.Contains("alreadyOrdered", await again.Content.ReadAsStringAsync());

        await PlaceAsync(manager, new { saleOrderNumber = so.Number, factoryId = second.Id, expectedDate = InTwoWeeks, lines = new[] { new { saleOrderLineId = so.Lines[1].Id, unitCost = 9_000m } } });
        var both = await manager.GetFromJsonAsync<List<PurchaseOrderDto>>($"/api/purchase-orders?saleOrder={so.Number}");
        Assert.Equal(2, both!.Count);
        Assert.Equal(110_000m - 40_000m - 18_000m, (await manager.GetFromJsonAsync<SaleOrderDto>($"/api/sale-orders/{so.Number}"))!.Margin);

        // Cancelling frees the line for another factory.
        await OkAsync<PurchaseOrderDto>(manager.PostAsJsonAsync($"/api/purchase-orders/{po1.Number}/cancel", new { reason = "Factory too busy", po1.Version }));
        await PlaceAsync(manager, new { saleOrderNumber = so.Number, factoryId = second.Id, expectedDate = InTwoWeeks, lines = new[] { new { saleOrderLineId = so.Lines[0].Id, unitCost = 42_000m } } });
    }

    [Fact]
    public async Task A_salesmans_factory_order_has_no_cost_and_waits_for_a_manager_to_approve_it()
    {
        var manager = await api.SignInAsync(ApiFixture.ManagerUser);
        var factory = await NewFactoryAsync(manager);
        var salesman = await api.SignInAsync(ApiFixture.SalesmanUser);
        var so = await Sales.PlacedSofaOrderAsync(salesman);

        // Any cost a Salesman sends is ignored.
        var po = await PlaceAsync(salesman, new
        {
            saleOrderNumber = so.Number, factoryId = factory.Id, expectedDate = InTwoWeeks, note = "Urgent",
            lines = so.Lines.Select(l => new { saleOrderLineId = l.Id, unitCost = 1m }),
        });
        Assert.Equal("pendingApproval", po.Status);
        Assert.Null(po.TotalCost);
        Assert.Equal("Confirmed".ToLowerInvariant(), (await salesman.GetFromJsonAsync<SaleOrderDto>($"/api/sale-orders/{so.Number}"))!.Status);

        // The Salesman can't approve it.
        Assert.Equal(HttpStatusCode.Forbidden, (await salesman.PostAsJsonAsync($"/api/purchase-orders/{po.Number}/approve", new { po.Version })).StatusCode);

        var waiting = await manager.GetFromJsonAsync<List<PurchaseOrderDto>>("/api/purchase-orders?status=pendingApproval&take=300");
        var seen = Assert.Single(waiting!, p => p.Number == po.Number);
        Assert.All(seen.Lines, l => Assert.Null(l.UnitCost));

        var missing = await manager.PostAsJsonAsync($"/api/purchase-orders/{po.Number}/approve",
            new { seen.Version, lines = new[] { new { id = seen.Lines[0].Id, unitCost = 35_000m } } });
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode); // every line needs a cost

        var approved = await OkAsync<PurchaseOrderDto>(manager.PostAsJsonAsync($"/api/purchase-orders/{po.Number}/approve",
            new { seen.Version, lines = seen.Lines.Select(l => new { id = l.Id, unitCost = 35_000m }) }));
        Assert.Equal("ordered", approved.Status);
        Assert.Equal(105_000m, approved.TotalCost);

        // The Salesman sees it approved, with no costs and no margin.
        var mine = await salesman.GetFromJsonAsync<PurchaseOrderDto>($"/api/purchase-orders/{po.Number}");
        Assert.Equal("ordered", mine!.Status);
        Assert.Null(mine.TotalCost);
        Assert.All(mine.Lines, l => Assert.Null(l.UnitCost));
        var saleOrder = await salesman.GetFromJsonAsync<SaleOrderDto>($"/api/sale-orders/{so.Number}");
        Assert.Equal("factoryOrdered", saleOrder!.Status);
        Assert.Null(saleOrder.FactoryCost);
        Assert.Null(saleOrder.Margin);
        Assert.All(saleOrder.Lines, l => Assert.Null(l.UnitCost));
    }

    [Fact]
    public async Task A_rejected_factory_order_shows_the_reason_and_the_salesman_fixes_and_resends_it()
    {
        var manager = await api.SignInAsync(ApiFixture.ManagerUser);
        var wrong = await NewFactoryAsync(manager);
        var right = await NewFactoryAsync(manager);
        var salesman = await api.SignInAsync(ApiFixture.SalesmanUser);
        var so = await Sales.PlacedSofaOrderAsync(salesman);
        var po = await PlaceAsync(salesman, new { saleOrderNumber = so.Number, factoryId = wrong.Id, expectedDate = InTwoWeeks, lines = so.Lines.Select(l => new { saleOrderLineId = l.Id }) });

        Assert.Equal(HttpStatusCode.BadRequest, (await manager.PostAsJsonAsync($"/api/purchase-orders/{po.Number}/reject", new { reason = "", po.Version })).StatusCode);
        var rejected = await OkAsync<PurchaseOrderDto>(manager.PostAsJsonAsync($"/api/purchase-orders/{po.Number}/reject", new { reason = "Use the other factory for sofas", po.Version }));
        Assert.Equal("rejected", rejected.Status);

        var seen = await salesman.GetFromJsonAsync<PurchaseOrderDto>($"/api/purchase-orders/{po.Number}");
        Assert.Equal("Use the other factory for sofas", seen!.RejectReason);

        var resent = await OkAsync<PurchaseOrderDto>(salesman.PutAsJsonAsync($"/api/purchase-orders/{po.Number}",
            new { factoryId = right.Id, expectedDate = InTwoWeeks, note = "Changed factory", seen.Version }));
        Assert.Equal("pendingApproval", resent.Status);
        Assert.Equal(right.Name, resent.FactoryName);

        // Once approved, the Salesman can no longer change or cancel it.
        await OkAsync<PurchaseOrderDto>(manager.PostAsJsonAsync($"/api/purchase-orders/{po.Number}/approve",
            new { resent.Version, lines = resent.Lines.Select(l => new { id = l.Id, unitCost = 30_000m }) }));
        var latest = await salesman.GetFromJsonAsync<PurchaseOrderDto>($"/api/purchase-orders/{po.Number}");
        Assert.Equal(HttpStatusCode.Conflict, (await salesman.PutAsJsonAsync($"/api/purchase-orders/{po.Number}", new { factoryId = wrong.Id, expectedDate = InTwoWeeks, latest!.Version })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await salesman.PostAsJsonAsync($"/api/purchase-orders/{po.Number}/cancel", new { reason = "x", latest.Version })).StatusCode);
    }

    [Fact]
    public async Task A_salesman_orders_only_for_their_own_sale_orders_and_sees_only_their_own_factory_orders()
    {
        var manager = await api.SignInAsync(ApiFixture.ManagerUser);
        var factory = await NewFactoryAsync(manager);
        var other = ApiFixture.UniqueName("0300");
        await api.CreateUserAsync(other, Roles.Salesman);
        var otherClient = await api.SignInAsync(other);
        var theirSo = await Sales.PlacedSofaOrderAsync(otherClient);
        var theirPo = await PlaceAsync(otherClient, new { saleOrderNumber = theirSo.Number, factoryId = factory.Id, expectedDate = InTwoWeeks, lines = theirSo.Lines.Select(l => new { saleOrderLineId = l.Id }) });

        var salesman = await api.SignInAsync(ApiFixture.SalesmanUser);
        var refused = await salesman.PostAsJsonAsync("/api/purchase-orders", new { saleOrderNumber = theirSo.Number, factoryId = factory.Id, expectedDate = InTwoWeeks, lines = theirSo.Lines.Select(l => new { saleOrderLineId = l.Id }) });
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await salesman.GetAsync($"/api/purchase-orders/{theirPo.Number}")).StatusCode);
        var mine = await salesman.GetFromJsonAsync<List<PurchaseOrderDto>>("/api/purchase-orders?take=300");
        Assert.DoesNotContain(mine!, p => p.Number == theirPo.Number);
        Assert.Contains((await manager.GetFromJsonAsync<List<PurchaseOrderDto>>("/api/purchase-orders?take=300"))!, p => p.Number == theirPo.Number);
    }

    [Fact]
    public async Task Bad_factory_orders_are_refused()
    {
        var manager = await api.SignInAsync(ApiFixture.ManagerUser);
        var factory = await NewFactoryAsync(manager);
        var so = await Sales.PlacedSofaOrderAsync(manager);
        var line = so.Lines[0].Id;

        async Task<string> ErrorsOf(object body)
        {
            var response = await manager.PostAsJsonAsync("/api/purchase-orders", body);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            return await response.Content.ReadAsStringAsync();
        }

        Assert.Contains("invalidAmount", await ErrorsOf(new { saleOrderNumber = so.Number, factoryId = factory.Id, expectedDate = InTwoWeeks, lines = new[] { new { saleOrderLineId = line } } }));
        Assert.Contains("inPast", await ErrorsOf(new { saleOrderNumber = so.Number, factoryId = factory.Id, expectedDate = "2020-01-01", lines = new[] { new { saleOrderLineId = line, unitCost = 5m } } }));
        Assert.Contains("factoryId", await ErrorsOf(new { saleOrderNumber = so.Number, factoryId = Guid.NewGuid(), expectedDate = InTwoWeeks, lines = new[] { new { saleOrderLineId = line, unitCost = 5m } } }));
        Assert.Contains("unknownItem", await ErrorsOf(new { saleOrderNumber = so.Number, factoryId = factory.Id, expectedDate = InTwoWeeks, lines = new[] { new { saleOrderLineId = Guid.NewGuid(), unitCost = 5m } } }));
        Assert.Contains("saleOrderNumber", await ErrorsOf(new { saleOrderNumber = "SO-999999", factoryId = factory.Id, expectedDate = InTwoWeeks, lines = new[] { new { saleOrderLineId = line, unitCost = 5m } } }));
    }

    [Fact]
    public async Task A_sale_order_with_factory_orders_is_cancelled_only_after_them()
    {
        var manager = await api.SignInAsync(ApiFixture.ManagerUser);
        var factory = await NewFactoryAsync(manager);
        var so = await Sales.PlacedSofaOrderAsync(manager);
        var po = await PlaceAsync(manager, new { saleOrderNumber = so.Number, factoryId = factory.Id, expectedDate = InTwoWeeks, lines = new[] { new { saleOrderLineId = so.Lines[0].Id, unitCost = 5_000m } } });

        var refused = await manager.PostAsJsonAsync($"/api/sale-orders/{so.Number}/cancel", new { reason = "Changed mind", so.Version });
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("cancelFactoryOrdersFirst", await refused.Content.ReadAsStringAsync());

        await OkAsync<PurchaseOrderDto>(manager.PostAsJsonAsync($"/api/purchase-orders/{po.Number}/cancel", new { reason = "Customer cancelled", po.Version }));
        var latest = await manager.GetFromJsonAsync<SaleOrderDto>($"/api/sale-orders/{so.Number}");
        Assert.Equal("confirmed", latest!.Status);
        await OkAsync<SaleOrderDto>(manager.PostAsJsonAsync($"/api/sale-orders/{so.Number}/cancel", new { reason = "Changed mind", latest.Version }));
    }

    [Fact]
    public async Task A_factory_order_prints_as_a_pdf_for_whoever_can_open_it()
    {
        var manager = await api.SignInAsync(ApiFixture.ManagerUser);
        var factory = await NewFactoryAsync(manager);
        var salesman = await api.SignInAsync(ApiFixture.SalesmanUser);
        var so = await Sales.PlacedSofaOrderAsync(salesman);
        var po = await PlaceAsync(salesman, new { saleOrderNumber = so.Number, factoryId = factory.Id, expectedDate = InTwoWeeks, lines = so.Lines.Select(l => new { saleOrderLineId = l.Id }) });

        foreach (var client in new[] { salesman, manager })
        {
            var response = await client.GetAsync($"/api/purchase-orders/{po.Number}/pdf");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("application/pdf", response.Content.Headers.ContentType!.MediaType);
            Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString((await response.Content.ReadAsByteArrayAsync())[..4]));
            Assert.Equal("inline", response.Content.Headers.ContentDisposition!.DispositionType);
        }
        Assert.Equal("attachment", (await manager.GetAsync($"/api/purchase-orders/{po.Number}/pdf?download=true")).Content.Headers.ContentDisposition!.DispositionType);
        var other = await api.SignInAsync(ApiFixture.AdminUser);
        Assert.Equal(HttpStatusCode.OK, (await other.GetAsync($"/api/purchase-orders/{po.Number}/pdf")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync("/api/purchase-orders/PO-999999/pdf")).StatusCode);
    }

    [Fact]
    public async Task Factory_orders_are_in_the_audit_log()
    {
        var manager = await api.SignInAsync(ApiFixture.ManagerUser);
        var factory = await NewFactoryAsync(manager);
        var so = await Sales.PlacedSofaOrderAsync(manager);
        var po = await PlaceAsync(manager, new { saleOrderNumber = so.Number, factoryId = factory.Id, expectedDate = InTwoWeeks, lines = new[] { new { saleOrderLineId = so.Lines[0].Id, unitCost = 5_000m } } });

        var rows = await (await api.SignInAsync(ApiFixture.AdminUser)).GetStringAsync("/api/admin/audit?entityType=PurchaseOrder&take=500");
        Assert.Contains($"\"label\":\"{po.Number}\"", rows);
        Assert.Contains($"{po.Number} · ", rows);
    }
}
