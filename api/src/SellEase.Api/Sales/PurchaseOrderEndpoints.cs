using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SellEase.Api.Auth;
using SellEase.Api.Common;
using SellEase.Api.Data;
using SellEase.Api.Domain;

namespace SellEase.Api.Sales;

/// <summary>
/// Factory (purchase) orders, each placed against one Sale Order.
/// - Manager and Admin place them with a factory cost per line; they start as Ordered.
/// - A Salesman places them for their own Sale Orders with no cost; they wait for a Manager, who
///   approves (entering the cost per line) or rejects with a reason. The Salesman can then fix and resend.
/// - A Salesman sees only the factory orders they placed, and never sees costs.
/// - Nothing is deleted: a factory order is cancelled with a reason, which frees its Sale Order lines.
/// </summary>
public static class PurchaseOrderEndpoints
{
    public sealed record PoLineDto(
        Guid Id, Guid SaleOrderLineId, int SaleOrderLineNo, string? DesignCode, string? DesignName, string ItemName,
        string? MaterialName, string? ColorName, int Quantity, decimal AgreedUnitPrice, decimal? UnitCost, decimal? TotalCost,
        string? ReceiptNumber);

    public sealed record PurchaseOrderDto(
        Guid Id, string Number, string SaleOrderNumber, string CustomerName, Guid FactoryId, string FactoryName,
        string CreatedBy, Guid CreatedById, DateOnly OrderDate, DateOnly ExpectedDate, string? Note, string Status, bool IsLate,
        string? RejectReason, string? CancelReason, string? ApprovedBy, decimal? TotalCost, decimal SellingTotal,
        string Items, uint Version, PoLineDto[] Lines,
        /// <summary>The delivery date promised to the customer on the Sale Order (a warning shows if the factory date is later).</summary>
        DateOnly? PromisedDelivery = null);

    public sealed record PoLineInput(Guid SaleOrderLineId, decimal? UnitCost);
    public sealed record PurchaseOrderInput(string? SaleOrderNumber, Guid FactoryId, DateOnly? ExpectedDate, string? Note, PoLineInput[]? Lines);
    public sealed record PurchaseOrderEditInput(Guid FactoryId, DateOnly? ExpectedDate, string? Note, uint Version);
    public sealed record CostInput(Guid Id, decimal UnitCost);
    public sealed record ApproveInput(CostInput[]? Lines, uint Version);
    public sealed record ReasonInput(string? Reason, uint Version);
    public sealed record VersionInput(uint Version);

    private static string Camel(Enum value) => JsonNamingPolicy.CamelCase.ConvertName(value.ToString());

    private static bool Manages(ClaimsPrincipal user) => Permissions.RolesWith(Permissions.OperationsManage).Any(user.IsInRole);
    private static bool SeesCosts(ClaimsPrincipal user) => Permissions.RolesWith(Permissions.CatalogPrices).Any(user.IsInRole);

    public static bool IsLate(PurchaseOrder po) =>
        po.Status is PurchaseOrderStatus.Ordered or PurchaseOrderStatus.InProduction or PurchaseOrderStatus.PartlyReceived
        && po.ExpectedDate < BusinessTime.Today;

    public static void MapPurchaseOrderEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/purchase-orders").RequireAuthorization(Permissions.PurchaseOrdersCreate);
        var manage = app.MapGroup("/api/purchase-orders").RequireAuthorization(Permissions.OperationsManage);

        group.MapGet("/", ListAsync);
        group.MapGet("/{number}", async (string number, AppDbContext db, ClaimsPrincipal user, ICurrentUser me) =>
            await FindAsync(db, number, user, me) is { } po ? Results.Ok((await ToDtosAsync(db, [po], SeesCosts(user)))[0]) : Results.NotFound());
        // The factory order as a PDF to give the factory (anyone who can open it; costs only for those who may see them).
        group.MapGet("/{number}/pdf", async (string number, bool? download, AppDbContext db, ClaimsPrincipal user, ICurrentUser me, HttpContext http) =>
        {
            if (await FindAsync(db, number, user, me) is not { } po) return Results.NotFound();
            var dto = (await ToDtosAsync(db, [po], SeesCosts(user)))[0];
            var settings = await db.Settings.AsNoTracking().SingleAsync();
            var factory = await db.Factories.AsNoTracking().SingleAsync(f => f.Id == po.FactoryId);
            return Reports.ReportExports.Pdf(http, Reports.PurchaseOrderPdf.Build(settings, factory, dto), $"Factory-order-{po.Number}.pdf", download == true);
        });
        group.MapPost("/", CreateAsync);
        group.MapPut("/{number}", EditAsync);
        group.MapPost("/{number}/cancel", CancelAsync);

        manage.MapPost("/{number}/approve", ApproveAsync);
        manage.MapPost("/{number}/reject", RejectAsync);
        manage.MapPost("/{number}/production", StartProductionAsync);
    }

    private static async Task<PurchaseOrder?> FindAsync(AppDbContext db, string number, ClaimsPrincipal user, ICurrentUser me)
    {
        var po = await db.PurchaseOrders.Include(p => p.Lines).FirstOrDefaultAsync(p => p.Number == number.Trim().ToUpper());
        // Someone else's factory order looks the same as a missing one to a Salesman.
        if (po is null || (!Manages(user) && po.CreatedById != me.Id)) return null;
        return po;
    }

    private static async Task<List<PurchaseOrderDto>> ListAsync(
        AppDbContext db, ClaimsPrincipal user, ICurrentUser me, string? status, string? saleOrder, int? take)
    {
        var query = db.PurchaseOrders.AsNoTracking();
        if (!Manages(user)) query = query.Where(p => p.CreatedById == me.Id);
        if (status == "late")
        {
            var today = BusinessTime.Today;
            query = query.Where(p => (p.Status == PurchaseOrderStatus.Ordered || p.Status == PurchaseOrderStatus.InProduction
                || p.Status == PurchaseOrderStatus.PartlyReceived) && p.ExpectedDate < today);
        }
        else if (status == "awaitingGoods")
            query = query.Where(p => p.Status == PurchaseOrderStatus.Ordered || p.Status == PurchaseOrderStatus.InProduction
                || p.Status == PurchaseOrderStatus.PartlyReceived);
        else if (!string.IsNullOrWhiteSpace(status) && Enum.TryParse<PurchaseOrderStatus>(status, ignoreCase: true, out var s))
            query = query.Where(p => p.Status == s);
        if (!string.IsNullOrWhiteSpace(saleOrder))
        {
            var number = saleOrder.Trim().ToUpper();
            query = query.Where(p => db.SaleOrders.Any(o => o.Id == p.SaleOrderId && o.Number == number));
        }
        var list = await query.Include(p => p.Lines).OrderByDescending(p => p.CreatedAt)
            .Take(Math.Clamp(take ?? 100, 1, 300)).ToListAsync();
        return await ToDtosAsync(db, list, SeesCosts(user));
    }

    private static async Task<List<PurchaseOrderDto>> ToDtosAsync(AppDbContext db, List<PurchaseOrder> pos, bool costs)
    {
        var orderIds = pos.Select(p => p.SaleOrderId).Distinct().ToArray();
        var orders = await db.SaleOrders.AsNoTracking().Where(o => orderIds.Contains(o.Id))
            .Select(o => new { o.Id, o.Number, o.CustomerId, o.DeliveryDate }).ToDictionaryAsync(o => o.Id);
        var customerIds = orders.Values.Select(o => o.CustomerId).Distinct().ToArray();
        var customers = await db.Customers.AsNoTracking().Where(c => customerIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name);
        var lineIds = pos.SelectMany(p => p.Lines).Select(l => l.SaleOrderLineId).Distinct().ToArray();
        var soLines = await db.SaleOrderLines.AsNoTracking().Where(l => lineIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id);
        var factoryIds = pos.Select(p => p.FactoryId).Distinct().ToArray();
        var factories = await db.Factories.AsNoTracking().Where(f => factoryIds.Contains(f.Id)).ToDictionaryAsync(f => f.Id, f => f.Name);
        var userIds = pos.Select(p => p.CreatedById).Concat(pos.Where(p => p.ApprovedById is not null).Select(p => p.ApprovedById!.Value)).Distinct().ToArray();
        var users = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);
        var poLineIds = pos.SelectMany(p => p.Lines).Select(l => l.Id).ToArray();
        var receipts = await db.GoodsReceiptLines.AsNoTracking().Where(r => poLineIds.Contains(r.PurchaseOrderLineId))
            .Join(db.GoodsReceipts, r => r.GoodsReceiptId, g => g.Id, (r, g) => new { r.PurchaseOrderLineId, g.Number })
            .ToDictionaryAsync(x => x.PurchaseOrderLineId, x => x.Number);

        return pos.Select(po =>
        {
            var order = orders[po.SaleOrderId];
            var lines = po.Lines.Select(l => (l, so: soLines[l.SaleOrderLineId])).OrderBy(x => x.so.LineNo).ToList();
            var allCosted = lines.All(x => x.l.UnitCost is not null);
            return new PurchaseOrderDto(
                po.Id, po.Number, order.Number, customers.GetValueOrDefault(order.CustomerId, "?"), po.FactoryId,
                factories.GetValueOrDefault(po.FactoryId, "?"), users.GetValueOrDefault(po.CreatedById, "?"), po.CreatedById,
                po.OrderDate, po.ExpectedDate, po.Note, Camel(po.Status), IsLate(po), po.RejectReason, po.CancelReason,
                po.ApprovedById is { } a ? users.GetValueOrDefault(a) : null,
                costs && allCosted ? lines.Sum(x => x.l.UnitCost!.Value * x.l.Quantity) : null,
                lines.Sum(x => x.so.AgreedUnitPrice * x.so.Quantity),
                string.Join(", ", lines.Select(x => x.l.Quantity > 1 ? $"{x.so.ItemName} ×{x.l.Quantity}" : x.so.ItemName)),
                po.Version,
                lines.Select(x => new PoLineDto(x.l.Id, x.so.Id, x.so.LineNo, x.so.DesignCode, x.so.DesignName, x.so.ItemName,
                    x.so.MaterialName, x.so.ColorName, x.l.Quantity, x.so.AgreedUnitPrice,
                    costs ? x.l.UnitCost : null, costs && x.l.UnitCost is { } c ? c * x.l.Quantity : null,
                    receipts.GetValueOrDefault(x.l.Id))).ToArray(), order.DeliveryDate);
        }).ToList();
    }

    private static Validator CheckDetails(Validator v, Guid factoryId, DateOnly? expected, string? note, bool factoryOk)
    {
        if (!factoryOk) v.Add("factoryId", "required");
        if (expected is null) v.Add("expectedDate", "required");
        else if (expected < BusinessTime.Today) v.Add("expectedDate", "inPast");
        return v.Optional("note", note, 1000);
    }

    private static async Task<IResult> CreateAsync(
        PurchaseOrderInput input, AppDbContext db, NumberSequences numbers, ICurrentUser me, ClaimsPrincipal user)
    {
        var manager = Manages(user);
        var order = string.IsNullOrWhiteSpace(input.SaleOrderNumber) ? null
            : await db.SaleOrders.Include(o => o.Lines).FirstOrDefaultAsync(o => o.Number == input.SaleOrderNumber.Trim().ToUpper());
        // A Salesman orders only for their own Sale Orders.
        if (order is not null && !manager && order.SalesmanId != me.Id) order = null;

        var factoryOk = await db.Factories.AnyAsync(f => f.Id == input.FactoryId && f.IsActive);
        var v = CheckDetails(new Validator(), input.FactoryId, input.ExpectedDate, input.Note, factoryOk);
        if (order is null) v.Add("saleOrderNumber", "required");
        var lines = input.Lines ?? [];
        if (lines.Length == 0) v.Add("lines", "required");
        if (lines.Select(l => l.SaleOrderLineId).Distinct().Count() != lines.Length) v.Add("lines", "duplicate");
        if (!v.IsValid) return v.Problem();
        if (order!.Status is SaleOrderStatus.Cancelled or SaleOrderStatus.Delivered or SaleOrderStatus.Closed)
            return Results.Conflict(new { error = "orderClosed" });

        var taken = await TakenLineIdsAsync(db, order.Id);
        var po = new PurchaseOrder
        {
            Number = "",
            BranchId = order.BranchId,
            SaleOrderId = order.Id,
            FactoryId = input.FactoryId,
            CreatedById = me.Id!.Value,
            OrderDate = BusinessTime.Today,
            ExpectedDate = input.ExpectedDate!.Value,
            Note = Validator.Clean(input.Note),
            // A Manager's factory order is approved as it is placed; a Salesman's waits, with no cost.
            Status = manager ? PurchaseOrderStatus.Ordered : PurchaseOrderStatus.PendingApproval,
        };
        for (var i = 0; i < lines.Length; i++)
        {
            var field = $"lines[{i}]";
            var soLine = order.Lines.FirstOrDefault(l => l.Id == lines[i].SaleOrderLineId);
            if (soLine is null) { v.Add(field, "unknownItem"); continue; }
            if (taken.Contains(soLine.Id)) v.Add(field, "alreadyOrdered");
            decimal? cost = null;
            if (manager)
            {
                cost = lines[i].UnitCost;
                if (cost is null or <= 0) v.Add(field, "invalidAmount");
                else v.Money(field, cost.Value);
            }
            po.Lines.Add(new PurchaseOrderLine { SaleOrderLineId = soLine.Id, Quantity = soLine.Quantity, UnitCost = cost });
        }
        if (!v.IsValid) return v.Problem();

        if (manager)
        {
            po.ApprovedById = me.Id;
            po.ApprovedAt = DateTimeOffset.UtcNow;
        }
        po.Number = await numbers.NextAsync(NumberSequences.PurchaseOrder);
        db.PurchaseOrders.Add(po);
        return await SaveAndSyncAsync(db, po, user, created: true);
    }

    private static async Task<HashSet<Guid>> TakenLineIdsAsync(AppDbContext db, Guid saleOrderId) =>
        (await db.PurchaseOrderLines.Where(l => l.IsActive)
            .Join(db.SaleOrderLines.Where(s => s.SaleOrderId == saleOrderId), l => l.SaleOrderLineId, s => s.Id, (l, s) => l.SaleOrderLineId)
            .ToListAsync()).ToHashSet();

    /// <summary>Saves, then brings the Sale Order's status in line (see <see cref="SaleOrderProgress"/>), in one transaction.</summary>
    private static async Task<IResult> SaveAndSyncAsync(AppDbContext db, PurchaseOrder po, ClaimsPrincipal user, bool created = false)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        if (await db.SaveOrConflictAsync() is { } problem) return problem;
        await SaleOrderProgress.SyncAsync(db, po.SaleOrderId);
        if (await db.SaveOrConflictAsync() is { } problem2) return problem2;
        await tx.CommitAsync();
        var dto = (await ToDtosAsync(db, [po], SeesCosts(user)))[0];
        return created ? Results.Created($"/api/purchase-orders/{po.Number}", dto) : Results.Ok(dto);
    }

    /// <summary>
    /// Changes the factory, expected date or note. The Salesman who placed it can change it while it
    /// waits or after it was rejected, which sends it to the Manager again. A Manager can change it until it is received.
    /// </summary>
    private static async Task<IResult> EditAsync(
        string number, PurchaseOrderEditInput input, AppDbContext db, ICurrentUser me, ClaimsPrincipal user)
    {
        var po = await FindAsync(db, number, user, me);
        if (po is null) return Results.NotFound();
        var manager = Manages(user);
        var editable = manager
            ? po.Status is not (PurchaseOrderStatus.Received or PurchaseOrderStatus.Cancelled)
            : po.Status is PurchaseOrderStatus.PendingApproval or PurchaseOrderStatus.Rejected;
        if (!editable) return Results.Conflict(new { error = "cannotChange" });

        var factoryOk = await db.Factories.AnyAsync(f => f.Id == input.FactoryId && (f.IsActive || f.Id == po.FactoryId));
        var v = CheckDetails(new Validator(), input.FactoryId, input.ExpectedDate, input.Note, factoryOk);
        if (!v.IsValid) return v.Problem();

        db.Entry(po).Property(p => p.Version).OriginalValue = input.Version;
        po.FactoryId = input.FactoryId;
        po.ExpectedDate = input.ExpectedDate!.Value;
        po.Note = Validator.Clean(input.Note);
        if (po.Status == PurchaseOrderStatus.Rejected) po.Status = PurchaseOrderStatus.PendingApproval; // sent again
        po.UpdatedAt = DateTimeOffset.UtcNow;
        return await SaveAndSyncAsync(db, po, user);
    }

    /// <summary>A Manager enters the factory cost per line and approves a Salesman's factory order.</summary>
    private static async Task<IResult> ApproveAsync(
        string number, ApproveInput input, AppDbContext db, ICurrentUser me, ClaimsPrincipal user)
    {
        var po = await FindAsync(db, number, user, me);
        if (po is null) return Results.NotFound();
        if (po.Status != PurchaseOrderStatus.PendingApproval) return Results.Conflict(new { error = "notWaiting" });

        var v = new Validator();
        var costs = input.Lines ?? [];
        for (var i = 0; i < po.Lines.Count; i++)
        {
            var line = po.Lines[i];
            var cost = costs.FirstOrDefault(c => c.Id == line.Id)?.UnitCost;
            if (cost is null or <= 0) { v.Add($"lines[{i}]", "invalidAmount"); continue; }
            v.Money($"lines[{i}]", cost.Value);
            line.UnitCost = cost;
        }
        if (!v.IsValid) return v.Problem();

        db.Entry(po).Property(p => p.Version).OriginalValue = input.Version;
        po.Status = PurchaseOrderStatus.Ordered;
        po.RejectReason = null;
        po.ApprovedById = me.Id;
        po.ApprovedAt = DateTimeOffset.UtcNow;
        po.UpdatedAt = DateTimeOffset.UtcNow;
        return await SaveAndSyncAsync(db, po, user);
    }

    private static async Task<IResult> RejectAsync(string number, ReasonInput input, AppDbContext db, ICurrentUser me, ClaimsPrincipal user)
    {
        var po = await FindAsync(db, number, user, me);
        if (po is null) return Results.NotFound();
        var v = new Validator().Required("reason", input.Reason, 500);
        if (!v.IsValid) return v.Problem();
        if (po.Status != PurchaseOrderStatus.PendingApproval) return Results.Conflict(new { error = "notWaiting" });

        db.Entry(po).Property(p => p.Version).OriginalValue = input.Version;
        po.Status = PurchaseOrderStatus.Rejected;
        po.RejectReason = input.Reason!.Trim();
        po.UpdatedAt = DateTimeOffset.UtcNow;
        return await SaveAndSyncAsync(db, po, user);
    }

    /// <summary>The factory has started work.</summary>
    private static async Task<IResult> StartProductionAsync(string number, VersionInput input, AppDbContext db, ICurrentUser me, ClaimsPrincipal user)
    {
        var po = await FindAsync(db, number, user, me);
        if (po is null) return Results.NotFound();
        if (po.Status != PurchaseOrderStatus.Ordered) return Results.Conflict(new { error = "cannotChange" });

        db.Entry(po).Property(p => p.Version).OriginalValue = input.Version;
        po.Status = PurchaseOrderStatus.InProduction;
        po.UpdatedAt = DateTimeOffset.UtcNow;
        return await SaveAndSyncAsync(db, po, user);
    }

    /// <summary>
    /// Cancels a factory order and frees its Sale Order lines. A Manager can cancel one until it is
    /// received; the Salesman who placed it only while it waits or after it was rejected.
    /// </summary>
    private static async Task<IResult> CancelAsync(string number, ReasonInput input, AppDbContext db, ICurrentUser me, ClaimsPrincipal user)
    {
        var po = await FindAsync(db, number, user, me);
        if (po is null) return Results.NotFound();
        var v = new Validator().Required("reason", input.Reason, 500);
        if (!v.IsValid) return v.Problem();
        // Once items have arrived the factory order stays (Manager until then; Salesman only while waiting or rejected).
        var allowed = Manages(user)
            ? po.Status is not (PurchaseOrderStatus.PartlyReceived or PurchaseOrderStatus.Received or PurchaseOrderStatus.Cancelled)
            : po.Status is PurchaseOrderStatus.PendingApproval or PurchaseOrderStatus.Rejected;
        if (!allowed) return Results.Conflict(new { error = "cannotChange" });

        db.Entry(po).Property(p => p.Version).OriginalValue = input.Version;
        po.Status = PurchaseOrderStatus.Cancelled;
        po.CancelReason = input.Reason!.Trim();
        po.CancelledAt = DateTimeOffset.UtcNow;
        po.UpdatedAt = DateTimeOffset.UtcNow;
        foreach (var line in po.Lines) line.IsActive = false;
        return await SaveAndSyncAsync(db, po, user);
    }
}
