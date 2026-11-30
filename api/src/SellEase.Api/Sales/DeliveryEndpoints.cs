using Microsoft.EntityFrameworkCore;
using SellEase.Api.Auth;
using SellEase.Api.Common;
using SellEase.Api.Data;
using SellEase.Api.Domain;
using SellEase.Api.Finance;
using SellEase.Api.Photos;

namespace SellEase.Api.Sales;

/// <summary>
/// Deliveries to customers. Manager and Admin schedule one once every item of a Sale Order has arrived,
/// pick the team of workers, and mark it delivered with the receiver's name and, optionally, a photo as proof.
/// The balance is collected at delivery; delivering while money is still owed needs a written reason.
/// </summary>
public static class DeliveryEndpoints
{
    public sealed record TeamMemberDto(Guid Id, string Name, string Role, string Phone);

    public sealed record DeliveryDto(
        Guid Id, string Number, string SaleOrderNumber, string CustomerName, string CustomerPhone, string Address,
        DateOnly ScheduledFor, string Status, string? Note, TeamMemberDto[] Team, string Items, decimal BalanceToCollect,
        DateTimeOffset? DeliveredAt, string? ReceivedBy, string? ProofPhotoUrl, string? OwingReason, string? CancelReason, uint Version);

    public sealed record DeliveryInput(string? SaleOrderNumber, DateOnly? ScheduledFor, string? Address, string? Note, Guid[]? WorkerIds);
    public sealed record DeliveryEditInput(DateOnly? ScheduledFor, string? Address, string? Note, Guid[]? WorkerIds, uint Version);
    public sealed record DeliveredInput(string? ReceivedBy, Guid? ProofPhotoId, SaleOrderEndpoints.MoneyInput? Payment, string? OwingReason, uint Version);
    public sealed record ReasonInput(string? Reason, uint Version);

    public static void MapDeliveryEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/deliveries").RequireAuthorization(Permissions.OperationsManage);

        group.MapGet("/", async (AppDbContext db, string? status, int? take) =>
        {
            var query = db.Deliveries.AsNoTracking().Include(d => d.Team).AsQueryable();
            if (Enum.TryParse<DeliveryStatus>(status, ignoreCase: true, out var s) && !int.TryParse(status, out _))
                query = query.Where(d => d.Status == s);
            // Upcoming deliveries soonest first; finished ones newest first.
            query = s == DeliveryStatus.Scheduled && status is not null
                ? query.OrderBy(d => d.ScheduledFor).ThenBy(d => d.CreatedAt)
                : query.OrderByDescending(d => d.ScheduledFor).ThenByDescending(d => d.CreatedAt);
            return await ToDtosAsync(db, await query.Take(Math.Clamp(take ?? 100, 1, 300)).ToListAsync());
        });

        group.MapGet("/{number}", async (string number, AppDbContext db) =>
            await db.Deliveries.Include(d => d.Team).FirstOrDefaultAsync(d => d.Number == number.Trim().ToUpper()) is { } d
                ? Results.Ok((await ToDtosAsync(db, [d]))[0])
                : Results.NotFound());

        group.MapPost("/", ScheduleAsync);
        group.MapPut("/{number}", EditAsync);
        group.MapPost("/{number}/cancel", CancelAsync);
        group.MapPost("/{number}/delivered", DeliveredAsync);
    }

    private static async Task<List<DeliveryDto>> ToDtosAsync(AppDbContext db, List<Delivery> deliveries)
    {
        var orderIds = deliveries.Select(d => d.SaleOrderId).Distinct().ToArray();
        var orders = await db.SaleOrders.AsNoTracking().Include(o => o.Lines).Include(o => o.Payments).AsSplitQuery()
            .Where(o => orderIds.Contains(o.Id)).ToDictionaryAsync(o => o.Id);
        var customerIds = orders.Values.Select(o => o.CustomerId).Distinct().ToArray();
        var customers = await db.Customers.AsNoTracking().Where(c => customerIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id);
        var workerIds = deliveries.SelectMany(d => d.Team).Select(t => t.WorkerId).Distinct().ToArray();
        var workers = await db.Workers.AsNoTracking().Where(w => workerIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id);

        return deliveries.Select(d =>
        {
            var o = orders[d.SaleOrderId];
            var c = customers[o.CustomerId];
            return new DeliveryDto(
                d.Id, d.Number, o.Number, c.Name, c.Phone, d.Address, d.ScheduledFor,
                d.Status.ToString().ToLowerInvariant(), d.Note,
                d.Team.Select(t => workers[t.WorkerId]).OrderBy(w => w.Name).Select(w => new TeamMemberDto(w.Id, w.Name, w.Role, w.Phone)).ToArray(),
                string.Join(", ", o.Lines.OrderBy(l => l.LineNo).GroupBy(l => l.Group).Select(g => g.First().DesignName ?? g.First().ItemName)),
                Math.Max(0, o.Total - SaleOrderEndpoints.PaidOf(o.Payments)),
                d.DeliveredAt, d.ReceivedBy, d.ProofPhotoId is { } p ? DocumentPhotoEndpoints.UrlOf(p) : null,
                d.OwingReason, d.CancelReason, d.Version);
        }).ToList();
    }

    private static async Task<Validator> CheckAsync(AppDbContext db, DateOnly? when, string? address, string? note, Guid[] workerIds)
    {
        var v = new Validator().Required("address", address, 500).Optional("note", note, 1000);
        if (when is null) v.Add("scheduledFor", "required");
        else if (when < BusinessTime.Today) v.Add("scheduledFor", "inPast");
        var found = await db.Workers.CountAsync(w => workerIds.Contains(w.Id) && w.IsActive);
        if (found != workerIds.Distinct().Count()) v.Add("workerIds", "unknownWorker");
        return v;
    }

    private static void SetTeam(Delivery d, Guid[] workerIds)
    {
        d.Team.RemoveAll(t => !workerIds.Contains(t.WorkerId));
        foreach (var id in workerIds.Distinct().Where(id => d.Team.All(t => t.WorkerId != id)))
            d.Team.Add(new DeliveryWorker { WorkerId = id });
    }

    private static async Task<IResult> SaveAndSyncAsync(AppDbContext db, Delivery d, bool created = false, Ledger? ledger = null)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        if (await db.SaveOrConflictAsync() is { } problem) return problem;
        await SaleOrderProgress.SyncAsync(db, d.SaleOrderId, ledger);
        if (await db.SaveOrConflictAsync() is { } problem2) return problem2;
        await tx.CommitAsync();
        var dto = (await ToDtosAsync(db, [d]))[0];
        return created ? Results.Created($"/api/deliveries/{d.Number}", dto) : Results.Ok(dto);
    }

    private static async Task<IResult> ScheduleAsync(DeliveryInput input, AppDbContext db, NumberSequences numbers, ICurrentUser me)
    {
        var workerIds = input.WorkerIds ?? [];
        var v = await CheckAsync(db, input.ScheduledFor, input.Address, input.Note, workerIds);
        var order = string.IsNullOrWhiteSpace(input.SaleOrderNumber) ? null
            : await db.SaleOrders.FirstOrDefaultAsync(o => o.Number == input.SaleOrderNumber.Trim().ToUpper());
        if (order is null) v.Add("saleOrderNumber", "required");
        if (!v.IsValid) return v.Problem();
        // Every item must have arrived from the factory, and there is one delivery under way at a time.
        if (order!.Status != SaleOrderStatus.Received) return Results.Conflict(new { error = "notReadyForDelivery" });

        var delivery = new Delivery
        {
            Number = await numbers.NextAsync(NumberSequences.Delivery),
            SaleOrderId = order.Id,
            ScheduledFor = input.ScheduledFor!.Value,
            Address = input.Address!.Trim(),
            Note = Validator.Clean(input.Note),
            CreatedById = me.Id!.Value,
        };
        SetTeam(delivery, workerIds);
        db.Deliveries.Add(delivery);
        return await SaveAndSyncAsync(db, delivery, created: true);
    }

    /// <summary>Changes the date, address, note or team of a delivery that hasn't happened yet.</summary>
    private static async Task<IResult> EditAsync(string number, DeliveryEditInput input, AppDbContext db)
    {
        var delivery = await db.Deliveries.Include(d => d.Team).FirstOrDefaultAsync(d => d.Number == number.Trim().ToUpper());
        if (delivery is null) return Results.NotFound();
        var workerIds = input.WorkerIds ?? [];
        var v = await CheckAsync(db, input.ScheduledFor, input.Address, input.Note, workerIds);
        if (!v.IsValid) return v.Problem();
        if (delivery.Status != DeliveryStatus.Scheduled) return Results.Conflict(new { error = "cannotChange" });

        db.Entry(delivery).Property(d => d.Version).OriginalValue = input.Version;
        delivery.ScheduledFor = input.ScheduledFor!.Value;
        delivery.Address = input.Address!.Trim();
        delivery.Note = Validator.Clean(input.Note);
        delivery.UpdatedAt = DateTimeOffset.UtcNow;
        SetTeam(delivery, workerIds);
        return await SaveAndSyncAsync(db, delivery);
    }

    private static async Task<IResult> CancelAsync(string number, ReasonInput input, AppDbContext db)
    {
        var delivery = await db.Deliveries.Include(d => d.Team).FirstOrDefaultAsync(d => d.Number == number.Trim().ToUpper());
        if (delivery is null) return Results.NotFound();
        var v = new Validator().Required("reason", input.Reason, 500);
        if (!v.IsValid) return v.Problem();
        if (delivery.Status != DeliveryStatus.Scheduled) return Results.Conflict(new { error = "cannotChange" });

        db.Entry(delivery).Property(d => d.Version).OriginalValue = input.Version;
        delivery.Status = DeliveryStatus.Cancelled;
        delivery.CancelReason = input.Reason!.Trim();
        delivery.UpdatedAt = DateTimeOffset.UtcNow;
        return await SaveAndSyncAsync(db, delivery);
    }

    /// <summary>
    /// The furniture reached the customer. Needs who received it and a photo. Money collected now is
    /// recorded as a payment; if the customer still owes after that, a reason is required.
    /// </summary>
    private static async Task<IResult> DeliveredAsync(
        string number, DeliveredInput input, AppDbContext db, NumberSequences numbers, ICurrentUser me, Ledger ledger)
    {
        var delivery = await db.Deliveries.Include(d => d.Team).FirstOrDefaultAsync(d => d.Number == number.Trim().ToUpper());
        if (delivery is null) return Results.NotFound();
        var order = await db.SaleOrders.Include(o => o.Payments).FirstAsync(o => o.Id == delivery.SaleOrderId);

        var v = new Validator().Required("receivedBy", input.ReceivedBy, 200).Optional("owingReason", input.OwingReason, 500);
        if (input.ProofPhotoId is { } photoId && !await db.DocumentPhotos.AnyAsync(p => p.Id == photoId)) v.Add("proofPhotoId", "required");
        var balance = order.Total - SaleOrderEndpoints.PaidOf(order.Payments);
        var payment = input.Payment is { Amount: > 0 } p ? p : null;
        if (payment is not null)
        {
            SaleOrderEndpoints.CheckMoney(v, payment, noteRequired: false);
            if (payment.Amount > balance) v.Add("amount", "moreThanBalance");
        }
        var owing = balance - (payment?.Amount ?? 0);
        if (owing > 0 && string.IsNullOrWhiteSpace(input.OwingReason)) v.Add("owingReason", "required");
        if (!v.IsValid) return v.Problem();
        if (delivery.Status != DeliveryStatus.Scheduled) return Results.Conflict(new { error = "cannotChange" });

        db.Entry(delivery).Property(d => d.Version).OriginalValue = input.Version;
        delivery.Status = DeliveryStatus.Delivered;
        delivery.DeliveredAt = DateTimeOffset.UtcNow;
        delivery.DeliveredById = me.Id;
        delivery.ReceivedBy = input.ReceivedBy!.Trim();
        delivery.ProofPhotoId = input.ProofPhotoId;
        delivery.OwingReason = owing > 0 ? input.OwingReason!.Trim() : null;
        delivery.UpdatedAt = DateTimeOffset.UtcNow;
        if (payment is not null)
        {
            // Collected on the doorstep: still counted as paid before delivery.
            var collected = SaleOrderEndpoints.NewEntry(await numbers.NextAsync(NumberSequences.Receipt), order, PaymentKind.Payment, payment, me.Id!.Value);
            collected.At = delivery.DeliveredAt!.Value; // taken as the furniture was handed over
            order.Payments.Add(collected);
            db.SalePayments.Add(collected);
            await ledger.PostCustomerMoneyAsync(collected, order, delivered: false);
            order.UpdatedAt = DateTimeOffset.UtcNow;
        }
        await ledger.PostDeliveredAsync(delivery, order, SaleOrderEndpoints.PaidOf(order.Payments), await ledger.CostOfOrderAsync(order.Id),
            BusinessTime.Today, delivery.DeliveredAt!.Value);
        return await SaveAndSyncAsync(db, delivery, ledger: ledger);
    }
}
