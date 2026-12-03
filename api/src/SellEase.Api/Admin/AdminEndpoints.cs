using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SellEase.Api.Auth;
using SellEase.Api.Common;
using SellEase.Api.Data;
using SellEase.Api.Domain;

namespace SellEase.Api.Admin;

public static partial class AdminEndpoints
{
    /// <summary>A sign-in. <c>StaffId</c> is the Staff record it belongs to; null for a login with no staff record.</summary>
    public sealed record UserDto(Guid Id, string UserName, string FullName, string Role, bool IsActive, Guid? StaffId = null);
    public sealed record CreateUserRequest(string UserName, string FullName, string Role, string Password);
    public sealed record UpdateUserRequest(string? UserName, string? FullName);
    public sealed record SetActiveRequest(bool IsActive);
    public sealed record SetRoleRequest(string Role);
    public sealed record ResetPasswordRequest(string Password);
    public sealed record SettingsDto(string BusinessName, string CurrencyCode, string CurrencySymbol, string TimeZone,
        string? Address = null, string? Phone = null, string? InvoiceFooter = null);
    /// <summary>One audit row. <c>Label</c> is a readable name for the record (e.g. "CU-000012 Ahmed Raza"), when known.</summary>
    public sealed record AuditDto(Guid Id, DateTimeOffset At, string? UserName, string Action, string EntityType, string EntityId, string? Label, string? Changes);

    public static void MapAdminEndpoints(this IEndpointRouteBuilder app)
    {
        MapUsers(app.MapGroup("/api/admin/users").RequireAuthorization(Permissions.UsersManage));
        MapSettings(app);

        app.MapGet("/api/admin/audit", ListAuditAsync).RequireAuthorization(Permissions.AuditView);
    }

    /// <summary>
    /// Newest first. <paramref name="before"/> pages backwards ("show older"); <paramref name="entityType"/>
    /// limits the list to one kind of record (a design's options and photos count as the design).
    /// </summary>
    private static async Task<List<AuditDto>> ListAuditAsync(
        AppDbContext db, int? take, DateTimeOffset? before, string? entityType, string? userName)
    {
        var query = db.AuditEntries.AsNoTracking();
        if (before is not null) query = query.Where(a => a.At < before);
        if (!string.IsNullOrWhiteSpace(entityType))
        {
            string[] types = entityType switch
            {
                nameof(Design) => [nameof(Design), nameof(DesignMaterial), nameof(DesignColor), nameof(DesignItem), nameof(DesignAccessory), nameof(DesignPhoto)],
                nameof(Category) => [nameof(Category), nameof(CategoryItem)],
                nameof(SaleOrder) => [nameof(SaleOrder), nameof(SaleOrderLine), nameof(SalePayment)],
                nameof(PurchaseOrder) => [nameof(PurchaseOrder), nameof(PurchaseOrderLine)],
                nameof(GoodsReceipt) => [nameof(GoodsReceipt), nameof(GoodsReceiptLine)],
                nameof(Delivery) => [nameof(Delivery), nameof(DeliveryWorker)],
                nameof(JournalEntry) => [nameof(JournalEntry), nameof(JournalLine)],
                _ => [entityType],
            };
            query = query.Where(a => types.Contains(a.EntityType));
        }
        if (!string.IsNullOrWhiteSpace(userName)) query = query.Where(a => a.UserName == userName.Trim());

        var rows = await query.OrderByDescending(a => a.At).ThenByDescending(a => a.Id)
            .Take(Math.Clamp(take ?? 100, 1, 500)).ToListAsync();
        var labels = await AuditLabelsAsync(db, rows);
        return rows.Select(a => new AuditDto(a.Id, a.At, a.UserName, a.Action, a.EntityType, a.EntityId,
            labels.GetValueOrDefault((a.EntityType, a.EntityId)), a.Changes)).ToList();
    }

    /// <summary>Readable names for the records in a page of audit rows, looked up in a few small queries.</summary>
    private static async Task<Dictionary<(string, string), string>> AuditLabelsAsync(AppDbContext db, List<AuditEntry> rows)
    {
        Guid[] IdsOf(params string[] types) => rows.Where(r => types.Contains(r.EntityType))
            .Select(r => Guid.TryParse(r.EntityId, out var g) ? g : Guid.Empty).Where(g => g != Guid.Empty).Distinct().ToArray();

        var labels = new Dictionary<(string, string), string>();
        void Add(string type, Guid id, string label) => labels[(type, id.ToString())] = label;

        var ids = IdsOf(nameof(Customer));
        foreach (var c in await db.Customers.Where(c => ids.Contains(c.Id)).Select(c => new { c.Id, c.Number, c.Name }).ToListAsync())
            Add(nameof(Customer), c.Id, $"{c.Number} {c.Name}");

        ids = IdsOf(nameof(Factory));
        foreach (var f in await db.Factories.Where(f => ids.Contains(f.Id)).Select(f => new { f.Id, f.Number, f.Name }).ToListAsync())
            Add(nameof(Factory), f.Id, $"{f.Number} {f.Name}");

        ids = IdsOf(nameof(Category));
        foreach (var c in await db.Categories.Where(c => ids.Contains(c.Id)).Select(c => new { c.Id, c.Name }).ToListAsync())
            Add(nameof(Category), c.Id, c.Name);

        // A category's items are named "Category · Item".
        ids = IdsOf(nameof(CategoryItem));
        var categoryItems = await db.CategoryItems.Where(i => ids.Contains(i.Id)).Select(i => new { i.Id, i.CategoryId, i.Name }).ToListAsync();
        var categoryIds = categoryItems.Select(i => i.CategoryId).Distinct().ToArray();
        var categoryNames = await db.Categories.Where(c => categoryIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name);
        foreach (var i in categoryItems) Add(nameof(CategoryItem), i.Id, $"{categoryNames.GetValueOrDefault(i.CategoryId, "?")} · {i.Name}");

        ids = IdsOf(nameof(OtherItem));
        foreach (var i in await db.OtherItems.Where(i => ids.Contains(i.Id)).Select(i => new { i.Id, i.Name }).ToListAsync())
            Add(nameof(OtherItem), i.Id, i.Name);

        // A Sale Order's lines and payments are named after the order: "SO-000145 · Bed king".
        ids = IdsOf(nameof(SaleOrderLine));
        var saleLines = await db.SaleOrderLines.Where(l => ids.Contains(l.Id)).Select(l => new { l.Id, l.SaleOrderId, l.ItemName }).ToListAsync();
        ids = IdsOf(nameof(SalePayment));
        var salePayments = await db.SalePayments.Where(p => ids.Contains(p.Id)).Select(p => new { p.Id, p.SaleOrderId, p.Number }).ToListAsync();
        var orderIds = IdsOf(nameof(SaleOrder)).Concat(saleLines.Select(l => l.SaleOrderId)).Concat(salePayments.Select(p => p.SaleOrderId)).Distinct().ToArray();
        var orderNumbers = await db.SaleOrders.Where(o => orderIds.Contains(o.Id)).ToDictionaryAsync(o => o.Id, o => o.Number);
        foreach (var (id, orderNumber) in orderNumbers) Add(nameof(SaleOrder), id, orderNumber);
        foreach (var l in saleLines) Add(nameof(SaleOrderLine), l.Id, $"{orderNumbers.GetValueOrDefault(l.SaleOrderId, "?")} · {l.ItemName}");
        foreach (var p in salePayments) Add(nameof(SalePayment), p.Id, $"{orderNumbers.GetValueOrDefault(p.SaleOrderId, "?")} · {p.Number}");

        // A factory order's lines are named "PO-000032 · Bed king".
        ids = IdsOf(nameof(PurchaseOrderLine));
        var poLines = await db.PurchaseOrderLines.Where(l => ids.Contains(l.Id))
            .Join(db.SaleOrderLines, l => l.SaleOrderLineId, s => s.Id, (l, s) => new { l.Id, l.PurchaseOrderId, s.ItemName }).ToListAsync();
        var poIds = IdsOf(nameof(PurchaseOrder)).Concat(poLines.Select(l => l.PurchaseOrderId)).Distinct().ToArray();
        var poNumbers = await db.PurchaseOrders.Where(p => poIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Number);
        foreach (var (id, poNumber) in poNumbers) Add(nameof(PurchaseOrder), id, poNumber);
        foreach (var l in poLines) Add(nameof(PurchaseOrderLine), l.Id, $"{poNumbers.GetValueOrDefault(l.PurchaseOrderId, "?")} · {l.ItemName}");

        ids = IdsOf(nameof(Worker));
        foreach (var w in await db.Workers.Where(w => ids.Contains(w.Id)).Select(w => new { w.Id, w.Number, w.Name }).ToListAsync())
            Add(nameof(Worker), w.Id, $"{w.Number} {w.Name}");

        // Receipts and deliveries by number; their lines and team members after them.
        ids = IdsOf(nameof(GoodsReceiptLine));
        var grLines = await db.GoodsReceiptLines.Where(l => ids.Contains(l.Id)).Select(l => new { l.Id, l.GoodsReceiptId }).ToListAsync();
        var grIds = IdsOf(nameof(GoodsReceipt)).Concat(grLines.Select(l => l.GoodsReceiptId)).Distinct().ToArray();
        var grNumbers = await db.GoodsReceipts.Where(g => grIds.Contains(g.Id)).ToDictionaryAsync(g => g.Id, g => g.Number);
        foreach (var (id, n) in grNumbers) Add(nameof(GoodsReceipt), id, n);
        foreach (var l in grLines) Add(nameof(GoodsReceiptLine), l.Id, grNumbers.GetValueOrDefault(l.GoodsReceiptId, "?"));

        ids = IdsOf(nameof(DeliveryWorker));
        var team = await db.Set<DeliveryWorker>().Where(t => ids.Contains(t.Id))
            .Join(db.Workers, t => t.WorkerId, w => w.Id, (t, w) => new { t.Id, t.DeliveryId, w.Name }).ToListAsync();
        var dlIds = IdsOf(nameof(Delivery)).Concat(team.Select(t => t.DeliveryId)).Distinct().ToArray();
        var dlNumbers = await db.Deliveries.Where(d => dlIds.Contains(d.Id)).ToDictionaryAsync(d => d.Id, d => d.Number);
        foreach (var (id, n) in dlNumbers) Add(nameof(Delivery), id, n);
        foreach (var t in team) Add(nameof(DeliveryWorker), t.Id, $"{dlNumbers.GetValueOrDefault(t.DeliveryId, "?")} · {t.Name}");

        // Money records by their numbers.
        ids = IdsOf(nameof(Expense));
        foreach (var x in await db.Expenses.Where(e => ids.Contains(e.Id)).Select(e => new { e.Id, e.Number, e.Description }).ToListAsync())
            Add(nameof(Expense), x.Id, $"{x.Number} {x.Description}");
        ids = IdsOf(nameof(FactoryPayment));
        foreach (var x in await db.FactoryPayments.Where(e => ids.Contains(e.Id)).Select(e => new { e.Id, e.Number }).ToListAsync())
            Add(nameof(FactoryPayment), x.Id, x.Number);
        ids = IdsOf(nameof(CommissionPayment));
        foreach (var x in await db.CommissionPayments.Where(e => ids.Contains(e.Id)).Select(e => new { e.Id, e.Number }).ToListAsync())
            Add(nameof(CommissionPayment), x.Id, x.Number);
        ids = IdsOf(nameof(SalesCommission));
        foreach (var x in await db.SalesCommissions.Where(e => ids.Contains(e.Id))
            .Join(db.SaleOrders, c => c.SaleOrderId, o => o.Id, (c, o) => new { c.Id, o.Number }).ToListAsync())
            Add(nameof(SalesCommission), x.Id, $"{x.Number} commission");
        ids = IdsOf(nameof(MoneyTransfer));
        foreach (var x in await db.MoneyTransfers.Where(e => ids.Contains(e.Id)).Select(e => new { e.Id, e.Number }).ToListAsync())
            Add(nameof(MoneyTransfer), x.Id, x.Number);
        ids = IdsOf(nameof(DayClosing));
        foreach (var x in await db.DayClosings.Where(e => ids.Contains(e.Id)).Select(e => new { e.Id, e.Date }).ToListAsync())
            Add(nameof(DayClosing), x.Id, $"Cash count {x.Date:yyyy-MM-dd}");
        ids = IdsOf(nameof(JournalLine));
        var jLines = await db.JournalLines.Where(l => ids.Contains(l.Id)).Select(l => new { l.Id, l.JournalEntryId }).ToListAsync();
        var jeIds = IdsOf(nameof(JournalEntry)).Concat(jLines.Select(l => l.JournalEntryId)).Distinct().ToArray();
        var jeNumbers = await db.JournalEntries.Where(e => jeIds.Contains(e.Id)).ToDictionaryAsync(e => e.Id, e => $"{e.Number} {e.Description}");
        foreach (var (id, n) in jeNumbers) Add(nameof(JournalEntry), id, n);
        foreach (var l in jLines) Add(nameof(JournalLine), l.Id, jeNumbers.GetValueOrDefault(l.JournalEntryId, "?"));

        ids = IdsOf(nameof(AppUser));
        foreach (var u in await db.Users.Where(u => ids.Contains(u.Id)).Select(u => new { u.Id, u.FullName, u.UserName }).ToListAsync())
            Add(nameof(AppUser), u.Id, $"{u.FullName} ({u.UserName})");

        // A design's options and photos are named after the design they belong to.
        var optionIds = IdsOf(nameof(DesignMaterial), nameof(DesignColor), nameof(DesignAccessory));
        var options = (await db.Set<DesignMaterial>().Where(o => optionIds.Contains(o.Id)).Select(o => new { o.Id, o.DesignId, o.Name }).ToListAsync())
            .Concat(await db.Set<DesignColor>().Where(o => optionIds.Contains(o.Id)).Select(o => new { o.Id, o.DesignId, o.Name }).ToListAsync())
            .Concat(await db.Set<DesignAccessory>().Where(o => optionIds.Contains(o.Id)).Select(o => new { o.Id, o.DesignId, o.Name }).ToListAsync())
            .ToList();
        // A design's items take their name from the category item.
        var designItemIds = IdsOf(nameof(DesignItem));
        options.AddRange(await db.Set<DesignItem>().Where(o => designItemIds.Contains(o.Id))
            .Join(db.CategoryItems, o => o.CategoryItemId, ci => ci.Id, (o, ci) => new { o.Id, o.DesignId, ci.Name }).ToListAsync());
        var photoIds = IdsOf(nameof(DesignPhoto));
        var photos = await db.Set<DesignPhoto>().Where(p => photoIds.Contains(p.Id)).Select(p => new { p.Id, p.DesignId }).ToListAsync();

        var designIds = IdsOf(nameof(Design)).Concat(options.Select(o => o.DesignId)).Concat(photos.Select(p => p.DesignId)).Distinct().ToArray();
        var designs = await db.Designs.Where(d => designIds.Contains(d.Id)).ToDictionaryAsync(d => d.Id, d => $"{d.Code} {d.Name}");
        foreach (var (id, label) in designs) Add(nameof(Design), id, label);
        foreach (var r in rows.Where(r => r.EntityType is nameof(DesignMaterial) or nameof(DesignColor) or nameof(DesignAccessory) or nameof(DesignItem)))
        {
            var option = options.FirstOrDefault(o => o.Id.ToString() == r.EntityId);
            if (option is not null) labels[(r.EntityType, r.EntityId)] = $"{designs.GetValueOrDefault(option.DesignId, "?")} · {option.Name}";
        }
        foreach (var p in photos)
            Add(nameof(DesignPhoto), p.Id, designs.GetValueOrDefault(p.DesignId, "?"));

        return labels;
    }

    private static void MapUsers(RouteGroupBuilder users)
    {
        users.MapGet("/", async (AppDbContext db) =>
        {
            var roleOf = await (from ur in db.UserRoles
                                join r in db.Roles on ur.RoleId equals r.Id
                                select new { ur.UserId, r.Name }).ToDictionaryAsync(x => x.UserId, x => x.Name!);
            var list = await db.Users.OrderBy(u => u.FullName).ToListAsync();
            var staffOf = await db.Workers.Where(w => w.UserId != null).ToDictionaryAsync(w => w.UserId!.Value, w => w.Id);
            return list.Select(u => new UserDto(u.Id, u.UserName!, u.FullName, roleOf.GetValueOrDefault(u.Id, ""), u.IsActive,
                staffOf.TryGetValue(u.Id, out var staffId) ? staffId : null));
        });

        users.MapPost("/", async (CreateUserRequest req, AppDbContext db, UserManager<AppUser> userManager, AuditLog audit) =>
        {
            var errors = new Dictionary<string, string[]>();
            if (string.IsNullOrWhiteSpace(req.FullName)) errors["fullName"] = ["required"];
            if (!Roles.All.Contains(req.Role)) errors["role"] = ["unknownRole"];
            if (errors.Count > 0) return Results.ValidationProblem(errors);

            var branch = await db.Branches.OrderBy(b => b.Code).FirstAsync();
            var user = new AppUser
            {
                UserName = UserNames.Normalize(req.UserName ?? ""),
                FullName = req.FullName.Trim(),
                BranchId = branch.Id,
            };
            var created = await userManager.CreateAsync(user, req.Password ?? "");
            if (!created.Succeeded) return IdentityProblem(created);

            await userManager.AddToRoleAsync(user, req.Role);
            audit.Record("RoleAssigned", nameof(AppUser), user.Id.ToString(), new { role = req.Role });
            await db.SaveChangesAsync();

            return Results.Created($"/api/admin/users/{user.Id}",
                new UserDto(user.Id, user.UserName, user.FullName, req.Role, user.IsActive));
        });

        // Changes a person's name and the username (or phone number) they sign in with.
        users.MapPut("/{id:guid}", async (Guid id, UpdateUserRequest req, AppDbContext db, UserManager<AppUser> userManager, AuditLog audit) =>
        {
            var errors = new Dictionary<string, string[]>();
            if (string.IsNullOrWhiteSpace(req.FullName)) errors["fullName"] = ["required"];
            else if (req.FullName.Trim().Length > 200) errors["fullName"] = ["tooLong"];
            if (errors.Count > 0) return Results.ValidationProblem(errors);
            var user = await userManager.FindByIdAsync(id.ToString());
            if (user is null) return Results.NotFound();

            var oldName = user.UserName;
            user.FullName = req.FullName!.Trim();
            var renamed = await userManager.SetUserNameAsync(user, UserNames.Normalize(req.UserName ?? ""));
            if (!renamed.Succeeded) return IdentityProblem(renamed);
            if (oldName != user.UserName) audit.Record("UserNameChanged", nameof(AppUser), user.Id.ToString(), new { from = oldName, to = user.UserName });
            await db.SaveChangesAsync();

            var role = (await userManager.GetRolesAsync(user)).FirstOrDefault() ?? "";
            return Results.Ok(new UserDto(user.Id, user.UserName!, user.FullName, role, user.IsActive));
        });

        users.MapPut("/{id:guid}/active", async (Guid id, SetActiveRequest req, ICurrentUser me, UserManager<AppUser> userManager) =>
        {
            if (id == me.Id) return Results.ValidationProblem(new Dictionary<string, string[]> { ["isActive"] = ["cannotChangeSelf"] });
            var user = await userManager.FindByIdAsync(id.ToString());
            if (user is null) return Results.NotFound();

            user.IsActive = req.IsActive;
            await userManager.UpdateAsync(user);
            // Signs the person out everywhere if they were deactivated.
            await userManager.UpdateSecurityStampAsync(user);
            return Results.NoContent();
        });

        users.MapPut("/{id:guid}/role", async (Guid id, SetRoleRequest req, ICurrentUser me, AppDbContext db,
            UserManager<AppUser> userManager, AuditLog audit) =>
        {
            if (!Roles.All.Contains(req.Role)) return Results.ValidationProblem(new Dictionary<string, string[]> { ["role"] = ["unknownRole"] });
            if (id == me.Id) return Results.ValidationProblem(new Dictionary<string, string[]> { ["role"] = ["cannotChangeSelf"] });
            var user = await userManager.FindByIdAsync(id.ToString());
            if (user is null) return Results.NotFound();

            var current = await userManager.GetRolesAsync(user);
            await userManager.RemoveFromRolesAsync(user, current);
            await userManager.AddToRoleAsync(user, req.Role);
            await userManager.UpdateSecurityStampAsync(user);
            audit.Record("RoleChanged", nameof(AppUser), user.Id.ToString(), new { from = current.FirstOrDefault(), to = req.Role });
            await db.SaveChangesAsync();
            return Results.NoContent();
        });

        users.MapPost("/{id:guid}/password", async (Guid id, ResetPasswordRequest req, AppDbContext db,
            UserManager<AppUser> userManager, AuditLog audit) =>
        {
            var user = await userManager.FindByIdAsync(id.ToString());
            if (user is null) return Results.NotFound();

            var token = await userManager.GeneratePasswordResetTokenAsync(user);
            var reset = await userManager.ResetPasswordAsync(user, token, req.Password ?? "");
            if (!reset.Succeeded) return IdentityProblem(reset);

            await userManager.SetLockoutEndDateAsync(user, null);
            audit.Record("PasswordReset", nameof(AppUser), user.Id.ToString());
            await db.SaveChangesAsync();
            return Results.NoContent();
        });
    }

    private static SettingsDto ToDto(BusinessSettings s) =>
        new(s.BusinessName, s.CurrencyCode, s.CurrencySymbol, s.TimeZone, s.Address, s.Phone, s.InvoiceFooter);

    private static void MapSettings(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/settings", async (AppDbContext db) =>
        {
            var s = await db.Settings.SingleAsync();
            return ToDto(s);
        }).RequireAuthorization();

        // Only the business name, for the sign-in page before anyone is signed in.
        app.MapGet("/api/business-name", async (AppDbContext db) =>
            Results.Ok(new { businessName = await db.Settings.Select(s => s.BusinessName).SingleAsync() })).AllowAnonymous();

        app.MapPut("/api/settings", async (SettingsDto req, AppDbContext db) =>
        {
            var errors = new Dictionary<string, string[]>();
            if (string.IsNullOrWhiteSpace(req.BusinessName)) errors["businessName"] = ["required"];
            if (!CurrencyCode().IsMatch(req.CurrencyCode ?? "")) errors["currencyCode"] = ["invalid"];
            if (string.IsNullOrWhiteSpace(req.CurrencySymbol) || req.CurrencySymbol.Trim().Length > 10) errors["currencySymbol"] = ["invalid"];
            if (req.Address?.Trim().Length > 300) errors["address"] = ["tooLong"];
            if (req.Phone?.Trim().Length > 60) errors["phone"] = ["tooLong"];
            if (req.InvoiceFooter?.Trim().Length > 500) errors["invoiceFooter"] = ["tooLong"];
            if (errors.Count > 0) return Results.ValidationProblem(errors);

            var s = await db.Settings.SingleAsync();
            s.Address = Common.Validator.Clean(req.Address);
            s.Phone = Common.Validator.Clean(req.Phone);
            s.InvoiceFooter = Common.Validator.Clean(req.InvoiceFooter);
            s.BusinessName = req.BusinessName.Trim();
            s.CurrencyCode = req.CurrencyCode!;
            s.CurrencySymbol = req.CurrencySymbol.Trim();
            // The time zone stays Asia/Karachi for now; it is not editable.
            await db.SaveChangesAsync();
            return Results.Ok(ToDto(s));
        }).RequireAuthorization(Permissions.SettingsManage);
    }

    private static IResult IdentityProblem(IdentityResult result) =>
        Results.ValidationProblem(result.Errors
            .GroupBy(e => e.Code.Contains("Password") ? "password" : e.Code.Contains("UserName") ? "userName" : "general")
            .ToDictionary(g => g.Key, g => g.Select(e => e.Code).ToArray()));

    [GeneratedRegex("^[A-Z]{3}$")]
    private static partial Regex CurrencyCode();
}
