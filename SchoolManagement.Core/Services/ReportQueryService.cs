using Dapper;
using SchoolManagement.Core.Data;

namespace SchoolManagement.Core.Services;

public interface IReportQueryService
{
    Task<List<ReceivingReportRow>> GetFeeReceivingDetailAsync(DateTime fromDate, DateTime toDate);
    Task<List<ReceivingReportRow>> GetStudentFeeReceivingDetailAsync(int studentId, DateTime? fromDate = null, DateTime? toDate = null);
    Task<List<ReceivingReportRow>> GetVanChargesReceivedAsync(DateTime fromDate, DateTime toDate);
    Task<List<StudentVoucherDto>> GetDefaultersAsync(int year, int month);
    Task<List<MonthWisePendingItemDto>> GetMonthWisePendingArrearsAsync(int? classId = null);
}

public class ReportQueryService : IReportQueryService
{
    private readonly IDbConnectionFactory _dbFactory;

    public ReportQueryService(IDbConnectionFactory dbFactory)
    {
        _dbFactory = dbFactory;
    }

    public async Task<List<ReceivingReportRow>> GetFeeReceivingDetailAsync(DateTime fromDate, DateTime toDate)
    {
        using var db = _dbFactory.CreateConnection();
        return (await db.QueryAsync<ReceivingReportRow>(@"
            SELECT r.DT, s.EntryID AS StudentID, s.StudentName, ISNULL(c.ClassName, '') AS ClassName,
                   ISNULL(s.Section, '') AS Section, ISNULL(s.VanNo, '') AS VanNo,
                   CONVERT(VARCHAR(20), m.FeeVoucherDT, 106) AS FeeMonth,
                   ISNULL(r.AmountReceived_Total, 0) AS AmountReceived,
                   CASE WHEN ISNULL(s.Sibling, 0) = 1 THEN 'Sibling' ELSE 'Full Fee' END AS VoucherType
            FROM dbo.FeeVouchers_Receiving r
            INNER JOIN dbo.FeeVouchers_Main m ON m.EntryID = r.FV_M_RefID
            INNER JOIN dbo.Students s ON s.EntryID = r.StudentID
            LEFT JOIN dbo.Classes c ON c.EntryID = s.ClassID
            WHERE CAST(r.DT AS DATE) BETWEEN CAST(@From AS DATE) AND CAST(@To AS DATE)
            ORDER BY r.DT DESC, s.StudentName;",
            new { From = fromDate, To = toDate })).ToList();
    }

    public async Task<List<ReceivingReportRow>> GetStudentFeeReceivingDetailAsync(int studentId, DateTime? fromDate = null, DateTime? toDate = null)
    {
        using var db = _dbFactory.CreateConnection();
        string sql = @"
            SELECT r.DT, s.EntryID AS StudentID, s.StudentName, ISNULL(c.ClassName, '') AS ClassName,
                   ISNULL(s.Section, '') AS Section, ISNULL(s.VanNo, '') AS VanNo,
                   CONVERT(VARCHAR(20), m.FeeVoucherDT, 106) AS FeeMonth,
                   ISNULL(r.AmountReceived_Total, 0) AS AmountReceived,
                   CASE WHEN ISNULL(s.Sibling, 0) = 1 THEN 'Sibling' ELSE 'Full Fee' END AS VoucherType
            FROM dbo.FeeVouchers_Receiving r
            INNER JOIN dbo.FeeVouchers_Main m ON m.EntryID = r.FV_M_RefID
            INNER JOIN dbo.Students s ON s.EntryID = r.StudentID
            LEFT JOIN dbo.Classes c ON c.EntryID = s.ClassID
            WHERE r.StudentID = @StudentID";

        if (fromDate.HasValue && toDate.HasValue)
            sql += " AND CAST(r.DT AS DATE) BETWEEN CAST(@From AS DATE) AND CAST(@To AS DATE)";

        sql += " ORDER BY r.DT DESC, r.EntryID DESC;";
        return (await db.QueryAsync<ReceivingReportRow>(sql, new { StudentID = studentId, From = fromDate, To = toDate })).ToList();
    }

    public async Task<List<ReceivingReportRow>> GetVanChargesReceivedAsync(DateTime fromDate, DateTime toDate)
    {
        using var db = _dbFactory.CreateConnection();
        return (await db.QueryAsync<ReceivingReportRow>(@"
            SELECT r.DT, s.EntryID AS StudentID, s.StudentName, ISNULL(c.ClassName, '') AS ClassName,
                   ISNULL(s.Section, '') AS Section, ISNULL(s.VanNo, '-') AS VanNo,
                   CONVERT(VARCHAR(20), m.FeeVoucherDT, 106) AS FeeMonth,
                   ISNULL(rd.AmountReceived, 0) AS AmountReceived,
                   'Van Charges' AS VoucherType
            FROM dbo.FeeVouchers_Receiving r
            INNER JOIN dbo.FeeVouchers_Receiving_Detail rd ON rd.FV_R_RefID = r.EntryID
            INNER JOIN dbo.FeeVouchers_Detail d ON d.EntryID = rd.FV_D_RefID
            INNER JOIN dbo.FeeVouchers_Main m ON m.EntryID = r.FV_M_RefID
            INNER JOIN dbo.Students s ON s.EntryID = r.StudentID
            LEFT JOIN dbo.Classes c ON c.EntryID = s.ClassID
            WHERE d.FV_T_RefID = 5
              AND ISNULL(rd.AmountReceived, 0) > 0
              AND CAST(r.DT AS DATE) BETWEEN CAST(@From AS DATE) AND CAST(@To AS DATE)
            ORDER BY ISNULL(s.VanNo, ''), r.DT DESC, s.StudentName;",
            new { From = fromDate, To = toDate })).ToList();
    }

    public async Task<List<StudentVoucherDto>> GetDefaultersAsync(int year, int month)
    {
        using var db = _dbFactory.CreateConnection();
        var rows = await db.QueryAsync<StudentVoucherDto>(@"
            SELECT m.EntryID AS MainEntryID, s.EntryID AS StudentID, s.StudentName,
                   ISNULL(s.FatherName, '') AS FatherName, ISNULL(s.CellPhoneNo, '') AS CellPhoneNo,
                   ISNULL(c.ClassName, '') AS ClassName, ISNULL(s.Section, '') AS Section,
                   ISNULL(s.Sibling, 0) AS Sibling, m.FeeVoucherDT, ISNULL(m.DueDT, m.FeeVoucherDT) AS DueDT,
                   ISNULL(tot.Amount, 0) AS TotalAmount,
                   ISNULL(adj.AdvanceAdjusted, 0) AS AdvanceAdjusted,
                   ISNULL(rcv.AmtRcvd, 0) AS AmountReceived
            FROM dbo.FeeVouchers_Main m
            INNER JOIN dbo.FeeVouchers_Detail tot ON tot.FV_M_RefID = m.EntryID AND tot.FV_T_RefID = 13
            INNER JOIN dbo.Students s ON s.EntryID = tot.StudentID
            LEFT JOIN dbo.Classes c ON c.EntryID = s.ClassID
            LEFT JOIN dbo.FeeVouchers_Main_Students_Advances_Adjustments adj ON adj.FV_M_RefID = m.EntryID AND adj.StudentID = s.EntryID
            LEFT JOIN (
                SELECT FV_M_RefID, StudentID, SUM(ISNULL(AmountReceived_Total, 0)) AS AmtRcvd
                FROM dbo.FeeVouchers_Receiving
                GROUP BY FV_M_RefID, StudentID
            ) rcv ON rcv.FV_M_RefID = m.EntryID AND rcv.StudentID = s.EntryID
            WHERE YEAR(m.FeeVoucherDT) = @Year AND MONTH(m.FeeVoucherDT) = @Month
              AND (ISNULL(tot.Amount, 0) - ISNULL(adj.AdvanceAdjusted, 0) - ISNULL(rcv.AmtRcvd, 0)) > 0
            ORDER BY ISNULL(c.ClassNo, 999), c.ClassName, s.StudentName;",
            new { Year = year, Month = month });
        return rows.ToList();
    }

    /// <summary>
    /// Returns exact month-by-month pending arrears per student using FIFO settlement.
    /// Only includes students whose latest voucher still has BalanceDue > 0.
    /// </summary>
    public async Task<List<MonthWisePendingItemDto>> GetMonthWisePendingArrearsAsync(int? classId = null)
    {
        using var db = _dbFactory.CreateConnection();
        string sql = @"
            WITH LatestPerStudent AS (
                SELECT d.StudentID, MAX(m.FeeVoucherDT) AS MaxDT
                FROM dbo.FeeVouchers_Main m
                INNER JOIN dbo.FeeVouchers_Detail d ON d.FV_M_RefID = m.EntryID AND d.FV_T_RefID = 13
                GROUP BY d.StudentID
            ),
            StudentsWithArrears AS (
                SELECT lps.StudentID
                FROM LatestPerStudent lps
                INNER JOIN dbo.FeeVouchers_Main m ON m.FeeVoucherDT = lps.MaxDT
                INNER JOIN dbo.FeeVouchers_Detail tot ON tot.FV_M_RefID = m.EntryID AND tot.StudentID = lps.StudentID AND tot.FV_T_RefID = 13
                LEFT JOIN dbo.FeeVouchers_Main_Students_Advances_Adjustments adj ON adj.FV_M_RefID = m.EntryID AND adj.StudentID = lps.StudentID
                LEFT JOIN (
                    SELECT FV_M_RefID, StudentID, SUM(ISNULL(AmountReceived_Total, 0)) AS AmtRcvd
                    FROM dbo.FeeVouchers_Receiving
                    GROUP BY FV_M_RefID, StudentID
                ) rcv ON rcv.FV_M_RefID = m.EntryID AND rcv.StudentID = lps.StudentID
                WHERE (ISNULL(tot.Amount, 0) - ISNULL(adj.AdvanceAdjusted, 0) - ISNULL(rcv.AmtRcvd, 0)) > 0
            )
            SELECT m.EntryID AS MainEntryID,
                   s.EntryID AS StudentID,
                   s.StudentName,
                   ISNULL(c.ClassName, '') AS ClassName,
                   ISNULL(s.Section, '') AS Section,
                   m.FeeVoucherDT AS MonthDT,
                   CASE
                       WHEN (ISNULL(tot.Amount, 0) - ISNULL(pend.Amount, 0) - ISNULL(adj.AdvanceAdjusted, 0)) > 0
                       THEN (ISNULL(tot.Amount, 0) - ISNULL(pend.Amount, 0) - ISNULL(adj.AdvanceAdjusted, 0))
                       ELSE 0
                   END AS OwnMonthCharges,
                   ISNULL(directRcv.DirectPaid, 0) AS DirectPaid,
                   ISNULL(fifo.FifoPaid, 0) AS FifoPaid
            FROM StudentsWithArrears swa
            INNER JOIN dbo.Students s ON s.EntryID = swa.StudentID
            LEFT JOIN dbo.Classes c ON c.EntryID = s.ClassID
            INNER JOIN dbo.FeeVouchers_Detail tot ON tot.StudentID = s.EntryID AND tot.FV_T_RefID = 13
            INNER JOIN dbo.FeeVouchers_Main m ON m.EntryID = tot.FV_M_RefID
            LEFT JOIN dbo.FeeVouchers_Detail pend ON pend.FV_M_RefID = m.EntryID AND pend.StudentID = s.EntryID AND pend.FV_T_RefID = 8
            LEFT JOIN dbo.FeeVouchers_Main_Students_Advances_Adjustments adj ON adj.FV_M_RefID = m.EntryID AND adj.StudentID = s.EntryID
            LEFT JOIN (
                SELECT d.FV_M_RefID, d.StudentID, SUM(ISNULL(rd.AmountReceived, 0)) AS DirectPaid
                FROM dbo.FeeVouchers_Receiving_Detail rd
                INNER JOIN dbo.FeeVouchers_Detail d ON d.EntryID = rd.FV_D_RefID
                WHERE d.FV_T_RefID <> 8
                GROUP BY d.FV_M_RefID, d.StudentID
            ) directRcv ON directRcv.FV_M_RefID = m.EntryID AND directRcv.StudentID = s.EntryID
            LEFT JOIN (
                SELECT TargetMainID, StudentID, SUM(AllocatedAmount) AS FifoPaid
                FROM dbo.FeeVouchers_Pending_FIFO_Allocations
                GROUP BY TargetMainID, StudentID
            ) fifo ON fifo.TargetMainID = m.EntryID AND fifo.StudentID = s.EntryID
            WHERE (@ClassID IS NULL OR s.ClassID = @ClassID)
            ORDER BY ISNULL(c.ClassNo, 999), c.ClassName, s.StudentName, m.FeeVoucherDT ASC;";

        var rows = (await db.QueryAsync<MonthWisePendingItemDto>(sql, new { ClassID = classId })).ToList();
        return rows.Where(r => r.RemainingPending > 0).ToList();
    }
}
