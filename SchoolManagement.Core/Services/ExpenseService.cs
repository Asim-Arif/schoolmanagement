using Dapper;
using SchoolManagement.Core.Data;
using SchoolManagement.Core.Models;

namespace SchoolManagement.Core.Services;

public interface IExpenseService
{
    Task<List<ExpensePurchaseModel>> GetExpensesAsync(DateTime fromDate, DateTime toDate, byte? typeFilter = null);
    Task SaveExpenseAsync(ExpensePurchaseModel model);
    Task DeleteExpenseAsync(int entryId);
}

public class ExpenseService : IExpenseService
{
    private readonly IDbConnectionFactory _dbFactory;

    public ExpenseService(IDbConnectionFactory dbFactory)
    {
        _dbFactory = dbFactory;
    }

    public async Task<List<ExpensePurchaseModel>> GetExpensesAsync(DateTime fromDate, DateTime toDate, byte? typeFilter = null)
    {
        using var db = _dbFactory.CreateConnection();
        string sql = @"
            SELECT EntryID, DT, Purchased_From, Particulars, Purchaser, ISNULL(Amount, 0) AS Amount, Remarks, ISNULL(Type, 0) AS Type
            FROM dbo.Expense_Purchase
            WHERE CAST(DT AS DATE) BETWEEN CAST(@From AS DATE) AND CAST(@To AS DATE)";

        if (typeFilter.HasValue)
            sql += " AND ISNULL(Type, 0) = @TypeFilter";

        sql += " ORDER BY DT DESC, EntryID DESC;";

        return (await db.QueryAsync<ExpensePurchaseModel>(sql, new { From = fromDate, To = toDate, TypeFilter = typeFilter })).ToList();
    }

    public async Task SaveExpenseAsync(ExpensePurchaseModel model)
    {
        using var db = _dbFactory.CreateConnection();
        if (model.EntryID == 0)
        {
            await db.ExecuteAsync(@"
                INSERT INTO dbo.Expense_Purchase (DT, Purchased_From, Particulars, Purchaser, Amount, Remarks, Type)
                VALUES (@DT, @Purchased_From, @Particulars, @Purchaser, @Amount, @Remarks, @Type);",
                model);
        }
        else
        {
            await db.ExecuteAsync(@"
                UPDATE dbo.Expense_Purchase
                SET DT = @DT, Purchased_From = @Purchased_From, Particulars = @Particulars,
                    Purchaser = @Purchaser, Amount = @Amount, Remarks = @Remarks, Type = @Type
                WHERE EntryID = @EntryID;",
                model);
        }
    }

    public async Task DeleteExpenseAsync(int entryId)
    {
        using var db = _dbFactory.CreateConnection();
        await db.ExecuteAsync("DELETE FROM dbo.Expense_Purchase WHERE EntryID = @EntryID", new { EntryID = entryId });
    }
}
