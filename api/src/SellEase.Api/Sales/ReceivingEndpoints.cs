using Microsoft.EntityFrameworkCore;
using SellEase.Api.Auth;
using SellEase.Api.Common;
using SellEase.Api.Data;
using SellEase.Api.Domain;
using SellEase.Api.Finance;
using SellEase.Api.Photos;

namespace SellEase.Api.Sales;

/// <summary>
/// Goods arriving from factories. Manager and Admin record which items of a factory order came (the
/// rest can come later), each item's condition, the factory's invoice number and a photo of the invoice.
/// Receipts are never changed or deleted.
/// </summary>
public static class ReceivingEndpoints
{
    public sealed record ReceiptLineDto(Guid Id, Guid PurchaseOrderLineId, string ItemName, string? DesignName, int Quantity, string Condition, string? Note);

    public sealed record GoodsReceiptDto(
        Guid Id, string Number, string PurchaseOrderNumber, string SaleOrderNumber, string FactoryName, DateOnly ReceivedOn,
        string ReceivedBy, string? FactoryInvoiceNo, string? Note, string? InvoicePhotoUrl, bool AnyDamaged, ReceiptLineDto[] Lines);

    public sealed record ReceiptLineInput(Guid PurchaseOrderLineId, string? Condition, string? Note);
    public sealed record GoodsReceiptInput(string? PurchaseOrderNumber, string? FactoryInvoiceNo, string? Note, Guid? InvoicePhotoId, ReceiptLineInput[]? Lines);

    public static void MapReceivingEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/goods-receipts").RequireAuthorization(Permissions.OperationsManage);

        group.MapGet("/", async (AppDbContext db, string? purchaseOrder, int? take) =>
        {
            var query = db.GoodsReceipts.AsNoTracking();
            if (!string.IsNullOrWhiteSpace(purchaseOrder))
            {
                var number = purchaseOrder.Trim().ToUpper();
                query = query.Where(g => db.PurchaseOrders.Any(p => p.Id == g.PurchaseOrderId && p.Number == number));
            }
            var list = await query.Include(g => g.Lines).OrderByDescending(g => g.CreatedAt).Take(Math.Clamp(take ?? 50, 1, 200)).ToListAsync();
            return await ToDtosAsync(db, list);
        });

        group.MapGet("/{number}", async (string number, AppDbContext db) =>
            await db.GoodsReceipts.Include(g => g.Lines).FirstOrDefaultAsync(g => g.Number == number.Trim().ToUpper()) is { } g
                ? Results.Ok((await ToDtosAsync(db, [g]))[0])
                : Results.NotFound());

        group.MapPost("/", CreateAsync);
    }

    private static async Task<List<GoodsReceiptDto>> ToDtosAsync(AppDbContext db, List<GoodsReceipt> receipts)
    {
        var poIds = receipts.Select(r => r.PurchaseOrderId).Distinct().ToArray();
        var pos = await db.PurchaseOrders.AsNoTracking().Where(p => poIds.Contains(p.Id))
            .Join(db.Factories, p => p.FactoryId, f => f.Id, (p, f) => new { p.Id, p.Number, p.SaleOrderId, Factory = f.Name })
            .Join(db.SaleOrders, x => x.SaleOrderId, o => o.Id, (x, o) => new { x.Id, x.Number, x.Factory, SaleOrder = o.Number })
            .ToDictionaryAsync(x => x.Id);
        var lineIds = receipts.SelectMany(r => r.Lines).Select(l => l.PurchaseOrderLineId).ToArray();
        var items = await db.PurchaseOrderLines.AsNoTracking().Where(l => lineIds.Contains(l.Id))
            .Join(db.SaleOrderLines, l => l.SaleOrderLineId, s => s.Id, (l, s) => new { l.Id, l.Quantity, s.ItemName, s.DesignName, s.LineNo })
            .ToDictionaryAsync(x => x.Id);
        var userIds = receipts.Select(r => r.ReceivedById).Distinct().ToArray();
        var users = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);

        return receipts.Select(r =>
        {
            var po = pos[r.PurchaseOrderId];
            return new GoodsReceiptDto(
                r.Id, r.Number, po.Number, po.SaleOrder, po.Factory, r.ReceivedOn, users.GetValueOrDefault(r.ReceivedById, "?"),
                r.FactoryInvoiceNo, r.Note, r.InvoicePhotoId is { } p ? DocumentPhotoEndpoints.UrlOf(p) : null,
                r.Lines.Any(l => l.Condition == ItemCondition.Damaged),
                r.Lines.OrderBy(l => items[l.PurchaseOrderLineId].LineNo).Select(l =>
                {
                    var item = items[l.PurchaseOrderLineId];
                    return new ReceiptLineDto(l.Id, l.PurchaseOrderLineId, item.ItemName, item.DesignName, item.Quantity,
                        l.Condition.ToString().ToLowerInvariant(), l.Note);
                }).ToArray());
        }).ToList();
    }

    private static async Task<IResult> CreateAsync(GoodsReceiptInput input, AppDbContext db, NumberSequences numbers, ICurrentUser me, Ledger ledger)
    {
        var v = new Validator()
            .Optional("factoryInvoiceNo", input.FactoryInvoiceNo, 100)
            .Optional("note", input.Note, 1000);
        var po = string.IsNullOrWhiteSpace(input.PurchaseOrderNumber) ? null
            : await db.PurchaseOrders.Include(p => p.Lines).FirstOrDefaultAsync(p => p.Number == input.PurchaseOrderNumber.Trim().ToUpper());
        if (po is null) v.Add("purchaseOrderNumber", "required");
        if (input.InvoicePhotoId is { } photoId && !await db.DocumentPhotos.AnyAsync(p => p.Id == photoId)) v.Add("invoicePhotoId", "required");
        var lines = input.Lines ?? [];
        if (lines.Length == 0) v.Add("lines", "required");
        if (lines.Select(l => l.PurchaseOrderLineId).Distinct().Count() != lines.Length) v.Add("lines", "duplicate");
        if (!v.IsValid) return v.Problem();
        // Only approved factory orders that are still at the factory can arrive.
        if (po!.Status is not (PurchaseOrderStatus.Ordered or PurchaseOrderStatus.InProduction or PurchaseOrderStatus.PartlyReceived))
            return Results.Conflict(new { error = "notAwaitingGoods" });

        var poLineIds = po.Lines.Select(l => l.Id).ToArray();
        var alreadyIn = (await db.GoodsReceiptLines.Where(r => poLineIds.Contains(r.PurchaseOrderLineId)).Select(r => r.PurchaseOrderLineId).ToListAsync()).ToHashSet();
        var receipt = new GoodsReceipt
        {
            Id = Guid.CreateVersion7(),
            Number = "",
            PurchaseOrderId = po.Id,
            ReceivedOn = BusinessTime.Today,
            ReceivedById = me.Id!.Value,
            FactoryInvoiceNo = Validator.Clean(input.FactoryInvoiceNo),
            Note = Validator.Clean(input.Note),
            InvoicePhotoId = input.InvoicePhotoId,
        };
        for (var i = 0; i < lines.Length; i++)
        {
            var field = $"lines[{i}]";
            var l = lines[i];
            if (!po.Lines.Any(x => x.Id == l.PurchaseOrderLineId && x.IsActive)) { v.Add(field, "unknownItem"); continue; }
            if (alreadyIn.Contains(l.PurchaseOrderLineId)) v.Add(field, "alreadyReceived");
            if (!Enum.TryParse<ItemCondition>(l.Condition, ignoreCase: true, out var condition) || int.TryParse(l.Condition, out _))
            {
                v.Add(field, "required");
                continue;
            }
            // A damaged item always says what is wrong.
            if (condition == ItemCondition.Damaged && string.IsNullOrWhiteSpace(l.Note)) v.Add(field, "damageNote");
            v.Optional(field, l.Note, 500);
            receipt.Lines.Add(new GoodsReceiptLine { PurchaseOrderLineId = l.PurchaseOrderLineId, Condition = condition, Note = Validator.Clean(l.Note) });
        }
        if (!v.IsValid) return v.Problem();

        receipt.Number = await numbers.NextAsync(NumberSequences.GoodsReceipt);
        db.GoodsReceipts.Add(receipt);
        // At factory cost: what arrived is now stock, and owed to the factory.
        var cost = receipt.Lines.Sum(l => po.Lines.First(x => x.Id == l.PurchaseOrderLineId) is var x ? (x.UnitCost ?? 0) * x.Quantity : 0);
        await ledger.PostGoodsReceivedAsync(receipt, po, cost);
        var allIn = po.Lines.All(x => alreadyIn.Contains(x.Id) || lines.Any(l => l.PurchaseOrderLineId == x.Id));
        po.Status = allIn ? PurchaseOrderStatus.Received : PurchaseOrderStatus.PartlyReceived;
        po.UpdatedAt = DateTimeOffset.UtcNow;

        await using var tx = await db.Database.BeginTransactionAsync();
        if (await db.SaveOrConflictAsync() is { } problem) return problem;
        await SaleOrderProgress.SyncAsync(db, po.SaleOrderId);
        if (await db.SaveOrConflictAsync() is { } problem2) return problem2;
        await tx.CommitAsync();
        return Results.Created($"/api/goods-receipts/{receipt.Number}", (await ToDtosAsync(db, [receipt]))[0]);
    }
}
