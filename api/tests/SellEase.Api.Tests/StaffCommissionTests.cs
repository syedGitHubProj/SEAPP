using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using SellEase.Api.Auth;

namespace SellEase.Api.Tests;

public sealed record LoginDto(Guid Id, string UserName, string FullName, string Role, Guid? StaffId);
public sealed record CommissionRow(string SaleOrderNumber, DateOnly EarnedOn, decimal BaseAmount, decimal Percent, decimal Amount);
public sealed record CommissionPaymentDto(Guid Id, string Number, DateOnly Date, decimal Amount, string Method, string? Note, string PaidBy, bool IsReversed, string? ReversedReason);
public sealed record CommissionDto(decimal Earned, decimal Paid, decimal Owed, CommissionRow[] Orders, CommissionPaymentDto[] Payments);
public sealed record UserDto(Guid Id, string UserName, string FullName, string Role, bool IsActive);

[Collection(ApiCollection.Name)]
public class StaffCommissionTests(ApiFixture api)
{
    private Books Books => new(api);

    /// <summary>A new Salesman login with a staff record at <paramref name="percent"/> commission.</summary>
    private async Task<(HttpClient salesman, WorkerDto staff)> SalesmanWithCommissionAsync(decimal? percent)
    {
        var userName = ApiFixture.UniqueName("ali");
        var user = await api.CreateUserAsync(userName, Roles.Salesman);
        var manager = await Books.ManagerAsync();
        var staff = await OperationsTests.ReadAsync<WorkerDto>(await manager.PostAsJsonAsync("/api/workers", new
        {
            name = "Ali Hassan", phone = "0300-1112223", role = "Salesman", monthlySalary = 40_000m, userId = user.Id, commissionPercent = percent,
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

        var again = await manager.PostAsJsonAsync("/api/workers", new { name = "Copy", phone = "0300-1112224", role = "Salesman", userId = staff.UserId });
        Assert.Contains("alreadyLinked", await again.Content.ReadAsStringAsync());
        var badPercent = await manager.PostAsJsonAsync("/api/workers", new { name = "Copy", phone = "0300-1112224", role = "Salesman", commissionPercent = 120m });
        Assert.Contains("invalidPercent", await badPercent.Content.ReadAsStringAsync());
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
