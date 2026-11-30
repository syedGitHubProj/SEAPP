using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace SellEase.Api.Tests;

public sealed record WorkerDto(Guid Id, string Number, string Name, string Phone, string? Address, string Role, decimal? MonthlySalary, DateOnly? JoinedOn, bool IsActive, uint Version,
    Guid? UserId = null, string? UserName = null, decimal? CommissionPercent = null, decimal CommissionOwed = 0, bool LoginActive = false, decimal? CommissionFixed = null);
public sealed record ReceiptLineDto(Guid Id, Guid PurchaseOrderLineId, string ItemName, string? DesignName, int Quantity, string Condition, string? Note);
public sealed record GoodsReceiptDto(
    Guid Id, string Number, string PurchaseOrderNumber, string SaleOrderNumber, string FactoryName, DateOnly ReceivedOn,
    string ReceivedBy, string? FactoryInvoiceNo, string? Note, string? InvoicePhotoUrl, bool AnyDamaged, ReceiptLineDto[] Lines);
public sealed record TeamMemberDto(Guid Id, string Name, string Role, string Phone);
public sealed record DeliveryDto(
    Guid Id, string Number, string SaleOrderNumber, string CustomerName, string CustomerPhone, string Address,
    DateOnly ScheduledFor, string Status, string? Note, TeamMemberDto[] Team, string Items, decimal BalanceToCollect,
    DateTimeOffset? DeliveredAt, string? ReceivedBy, string? ProofPhotoUrl, string? OwingReason, string? CancelReason, uint Version);

[Collection(ApiCollection.Name)]
public class OperationsTests(ApiFixture api)
{
    private static readonly string Tomorrow = DateTime.UtcNow.AddDays(2).ToString("yyyy-MM-dd");
    private static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");

    private SaleOrderTests Sales => new(api);

    public static async Task<T> ReadAsync<T>(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        Assert.True(response.StatusCode == expected, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    public static async Task<Guid> UploadPhotoAsync(HttpClient client)
    {
        var file = new ByteArrayContent(Png);
        file.Headers.ContentType = new("image/png");
        var response = await client.PostAsync("/api/documents/photos", new MultipartFormDataContent { { file, "file", "invoice.png" } });
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return doc.RootElement.GetProperty("id").GetGuid();
    }

    /// <summary>A Sale Order (110,000; 50,000 paid) with both its lines on one approved factory order.</summary>
    public async Task<(SaleOrderDto so, PurchaseOrderDto po)> OrderedAsync(HttpClient manager)
    {
        var so = await Sales.PlacedSofaOrderAsync(manager);
        var factory = await PurchaseOrderTests.NewFactoryAsync(manager);
        var po = await PurchaseOrderTests.PlaceAsync(manager, new
        {
            saleOrderNumber = so.Number, factoryId = factory.Id, expectedDate = Tomorrow,
            lines = so.Lines.Select(l => new { saleOrderLineId = l.Id, unitCost = 30_000m }),
        });
        return (so, po);
    }

    public static Task<HttpResponseMessage> ReceiveAsync(HttpClient manager, PurchaseOrderDto po, object lines, Guid? photoId = null) =>
        manager.PostAsJsonAsync("/api/goods-receipts", new { purchaseOrderNumber = po.Number, factoryInvoiceNo = "CRW-0457", invoicePhotoId = photoId, lines });

    private async Task<(SaleOrderDto so, PurchaseOrderDto po)> ReceivedAsync(HttpClient manager)
    {
        var (so, po) = await OrderedAsync(manager);
        await ReadAsync<GoodsReceiptDto>(await ReceiveAsync(manager, po, po.Lines.Select(l => new { purchaseOrderLineId = l.Id, condition = "good" })), HttpStatusCode.Created);
        return (so, po);
    }

    public static async Task<WorkerDto> NewWorkerAsync(HttpClient manager, string role = "Loader")
    {
        // Job roles must be on the list; adding one that is already there is simply refused.
        await manager.PostAsJsonAsync("/api/workers/roles", new { name = role, sortOrder = 10 });
        return await ReadAsync<WorkerDto>(await manager.PostAsJsonAsync("/api/workers", new
        {
            name = ApiFixture.UniqueName("Rashid"), phone = "0300-1112223", address = "Model Town", role, monthlySalary = 35_000m, joinedOn = "2025-03-01",
        }), HttpStatusCode.Created);
    }

    [Fact]
    public async Task Manager_keeps_a_list_of_workers_that_a_salesman_cannot_see()
    {
        var manager = await api.SignInAsync(ApiFixture.ManagerUser);
        var worker = await NewWorkerAsync(manager, "Carpenter");
        Assert.Matches(@"^WK-\d{6}$", worker.Number);
        Assert.Equal(35_000m, worker.MonthlySalary);
        Assert.Equal(new DateOnly(2025, 3, 1), worker.JoinedOn);

        var bad = await manager.PostAsJsonAsync("/api/workers", new { name = "", phone = "12", role = "" });
        var errors = await bad.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Contains("name", errors);
        Assert.Contains("role", errors);

        var off = await ReadAsync<WorkerDto>(await manager.PutAsJsonAsync($"/api/workers/{worker.Id}", new
        {
            worker.Name, worker.Phone, worker.Address, worker.Role, worker.MonthlySalary, worker.JoinedOn, isActive = false, worker.Version,
        }));
        Assert.False(off.IsActive);
        Assert.DoesNotContain((await manager.GetFromJsonAsync<List<WorkerDto>>("/api/workers"))!, w => w.Id == worker.Id);

        var salesman = await api.SignInAsync(ApiFixture.SalesmanUser);
        Assert.Equal(HttpStatusCode.Forbidden, (await salesman.GetAsync("/api/workers")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await salesman.GetAsync("/api/deliveries")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await salesman.GetAsync("/api/goods-receipts")).StatusCode);
    }

    [Fact]
    public async Task Goods_arrive_in_parts_with_their_condition_and_the_invoice_photo()
    {
        var manager = await api.SignInAsync(ApiFixture.ManagerUser);
        var (so, po) = await OrderedAsync(manager);

        var first = await ReadAsync<GoodsReceiptDto>(await ReceiveAsync(manager, po, new[] { new { purchaseOrderLineId = po.Lines[0].Id, condition = "good", note = (string?)null } }), HttpStatusCode.Created);
        Assert.Matches(@"^GR-\d{6}$", first.Number);
        Assert.False(first.AnyDamaged);
        Assert.Equal("partlyReceived", (await manager.GetFromJsonAsync<PurchaseOrderDto>($"/api/purchase-orders/{po.Number}"))!.Status);
        Assert.Equal("inProduction", (await manager.GetFromJsonAsync<SaleOrderDto>($"/api/sale-orders/{so.Number}"))!.Status);

        // The same item can't arrive twice, and a damaged item needs a note.
        Assert.Contains("alreadyReceived", await (await ReceiveAsync(manager, po, new[] { new { purchaseOrderLineId = po.Lines[0].Id, condition = "good" } })).Content.ReadAsStringAsync());
        Assert.Contains("damageNote", await (await ReceiveAsync(manager, po, new[] { new { purchaseOrderLineId = po.Lines[1].Id, condition = "damaged" } })).Content.ReadAsStringAsync());
        // Once items have arrived the factory order can't be cancelled.
        var latest = await manager.GetFromJsonAsync<PurchaseOrderDto>($"/api/purchase-orders/{po.Number}");
        Assert.Equal(HttpStatusCode.Conflict, (await manager.PostAsJsonAsync($"/api/purchase-orders/{po.Number}/cancel", new { reason = "x", latest!.Version })).StatusCode);

        var photo = await UploadPhotoAsync(manager);
        var second = await ReadAsync<GoodsReceiptDto>(await ReceiveAsync(manager, po,
            new[] { new { purchaseOrderLineId = po.Lines[1].Id, condition = "damaged", note = "Scratch on the top" } }, photo), HttpStatusCode.Created);
        Assert.True(second.AnyDamaged);
        Assert.Equal("Scratch on the top", second.Lines.Single().Note);
        Assert.Equal(HttpStatusCode.OK, (await manager.GetAsync(second.InvoicePhotoUrl)).StatusCode);

        var done = await manager.GetFromJsonAsync<PurchaseOrderDto>($"/api/purchase-orders/{po.Number}");
        Assert.Equal("received", done!.Status);
        Assert.Equal([first.Number, second.Number], done.Lines.Select(l => l.ReceiptNumber));
        Assert.Equal("received", (await manager.GetFromJsonAsync<SaleOrderDto>($"/api/sale-orders/{so.Number}"))!.Status);
        Assert.Equal(2, (await manager.GetFromJsonAsync<List<GoodsReceiptDto>>($"/api/goods-receipts?purchaseOrder={po.Number}"))!.Count);
    }

    [Fact]
    public async Task A_factory_order_waiting_for_approval_cannot_be_received()
    {
        var manager = await api.SignInAsync(ApiFixture.ManagerUser);
        var salesman = await api.SignInAsync(ApiFixture.SalesmanUser);
        var so = await Sales.PlacedSofaOrderAsync(salesman);
        var factory = await PurchaseOrderTests.NewFactoryAsync(manager);
        var po = await PurchaseOrderTests.PlaceAsync(salesman, new { saleOrderNumber = so.Number, factoryId = factory.Id, expectedDate = Tomorrow, lines = so.Lines.Select(l => new { saleOrderLineId = l.Id }) });

        var response = await ReceiveAsync(manager, po, po.Lines.Select(l => new { purchaseOrderLineId = l.Id, condition = "good" }));
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Delivery_is_scheduled_once_everything_arrived_and_closes_the_order_when_the_balance_is_collected()
    {
        var manager = await api.SignInAsync(ApiFixture.ManagerUser);
        var (so, po) = await OrderedAsync(manager);
        var worker = await NewWorkerAsync(manager);
        var schedule = new { saleOrderNumber = so.Number, scheduledFor = Tomorrow, address = "House 12, DHA Phase 5", workerIds = new[] { worker.Id } };

        // Not before every item has arrived.
        var early = await manager.PostAsJsonAsync("/api/deliveries", schedule);
        Assert.Equal(HttpStatusCode.Conflict, early.StatusCode);
        Assert.Contains("notReadyForDelivery", await early.Content.ReadAsStringAsync());
        await ReadAsync<GoodsReceiptDto>(await ReceiveAsync(manager, po, po.Lines.Select(l => new { purchaseOrderLineId = l.Id, condition = "good" })), HttpStatusCode.Created);

        var delivery = await ReadAsync<DeliveryDto>(await manager.PostAsJsonAsync("/api/deliveries", schedule), HttpStatusCode.Created);
        Assert.Matches(@"^DL-\d{6}$", delivery.Number);
        Assert.Equal(60_000m, delivery.BalanceToCollect);
        Assert.Equal(worker.Name, delivery.Team.Single().Name);
        Assert.Equal("readyForDelivery", (await manager.GetFromJsonAsync<SaleOrderDto>($"/api/sale-orders/{so.Number}"))!.Status);
        Assert.Equal(HttpStatusCode.Conflict, (await manager.PostAsJsonAsync("/api/deliveries", schedule)).StatusCode); // one at a time

        var url = $"/api/deliveries/{delivery.Number}/delivered";
        var unknownPhoto = await manager.PostAsJsonAsync(url, new { receivedBy = "Mr. Khan", proofPhotoId = Guid.NewGuid(), payment = new { method = "cash", amount = 60_000m }, delivery.Version });
        Assert.Contains("proofPhotoId", await unknownPhoto.Content.ReadAsStringAsync());
        var photo = await UploadPhotoAsync(manager);
        var owing = await manager.PostAsJsonAsync(url, new { receivedBy = "Mr. Khan", proofPhotoId = photo, payment = new { method = "cash", amount = 50_000m }, delivery.Version });
        Assert.Contains("owingReason", await owing.Content.ReadAsStringAsync()); // 10,000 would still be owed
        var tooMuch = await manager.PostAsJsonAsync(url, new { receivedBy = "Mr. Khan", proofPhotoId = photo, payment = new { method = "cash", amount = 60_001m }, delivery.Version });
        Assert.Contains("moreThanBalance", await tooMuch.Content.ReadAsStringAsync());

        var delivered = await ReadAsync<DeliveryDto>(await manager.PostAsJsonAsync(url, new
        {
            receivedBy = "Mr. Khan", proofPhotoId = photo, payment = new { method = "cash", amount = 60_000m }, delivery.Version,
        }));
        Assert.Equal("delivered", delivered.Status);
        Assert.Equal("Mr. Khan", delivered.ReceivedBy);
        Assert.Equal(0m, delivered.BalanceToCollect);
        Assert.Equal(HttpStatusCode.OK, (await manager.GetAsync(delivered.ProofPhotoUrl)).StatusCode);

        var closed = await manager.GetFromJsonAsync<SaleOrderDto>($"/api/sale-orders/{so.Number}");
        Assert.Equal("closed", closed!.Status);
        Assert.Equal("paid", closed.PaymentStatus);
        Assert.Equal(2, closed.Payments.Length);
        Assert.Equal("delivered", closed.DeliveryStatus);

    }

    [Fact]
    public async Task Delivered_with_money_owing_needs_a_reason_and_closes_once_paid()
    {
        var manager = await api.SignInAsync(ApiFixture.ManagerUser);
        var (so, _) = await ReceivedAsync(manager);
        var delivery = await ReadAsync<DeliveryDto>(await manager.PostAsJsonAsync("/api/deliveries", new { saleOrderNumber = so.Number, scheduledFor = Tomorrow, address = "Gulberg III" }), HttpStatusCode.Created);

        await ReadAsync<DeliveryDto>(await manager.PostAsJsonAsync($"/api/deliveries/{delivery.Number}/delivered", new
        {
            receivedBy = "Mrs. Raza", owingReason = "Pays the rest on Friday", delivery.Version,
        })); // no proof photo: it is optional
        Assert.Equal("delivered", (await manager.GetFromJsonAsync<SaleOrderDto>($"/api/sale-orders/{so.Number}"))!.Status);

        var paid = await ReadAsync<SaleOrderDto>(await manager.PostAsJsonAsync($"/api/sale-orders/{so.Number}/payments", new { method = "bank", amount = 60_000m }));
        Assert.Equal("closed", paid.Status);
    }

    [Fact]
    public async Task A_cancelled_delivery_puts_the_order_back_and_it_can_be_scheduled_again()
    {
        var manager = await api.SignInAsync(ApiFixture.ManagerUser);
        var (so, _) = await ReceivedAsync(manager);
        var first = await ReadAsync<DeliveryDto>(await manager.PostAsJsonAsync("/api/deliveries", new { saleOrderNumber = so.Number, scheduledFor = Tomorrow, address = "Johar Town" }), HttpStatusCode.Created);

        // Rescheduled with a new team first.
        var worker = await NewWorkerAsync(manager, "Driver");
        var moved = await ReadAsync<DeliveryDto>(await manager.PutAsJsonAsync($"/api/deliveries/{first.Number}", new
        {
            scheduledFor = DateTime.UtcNow.AddDays(5).ToString("yyyy-MM-dd"), address = "Johar Town, block C", workerIds = new[] { worker.Id }, first.Version,
        }));
        Assert.Equal("Johar Town, block C", moved.Address);
        Assert.Single(moved.Team);

        Assert.Equal(HttpStatusCode.BadRequest, (await manager.PostAsJsonAsync($"/api/deliveries/{first.Number}/cancel", new { reason = "", moved.Version })).StatusCode);
        var cancelled = await ReadAsync<DeliveryDto>(await manager.PostAsJsonAsync($"/api/deliveries/{first.Number}/cancel", new { reason = "Customer away", moved.Version }));
        Assert.Equal("cancelled", cancelled.Status);
        Assert.Equal("received", (await manager.GetFromJsonAsync<SaleOrderDto>($"/api/sale-orders/{so.Number}"))!.Status);

        await ReadAsync<DeliveryDto>(await manager.PostAsJsonAsync("/api/deliveries", new { saleOrderNumber = so.Number, scheduledFor = Tomorrow, address = "Johar Town" }), HttpStatusCode.Created);
        var scheduled = await manager.GetFromJsonAsync<List<DeliveryDto>>("/api/deliveries?status=scheduled&take=300");
        Assert.Contains(scheduled!, d => d.SaleOrderNumber == so.Number);
    }
}
