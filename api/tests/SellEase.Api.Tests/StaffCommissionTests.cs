using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using SellEase.Api.Auth;

namespace SellEase.Api.Tests;

public sealed record LoginDto(Guid Id, string UserName, string FullName, string Role, Guid? StaffId);
public sealed record CommissionRow(string SaleOrderNumber, DateOnly EarnedOn, decimal BaseAmount, decimal Percent, decimal Amount, decimal Outstanding, bool IsFixed = false);
public sealed record CommissionPaymentDto(Guid Id, string Number, DateOnly Date, decimal Amount, string Method, string? Note, string PaidBy, bool IsReversed, string? ReversedReason);
public sealed record CommissionDto(decimal Earned, decimal Paid, decimal Owed, CommissionRow[] Orders, CommissionPaymentDto[] Payments);
public sealed record UserDto(Guid Id, string UserName, string FullName, string Role, bool IsActive, Guid? StaffId = null);

[Collection(ApiCollection.Name)]
public class StaffCommissionTests(ApiFixture api)
{
    private Books Books => new(api);

    /// <summary>A new Salesman login with a staff record at <paramref name="percent"/> commission.</summary>
    private async Task<(HttpClient salesman, WorkerDto staff)> SalesmanWithCommissionAsync(decimal? percent, decimal? fixedAmount = null)
    {
        var userName = ApiFixture.UniqueName("ali");
        var user = await api.CreateUserAsync(userName, Roles.Salesman);
        var admin = await api.SignInAsync(ApiFixture.AdminUser);
        var staff = await OperationsTests.ReadAsync<WorkerDto>(await admin.PostAsJsonAsync("/api/workers", new
        {
            name = "Ali Hassan", phone = "0300-1112223", role = "Salesman", monthlySalary = 40_000m, appLogin = true, userId = user.Id, commissionPercent = percent, commissionFixed = fixedAmount,
        }), HttpStatusCode.Created);
        return (await api.SignInAsync(userName), staff);
    }

    /// <summary>Takes the order to Delivered: factory order, goods in, delivered with nothing collected.</summary>
    private async Task DeliverAsync(SaleOrderDto so)
    {
        var manager = await Books.ManagerAsync();
        var po = await Books.FactoryOrderAsync(manager, so, so.Total / 2);
        await Books.DeliverAsync(manager, so, po);
    }

    [Fact]
    public async Task Admin_changes_a_staff_accounts_name_and_username()
    {
        var admin = await api.SignInAsync(ApiFixture.AdminUser);
        var oldName = ApiFixture.UniqueName("kashif");
        var user = await api.CreateUserAsync(oldName, Roles.Salesman);
        var newName = ApiFixture.UniqueName("kashif-m");

        var updated = await OperationsTests.ReadAsync<UserDto>(await admin.PutAsJsonAsync($"/api/admin/users/{user.Id}", new { userName = newName, fullName = "Kashif Mehmood" }));
        Assert.Equal("Kashif Mehmood", updated.FullName);
        Assert.Equal(newName, updated.UserName);
        Assert.Equal("Salesman", updated.Role);
        await api.SignInAsync(newName);

        var taken = await admin.PutAsJsonAsync($"/api/admin/users/{user.Id}", new { userName = ApiFixture.ManagerUser, fullName = "X" });
        Assert.Equal(HttpStatusCode.BadRequest, taken.StatusCode);
        Assert.Contains("DuplicateUserName", await taken.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync($"/api/admin/users/{user.Id}", new { userName = newName, fullName = " " })).StatusCode);

        var manager = await Books.ManagerAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PutAsJsonAsync($"/api/admin/users/{user.Id}", new { userName = newName, fullName = "Y" })).StatusCode);
    }

    [Fact]
    public async Task A_staff_record_links_to_one_login_and_lists_logins_for_the_manager()
    {
        var (_, staff) = await SalesmanWithCommissionAsync(2m);
        var manager = await Books.ManagerAsync();
        var logins = await manager.GetFromJsonAsync<List<LoginDto>>("/api/workers/logins");
        Assert.Equal(staff.Id, Assert.Single(logins!, l => l.Id == staff.UserId).StaffId);

        var admin = await api.SignInAsync(ApiFixture.AdminUser);
        var again = await admin.PostAsJsonAsync("/api/workers", new { name = "Copy", phone = "0300-1112224", role = "Salesman", appLogin = true, userId = staff.UserId });
        Assert.Contains("alreadyLinked", await again.Content.ReadAsStringAsync());
        var badPercent = await manager.PostAsJsonAsync("/api/workers", new { name = "Copy", phone = "0300-1112224", role = "Salesman", commissionPercent = 120m });
        Assert.Contains("invalidPercent", await badPercent.Content.ReadAsStringAsync());
    }

    private static object StaffBody(WorkerDto w, object? extra = null)
    {
        var body = new Dictionary<string, object?>
        {
            ["name"] = w.Name, ["phone"] = w.Phone, ["address"] = w.Address, ["role"] = w.Role, ["monthlySalary"] = w.MonthlySalary,
            ["joinedOn"] = w.JoinedOn, ["isActive"] = w.IsActive, ["version"] = w.Version, ["commissionPercent"] = w.CommissionPercent, ["commissionFixed"] = w.CommissionFixed,
        };
        if (extra is not null)
            foreach (var p in extra.GetType().GetProperties()) body[p.Name] = p.GetValue(extra);
        return body;
    }

    [Fact]
    public async Task Admin_adds_a_staff_member_with_a_new_login_who_can_then_sign_in()
    {
        var admin = await api.SignInAsync(ApiFixture.AdminUser);
        var userName = ApiFixture.UniqueName("omer");
        var created = await OperationsTests.ReadAsync<WorkerDto>(await admin.PostAsJsonAsync("/api/workers", new
        {
            name = "Omer Hussain", phone = "0300-5556667", role = "Salesman", appLogin = true, userName, password = ApiFixture.Password, commissionPercent = 2m,
        }), HttpStatusCode.Created);
        Assert.Equal(userName, created.UserName);
        Assert.True(created.LoginActive);

        var salesman = await api.SignInAsync(userName);
        Assert.Equal(HttpStatusCode.Forbidden, (await salesman.GetAsync("/api/workers")).StatusCode); // a salesman, not a manager

        // Made a Manager: the login's role follows.
        var promoted = await OperationsTests.ReadAsync<WorkerDto>(await admin.PutAsJsonAsync($"/api/workers/{created.Id}", StaffBody(created, new { role = "Manager", appLogin = true })));
        Assert.Equal("Manager", promoted.Role);
        Assert.Equal(HttpStatusCode.OK, (await (await api.SignInAsync(userName)).GetAsync("/api/workers")).StatusCode);

        // A new password set from the staff page works.
        var newPassword = "new-" + Guid.NewGuid().ToString("N")[..10];
        await OperationsTests.ReadAsync<WorkerDto>(await admin.PutAsJsonAsync($"/api/workers/{created.Id}", StaffBody(promoted, new { appLogin = true, password = newPassword })));
        await api.SignInAsync(userName, newPassword);

        // App login → No: the login is switched off.
        var latest = (await admin.GetFromJsonAsync<List<WorkerDto>>("/api/workers"))!.Single(w => w.Id == created.Id);
        var removed = await OperationsTests.ReadAsync<WorkerDto>(await admin.PutAsJsonAsync($"/api/workers/{created.Id}", StaffBody(latest, new { appLogin = false })));
        Assert.Null(removed.UserId);
        var refused = await api.Factory.CreateClient().PostAsJsonAsync("/api/auth/sign-in", new { userName, password = newPassword });
        Assert.NotEqual(HttpStatusCode.OK, refused.StatusCode);
    }

    [Fact]
    public async Task A_new_login_needs_a_username_and_password_and_a_role_from_the_list()
    {
        var admin = await api.SignInAsync(ApiFixture.AdminUser);
        var missing = await admin.PostAsJsonAsync("/api/workers", new { name = "X", phone = "0300-5556668", role = "Salesman", appLogin = true });
        var errors = await missing.Content.ReadAsStringAsync();
        Assert.Contains("userName", errors);
        Assert.Contains("password", errors);
        var notListed = await admin.PostAsJsonAsync("/api/workers", new { name = "X", phone = "0300-5556668", role = "Astronaut" });
        Assert.Contains("unknownRole", await notListed.Content.ReadAsStringAsync());
        await OperationsTests.NewWorkerAsync(admin, "Loader"); // makes sure the Loader job role exists
        var loaderLogin = await admin.PostAsJsonAsync("/api/workers", new { name = "X", phone = "0300-5556668", role = "Loader", appLogin = true, userName = ApiFixture.UniqueName("x"), password = ApiFixture.Password });
        Assert.Contains("noLoginForRole", await loaderLogin.Content.ReadAsStringAsync());

        // A username already used by someone on the Staff list can't be used again.
        var (_, linked) = await SalesmanWithCommissionAsync(null);
        var taken = await admin.PostAsJsonAsync("/api/workers", new { name = "X", phone = "0300-5556668", role = "Salesman", appLogin = true, userName = linked.UserName, password = ApiFixture.Password });
        Assert.Contains("alreadyLinked", await taken.Content.ReadAsStringAsync());
        // Nothing half-saved: no staff record named X with a login appeared.
        Assert.Equal(0, await api.WithDbAsync(db => db.Workers.CountAsync(w => w.Name == "X" && w.UserId != null)));
    }

    [Fact]
    public async Task A_login_made_earlier_is_attached_when_its_username_is_typed_for_new_staff()
    {
        var userName = ApiFixture.UniqueName("aziz");
        var earlier = await api.CreateUserAsync(userName, Roles.Salesman); // made under Users & Roles, not on the Staff list
        var admin = await api.SignInAsync(ApiFixture.AdminUser);
        var password = "set-" + Guid.NewGuid().ToString("N")[..10];

        var staff = await OperationsTests.ReadAsync<WorkerDto>(await admin.PostAsJsonAsync("/api/workers", new
        {
            name = "Abdul Aziz", phone = "0300-7778889", role = "Salesman", appLogin = true, userName, password,
        }), HttpStatusCode.Created);
        Assert.Equal(earlier.Id, staff.UserId);
        await api.SignInAsync(userName, password); // the password typed on the staff form
    }

    [Fact]
    public async Task Job_roles_are_added_and_renamed_with_their_staff()
    {
        var manager = await Books.ManagerAsync();
        var name = ApiFixture.UniqueName("Polisher");
        var created = await manager.PostAsJsonAsync("/api/workers/roles", new { name, sortOrder = 5 });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var role = (await created.Content.ReadFromJsonAsync<JsonRole>())!;
        Assert.Equal(HttpStatusCode.Conflict, (await manager.PostAsJsonAsync("/api/workers/roles", new { name, sortOrder = 5 })).StatusCode);
        // The app's own roles aren't job roles.
        Assert.Equal(HttpStatusCode.BadRequest, (await manager.PostAsJsonAsync("/api/workers/roles", new { name = "salesman", sortOrder = 5 })).StatusCode);

        var staff = await OperationsTests.ReadAsync<WorkerDto>(await manager.PostAsJsonAsync("/api/workers", new { name = "P", phone = "0300-1231231", role = name }), HttpStatusCode.Created);
        var renamed = name + " senior";
        Assert.Equal(HttpStatusCode.OK, (await manager.PutAsJsonAsync($"/api/workers/roles/{role.Id}", new { name = renamed, sortOrder = 5, isActive = true, role.Version })).StatusCode);
        Assert.Equal(renamed, (await manager.GetFromJsonAsync<List<WorkerDto>>("/api/workers"))!.Single(w => w.Id == staff.Id).Role);

        var salesman = await api.SignInAsync(ApiFixture.SalesmanUser);
        Assert.Equal(HttpStatusCode.Forbidden, (await salesman.GetAsync("/api/workers/roles")).StatusCode);
    }

    private sealed record JsonRole(Guid Id, string Name, int SortOrder, bool IsActive, uint Version);

    [Fact]
    public async Task A_manager_adds_staff_without_login_but_cannot_give_or_change_logins()
    {
        var manager = await Books.ManagerAsync();
        var loader = await OperationsTests.ReadAsync<WorkerDto>(await manager.PostAsJsonAsync("/api/workers",
            new { name = "Rashid", phone = "0300-5556669", role = "Salesman", monthlySalary = 30_000m }), HttpStatusCode.Created);
        Assert.Null(loader.UserId);

        var giveLogin = await manager.PutAsJsonAsync($"/api/workers/{loader.Id}", StaffBody(loader, new { appLogin = true, userName = ApiFixture.UniqueName("r"), password = ApiFixture.Password }));
        Assert.Contains("adminOnly", await giveLogin.Content.ReadAsStringAsync());

        // A salesman with a login: the manager may change the salary, not the role or switch them off.
        var (_, staff) = await SalesmanWithCommissionAsync(2m);
        var raised = await OperationsTests.ReadAsync<WorkerDto>(await manager.PutAsJsonAsync($"/api/workers/{staff.Id}", StaffBody(staff, new { monthlySalary = 45_000m })));
        Assert.Equal(45_000m, raised.MonthlySalary);
        Assert.NotNull(raised.UserId);
        Assert.Contains("adminOnly", await (await manager.PutAsJsonAsync($"/api/workers/{staff.Id}", StaffBody(raised, new { role = "Admin" }))).Content.ReadAsStringAsync());
        Assert.Contains("adminOnly", await (await manager.PutAsJsonAsync($"/api/workers/{staff.Id}", StaffBody(raised, new { isActive = false }))).Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Commission_is_earned_when_the_order_is_delivered_and_fully_paid_and_paid_later()
    {
        var (salesman, staff) = await SalesmanWithCommissionAsync(2.5m);
        var so = await Books.OrderAsync(salesman, 200_000, advance: 50_000);
        await DeliverAsync(so);

        // Delivered but still owed: nothing earned yet.
        var manager = await Books.ManagerAsync();
        Assert.Equal(0m, (await manager.GetFromJsonAsync<CommissionDto>($"/api/workers/{staff.Id}/commission"))!.Earned);

        // Fully paid: the order closes and 2.5% of 200,000 is owed to the salesman.
        var closed = await OperationsTests.ReadAsync<SaleOrderDto>(await manager.PostAsJsonAsync($"/api/sale-orders/{so.Number}/payments", new { method = "cash", amount = 150_000m }));
        Assert.Equal("closed", closed.Status);
        var commission = await manager.GetFromJsonAsync<CommissionDto>($"/api/workers/{staff.Id}/commission");
        var row = Assert.Single(commission!.Orders);
        Assert.Equal(so.Number, row.SaleOrderNumber);
        Assert.Equal(2.5m, row.Percent);
        Assert.Equal(5_000m, row.Amount);
        Assert.Equal(5_000m, commission.Owed);
        Assert.Equal(5_000m, (await manager.GetFromJsonAsync<List<WorkerDto>>("/api/workers"))!.Single(w => w.Id == staff.Id).CommissionOwed);

        // Paid in part, never more than owed; a mistaken payment is reversed.
        var tooMuch = await manager.PostAsJsonAsync($"/api/workers/{staff.Id}/commission-payments", new { amount = 5_001m, method = "cash" });
        Assert.Contains("moreThanOwed", await tooMuch.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Created, (await manager.PostAsJsonAsync($"/api/workers/{staff.Id}/commission-payments", new { amount = 3_000m, method = "bank", note = "November" })).StatusCode);
        commission = await manager.GetFromJsonAsync<CommissionDto>($"/api/workers/{staff.Id}/commission");
        Assert.Equal(2_000m, commission!.Owed);
        var payment = Assert.Single(commission.Payments);
        Assert.Equal(HttpStatusCode.NoContent, (await manager.PostAsJsonAsync($"/api/workers/commission-payments/{payment.Id}/reverse", new { reason = "Wrong amount" })).StatusCode);
        Assert.Equal(5_000m, (await manager.GetFromJsonAsync<CommissionDto>($"/api/workers/{staff.Id}/commission"))!.Owed);

        // It shows as an expense in the books, and the books still balance.
        var pnl = await manager.GetFromJsonAsync<ProfitLossDto>("/api/reports/profit-loss");
        Assert.Contains(pnl!.Expenses, e => e.Name == "Sales commission" && e.Amount >= 5_000m);
        Assert.True((await manager.GetFromJsonAsync<BalanceSheetDto>("/api/reports/balance-sheet"))!.Balanced);
    }

    [Fact]
    public async Task Collecting_the_balance_at_delivery_also_earns_the_commission()
    {
        var (salesman, staff) = await SalesmanWithCommissionAsync(1m);
        var so = await Books.OrderAsync(salesman, 100_000);
        var manager = await Books.ManagerAsync();
        var po = await Books.FactoryOrderAsync(manager, so, 50_000);
        await OperationsTests.ReceiveAsync(manager, po, po.Lines.Select(l => new { purchaseOrderLineId = l.Id, condition = "good" }));
        var d = await OperationsTests.ReadAsync<DeliveryDto>(await manager.PostAsJsonAsync("/api/deliveries",
            new { saleOrderNumber = so.Number, scheduledFor = Books.Soon, address = "DHA" }), HttpStatusCode.Created);
        await OperationsTests.ReadAsync<DeliveryDto>(await manager.PostAsJsonAsync($"/api/deliveries/{d.Number}/delivered", new
        {
            receivedBy = "Customer", proofPhotoId = await OperationsTests.UploadPhotoAsync(manager),
            payment = new { method = "cash", amount = 100_000m }, d.Version,
        }));

        Assert.Equal(1_000m, (await manager.GetFromJsonAsync<CommissionDto>($"/api/workers/{staff.Id}/commission"))!.Owed);
        Assert.Equal(1, await api.WithDbAsync(db => db.SalesCommissions.CountAsync(c => c.SaleOrderId == so.Id)));
    }

    [Fact]
    public async Task Salary_and_commission_are_paid_together_and_recorded_separately()
    {
        var (salesman, staff) = await SalesmanWithCommissionAsync(2m);
        var manager = await Books.ManagerAsync();
        // Two completed orders: 2% of 100,000 and of 50,000.
        foreach (var total in new[] { 100_000m, 50_000m })
        {
            var so = await Books.OrderAsync(salesman, total, advance: total);
            await DeliverAsync(so);
        }
        var before = await manager.GetFromJsonAsync<CommissionDto>($"/api/workers/{staff.Id}/commission");
        Assert.Equal(3_000m, before!.Owed);

        var nothing = await manager.PostAsJsonAsync($"/api/workers/{staff.Id}/pay", new { month = "2026-11-01", salary = 0m, commission = 0m, method = "cash" });
        Assert.Contains("nothingToPay", await nothing.Content.ReadAsStringAsync());
        var tooMuch = await manager.PostAsJsonAsync($"/api/workers/{staff.Id}/pay", new { month = "2026-11-01", salary = 40_000m, commission = 3_001m, method = "cash" });
        Assert.Contains("moreThanOwed", await tooMuch.Content.ReadAsStringAsync());

        // Salary 40,000 and 2,500 of the commission, from the bank.
        var paid = await manager.PostAsJsonAsync($"/api/workers/{staff.Id}/pay", new { month = "2026-11-15", salary = 40_000m, commission = 2_500m, method = "bank", note = "November" });
        Assert.Equal(HttpStatusCode.OK, paid.StatusCode);

        var salaries = await manager.GetFromJsonAsync<List<ExpenseDto>>($"/api/workers/{staff.Id}/salaries");
        var salary = Assert.Single(salaries!);
        Assert.Equal(40_000m, salary.Amount);
        Assert.Equal(new DateOnly(2026, 11, 1), salary.SalaryMonth);

        var after = await manager.GetFromJsonAsync<CommissionDto>($"/api/workers/{staff.Id}/commission");
        Assert.Equal(500m, after!.Owed);
        Assert.Equal(2_500m, Assert.Single(after.Payments).Amount);
        // The oldest order (2,000) is settled first; 500 is left on the newer one.
        Assert.Equal([500m, 0m], after.Orders.Select(o => o.Outstanding));

        // Only the salary is a new expense; the commission was counted when it was earned.
        var book = await manager.GetFromJsonAsync<CashBookDto>("/api/finance/cash-book");
        Assert.Contains(book!.Movements, m => m.Account == "bank" && m.Out == 40_000m && m.Description.Contains("Salary"));
        Assert.Contains(book.Movements, m => m.Account == "bank" && m.Out == 2_500m && m.Description.Contains("commission"));
    }

    private sealed record ReportOrder(string SaleOrderNumber, DateOnly EarnedOn, decimal OrderTotal, decimal Percent, decimal Amount, decimal Outstanding, bool IsFixed);
    private sealed record ReportSalesman(Guid StaffId, string Name, decimal? Percent, decimal? Fixed, decimal EarnedInPeriod, decimal PaidInPeriod, decimal OwedNow, ReportOrder[] Orders);
    private sealed record CommissionReport(DateOnly From, DateOnly To, ReportSalesman[] Rows, decimal EarnedInPeriod, decimal PaidInPeriod, decimal OwedNow);

    [Fact]
    public async Task The_commission_report_lists_every_salesman_with_what_is_owed()
    {
        var (salesman, staff) = await SalesmanWithCommissionAsync(2m);
        var (_, idle) = await SalesmanWithCommissionAsync(3m); // nothing earned yet: still listed, at zero
        var so = await Books.OrderAsync(salesman, 100_000, advance: 100_000);
        await DeliverAsync(so);
        var manager = await Books.ManagerAsync();
        await manager.PostAsJsonAsync($"/api/workers/{staff.Id}/pay", new { month = "2026-11-01", salary = 0m, commission = 500m, method = "cash" });

        var report = await manager.GetFromJsonAsync<CommissionReport>("/api/reports/commission");
        var row = Assert.Single(report!.Rows, r => r.StaffId == staff.Id);
        Assert.Equal(2_000m, row.EarnedInPeriod);
        Assert.Equal(500m, row.PaidInPeriod);
        Assert.Equal(1_500m, row.OwedNow);
        Assert.Equal(1_500m, Assert.Single(row.Orders).Outstanding);
        var zero = Assert.Single(report.Rows, r => r.StaffId == idle.Id);
        Assert.Equal(0m, zero.OwedNow);

        var summary = await manager.GetFromJsonAsync<SummaryDto>("/api/reports/summary");
        Assert.True(summary!.CommissionOwed >= 1_500m);
    }

    [Fact]
    public async Task A_fixed_commission_is_earned_per_completed_order_whatever_its_total()
    {
        var (salesman, staff) = await SalesmanWithCommissionAsync(null, 1_000m);
        Assert.Equal(1_000m, staff.CommissionFixed);
        Assert.Null(staff.CommissionPercent);

        // Two completed orders of different totals earn 1,000 each.
        foreach (var total in new[] { 30_000m, 85_000m })
        {
            var so = await Books.OrderAsync(salesman, total, advance: total);
            await DeliverAsync(so);
        }
        var manager = await Books.ManagerAsync();
        var commission = await manager.GetFromJsonAsync<CommissionDto>($"/api/workers/{staff.Id}/commission");
        Assert.Equal(2, commission!.Orders.Length);
        Assert.All(commission.Orders, o => { Assert.True(o.IsFixed); Assert.Equal(1_000m, o.Amount); Assert.Equal(0m, o.Percent); });
        Assert.Equal(2_000m, commission.Owed);

        var report = await manager.GetFromJsonAsync<CommissionReport>("/api/reports/commission");
        var row = report!.Rows.Single(r => r.StaffId == staff.Id);
        Assert.Equal(1_000m, row.Fixed);
        Assert.Null(row.Percent);
        Assert.Equal(2_000m, row.OwedNow);
        Assert.True((await manager.GetFromJsonAsync<BalanceSheetDto>("/api/reports/balance-sheet"))!.Balanced);
    }

    [Fact]
    public async Task Commission_is_a_percentage_or_a_fixed_amount_not_both()
    {
        var manager = await Books.ManagerAsync();
        var both = await manager.PostAsJsonAsync("/api/workers", new { name = "Both", phone = "0300-1112225", role = "Salesman", commissionPercent = 2m, commissionFixed = 1_000m });
        Assert.Equal(HttpStatusCode.BadRequest, both.StatusCode);
        Assert.Contains("commissionBoth", await both.Content.ReadAsStringAsync());
        var negative = await manager.PostAsJsonAsync("/api/workers", new { name = "Neg", phone = "0300-1112226", role = "Salesman", commissionFixed = -5m });
        Assert.Contains("commissionFixed", await negative.Content.ReadAsStringAsync());

        // Changing from a % to a fixed amount keeps only the fixed amount.
        var staff = await OperationsTests.ReadAsync<WorkerDto>(await manager.PostAsJsonAsync("/api/workers",
            new { name = "Switcher", phone = "0300-1112227", role = "Salesman", commissionPercent = 2m }), HttpStatusCode.Created);
        var changed = await OperationsTests.ReadAsync<WorkerDto>(await manager.PutAsJsonAsync($"/api/workers/{staff.Id}",
            StaffBody(staff, new { commissionPercent = (decimal?)null, commissionFixed = 1_500m })));
        Assert.Equal(1_500m, changed.CommissionFixed);
        Assert.Null(changed.CommissionPercent);
    }

    [Fact]
    public async Task Sign_ins_show_which_have_a_staff_record_and_one_without_is_added_to_staff()
    {
        var admin = await api.SignInAsync(ApiFixture.AdminUser);
        var userName = ApiFixture.UniqueName("loose");
        var user = await api.CreateUserAsync(userName, Roles.Salesman);
        var listed = (await admin.GetFromJsonAsync<List<UserDto>>("/api/admin/users"))!.Single(u => u.Id == user.Id);
        Assert.Null(listed.StaffId);

        // "Add to staff": a new staff record takes over the login as it is, with no new password.
        var staff = await OperationsTests.ReadAsync<WorkerDto>(await admin.PostAsJsonAsync("/api/workers",
            new { name = "Loose Salesman", phone = "0300-1112228", role = "Salesman", appLogin = true, userId = user.Id }), HttpStatusCode.Created);
        Assert.Equal(user.Id, staff.UserId);
        Assert.Equal(staff.Id, (await admin.GetFromJsonAsync<List<UserDto>>("/api/admin/users"))!.Single(u => u.Id == user.Id).StaffId);
        await api.SignInAsync(userName); // the password is unchanged
    }

    [Fact]
    public async Task No_commission_without_a_percentage()
    {
        var (salesman, staff) = await SalesmanWithCommissionAsync(null);
        var so = await Books.OrderAsync(salesman, 30_000, advance: 30_000);
        await DeliverAsync(so);
        Assert.Equal(0m, (await (await Books.ManagerAsync()).GetFromJsonAsync<CommissionDto>($"/api/workers/{staff.Id}/commission"))!.Earned);
    }

    [Fact]
    public async Task An_expense_can_be_for_a_staff_member()
    {
        var manager = await Books.ManagerAsync();
        var staff = await OperationsTests.NewWorkerAsync(manager);
        var categories = await manager.GetFromJsonAsync<List<CategoryDto2>>("/api/finance/expense-categories");
        var other = categories!.Single(c => c.Name.StartsWith("Other")).Id;

        var expense = await OperationsTests.ReadAsync<ExpenseDto>(await manager.PostAsJsonAsync("/api/finance/expenses",
            new { categoryId = other, description = "Eid bonus", amount = 5_000m, method = "cash", workerId = staff.Id }), HttpStatusCode.Created);
        Assert.Equal(staff.Name, expense.WorkerName);
        var bad = await manager.PostAsJsonAsync("/api/finance/expenses", new { categoryId = other, description = "x", amount = 1m, method = "cash", workerId = Guid.NewGuid() });
        Assert.Contains("workerId", await bad.Content.ReadAsStringAsync());
    }
}
