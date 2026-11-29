using SellEase.Api.Domain;

namespace SellEase.Api.Setup;

/// <summary>The accounts every business starts with. Added by the database setup when missing.</summary>
public static class ChartOfAccounts
{
    private static Account A(string code, string name, AccountType type, string? key = null, bool category = false) =>
        new() { Code = code, Name = name, Type = type, SystemKey = key, IsExpenseCategory = category, SortOrder = int.Parse(code) };

    public static IEnumerable<Account> Starting =>
    [
        A("1000", "Cash", AccountType.Asset, Accounts.Cash),
        A("1010", "Bank", AccountType.Asset, Accounts.Bank),
        A("1020", "Card payments (not yet in bank)", AccountType.Asset, Accounts.Card),
        A("1100", "Customers owe us", AccountType.Asset, Accounts.Receivables),
        A("1200", "Stock (received, not delivered)", AccountType.Asset, Accounts.Stock),
        A("2000", "Customer advances", AccountType.Liability, Accounts.CustomerAdvances),
        A("2100", "Owed to factories", AccountType.Liability, Accounts.FactoryPayables),
        A("2200", "Commission owed to staff", AccountType.Liability, Accounts.CommissionPayable),
        A("3000", "Owner's capital", AccountType.Equity, Accounts.OwnerCapital),
        A("4000", "Sales", AccountType.Income, Accounts.Sales),
        A("5000", "Cost of goods sold", AccountType.Expense, Accounts.CostOfSales),
        A("6000", "Salaries", AccountType.Expense, Accounts.Salaries, category: true),
        A("6010", "Rent", AccountType.Expense, category: true),
        A("6020", "Utilities (electricity, gas, water)", AccountType.Expense, category: true),
        A("6030", "Transport and delivery", AccountType.Expense, category: true),
        A("6040", "Refreshments (lunch, tea)", AccountType.Expense, category: true),
        A("6050", "Repairs and maintenance", AccountType.Expense, category: true),
        A("6060", "Marketing", AccountType.Expense, category: true),
        A("6070", "Sales commission", AccountType.Expense, Accounts.Commission),
        A("6090", "Other expenses", AccountType.Expense, category: true),
        A("6900", "Cash over / short", AccountType.Expense, Accounts.CashOverShort),
    ];
}
