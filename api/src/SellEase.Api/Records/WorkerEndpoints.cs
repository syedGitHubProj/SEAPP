using Microsoft.EntityFrameworkCore;
using SellEase.Api.Auth;
using SellEase.Api.Common;
using SellEase.Api.Data;
using SellEase.Api.Domain;

namespace SellEase.Api.Records;

/// <summary>
/// Workers who go on deliveries (loaders, carpenters, drivers). They don't sign in. Manager and Admin
/// keep the list, including salaries; workers are switched off, never deleted.
/// </summary>
public static class WorkerEndpoints
{
    public sealed record WorkerDto(
        Guid Id, string Number, string Name, string Phone, string? Address, string Role,
        decimal? MonthlySalary, DateOnly? JoinedOn, bool IsActive, uint Version);

    public sealed record WorkerInput(
        string? Name, string? Phone, string? Address, string? Role, decimal? MonthlySalary, DateOnly? JoinedOn,
        bool IsActive = true, uint Version = 0);

    public static WorkerDto ToDto(Worker w) =>
        new(w.Id, w.Number, w.Name, w.Phone, w.Address, w.Role, w.MonthlySalary, w.JoinedOn, w.IsActive, w.Version);

    public static void MapWorkerEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/workers").RequireAuthorization(Permissions.OperationsManage);

        group.MapGet("/", async (AppDbContext db, bool? includeInactive) =>
        {
            var query = db.Workers.AsNoTracking();
            if (includeInactive != true) query = query.Where(w => w.IsActive);
            return (await query.OrderBy(w => w.Name).ToListAsync()).Select(ToDto);
        });

        group.MapPost("/", async (WorkerInput input, AppDbContext db, NumberSequences numbers) =>
        {
            if (Validate(input) is { IsValid: false } v) return v.Problem();
            var worker = new Worker { Number = await numbers.NextAsync(NumberSequences.Worker), Name = "", Phone = "", Role = "" };
            Apply(worker, input);
            db.Workers.Add(worker);
            return await db.SaveOrConflictAsync() ?? Results.Created($"/api/workers/{worker.Id}", ToDto(worker));
        });

        group.MapPut("/{id:guid}", async (Guid id, WorkerInput input, AppDbContext db) =>
        {
            if (Validate(input) is { IsValid: false } v) return v.Problem();
            var worker = await db.Workers.FindAsync(id);
            if (worker is null) return Results.NotFound();
            db.ExpectVersion(worker, input.Version);
            Apply(worker, input);
            worker.IsActive = input.IsActive;
            return await db.SaveOrConflictAsync() ?? Results.Ok(ToDto(worker));
        });
    }

    private static Validator Validate(WorkerInput input)
    {
        var v = new Validator()
            .Required("name", input.Name, 200)
            .Phone("phone", input.Phone)
            .Optional("address", input.Address, 500)
            .Required("role", input.Role, 50);
        if (input.MonthlySalary is { } salary) v.Money("monthlySalary", salary);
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
    }
}
