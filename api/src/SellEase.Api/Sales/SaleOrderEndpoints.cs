using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SellEase.Api.Auth;
using SellEase.Api.Common;
using SellEase.Api.Data;
using SellEase.Api.Domain;
using SellEase.Api.Finance;

namespace SellEase.Api.Sales;

/// <summary>
/// Sale Orders and the money taken on them.
/// - Every role takes orders and payments; a Salesman sees and works on only their own orders.
/// - Prices come from the catalogue on the server; a Salesman never sees catalogue prices and types the agreed price.
/// - Manager and Admin cancel orders (with a reason), give refunds and reverse mistaken payments.
///   Nothing is ever deleted.
/// </summary>
public static class SaleOrderEndpoints
{
    public sealed record SaleLineDto(
        Guid Id, int LineNo, int Group, Guid? DesignId, string? DesignCode, string? DesignName, string ItemName,
        string? MaterialName, string? ColorName, string? ColorHex, int Quantity, decimal? ListUnitPrice, decimal AgreedUnitPrice, decimal Total,
        string? PurchaseOrderNumber, string? PurchaseOrderStatus, decimal? UnitCost);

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
        decimal? FactoryCost, decimal? Margin,
        string? DeliveryNumber, string? DeliveryStatus, DateOnly? DeliveryScheduledFor, DateTimeOffset? DeliveredAt);

    /// <summary>
    /// One chosen item. Either a design's item (<c>DesignId</c> + <c>DesignItemId</c>, with the design's
    /// material and colour) or an other item (<c>OtherItemId</c>). <c>Group</c> keeps items picked together.
    /// </summary>
    public sealed record SaleLineInput(
        int Group, Guid? DesignId, Guid? DesignItemId, Guid? MaterialId, Guid? ColorId, Guid? OtherItemId,
        int Quantity, decimal AgreedUnitPrice);

    /// <summary>Money in or out. <c>Method</c> is cash, bank or card.</summary>
    public sealed record MoneyInput(string? Method, decimal Amount, string? Note);

    public sealed record SaleOrderInput(Guid CustomerId, DateOnly? DeliveryDate, string? Note, SaleLineInput[]? Lines, MoneyInput? Advance);
    public sealed record CancelInput(string? Reason, uint Version);
    public sealed record ReverseInput(string? Reason);

    public const int MaxLines = 100;
    public const int MaxQuantity = 999;

    private static string Camel(Enum value) => JsonNamingPolicy.CamelCase.ConvertName(value.ToString());

    /// <summary>Manager and Admin see every order; a Salesman only their own.</summary>
    private static bool SeesAll(ClaimsPrincipal user) => Permissions.RolesWith(Permissions.OperationsManage).Any(user.IsInRole);
    private static bool SeesPrices(ClaimsPrincipal user) => Permissions.RolesWith(Permissions.CatalogPrices).Any(user.IsInRole);

    /// <summary>The furniture has reached the customer (money now settles what they owe, not an advance).</summary>
    public static bool IsDelivered(SaleOrder o) => o.Status is SaleOrderStatus.Delivered or SaleOrderStatus.Closed;

    public static decimal PaidOf(IEnumerable<SalePayment> payments) => payments.Sum(p => p.Direction * p.Amount);

    /// <summary>unpaid / partial / paid / refunded: tracked separately from the order's progress.</summary>
    public static string PaymentStatusOf(SaleOrder o)
    {
        var paid = PaidOf(o.Payments);
        if (paid <= 0)
        {
            var reversed = o.Payments.Where(p => p.ReversesPaymentId is not null).Select(p => p.ReversesPaymentId).ToHashSet();
            return o.Payments.Any(p => p.Kind == PaymentKind.Refund && !reversed.Contains(p.Id)) ? "refunded" : "unpaid";
        }
        return paid >= o.Total ? "paid" : "partial";
    }

    /// <summary>A short list of what was bought, e.g. "Shandar Bedroom Set, Mirror".</summary>
    private static string ItemsOf(IEnumerable<SaleOrderLine> lines) =>
        string.Join(", ", lines.OrderBy(l => l.LineNo).GroupBy(l => l.Group).Select(g => g.First().DesignName ?? g.First().ItemName));

    public static void MapSaleOrderEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/sale-orders").RequireAuthorization(Permissions.SaleOrdersEdit);
        var manage = app.MapGroup("/api/sale-orders").RequireAuthorization(Permissions.OperationsManage);

        group.MapGet("/", ListAsync);
        group.MapGet("/{number}", async (string number, AppDbContext db, ClaimsPrincipal user, ICurrentUser me) =>
            await FindAsync(db, number, user, me) is { } o ? Results.Ok(await ToDtoAsync(db, o, SeesPrices(user))) : Results.NotFound());
        group.MapPost("/", CreateAsync);
        group.MapPost("/{number}/payments", TakePaymentAsync);
        // The customer's invoice (a Salesman, only for their own Sale Orders). Agreed prices only.
        group.MapGet("/{number}/invoice", async (string number, bool? download, AppDbContext db, ClaimsPrincipal user, ICurrentUser me, HttpContext http) =>
        {
            if (await FindAsync(db, number, user, me) is not { } o) return Results.NotFound();
            var settings = await db.Settings.AsNoTracking().SingleAsync();
            var pdf = Reports.InvoicePdf.Build(settings, await ToDtoAsync(db, o, prices: false));
            return Reports.ReportExports.Pdf(http, pdf, $"Invoice-{o.Number}.pdf", download == true);
        });

        manage.MapPost("/{number}/refunds", RefundAsync);
        manage.MapPost("/{number}/payments/{paymentId:guid}/reverse", ReverseAsync);
        manage.MapPost("/{number}/cancel", CancelAsync);
    }

    private static async Task<SaleOrder?> FindAsync(AppDbContext db, string number, ClaimsPrincipal user, ICurrentUser me)
    {
        var order = await db.SaleOrders.Include(o => o.Lines).Include(o => o.Payments).AsSplitQuery()
            .FirstOrDefaultAsync(o => o.Number == number.Trim().ToUpper());
        // Someone else's order looks the same as a missing one to a Salesman.
        if (order is null || (!SeesAll(user) && order.SalesmanId != me.Id)) return null;
        return order;
    }

    private static async Task<List<SaleOrderSummaryDto>> ListAsync(
        AppDbContext db, ClaimsPrincipal user, ICurrentUser me, string? q, string? status, int? take)
    {
        var query = db.SaleOrders.AsNoTracking();
        if (!SeesAll(user)) query = query.Where(o => o.SalesmanId == me.Id);
        if (!string.IsNullOrWhiteSpace(status) && Enum.TryParse<SaleOrderStatus>(status, ignoreCase: true, out var s))
            query = query.Where(o => o.Status == s);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var text = $"%{q.Trim()}%";
            // A search with letters is a name or number, not a phone: its digits don't search phones.
            var digits = q.Any(char.IsLetter) ? "" : Validator.DigitsOf(q);
            query = query.Where(o => EF.Functions.ILike(o.Number, text)
                || db.Customers.Any(c => c.Id == o.CustomerId && (EF.Functions.ILike(c.Name, text) || (digits.Length >= 3 && c.PhoneDigits.Contains(digits)))));
        }

        var orders = await query.Include(o => o.Lines).Include(o => o.Payments).AsSplitQuery()
            .OrderByDescending(o => o.CreatedAt).Take(Math.Clamp(take ?? 100, 1, 300)).ToListAsync();
        var customerIds = orders.Select(o => o.CustomerId).Distinct().ToArray();
        var customers = await db.Customers.AsNoTracking().Where(c => customerIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id);
        var names = await UserNamesAsync(db, orders.Select(o => o.SalesmanId));

        return orders.Select(o =>
        {
            var paid = PaidOf(o.Payments);
            var c = customers[o.CustomerId];
            return new SaleOrderSummaryDto(o.Id, o.Number, c.Name, c.Phone, o.OrderDate, o.DeliveryDate,
                names.GetValueOrDefault(o.SalesmanId, "?"), Camel(o.Status), PaymentStatusOf(o),
                o.Total, paid, Math.Max(0, o.Total - paid), ItemsOf(o.Lines));
        }).ToList();
    }

    private static async Task<Dictionary<Guid, string>> UserNamesAsync(AppDbContext db, IEnumerable<Guid> ids)
    {
        var list = ids.Distinct().ToArray();
        return await db.Users.AsNoTracking().Where(u => list.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);
    }

    private static async Task<SaleOrderDto> ToDtoAsync(AppDbContext db, SaleOrder o, bool prices)
    {
        var customer = await db.Customers.AsNoTracking().FirstAsync(c => c.Id == o.CustomerId);
        var names = await UserNamesAsync(db, o.Payments.Select(p => p.TakenById).Append(o.SalesmanId));
        var reversed = o.Payments.Where(p => p.ReversesPaymentId is not null).Select(p => p.ReversesPaymentId!.Value).ToHashSet();
        var paid = PaidOf(o.Payments);
        var lines = o.Lines.OrderBy(l => l.LineNo).ToList();
        // Each line's active factory order (cancelled ones free the line).
        var lineIds = lines.Select(l => l.Id).ToArray();
        var placed = await db.PurchaseOrderLines.AsNoTracking().Where(l => l.IsActive && lineIds.Contains(l.SaleOrderLineId))
            .Join(db.PurchaseOrders, l => l.PurchaseOrderId, p => p.Id, (l, p) => new { l.SaleOrderLineId, l.UnitCost, l.Quantity, p.Number, p.Status })
            .ToDictionaryAsync(x => x.SaleOrderLineId);
        var allCosted = lines.Count > 0 && lines.All(l => placed.TryGetValue(l.Id, out var x) && x.UnitCost is not null);
        var factoryCost = placed.Values.Sum(x => (x.UnitCost ?? 0) * x.Quantity);
        // The delivery under way or done (a cancelled one is left out).
        var delivery = await db.Deliveries.AsNoTracking().Where(d => d.SaleOrderId == o.Id && d.Status != Domain.DeliveryStatus.Cancelled)
            .Select(d => new { d.Number, d.Status, d.ScheduledFor, d.DeliveredAt }).FirstOrDefaultAsync();
        return new SaleOrderDto(
            o.Id, o.Number, customer.Id, customer.Number, customer.Name, customer.Phone, customer.Address,
            o.OrderDate, o.DeliveryDate, o.SalesmanId, names.GetValueOrDefault(o.SalesmanId, "?"), o.Note,
            Camel(o.Status), PaymentStatusOf(o), o.Total, prices ? lines.Sum(l => l.ListUnitPrice * l.Quantity) : null,
            paid, Math.Max(0, o.Total - paid), o.CancelReason, o.CancelledAt, o.Version,
            lines.Select(l => new SaleLineDto(l.Id, l.LineNo, l.Group, l.DesignId, l.DesignCode, l.DesignName, l.ItemName,
                l.MaterialName, l.ColorName, l.ColorHex, l.Quantity, prices ? l.ListUnitPrice : null, l.AgreedUnitPrice,
                l.AgreedUnitPrice * l.Quantity,
                placed.GetValueOrDefault(l.Id)?.Number, placed.TryGetValue(l.Id, out var po) ? Camel(po.Status) : null,
                prices ? placed.GetValueOrDefault(l.Id)?.UnitCost : null)).ToArray(),
            o.Payments.OrderBy(p => p.At).ThenBy(p => p.Number).Select(p => new PaymentDto(p.Id, p.Number, Camel(p.Kind), Camel(p.Method),
                p.Amount, p.Direction, p.At, names.GetValueOrDefault(p.TakenById, "?"), p.Note, p.ReversesPaymentId, reversed.Contains(p.Id))).ToArray(),
            prices ? factoryCost : null,
            // The margin is known once every line has a factory cost.
            prices && allCosted ? o.Total - factoryCost : null,
            delivery?.Number, delivery is null ? null : Camel(delivery.Status), delivery?.ScheduledFor, delivery?.DeliveredAt);
    }

    internal static Validator CheckMoney(Validator v, MoneyInput input, bool noteRequired)
    {
        if (!Enum.TryParse<PaymentMethod>(input.Method, ignoreCase: true, out _) || int.TryParse(input.Method, out _))
            v.Add("method", "required");
        if (input.Amount <= 0) v.Add("amount", "invalidAmount");
        else v.Money("amount", input.Amount);
        if (noteRequired) v.Required("note", input.Note, 500);
        else v.Optional("note", input.Note, 500);
        return v;
    }

    internal static SalePayment NewEntry(string number, SaleOrder o, PaymentKind kind, MoneyInput input, Guid by) => new()
    {
        Id = Guid.CreateVersion7(),
        Number = number,
        SaleOrderId = o.Id,
        Kind = kind,
        Method = Enum.Parse<PaymentMethod>(input.Method!, ignoreCase: true),
        Amount = input.Amount,
        Direction = kind == PaymentKind.Refund ? -1 : 1,
        TakenById = by,
        Note = Validator.Clean(input.Note),
    };

    private static async Task<IResult> CreateAsync(
        SaleOrderInput input, AppDbContext db, NumberSequences numbers, ICurrentUser me, ClaimsPrincipal user, Ledger ledger)
    {
        var v = new Validator().Optional("note", input.Note, 1000);
        var today = BusinessTime.Today;
        if (input.DeliveryDate is null) v.Add("deliveryDate", "required");
        else if (input.DeliveryDate < today) v.Add("deliveryDate", "inPast");
        var lines = input.Lines ?? [];
        if (lines.Length == 0) v.Add("lines", "required");
        if (lines.Length > MaxLines) v.Add("lines", "tooMany");

        var customer = await db.Customers.FirstOrDefaultAsync(c => c.Id == input.CustomerId && c.IsActive);
        if (customer is null) v.Add("customerId", "required");

        // Everything the lines refer to, loaded in a few queries.
        var designIds = lines.Where(l => l.DesignId is not null).Select(l => l.DesignId!.Value).Distinct().ToArray();
        var designs = await db.Designs.Include(d => d.Items).Include(d => d.Materials).Include(d => d.Colors).AsSplitQuery()
            .Where(d => designIds.Contains(d.Id) && d.IsActive).ToDictionaryAsync(d => d.Id);
        var categoryItemIds = designs.Values.SelectMany(d => d.Items).Select(i => i.CategoryItemId).Distinct().ToArray();
        var categoryItems = await db.CategoryItems.Where(i => categoryItemIds.Contains(i.Id) && i.IsActive).ToDictionaryAsync(i => i.Id);
        var otherIds = lines.Where(l => l.OtherItemId is not null).Select(l => l.OtherItemId!.Value).Distinct().ToArray();
        var others = await db.OtherItems.Where(i => otherIds.Contains(i.Id) && i.IsActive).ToDictionaryAsync(i => i.Id);

        var order = new SaleOrder { Id = Guid.CreateVersion7(), Number = "", OrderDate = today, DeliveryDate = input.DeliveryDate ?? today, Note = Validator.Clean(input.Note) };
        var groupsWithSurcharge = new HashSet<int>();
        for (var i = 0; i < lines.Length; i++)
        {
            var l = lines[i];
            var field = $"lines[{i}]";
            if (l.Quantity is < 1 or > MaxQuantity) v.Add(field, "invalidQuantity");
            if (l.AgreedUnitPrice <= 0) v.Add(field, "invalidAmount");
            else v.Money(field, l.AgreedUnitPrice);

            var line = new SaleOrderLine
            {
                LineNo = i + 1,
                Group = l.Group,
                ItemName = "",
                Quantity = l.Quantity,
                AgreedUnitPrice = l.AgreedUnitPrice,
            };
            if (l.OtherItemId is not null && l.DesignId is null)
            {
                if (!others.TryGetValue(l.OtherItemId.Value, out var other)) { v.Add(field, "unknownItem"); continue; }
                line.OtherItemId = other.Id;
                line.ItemName = other.Name;
                line.ListUnitPrice = other.Price;
            }
            else if (l.DesignId is not null && l.OtherItemId is null && designs.TryGetValue(l.DesignId.Value, out var design)
                && design.Items.FirstOrDefault(x => x.Id == l.DesignItemId) is { } designItem
                && categoryItems.TryGetValue(designItem.CategoryItemId, out var categoryItem))
            {
                var material = design.Materials.FirstOrDefault(m => m.Id == l.MaterialId);
                var color = design.Colors.FirstOrDefault(c => c.Id == l.ColorId);
                if (l.MaterialId is not null && material is null) { v.Add(field, "unknownItem"); continue; }
                if (l.ColorId is not null && color is null) { v.Add(field, "unknownItem"); continue; }
                line.DesignId = design.Id;
                line.DesignCode = design.Code;
                line.DesignName = design.Name;
                line.CategoryItemId = categoryItem.Id;
                line.ItemName = categoryItem.Name;
                line.MaterialName = material?.Name;
                line.ColorName = color?.Name;
                line.ColorHex = color?.Hex;
                // The material's extra charge is counted once per design chosen, on its first item.
                line.ListUnitPrice = designItem.Price + (material is not null && groupsWithSurcharge.Add(l.Group) ? material.Surcharge : 0);
            }
            else
            {
                v.Add(field, "unknownItem");
                continue;
            }
            order.Lines.Add(line);
        }
        order.Total = order.Lines.Sum(l => l.AgreedUnitPrice * l.Quantity);

        var advance = input.Advance is { Amount: > 0 } a ? a : null;
        if (advance is not null)
        {
            var av = CheckMoney(new Validator(), advance, noteRequired: false);
            if (v.IsValid && av.IsValid && advance.Amount > order.Total) av.Add("amount", "moreThanBalance");
            if (!av.IsValid) return av.Problem();
        }
        if (!v.IsValid) return v.Problem();

        var userId = me.Id!.Value;
        order.Number = await numbers.NextAsync(NumberSequences.SaleOrder);
        order.CustomerId = customer!.Id;
        order.SalesmanId = userId;
        order.BranchId = await db.Users.Where(u => u.Id == userId).Select(u => u.BranchId).SingleAsync();
        if (advance is not null)
        {
            var payment = NewEntry(await numbers.NextAsync(NumberSequences.Receipt), order, PaymentKind.Payment, advance, userId);
            order.Payments.Add(payment);
            db.SalePayments.Add(payment); // a new entry, even though its id is already set
            await ledger.PostCustomerMoneyAsync(payment, order, delivered: false);
        }
        db.SaleOrders.Add(order);

        return await db.SaveOrConflictAsync()
            ?? Results.Created($"/api/sale-orders/{order.Number}", await ToDtoAsync(db, order, SeesPrices(user)));
    }

    private static async Task<IResult> TakePaymentAsync(
        string number, MoneyInput input, AppDbContext db, NumberSequences numbers, ICurrentUser me, ClaimsPrincipal user, Ledger ledger)
    {
        var order = await FindAsync(db, number, user, me);
        if (order is null) return Results.NotFound();
        if (order.Status == SaleOrderStatus.Cancelled) return Results.Conflict(new { error = "orderCancelled" });

        var v = CheckMoney(new Validator(), input, noteRequired: false);
        if (v.IsValid && input.Amount > order.Total - PaidOf(order.Payments)) v.Add("amount", "moreThanBalance");
        if (!v.IsValid) return v.Problem();

        var payment = NewEntry(await numbers.NextAsync(NumberSequences.Receipt), order, PaymentKind.Payment, input, me.Id!.Value);
        order.Payments.Add(payment);
        db.SalePayments.Add(payment); // a new entry, even though its id is already set
        await ledger.PostCustomerMoneyAsync(payment, order, IsDelivered(order));
        order.UpdatedAt = DateTimeOffset.UtcNow;
        // A delivered order is closed once it is fully paid.
        if (order.Status == SaleOrderStatus.Delivered && PaidOf(order.Payments) >= order.Total) order.Status = SaleOrderStatus.Closed;
        await Commissions.EarnIfCompletedAsync(db, ledger, order);
        return await db.SaveOrConflictAsync() ?? Results.Ok(await ToDtoAsync(db, order, SeesPrices(user)));
    }

    /// <summary>Gives money back to the customer (for example after a cancellation). The reason is required.</summary>
    private static async Task<IResult> RefundAsync(
        string number, MoneyInput input, AppDbContext db, NumberSequences numbers, ICurrentUser me, ClaimsPrincipal user, Ledger ledger)
    {
        var order = await FindAsync(db, number, user, me);
        if (order is null) return Results.NotFound();

        var v = CheckMoney(new Validator(), input, noteRequired: true);
        if (v.IsValid && input.Amount > PaidOf(order.Payments)) v.Add("amount", "moreThanPaid");
        if (!v.IsValid) return v.Problem();

        var refund = NewEntry(await numbers.NextAsync(NumberSequences.Receipt), order, PaymentKind.Refund, input, me.Id!.Value);
        order.Payments.Add(refund);
        db.SalePayments.Add(refund); // a new entry, even though its id is already set
        await ledger.PostCustomerMoneyAsync(refund, order, IsDelivered(order));
        order.UpdatedAt = DateTimeOffset.UtcNow;
        return await db.SaveOrConflictAsync() ?? Results.Ok(await ToDtoAsync(db, order, SeesPrices(user)));
    }

    /// <summary>Undoes a payment or refund entered by mistake, with a new entry the other way. The original stays.</summary>
    private static async Task<IResult> ReverseAsync(
        string number, Guid paymentId, ReverseInput input, AppDbContext db, NumberSequences numbers, ICurrentUser me, ClaimsPrincipal user, Ledger ledger)
    {
        var order = await FindAsync(db, number, user, me);
        var original = order?.Payments.FirstOrDefault(p => p.Id == paymentId);
        if (order is null || original is null) return Results.NotFound();

        var v = new Validator().Required("reason", input.Reason, 500);
        if (!v.IsValid) return v.Problem();
        if (original.Kind == PaymentKind.Reversal || order.Payments.Any(p => p.ReversesPaymentId == original.Id))
            return Results.Conflict(new { error = "alreadyReversed" });
        // Undoing a payment that was already refunded would leave the customer owed money twice.
        if (PaidOf(order.Payments) - original.Direction * original.Amount < 0)
            return Results.Conflict(new { error = "reverseRefundFirst" });

        var reversal = new SalePayment
        {
            Id = Guid.CreateVersion7(),
            Number = await numbers.NextAsync(NumberSequences.Receipt),
            SaleOrderId = order.Id,
            Kind = PaymentKind.Reversal,
            Method = original.Method,
            Amount = original.Amount,
            Direction = -original.Direction,
            TakenById = me.Id!.Value,
            Note = input.Reason!.Trim(),
            ReversesPaymentId = original.Id,
        };
        order.Payments.Add(reversal);
        db.SalePayments.Add(reversal); // a new entry, even though its id is already set
        await ledger.PostCustomerMoneyAsync(reversal, order, IsDelivered(order));
        order.UpdatedAt = DateTimeOffset.UtcNow;
        return await db.SaveOrConflictAsync() ?? Results.Ok(await ToDtoAsync(db, order, SeesPrices(user)));
    }

    /// <summary>Cancels an order that hasn't been delivered. Money already taken is given back with a refund.</summary>
    private static async Task<IResult> CancelAsync(
        string number, CancelInput input, AppDbContext db, ICurrentUser me, ClaimsPrincipal user)
    {
        var order = await FindAsync(db, number, user, me);
        if (order is null) return Results.NotFound();
        var v = new Validator().Required("reason", input.Reason, 500);
        if (!v.IsValid) return v.Problem();
        if (order.Status is SaleOrderStatus.Delivered or SaleOrderStatus.Closed or SaleOrderStatus.Cancelled)
            return Results.Conflict(new { error = "cannotCancel" });
        // Factory orders are cancelled first, so nothing is left ordered for a cancelled sale.
        var lineIds = order.Lines.Select(l => l.Id).ToArray();
        if (await db.PurchaseOrderLines.AnyAsync(l => l.IsActive && lineIds.Contains(l.SaleOrderLineId)))
            return Results.Conflict(new { error = "cancelFactoryOrdersFirst" });

        db.Entry(order).Property(o => o.Version).OriginalValue = input.Version;
        order.Status = SaleOrderStatus.Cancelled;
        order.CancelReason = input.Reason!.Trim();
        order.CancelledAt = DateTimeOffset.UtcNow;
        order.CancelledById = me.Id;
        order.UpdatedAt = DateTimeOffset.UtcNow;
        return await db.SaveOrConflictAsync() ?? Results.Ok(await ToDtoAsync(db, order, SeesPrices(user)));
    }
}
