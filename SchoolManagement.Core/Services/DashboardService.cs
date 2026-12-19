using Dapper;
using SchoolManagement.Core.Data;
using SchoolManagement.Core.Models;

namespace SchoolManagement.Core.Services;

public interface IDashboardService
{
    Task<DashboardKpiSummary> GetKpiSummaryAsync(int year, int month);
}

public class DashboardService : IDashboardService
{
    private readonly IDbConnectionFactory _dbFactory;

    public DashboardService(IDbConnectionFactory dbFactory)
    {
        _dbFactory = dbFactory;
    }

    public async Task<DashboardKpiSummary> GetKpiSummaryAsync(int year, int month)
    {
        using var db = _dbFactory.CreateConnection();
        var summary = new DashboardKpiSummary
        {
            ActiveYear = year,
            ActiveMonth = month,
            ActiveMonthLabel = new DateTime(year, month, 1).ToString("MMMM yyyy")
        };

        // 1. Active student counts (Full Fee vs Sibling) & Classes
        var counts = await db.QueryFirstAsync(@"
            SELECT
                COUNT(1) AS TotalActive,
                SUM(CASE WHEN ISNULL(Sibling, 0) = 0 THEN 1 ELSE 0 END) AS FullFeeCount,
                SUM(CASE WHEN ISNULL(Sibling, 0) = 1 THEN 1 ELSE 0 END) AS SiblingCount,
                (SELECT COUNT(1) FROM dbo.Classes) AS ClassCount
            FROM dbo.Students
            WHERE ISNULL(Active, 0) = 1;");

        summary.TotalActiveStudents = (int)(counts.TotalActive ?? 0);
        summary.FullFeeStudentsCount = (int)(counts.FullFeeCount ?? 0);
        summary.SiblingStudentsCount = (int)(counts.SiblingCount ?? 0);
        summary.TotalClasses = (int)(counts.ClassCount ?? 0);

        // 2. Check if Monthly General Template is finalized for selected month
        int finalizedCount = await db.ExecuteScalarAsync<int>(
            "SELECT COUNT(1) FROM dbo.FeeVoucher_MonthlyTemplate WHERE ApplyYear = @Year AND ApplyMonth = @Month AND IsFinalized = 1",
            new { Year = year, Month = month });
        summary.IsMonthlyTemplateFinalized = finalizedCount > 0;

        // 3. Full Fee Billed & Collected for the selected month
        var fullFeeStats = await db.QueryFirstOrDefaultAsync(@"
            SELECT
                ISNULL(SUM(CAST(d.Amount AS BIGINT)), 0) AS Billed
            FROM dbo.FeeVouchers_Main m
            INNER JOIN dbo.FeeVouchers_Detail d ON d.FV_M_RefID = m.EntryID
            INNER JOIN dbo.Students s ON s.EntryID = d.StudentID
            WHERE YEAR(m.FeeVoucherDT) = @Year
              AND MONTH(m.FeeVoucherDT) = @Month
              AND d.FV_T_RefID = 13
              AND ISNULL(s.Sibling, 0) = 0;",
            new { Year = year, Month = month });

        var fullFeeRcvd = await db.ExecuteScalarAsync<long>(@"
            SELECT ISNULL(SUM(CAST(r.AmountReceived_Total AS BIGINT)), 0)
            FROM dbo.FeeVouchers_Receiving r
            INNER JOIN dbo.FeeVouchers_Main m ON m.EntryID = r.FV_M_RefID
            INNER JOIN dbo.Students s ON s.EntryID = r.StudentID
            WHERE YEAR(m.FeeVoucherDT) = @Year
              AND MONTH(m.FeeVoucherDT) = @Month
              AND ISNULL(s.Sibling, 0) = 0;",
            new { Year = year, Month = month });

        summary.FullFeeBilled = (long)(fullFeeStats?.Billed ?? 0L);
        summary.FullFeeCollected = fullFeeRcvd;

        // 4. Sibling Billed & Collected for the selected month
        var siblingBilled = await db.ExecuteScalarAsync<long>(@"
            SELECT ISNULL(SUM(CAST(d.Amount AS BIGINT)), 0)
            FROM dbo.FeeVouchers_Main m
            INNER JOIN dbo.FeeVouchers_Detail d ON d.FV_M_RefID = m.EntryID
            INNER JOIN dbo.Students s ON s.EntryID = d.StudentID
            WHERE YEAR(m.FeeVoucherDT) = @Year
              AND MONTH(m.FeeVoucherDT) = @Month
              AND d.FV_T_RefID = 13
              AND ISNULL(s.Sibling, 0) = 1;",
            new { Year = year, Month = month });

        var siblingRcvd = await db.ExecuteScalarAsync<long>(@"
            SELECT
                ISNULL((
                    SELECT SUM(CAST(r.AmountReceived_Total AS BIGINT))
                    FROM dbo.FeeVouchers_Sibling_Receiving r
                    INNER JOIN dbo.FeeVouchers_Sibling_Main m ON m.EntryID = r.FV_M_RefID
                    WHERE YEAR(m.FeeVoucherDT) = @Year AND MONTH(m.FeeVoucherDT) = @Month
                ), 0)
                +
                ISNULL((
                    SELECT SUM(CAST(r.AmountReceived_Total AS BIGINT))
                    FROM dbo.FeeVouchers_Receiving r
                    INNER JOIN dbo.FeeVouchers_Main m ON m.EntryID = r.FV_M_RefID
                    INNER JOIN dbo.Students s ON s.EntryID = r.StudentID
                    WHERE YEAR(m.FeeVoucherDT) = @Year AND MONTH(m.FeeVoucherDT) = @Month AND ISNULL(s.Sibling, 0) = 1
                ), 0);",
            new { Year = year, Month = month });

        summary.SiblingBilled = siblingBilled;
        summary.SiblingCollected = siblingRcvd;

        // 5. Today's Cash Desk
        summary.TodayFeeReceived = await db.ExecuteScalarAsync<long>(@"
            SELECT
                ISNULL((SELECT SUM(CAST(AmountReceived_Total AS BIGINT)) FROM dbo.FeeVouchers_Receiving WHERE CAST(DT AS DATE) = CAST(GETDATE() AS DATE)), 0)
                +
                ISNULL((SELECT SUM(CAST(AmountReceived_Total AS BIGINT)) FROM dbo.FeeVouchers_Sibling_Receiving WHERE CAST(DT AS DATE) = CAST(GETDATE() AS DATE)), 0);");

        summary.TodayExpenses = await db.ExecuteScalarAsync<long>(@"
            SELECT ISNULL(SUM(CAST(Amount AS BIGINT)), 0)
            FROM dbo.Expense_Purchase
            WHERE CAST(DT AS DATE) = CAST(GETDATE() AS DATE);");

        return summary;
    }
}
