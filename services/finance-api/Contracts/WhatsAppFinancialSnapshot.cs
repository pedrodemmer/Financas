namespace Financas.Contracts;

public sealed record WhatsAppFinancialSnapshot(
    string UserId,
    string Currency,
    DateTimeOffset AsOf,
    IReadOnlyList<SnapshotAccount> Accounts,
    SnapshotMonth CurrentMonth,
    IReadOnlyList<SnapshotBudget> Budgets,
    IReadOnlyList<SnapshotGoal> Goals,
    IReadOnlyList<SnapshotTransaction> RecentTransactions);

public sealed record SnapshotAccount(string Name, string Type, decimal Balance);
public sealed record SnapshotMonth(
    DateOnly Month, decimal Income, decimal Expenses, IReadOnlyDictionary<string, decimal> ExpensesByCategory);
public sealed record SnapshotBudget(string Category, decimal Limit, decimal Spent);
public sealed record SnapshotGoal(string Name, decimal TargetAmount, decimal CurrentAmount, DateOnly? Deadline);
public sealed record SnapshotTransaction(DateOnly Date, string Description, string Category, decimal Amount);
