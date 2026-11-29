using System.Text.Json;
using Microsoft.AspNetCore.Identity;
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
        Guid? UserId = null, string? UserName = null, decimal? CommissionPercent = null, decimal CommissionOwed = 0,
        bool LoginActive = false, decimal? CommissionFixed = null);

    /// <summary>
    /// <c>AppLogin</c>: null leaves their login as it is (what a Manager sends); false removes it (the
    /// login is switched off); true gives them one: the existing login <c>UserId</c>, or a new one with
    /// <c>UserName</c> and <c>Password</c>. For someone who already has a login, <c>UserName</c> and
    /// <c>Password</c> (optional) change it. Only Admin may change logins.
    /// </summary>
    public sealed record WorkerInput(
        string? Name, string? Phone, string? Address, string? Role, decimal? MonthlySalary, DateOnly? JoinedOn,
        bool IsActive = true, uint Version = 0, Guid? UserId = null, decimal? CommissionPercent = null,
        bool? AppLogin = null, string? UserName = null, string? Password = null, decimal? CommissionFixed = null);

    public sealed record StaffRoleDto(Guid Id, string Name, int SortOrder, bool IsActive, uint Version);
    public sealed record StaffRoleInput(string? Name, int SortOrder, bool IsActive = true, uint Version = 0);

    private static Validator CheckRole(StaffRoleInput input)
    {
        var v = new Validator().Required("name", input.Name, 50);
        // The app's own roles can't be job roles too.
        if (input.Name is not null && Roles.All.Contains(input.Name.Trim(), StringComparer.OrdinalIgnoreCase)) v.Add("name", "duplicate");
        return v;
    }

    public sealed record LoginDto(Guid Id, string UserName, string FullName, string Role, Guid? StaffId);

    /// <summary>One order's commission; payments settle the oldest first, so <c>Outstanding</c> is what is left on it.</summary>
    public sealed record CommissionRow(string SaleOrderNumber, DateOnly EarnedOn, decimal BaseAmount, decimal Percent, decimal Amount, decimal Outstanding = 0, bool IsFixed = false);
    /// <summary>Salary and/or commission paid together. Either amount may be zero, not both.</summary>
    public sealed record PayInput(DateOnly? Month, decimal Salary, decimal Commission, string? Method, string? Note);
    public sealed record CommissionPaymentDto(Guid Id, string Number, DateOnly Date, decimal Amount, string Method, string? Note, string PaidBy, bool IsReversed, string? ReversedReason);
    public sealed record CommissionDto(decimal Earned, decimal Paid, decimal Owed, CommissionRow[] Orders, CommissionPaymentDto[] Payments);
    public sealed record CommissionPaymentInput(decimal Amount, string? Method, string? Note);
    public sealed record ReasonInput(string? Reason);

    private static string Camel(Enum value) => JsonNamingPolicy.CamelCase.ConvertName(value.ToString());

    public static WorkerDto ToDto(Worker w) =>
        new(w.Id, w.Number, w.Name, w.Phone, w.Address, w.Role, w.MonthlySalary, w.JoinedOn, w.IsActive, w.Version, w.UserId, null, w.CommissionPercent, CommissionFixed: w.CommissionFixed);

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
        var users = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => new { u.UserName, u.IsActive });
        var owed = await OwedAsync(db);
        return list.Select(w => ToDto(w) with
        {
            UserName = w.UserId is { } u ? users.GetValueOrDefault(u)?.UserName : null,
            LoginActive = w.UserId is { } l && users.TryGetValue(l, out var login) && login.IsActive,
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

        // Job roles for staff without an app login (Loader, Driver…), kept by Manager and Admin.
        group.MapGet("/roles", async (AppDbContext db, bool? includeInactive) =>
            (await db.StaffRoles.AsNoTracking().Where(x => includeInactive == true || x.IsActive).OrderBy(x => x.SortOrder).ThenBy(x => x.Name).ToListAsync())
                .Select(x => new StaffRoleDto(x.Id, x.Name, x.SortOrder, x.IsActive, x.Version)));
        group.MapPost("/roles", async (StaffRoleInput input, AppDbContext db) =>
        {
            if (CheckRole(input) is { IsValid: false } v) return v.Problem();
            var role = new StaffRole { Name = input.Name!.Trim(), SortOrder = input.SortOrder };
            db.StaffRoles.Add(role);
            return await db.SaveOrConflictAsync() ?? Results.Created($"/api/workers/roles/{role.Id}", new StaffRoleDto(role.Id, role.Name, role.SortOrder, role.IsActive, role.Version));
        });
        group.MapPut("/roles/{id:guid}", async (Guid id, StaffRoleInput input, AppDbContext db) =>
        {
            if (CheckRole(input) is { IsValid: false } v) return v.Problem();
            var role = await db.StaffRoles.FindAsync(id);
            if (role is null) return Results.NotFound();
            db.ExpectVersion(role, input.Version);
            // Staff who have this role keep it under its new name.
            var newName = input.Name!.Trim();
            if (newName != role.Name)
                foreach (var w in await db.Workers.Where(w => w.Role == role.Name).ToListAsync()) w.Role = newName;
            role.Name = newName;
            role.SortOrder = input.SortOrder;
            role.IsActive = input.IsActive;
            return await db.SaveOrConflictAsync() ?? Results.Ok(new StaffRoleDto(role.Id, role.Name, role.SortOrder, role.IsActive, role.Version));
        });

        group.MapPost("/", SaveAsync);
        group.MapPut("/{id:guid}", SaveAsync);

        group.MapGet("/{id:guid}/commission", CommissionAsync);
        group.MapPost("/{id:guid}/commission-payments", PayCommissionAsync);
        group.MapPost("/{id:guid}/pay", PayAsync);
        group.MapPost("/commission-payments/{paymentId:guid}/reverse", ReverseCommissionPaymentAsync);
    }

    /// <summary>The roles staff can have; with an app login it is also their role in the app.</summary>
    public static readonly string[] StaffRoles = Roles.All;

    private static bool IsAdmin(System.Security.Claims.ClaimsPrincipal user) => Permissions.RolesWith(Permissions.UsersManage).Any(user.IsInRole);

    /// <summary>
    /// Adds (no id) or changes (id) a staff member, and their app login when an Admin asks for it:
    /// creates a new login, links an existing one, renames it, sets a new password, keeps its role and
    /// name in step with the staff record, or switches it off. All in one save.
    /// </summary>
    private static async Task<IResult> SaveAsync(
        Guid? id, WorkerInput input, AppDbContext db, NumberSequences numbers, UserManager<AppUser> userManager,
        System.Security.Claims.ClaimsPrincipal principal, ICurrentUser me, AuditLog audit)
    {
        Worker? worker = null;
        if (id is not null)
        {
            worker = await db.Workers.FindAsync(id.Value);
            if (worker is null) return Results.NotFound();
        }
        var admin = IsAdmin(principal);
        var current = worker?.UserId;
        var role = input.Role?.Trim();

        var v = new Validator()
            .Required("name", input.Name, 200)
            .Phone("phone", input.Phone)
            .Optional("address", input.Address, 500)
            .Required("role", input.Role, 50);
        if (input.MonthlySalary is { } salary) v.Money("monthlySalary", salary);
        if (input.CommissionPercent is { } pct && (pct < 0 || pct > 100 || pct != Math.Round(pct, 2))) v.Add("commissionPercent", "invalidPercent");
        if (input.CommissionFixed is { } fixedAmount) v.Money("commissionFixed", fixedAmount);
        // A percentage or a fixed amount per order, not both.
        if (input.CommissionPercent > 0 && input.CommissionFixed > 0) v.Add("commissionFixed", "commissionBoth");

        // What the login will be after this save.
        var wantsLogin = input.AppLogin ?? current is not null;
        var linkTo = input.AppLogin == true && input.UserId is { } existing && existing != current ? existing : (Guid?)null;
        var createNew = input.AppLogin == true && current is null && linkTo is null;

        // Only Admin changes logins, and a Manager can't change the role or switch off someone who has one.
        var loginChange = input.AppLogin is not null && (input.AppLogin != (current is not null) || linkTo is not null
            || !string.IsNullOrWhiteSpace(input.Password) || (input.UserName is not null && current is not null));
        if (!admin)
        {
            if (loginChange) v.Add("appLogin", "adminOnly");
            if (current is not null && worker!.Role != role) v.Add("role", "adminOnly");
            if (current is not null && worker!.IsActive != input.IsActive) v.Add("isActive", "adminOnly");
        }
        if (role is not null && role.Length > 0)
        {
            var appRole = StaffRoles.Contains(role);
            // A job role (Loader, Driver…) must be on the list; an older record may keep the role it has.
            if (!appRole && role != worker?.Role && !await db.StaffRoles.AnyAsync(x => x.Name == role && x.IsActive)) v.Add("role", "unknownRole");
            // Only Salesman, Manager and Admin can sign in to the app.
            if (wantsLogin && !appRole) v.Add("role", "noLoginForRole");
        }
        if (createNew)
        {
            if (string.IsNullOrWhiteSpace(input.UserName)) v.Add("userName", "required");
            if (string.IsNullOrWhiteSpace(input.Password)) v.Add("password", "required");
        }
        if (linkTo is not null)
        {
            if (!await db.Users.AnyAsync(u => u.Id == linkTo)) v.Add("userId", "required");
            else if (await db.Workers.AnyAsync(w => w.UserId == linkTo && w.Id != id)) v.Add("userId", "alreadyLinked");
        }
        // Your own login stays as it is here (role and access): change those in Users & Roles with another Admin.
        var touchesSelf = (current is not null && current == me.Id) || linkTo == me.Id;
        if (touchesSelf && (input.AppLogin == false || !input.IsActive || (worker is not null && worker.Role != role)))
            v.Add("appLogin", "cannotChangeSelf");
        if (!v.IsValid) return v.Problem();

        await using var tx = await db.Database.BeginTransactionAsync();
        if (worker is null)
        {
            worker = new Worker { Number = await numbers.NextAsync(NumberSequences.Worker), Name = "", Phone = "", Role = "" };
            db.Workers.Add(worker);
        }
        else db.ExpectVersion(worker, input.Version);

        worker.Name = input.Name!.Trim();
        worker.Phone = input.Phone!.Trim();
        worker.Address = Validator.Clean(input.Address);
        worker.Role = role!;
        worker.MonthlySalary = input.MonthlySalary;
        worker.JoinedOn = input.JoinedOn;
        worker.CommissionPercent = input.CommissionFixed > 0 ? null : input.CommissionPercent;
        worker.CommissionFixed = input.CommissionFixed > 0 ? input.CommissionFixed : null;
        worker.IsActive = input.IsActive;

        if (admin && input.AppLogin is not null)
        {
            AppUser? user;
            if (input.AppLogin == false)
            {
                // No app access any more: the login is switched off (kept for the records).
                if (current is { } old && await userManager.FindByIdAsync(old.ToString()) is { } gone)
                {
                    gone.IsActive = false;
                    await userManager.UpdateAsync(gone);
                    await userManager.UpdateSecurityStampAsync(gone);
                }
                worker.UserId = null;
                user = null;
            }
            else if (createNew)
            {
                // A login made earlier (e.g. under Users & Roles) that isn't on the Staff list is attached,
                // with the password typed here. One already on the list can't be used twice.
                var normalized = UserNames.Normalize(input.UserName!);
                user = await userManager.FindByNameAsync(normalized);
                if (user is not null)
                {
                    if (await db.Workers.AnyAsync(w => w.UserId == user.Id && w.Id != worker.Id))
                        return new Validator().Add("userName", "alreadyLinked").Problem();
                    if (user.Id == me.Id) return new Validator().Add("appLogin", "cannotChangeSelf").Problem();
                    var token = await userManager.GeneratePasswordResetTokenAsync(user);
                    var reset = await userManager.ResetPasswordAsync(user, token, input.Password!);
                    if (!reset.Succeeded) return IdentityProblem(reset);
                    audit.Record("PasswordReset", nameof(AppUser), user.Id.ToString());
                }
                else
                {
                    var branch = await db.Branches.OrderBy(b => b.Code).FirstAsync();
                    user = new AppUser { UserName = normalized, FullName = worker.Name, BranchId = branch.Id };
                    var created = await userManager.CreateAsync(user, input.Password!);
                    if (!created.Succeeded) return IdentityProblem(created);
                }
                worker.UserId = user.Id;
            }
            else
            {
                user = await userManager.FindByIdAsync((linkTo ?? current)!.Value.ToString());
                if (user is null) return Results.NotFound();
                worker.UserId = user.Id;
                if (current is not null && linkTo is null)
                {
                    if (!string.IsNullOrWhiteSpace(input.UserName) && UserNames.Normalize(input.UserName) != user.UserName)
                    {
                        var renamed = await userManager.SetUserNameAsync(user, UserNames.Normalize(input.UserName));
                        if (!renamed.Succeeded) return IdentityProblem(renamed);
                    }
                    if (!string.IsNullOrWhiteSpace(input.Password))
                    {
                        var token = await userManager.GeneratePasswordResetTokenAsync(user);
                        var reset = await userManager.ResetPasswordAsync(user, token, input.Password);
                        if (!reset.Succeeded) return IdentityProblem(reset);
                        audit.Record("PasswordReset", nameof(AppUser), user.Id.ToString());
                    }
                }
            }

            if (user is not null)
            {
                // The login follows the staff record: name, role, and switched on or off with them.
                user.FullName = worker.Name;
                if (user.Id != me.Id) user.IsActive = worker.IsActive;
                await userManager.UpdateAsync(user);
                var roles = await userManager.GetRolesAsync(user);
                if (user.Id != me.Id && !(roles.Count == 1 && roles[0] == worker.Role))
                {
                    await userManager.RemoveFromRolesAsync(user, roles);
                    await userManager.AddToRoleAsync(user, worker.Role);
                    await userManager.UpdateSecurityStampAsync(user);
                    audit.Record("RoleAssigned", nameof(AppUser), user.Id.ToString(), new { role = worker.Role });
                }
            }
        }
        else if (worker.UserId is { } linked && await userManager.FindByIdAsync(linked.ToString()) is { } keep && keep.FullName != worker.Name)
        {
            keep.FullName = worker.Name; // names stay in step even when a Manager edits
            await userManager.UpdateAsync(keep);
        }

        if (await db.SaveOrConflictAsync() is { } problem) return problem;
        await tx.CommitAsync();
        var dto = (await ToDtosAsync(db, [worker]))[0];
        return id is null ? Results.Created($"/api/workers/{worker.Id}", dto) : Results.Ok(dto);
    }

    private static IResult IdentityProblem(IdentityResult result) =>
        Results.ValidationProblem(result.Errors
            .GroupBy(e => e.Code.Contains("Password") ? "password" : e.Code.Contains("UserName") ? "userName" : "general")
            .ToDictionary(g => g.Key, g => g.Select(e => e.Code).ToArray()));

    // ── Commission ─────────────────────────────────────────────────────────

    private static async Task<IResult> CommissionAsync(Guid id, AppDbContext db)
    {
        if (!await db.Workers.AnyAsync(w => w.Id == id)) return Results.NotFound();
        var oldestFirst = await db.SalesCommissions.AsNoTracking().Where(c => c.WorkerId == id)
            .Join(db.SaleOrders, c => c.SaleOrderId, o => o.Id, (c, o) => new { o.Number, c.EarnedOn, c.BaseAmount, c.Percent, c.IsFixed, c.Amount, c.CreatedAt })
            .OrderBy(c => c.CreatedAt).ToListAsync();
        var payments = await db.CommissionPayments.AsNoTracking().Where(p => p.WorkerId == id).OrderByDescending(p => p.CreatedAt).ToListAsync();
        var userIds = payments.Select(p => p.PaidById).Distinct().ToArray();
        var users = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);
        var paid = payments.Where(p => p.ReversedAt is null).Sum(p => p.Amount);
        // Payments settle the oldest orders first; what remains on each order is outstanding.
        var toSettle = paid;
        var earned = oldestFirst.Select(c =>
        {
            var settled = Math.Min(toSettle, c.Amount);
            toSettle -= settled;
            return new CommissionRow(c.Number, c.EarnedOn, c.BaseAmount, c.Percent, c.Amount, c.Amount - settled, c.IsFixed);
        }).Reverse().ToList();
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

        var payment = await AddCommissionPaymentAsync(db, numbers, ledger, worker, input.Amount, method!.Value, input.Note, me.Id!.Value);
        return await db.SaveOrConflictAsync() ?? Results.Created($"/api/workers/{id}/commission", new { payment.Id, payment.Number });
    }

    private static async Task<CommissionPayment> AddCommissionPaymentAsync(
        AppDbContext db, NumberSequences numbers, Ledger ledger, Worker worker, decimal amount, PaymentMethod method, string? note, Guid by)
    {
        var payment = new CommissionPayment
        {
            Id = Guid.CreateVersion7(),
            Number = await numbers.NextAsync(NumberSequences.CommissionPayment),
            WorkerId = worker.Id,
            Date = BusinessTime.Today,
            Amount = amount,
            Method = method,
            Note = Validator.Clean(note),
            PaidById = by,
        };
        var entry = new Ledger.Entry(nameof(CommissionPayment), payment.Id, $"{payment.Number} commission paid to {worker.Name}")
            .Debit(await ledger.IdOfAsync(Accounts.CommissionPayable), payment.Amount, workerId: worker.Id)
            .Credit(await ledger.IdOfAsync(Ledger.KeyOf(method)), payment.Amount);
        await ledger.PostAsync(entry);
        db.CommissionPayments.Add(payment);
        return payment;
    }

    /// <summary>
    /// Pays a staff member in one go: their salary for a month and/or commission owed, from cash or bank.
    /// Each is recorded on its own (a salary expense, a commission payment), in one save.
    /// </summary>
    private static async Task<IResult> PayAsync(Guid id, PayInput input, AppDbContext db, NumberSequences numbers, Ledger ledger, ICurrentUser me)
    {
        var worker = await db.Workers.FindAsync(id);
        if (worker is null) return Results.NotFound();
        var v = new Validator().Optional("note", input.Note, 200);
        if (input.Salary < 0) v.Add("salary", "invalidAmount");
        else v.Money("salary", input.Salary);
        if (input.Commission < 0) v.Add("commission", "invalidAmount");
        else v.Money("commission", input.Commission);
        if (input.Salary == 0 && input.Commission == 0) v.Add("salary", "nothingToPay");
        if (input.Salary > 0 && input.Month is null) v.Add("month", "required");
        var method = Enum.TryParse<PaymentMethod>(input.Method, ignoreCase: true, out var m) && !int.TryParse(input.Method, out _) && m != PaymentMethod.Card ? m : (PaymentMethod?)null;
        if (method is null) v.Add("method", "required");
        if (v.IsValid && input.Commission > (await OwedAsync(db)).GetValueOrDefault(id)) v.Add("commission", "moreThanOwed");
        if (!v.IsValid) return v.Problem();

        string? salaryNumber = null, commissionNumber = null;
        if (input.Salary > 0)
            salaryNumber = (await FinanceEndpoints.AddSalaryAsync(db, numbers, ledger, worker, input.Month!.Value, input.Salary, method!.Value, input.Note, me.Id!.Value)).Number;
        if (input.Commission > 0)
            commissionNumber = (await AddCommissionPaymentAsync(db, numbers, ledger, worker, input.Commission, method!.Value, input.Note, me.Id!.Value)).Number;
        return await db.SaveOrConflictAsync() ?? Results.Ok(new { salaryNumber, commissionNumber });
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
