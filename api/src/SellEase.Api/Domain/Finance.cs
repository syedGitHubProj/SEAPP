namespace SellEase.Api.Domain;

public enum AccountType { Asset, Liability, Equity, Income, Expense }

/// <summary>
/// An account in the chart of accounts. Fixed accounts have a <c>SystemKey</c> the app posts to
/// (cash, bank, sales…); expense categories are expense accounts staff pick when entering an expense.
/// </summary>
public class Account : IAudited
{
    public Guid Id { get; set; }
    /// <summary>e.g. 1000.</summary>
    public required string Code { get; set; }
    public required string Name { get; set; }
    public AccountType Type { get; set; }
    /// <summary>Set on the accounts the app posts to by itself, e.g. "cash", "sales". See <see cref="Accounts"/>.</summary>
    public string? SystemKey { get; set; }
    /// <summary>Offered as a category when entering an expense.</summary>
    public bool IsExpenseCategory { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>The fixed accounts' keys.</summary>
public static class Accounts
{
    public const string Cash = "cash";
    public const string Bank = "bank";
    /// <summary>Card payments waiting to reach the bank.</summary>
    public const string Card = "card";
    /// <summary>What customers owe after delivery.</summary>
    public const string Receivables = "receivables";
    /// <summary>Furniture received from factories and not yet delivered, at factory cost.</summary>
    public const string Stock = "stock";
    /// <summary>Money customers paid before delivery (a liability until delivered).</summary>
    public const string CustomerAdvances = "customerAdvances";
    /// <summary>What we owe factories (a debit balance on a factory means we paid in advance).</summary>
    public const string FactoryPayables = "factoryPayables";
    public const string OwnerCapital = "ownerCapital";
    public const string Sales = "sales";
    public const string CostOfSales = "costOfSales";
    public const string Salaries = "salaries";
    public const string CashOverShort = "cashOverShort";
    /// <summary>Commission earned by salesmen (an expense).</summary>
    public const string Commission = "commission";
    /// <summary>Commission earned and not yet paid (a liability, per staff member).</summary>
    public const string CommissionPayable = "commissionPayable";

    /// <summary>Where money sits: the accounts in the cash book.</summary>
    public static readonly string[] Money = [Cash, Bank, Card];
}

/// <summary>
/// A balanced double-entry journal entry, made automatically by a business action (a payment, goods
/// received, a delivery, an expense…). Entries are never changed or deleted; mistakes are reversed.
/// </summary>
public class JournalEntry : IAudited
{
    public Guid Id { get; set; }
    /// <summary>Readable number, e.g. JE-000301.</summary>
    public required string Number { get; set; }
    /// <summary>The business day (Asia/Karachi).</summary>
    public DateOnly Date { get; set; }
    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;
    public required string Description { get; set; }
    /// <summary>What made it, e.g. "SalePayment", and that record's id. One entry per source.</summary>
    public required string SourceType { get; set; }
    public Guid SourceId { get; set; }
    public Guid? CreatedById { get; set; }
    public List<JournalLine> Lines { get; set; } = [];
}

public class JournalLine : IAudited
{
    public Guid Id { get; set; }
    public Guid JournalEntryId { get; set; }
    public Guid AccountId { get; set; }
    public decimal Debit { get; set; }
    public decimal Credit { get; set; }
    /// <summary>For lines on what we owe factories: which factory.</summary>
    public Guid? FactoryId { get; set; }
    /// <summary>For lines about a customer's order: which Sale Order.</summary>
    public Guid? SaleOrderId { get; set; }
    /// <summary>For lines on commission owed: which staff member.</summary>
    public Guid? WorkerId { get; set; }
}

/// <summary>Money spent on running the showroom (not factory purchases). Reversed, never deleted.</summary>
public class Expense : IAudited
{
    public Guid Id { get; set; }
    /// <summary>Readable number, e.g. EX-000318.</summary>
    public required string Number { get; set; }
    public DateOnly Date { get; set; }
    /// <summary>The expense category (an expense account).</summary>
    public Guid AccountId { get; set; }
    public required string Description { get; set; }
    public decimal Amount { get; set; }
    public PaymentMethod Method { get; set; }
    public Guid EnteredById { get; set; }
    /// <summary>For a salary payment: the worker and the month (first day) it is for.</summary>
    public Guid? WorkerId { get; set; }
    public DateOnly? SalaryMonth { get; set; }
    /// <summary>A direct cost of one Sale Order (e.g. its delivery transport); counted in that order's profit.</summary>
    public Guid? SaleOrderId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public string? ReversedReason { get; set; }
    public DateTimeOffset? ReversedAt { get; set; }
}

/// <summary>Money paid to a factory, usually against a factory order (before goods arrive is allowed).</summary>
public class FactoryPayment : IAudited
{
    public Guid Id { get; set; }
    /// <summary>Readable number, e.g. FP-000040.</summary>
    public required string Number { get; set; }
    public Guid FactoryId { get; set; }
    public Guid? PurchaseOrderId { get; set; }
    public DateOnly Date { get; set; }
    public decimal Amount { get; set; }
    public PaymentMethod Method { get; set; }
    public string? Note { get; set; }
    public Guid PaidById { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public string? ReversedReason { get; set; }
    public DateTimeOffset? ReversedAt { get; set; }
}

/// <summary>Moving money between cash, bank and card, e.g. depositing the day's cash in the bank.</summary>
public class MoneyTransfer : IAudited
{
    public Guid Id { get; set; }
    /// <summary>Readable number, e.g. TR-000007.</summary>
    public required string Number { get; set; }
    public DateOnly Date { get; set; }
    public PaymentMethod From { get; set; }
    public PaymentMethod To { get; set; }
    public decimal Amount { get; set; }
    public string? Note { get; set; }
    public Guid ById { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// The end-of-day cash count. The difference from the book goes to "cash over/short" with a reason.
/// Once a day is closed no more money can move that day, unless an Admin reopens it.
/// </summary>
public class DayClosing : IAudited
{
    public Guid Id { get; set; }
    public DateOnly Date { get; set; }
    public decimal BookCash { get; set; }
    public decimal CountedCash { get; set; }
    public decimal Difference => CountedCash - BookCash;
    public string? Reason { get; set; }
    public Guid ClosedById { get; set; }
    public DateTimeOffset ClosedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ReopenedAt { get; set; }
    public Guid? ReopenedById { get; set; }
    public string? ReopenReason { get; set; }
}
