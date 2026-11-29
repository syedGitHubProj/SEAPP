using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SellEase.Api.Auth;
using SellEase.Api.Common;
using SellEase.Api.Data;
using SellEase.Api.Domain;
using SellEase.Api.Finance;

namespace SellEase.Api.Records;

/// <summary>
/// Staff (shown as "Staff" on screen; the API keeps the older name "workers"): everyone who works at the
/// showroom. Loaders and drivers don't sign in; a salesman's or manager's record can be linked to their
/// app login. Manager and Admin keep the list, including salaries and each salesman's commission
/// percentage, and pay commission owed. Staff are switched off, never deleted.
/// </summary>
public static class WorkerEndpoints
{
    public sealed record WorkerDto(
        Guid Id, string Number, string Name, string Phone, string? Address, string Role,
        decimal? MonthlySalary, DateOnly? JoinedOn, bool IsActive, uint Version,
        Guid? UserId = null, string? UserName = null, decimal? CommissionPercent = null, decimal CommissionOwed = 0);

    public sealed record WorkerInput(
        string? Name, string? Phone, string? Address, string? Role, decimal? MonthlySalary, DateOnly? JoinedOn,
        bool IsActive = true, uint Version = 0, Guid? UserId = null, decimal? CommissionPercent = null);

    public sealed record LoginDto(Guid Id, string UserName, string FullName, string Role, Guid? StaffId);

    public sealed record CommissionRow(string SaleOrderNumber, DateOnly EarnedOn, decimal BaseAmount, decimal Percent, decimal Amount);
    public sealed record CommissionPaymentDto(Guid Id, string Number, DateOnly Date, decimal Amount, string Method, string? Note, string PaidBy, bool IsReversed, string? ReversedReason);
    public sealed record CommissionDto(decimal Earned, decimal Paid, decimal Owed, CommissionRow[] Orders, CommissionPaymentDto[] Payments);
    public sealed record CommissionPaymentInput(decimal Amount, string? Method, string? Note);
    public sealed record ReasonInput(string? Reason);

    private static string Camel(Enum value) => JsonNamingPolicy.CamelCase.ConvertName(value.ToString());

    public static WorkerDto ToDto(Worker w) =>
        new(w.Id, w.Number, w.Name, w.Phone, w.Address, w.Role, w.MonthlySalary, w.JoinedOn, w.IsActive, w.Version, w.UserId, null, w.CommissionPercent);

    /// <summary>Commission still owed per staff member, from the books.</summary>
    private static async Task<Dictionary<Guid, decimal>> OwedAsync(AppDbContext db)
    {
        var payable = await db.Accounts.Where(a => a.SystemKey == Accounts.CommissionPayable).Select(a => a.Id).SingleAsync();
        return await db.JournalLines.Where(l => l.AccountId == payable && l.WorkerId != null)
            .GroupBy(l => l.WorkerId!.Value).Select(g => new { g.Key, Owed = g.Sum(l => l.Credit - l.Debit) })
            .ToDictionaryAsync(x => x.Key, x => x.Owed);
    }

    private static async Task<List<WorkerDto>> ToDtosAsync(AppDbContext db, List<Worker> list)
    {
        var userIds = list.Where(w => w.UserId is not null).Select(w => w.UserId!.Value).ToArray();
        var users = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.UserName!);
        var owed = await OwedAsync(db);
        return list.Select(w => ToDto(w) with
        {
            UserName = w.UserId is { } u ? users.GetValueOrDefault(u) : null,
            CommissionOwed = owed.GetValueOrDefault(w.Id),
        }).ToList();
    }

    public static void MapWorkerEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/workers").RequireAuthorization(Permissions.OperationsManage);

        group.MapGet("/", async (AppDbContext db, bool? includeInactive) =>
        {
            var query = db.Workers.AsNoTracking();
            if (includeInactive != true) query = query.Where(w => w.IsActive);
            return await ToDtosAsync(db, await query.OrderBy(w => w.Name).ToListAsync());
        });

        // App logins a staff record can be linked to (Managers can't open Users & Roles).
        group.MapGet("/logins", async (AppDbContext db) =>
        {
            var roleOf = await (from ur in db.UserRoles join r in db.Roles on ur.RoleId equals r.Id select new { ur.UserId, r.Name })
                .ToDictionaryAsync(x => x.UserId, x => x.Name!);
            var linked = await db.Workers.Where(w => w.UserId != null).ToDictionaryAsync(w => w.UserId!.Value, w => w.Id);
            var users = await db.Users.AsNoTracking().Where(u => u.IsActive).OrderBy(u => u.FullName).ToListAsync();
            return users.Select(u => new LoginDto(u.Id, u.UserName!, u.FullName, roleOf.GetValueOrDefault(u.Id, ""), linked.TryGetValue(u.Id, out var s) ? s : null));
        });

        group.MapPost("/", async (WorkerInput input, AppDbContext db, NumberSequences numbers) =>
        {
            if (await ValidateAsync(db, input, null) is { IsValid: false } v) return v.Problem();
            var worker = new Worker { Number = await numbers.NextAsync(NumberSequences.Worker), Name = "", Phone = "", Role = "" };
            Apply(worker, input);
            db.Workers.Add(worker);
            return await db.SaveOrConflictAsync() ?? Results.Created($"/api/workers/{worker.Id}", (await ToDtosAsync(db, [worker]))[0]);
        });

        group.MapPut("/{id:guid}", async (Guid id, WorkerInput input, AppDbContext db) =>
        {
            if (await ValidateAsync(db, input, id) is { IsValid: false } v) return v.Problem();
            var worker = await db.Workers.FindAsync(id);
            if (worker is null) return Results.NotFound();
            db.ExpectVersion(worker, input.Version);
            Apply(worker, input);
            worker.IsActive = input.IsActive;
            return await db.SaveOrConflictAsync() ?? Results.Ok((await ToDtosAsync(db, [worker]))[0]);
        });

        group.MapGet("/{id:guid}/commission", CommissionAsync);
        group.MapPost("/{id:guid}/commission-payments", PayCommissionAsync);
        group.MapPost("/commission-payments/{paymentId:guid}/reverse", ReverseCommissionPaymentAsync);
    }

    private static async Task<Validator> ValidateAsync(AppDbContext db, WorkerInput input, Guid? id)
    {
        var v = new Validator()
            .Required("name", input.Name, 200)
            .Phone("phone", input.Phone)
            .Optional("address", input.Address, 500)
            .Required("role", input.Role, 50);
        if (input.MonthlySalary is { } salary) v.Money("monthlySalary", salary);
        if (input.CommissionPercent is { } pct && (pct < 0 || pct > 100 || pct != Math.Round(pct, 2))) v.Add("commissionPercent", "invalidPercent");
        if (input.UserId is { } userId)
        {
            if (!await db.Users.AnyAsync(u => u.Id == userId)) v.Add("userId", "required");
            else if (await db.Workers.AnyAsync(w => w.UserId == userId && w.Id != id)) v.Add("userId", "alreadyLinked");
        }
        return v;
    }

    private static void Apply(Worker w, WorkerInput input)
    {
        w.Name = input.Name!.Trim();
        w.Phone = input.Phone!.Trim();
        w.Address = Validator.Clean(input.Address);
        w.Role = input.Role!.Trim();
        w.MonthlySalary = input.MonthlySalary;
        w.JoinedOn = input.JoinedOn;
        w.UserId = input.UserId;
        w.CommissionPercent = input.CommissionPercent;
    }

    // ── Commission ─────────────────────────────────────────────────────────

    private static async Task<IResult> CommissionAsync(Guid id, AppDbContext db)
    {
        if (!await db.Workers.AnyAsync(w => w.Id == id)) return Results.NotFound();
        var earned = (await db.SalesCommissions.AsNoTracking().Where(c => c.WorkerId == id)
            .Join(db.SaleOrders, c => c.SaleOrderId, o => o.Id, (c, o) => new { o.Number, c.EarnedOn, c.BaseAmount, c.Percent, c.Amount, c.CreatedAt })
            .OrderByDescending(c => c.CreatedAt).ToListAsync())
            .Select(c => new CommissionRow(c.Number, c.EarnedOn, c.BaseAmount, c.Percent, c.Amount)).ToList();
        var payments = await db.CommissionPayments.AsNoTracking().Where(p => p.WorkerId == id).OrderByDescending(p => p.CreatedAt).ToListAsync();
        var userIds = payments.Select(p => p.PaidById).Distinct().ToArray();
        var users = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);
        var paid = payments.Where(p => p.ReversedAt is null).Sum(p => p.Amount);
        var total = earned.Sum(e => e.Amount);
        return Results.Ok(new CommissionDto(total, paid, total - paid, earned.ToArray(),
            payments.Select(p => new CommissionPaymentDto(p.Id, p.Number, p.Date, p.Amount, Camel(p.Method), p.Note,
                users.GetValueOrDefault(p.PaidById, "?"), p.ReversedAt is not null, p.ReversedReason)).ToArray()));
    }

    /// <summary>Pays commission owed (cash or bank), never more than is owed.</summary>
    private static async Task<IResult> PayCommissionAsync(Guid id, CommissionPaymentInput input, AppDbContext db, NumberSequences numbers, Ledger ledger, ICurrentUser me)
    {
        var worker = await db.Workers.FindAsync(id);
        if (worker is null) return Results.NotFound();
        var v = new Validator().Optional("note", input.Note, 500);
        if (input.Amount <= 0) v.Add("amount", "invalidAmount");
        else v.Money("amount", input.Amount);
        var method = Enum.TryParse<PaymentMethod>(input.Method, ignoreCase: true, out var m) && !int.TryParse(input.Method, out _) && m != PaymentMethod.Card ? m : (PaymentMethod?)null;
        if (method is null) v.Add("method", "required");
        if (v.IsValid && input.Amount > (await OwedAsync(db)).GetValueOrDefault(id)) v.Add("amount", "moreThanOwed");
        if (!v.IsValid) return v.Problem();

        var payment = new CommissionPayment
        {
            Id = Guid.CreateVersion7(),
            Number = await numbers.NextAsync(NumberSequences.CommissionPayment),
            WorkerId = id,
            Date = BusinessTime.Today,
            Amount = input.Amount,
            Method = method!.Value,
            Note = Validator.Clean(input.Note),
            PaidById = me.Id!.Value,
        };
        var entry = new Ledger.Entry(nameof(CommissionPayment), payment.Id, $"{payment.Number} commission paid to {worker.Name}")
            .Debit(await ledger.IdOfAsync(Accounts.CommissionPayable), payment.Amount, workerId: id)
            .Credit(await ledger.IdOfAsync(Ledger.KeyOf(payment.Method)), payment.Amount);
        await ledger.PostAsync(entry);
        db.CommissionPayments.Add(payment);
        return await db.SaveOrConflictAsync() ?? Results.Created($"/api/workers/{id}/commission", new { payment.Id, payment.Number });
    }

    private static async Task<IResult> ReverseCommissionPaymentAsync(Guid paymentId, ReasonInput input, AppDbContext db, Ledger ledger)
    {
        var payment = await db.CommissionPayments.FindAsync(paymentId);
        if (payment is null) return Results.NotFound();
        var v = new Validator().Required("reason", input.Reason, 500);
        if (!v.IsValid) return v.Problem();
        if (payment.ReversedAt is not null) return Results.Conflict(new { error = "alreadyReversed" });

        var original = await ledger.EntryForAsync(nameof(CommissionPayment), payment.Id)
            ?? throw new InvalidOperationException("The commission payment has no journal entry.");
        await ledger.PostAsync(Ledger.ReverseOf(original, "CommissionPaymentReversal", payment.Id, $"{payment.Number} reversed: {input.Reason!.Trim()}"));
        payment.ReversedAt = DateTimeOffset.UtcNow;
        payment.ReversedReason = input.Reason!.Trim();
        return await db.SaveOrConflictAsync() ?? Results.NoContent();
    }
}
