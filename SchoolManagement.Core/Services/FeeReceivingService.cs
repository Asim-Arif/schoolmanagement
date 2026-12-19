using Dapper;
using SchoolManagement.Core.Data;
using SchoolManagement.Core.Models;

namespace SchoolManagement.Core.Services;

public class ReceivableVoucherDto
{
    public int MainEntryID { get; set; }
    public int StudentID { get; set; }
    public string StudentName { get; set; } = string.Empty;
    public string FatherCNIC { get; set; } = string.Empty;
    public string CellPhoneNo { get; set; } = string.Empty;
    public string ClassName { get; set; } = string.Empty;
    public string Section { get; set; } = string.Empty;
    public DateTime FeeVoucherDT { get; set; }
    public int TotalAmount { get; set; }
    public int DiscountAmount { get; set; }
    public int AdvanceAdjusted { get; set; }
    public int PreviouslyReceived { get; set; }
    public int BalanceDue => Math.Max(0, TotalAmount - AdvanceAdjusted - PreviouslyReceived);
    public bool IsSibling { get; set; }
}

public class ReceivableLineDto
{
    public int DetailEntryID { get; set; }
    public int FV_T_RefID { get; set; }
    public string Description { get; set; } = string.Empty;
    public byte FieldType { get; set; }
    public int BilledAmount { get; set; }
    public int PreviouslyReceived { get; set; }
    public int PendingAmount => Math.Max(0, BilledAmount - PreviouslyReceived);
    public int ReceivingNow { get; set; }
}

public class MonthWisePendingItemDto
{
    public int MainEntryID { get; set; } // 0 = Opening Balance
    public int StudentID { get; set; }
    public string StudentName { get; set; } = string.Empty;
    public string ClassName { get; set; } = string.Empty;
    public string Section { get; set; } = string.Empty;
    public DateTime? MonthDT { get; set; }
    public string MonthLabel => MonthDT.HasValue ? MonthDT.Value.ToString("MMM yyyy") : "Opening Balance";
    public int OwnMonthCharges { get; set; }
    public int DirectPaid { get; set; }
    public int FifoPaid { get; set; }
    public int RemainingPending => Math.Max(0, OwnMonthCharges - DirectPaid - FifoPaid);
}

public class AdvanceEntryDto
{
    public int EntryID { get; set; }
    public int StudentID { get; set; }
    public string StudentName { get; set; } = string.Empty;
    public string ClassName { get; set; } = string.Empty;
    public DateTime DT { get; set; }
    public int Amount { get; set; }
}

public interface IFeeReceivingService
{
    Task<List<ReceivableVoucherDto>> SearchUnpaidVouchersAsync(bool siblingMode, string? searchText, int? classId = null);
    Task<List<ReceivableLineDto>> GetReceivableLinesAsync(int mainEntryId, int studentId, int maxPayableCap);
    Task<List<MonthWisePendingItemDto>> GetStudentMonthWisePendingAsync(int studentId);
    Task<int> ReceiveFeeAsync(ReceivableVoucherDto voucher, DateTime receiveDate, List<ReceivableLineDto> lines, string userName);
    Task<List<AdvanceEntryDto>> GetRecentAdvancesAsync();
    Task<int> GetStudentAdvanceBalanceAsync(int studentId);
    Task SaveAdvanceAsync(int studentId, DateTime dt, int amount);
}

public class FeeReceivingService : IFeeReceivingService
{
    private readonly IDbConnectionFactory _dbFactory;

    public FeeReceivingService(IDbConnectionFactory dbFactory)
    {
        _dbFactory = dbFactory;
    }

    /// <summary>
    /// Returns ONLY each student's LATEST voucher with BalanceDue > 0.
    /// Older vouchers are locked/superseded because their unpaid balance is carried forward
    /// into the latest voucher's Pending head (and tracked month-by-month via FIFO).
    /// </summary>
    public async Task<List<ReceivableVoucherDto>> SearchUnpaidVouchersAsync(bool siblingMode, string? searchText, int? classId = null)
    {
        using var db = _dbFactory.CreateConnection();
        string sql = @"
            WITH LatestPerStudent AS (
                SELECT d.StudentID, MAX(m.FeeVoucherDT) AS MaxDT
                FROM dbo.FeeVouchers_Main m
                INNER JOIN dbo.FeeVouchers_Detail d ON d.FV_M_RefID = m.EntryID AND d.FV_T_RefID = 13
                GROUP BY d.StudentID
            )
            SELECT TOP 150
                   m.EntryID AS MainEntryID,
                   s.EntryID AS StudentID,
                   s.StudentName,
                   ISNULL(s.FatherCNIC, '') AS FatherCNIC,
                   ISNULL(s.CellPhoneNo, '') AS CellPhoneNo,
                   ISNULL(c.ClassName, '') AS ClassName,
                   ISNULL(s.Section, '') AS Section,
                   m.FeeVoucherDT,
                   ISNULL(tot.Amount, 0) AS TotalAmount,
                   ISNULL(disc.Amount, 0) AS DiscountAmount,
                   ISNULL(adj.AdvanceAdjusted, 0) AS AdvanceAdjusted,
                   ISNULL(rcv.AmtRcvd, 0) AS PreviouslyReceived,
                   ISNULL(s.Sibling, 0) AS IsSibling
            FROM LatestPerStudent lps
            INNER JOIN dbo.FeeVouchers_Main m ON m.FeeVoucherDT = lps.MaxDT
            INNER JOIN dbo.FeeVouchers_Detail tot ON tot.FV_M_RefID = m.EntryID AND tot.StudentID = lps.StudentID AND tot.FV_T_RefID = 13
            INNER JOIN dbo.Students s ON s.EntryID = lps.StudentID
            LEFT JOIN dbo.Classes c ON c.EntryID = s.ClassID
            LEFT JOIN dbo.FeeVouchers_Detail disc ON disc.FV_M_RefID = m.EntryID AND disc.StudentID = s.EntryID AND disc.FV_T_RefID = 12
            LEFT JOIN dbo.FeeVouchers_Main_Students_Advances_Adjustments adj ON adj.FV_M_RefID = m.EntryID AND adj.StudentID = s.EntryID
            LEFT JOIN (
                SELECT FV_M_RefID, StudentID, SUM(ISNULL(AmountReceived_Total, 0)) AS AmtRcvd
                FROM dbo.FeeVouchers_Receiving
                GROUP BY FV_M_RefID, StudentID
            ) rcv ON rcv.FV_M_RefID = m.EntryID AND rcv.StudentID = s.EntryID
            WHERE ISNULL(s.Sibling, 0) = @SiblingBit
              AND (ISNULL(tot.Amount, 0) - ISNULL(adj.AdvanceAdjusted, 0) - ISNULL(rcv.AmtRcvd, 0)) > 0";

        var p = new DynamicParameters();
        p.Add("SiblingBit", siblingMode ? 1 : 0);

        if (classId.HasValue && classId.Value > 0)
        {
            sql += " AND s.ClassID = @ClassID";
            p.Add("ClassID", classId.Value);
        }

        if (!string.IsNullOrWhiteSpace(searchText))
        {
            sql += " AND (s.StudentName LIKE @Q OR ISNULL(s.FatherName, '') LIKE @Q OR ISNULL(s.FatherCNIC, '') LIKE @Q OR CAST(s.EntryID AS VARCHAR(20)) LIKE @Q)";
            p.Add("Q", $"%{searchText.Trim()}%");
        }

        sql += " ORDER BY m.FeeVoucherDT DESC, s.StudentName;";
        return (await db.QueryAsync<ReceivableVoucherDto>(sql, p)).ToList();
    }

    public async Task<List<ReceivableLineDto>> GetReceivableLinesAsync(int mainEntryId, int studentId, int maxPayableCap)
    {
        using var db = _dbFactory.CreateConnection();
        var rows = await db.QueryAsync<ReceivableLineDto>(@"
            SELECT d.EntryID AS DetailEntryID,
                   d.FV_T_RefID,
                   ISNULL(NULLIF(LTRIM(RTRIM(d.Description)), ''), t.Description) AS Description,
                   ISNULL(t.FieldType, 0) AS FieldType,
                   ISNULL(d.Amount, 0) AS BilledAmount,
                   ISNULL((SELECT SUM(rd.AmountReceived) FROM dbo.FeeVouchers_Receiving_Detail rd WHERE rd.FV_D_RefID = d.EntryID), 0) AS PreviouslyReceived
            FROM dbo.FeeVouchers_Detail d
            LEFT JOIN dbo.FeeVoucher_Template t ON t.EntryID = d.FV_T_RefID
            WHERE d.FV_M_RefID = @MainID
              AND d.StudentID = @StudentID
              AND ISNULL(t.FieldType, 0) = 0
              AND ISNULL(d.Amount, 0) > 0
            ORDER BY ISNULL(t.SortOrder, d.FV_T_RefID), d.EntryID;",
            new { MainID = mainEntryId, StudentID = studentId });

        var list = rows.ToList();

        // Cap initial pre-fill strictly to voucher BalanceDue (respects Discount & AdvanceAdjusted!)
        int remainingCap = Math.Max(0, maxPayableCap);
        foreach (var l in list)
        {
            int alloc = Math.Min(remainingCap, l.PendingAmount);
            l.ReceivingNow = alloc;
            remainingCap -= alloc;
        }
        return list;
    }

    /// <summary>
    /// Computes exact month-by-month pending breakdown for a student using FIFO allocations.
    /// </summary>
    public async Task<List<MonthWisePendingItemDto>> GetStudentMonthWisePendingAsync(int studentId)
    {
        using var db = _dbFactory.CreateConnection();
        return await GetStudentMonthWisePendingInternalAsync(db, null, studentId, includeCurrentLatest: true);
    }

    private static async Task<List<MonthWisePendingItemDto>> GetStudentMonthWisePendingInternalAsync(
        System.Data.IDbConnection db, System.Data.IDbTransaction? trans, int studentId, bool includeCurrentLatest, int? excludeMainId = null)
    {
        var rows = (await db.QueryAsync<MonthWisePendingItemDto>(@"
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
            FROM dbo.FeeVouchers_Main m
            INNER JOIN dbo.FeeVouchers_Detail tot ON tot.FV_M_RefID = m.EntryID AND tot.StudentID = @StudentID AND tot.FV_T_RefID = 13
            INNER JOIN dbo.Students s ON s.EntryID = @StudentID
            LEFT JOIN dbo.Classes c ON c.EntryID = s.ClassID
            LEFT JOIN dbo.FeeVouchers_Detail pend ON pend.FV_M_RefID = m.EntryID AND pend.StudentID = @StudentID AND pend.FV_T_RefID = 8
            LEFT JOIN dbo.FeeVouchers_Main_Students_Advances_Adjustments adj ON adj.FV_M_RefID = m.EntryID AND adj.StudentID = @StudentID
            LEFT JOIN (
                SELECT d.FV_M_RefID, SUM(ISNULL(rd.AmountReceived, 0)) AS DirectPaid
                FROM dbo.FeeVouchers_Receiving_Detail rd
                INNER JOIN dbo.FeeVouchers_Detail d ON d.EntryID = rd.FV_D_RefID
                WHERE d.StudentID = @StudentID AND d.FV_T_RefID <> 8
                GROUP BY d.FV_M_RefID
            ) directRcv ON directRcv.FV_M_RefID = m.EntryID
            LEFT JOIN (
                SELECT TargetMainID, SUM(AllocatedAmount) AS FifoPaid
                FROM dbo.FeeVouchers_Pending_FIFO_Allocations
                WHERE StudentID = @StudentID
                GROUP BY TargetMainID
            ) fifo ON fifo.TargetMainID = m.EntryID
            WHERE (@ExcludeMainID IS NULL OR m.EntryID <> @ExcludeMainID)
            ORDER BY m.FeeVoucherDT ASC, m.EntryID ASC;",
            new { StudentID = studentId, ExcludeMainID = excludeMainId }, trans)).ToList();

        // Check if student had an Opening Pending balance on their very first voucher
        if (rows.Count > 0)
        {
            int firstMainId = rows[0].MainEntryID;
            int openingPending = await db.ExecuteScalarAsync<int>(
                "SELECT ISNULL(Amount, 0) FROM dbo.FeeVouchers_Detail WHERE FV_M_RefID = @MainID AND StudentID = @StudentID AND FV_T_RefID = 8",
                new { MainID = firstMainId, StudentID = studentId }, trans);

            if (openingPending > 0)
            {
                int openingDirect = await db.ExecuteScalarAsync<int>(@"
                    SELECT ISNULL(SUM(rd.AmountReceived), 0)
                    FROM dbo.FeeVouchers_Receiving_Detail rd
                    INNER JOIN dbo.FeeVouchers_Detail d ON d.EntryID = rd.FV_D_RefID
                    WHERE d.FV_M_RefID = @MainID AND d.StudentID = @StudentID AND d.FV_T_RefID = 8;",
                    new { MainID = firstMainId, StudentID = studentId }, trans);

                int openingFifo = await db.ExecuteScalarAsync<int>(
                    "SELECT ISNULL(SUM(AllocatedAmount), 0) FROM dbo.FeeVouchers_Pending_FIFO_Allocations WHERE StudentID = @StudentID AND TargetMainID = 0",
                    new { StudentID = studentId }, trans);

                if (openingPending - openingDirect - openingFifo > 0)
                {
                    rows.Insert(0, new MonthWisePendingItemDto
                    {
                        MainEntryID = 0,
                        StudentID = studentId,
                        StudentName = rows[0].StudentName,
                        ClassName = rows[0].ClassName,
                        Section = rows[0].Section,
                        MonthDT = null,
                        OwnMonthCharges = openingPending,
                        DirectPaid = openingDirect,
                        FifoPaid = openingFifo
                    });
                }
            }
        }

        if (!includeCurrentLatest && rows.Count > 0)
        {
            // Exclude the very last month (caller passes excludeMainId for precision)
        }

        return rows.Where(r => r.RemainingPending > 0).ToList();
    }

    public async Task<int> ReceiveFeeAsync(ReceivableVoucherDto voucher, DateTime receiveDate, List<ReceivableLineDto> lines, string userName)
    {
        int totalReceived = lines.Sum(l => l.ReceivingNow);
        if (totalReceived <= 0)
            throw new InvalidOperationException("Total amount received must be greater than zero.");

        if (lines.Any(l => l.ReceivingNow < 0))
            throw new InvalidOperationException("Line receiving amount cannot be negative.");

        using var db = _dbFactory.CreateConnection();
        db.Open();
        using var trans = db.BeginTransaction();
        try
        {
            // Concurrency & double-click lock per (MainID, StudentID)
            string lockResource = $"FeeRcv_{voucher.MainEntryID}_{voucher.StudentID}";
            await db.ExecuteAsync(
                "EXEC sp_getapplock @Resource = @Res, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000;",
                new { Res = lockResource }, trans);

            // Guard 1: Ensure this voucher is still the student's LATEST voucher (not superseded)
            int newerCount = await db.ExecuteScalarAsync<int>(@"
                SELECT COUNT(1)
                FROM dbo.FeeVouchers_Main m2
                INNER JOIN dbo.FeeVouchers_Detail d2 ON d2.FV_M_RefID = m2.EntryID AND d2.StudentID = @StudentID
                WHERE m2.FeeVoucherDT > (SELECT FeeVoucherDT FROM dbo.FeeVouchers_Main WHERE EntryID = @MainID);",
                new { MainID = voucher.MainEntryID, voucher.StudentID }, trans);

            if (newerCount > 0)
                throw new InvalidOperationException("This voucher is superseded by a newer month's voucher. Please receive payment on the student's latest voucher.");

            // Guard 2: Verify live remaining BalanceDue (prevents overpayment after Discount / AdvanceAdjusted / double-click)
            int liveBalanceDue = await db.ExecuteScalarAsync<int>(@"
                SELECT ISNULL((SELECT TOP 1 Amount FROM dbo.FeeVouchers_Detail WHERE FV_M_RefID = @MainID AND StudentID = @StudentID AND FV_T_RefID = 13), 0)
                     - ISNULL((SELECT SUM(AdvanceAdjusted) FROM dbo.FeeVouchers_Main_Students_Advances_Adjustments WHERE FV_M_RefID = @MainID AND StudentID = @StudentID), 0)
                     - ISNULL((SELECT SUM(AmountReceived_Total) FROM dbo.FeeVouchers_Receiving WHERE FV_M_RefID = @MainID AND StudentID = @StudentID), 0);",
                new { MainID = voucher.MainEntryID, voucher.StudentID }, trans);

            if (totalReceived > liveBalanceDue)
                throw new InvalidOperationException($"Amount received (Rs. {totalReceived:N0}) exceeds the voucher's remaining payable balance (Rs. {Math.Max(0, liveBalanceDue):N0}).");

            int rcvId = await db.ExecuteScalarAsync<int>(@"
                INSERT INTO dbo.FeeVouchers_Receiving (FV_M_RefID, DT, UserName, MachineName, DTEntry, AmountReceived_Total, StudentID)
                VALUES (@MainID, @DT, @UserName, @MachineName, GETDATE(), @Amount, @StudentID);
                SELECT CAST(SCOPE_IDENTITY() AS INT);",
                new
                {
                    MainID = voucher.MainEntryID,
                    DT = receiveDate,
                    UserName = userName,
                    MachineName = Environment.MachineName,
                    Amount = totalReceived,
                    voucher.StudentID
                }, trans);

            foreach (var line in lines.Where(l => l.ReceivingNow > 0))
            {
                await db.ExecuteAsync(@"
                    INSERT INTO dbo.FeeVouchers_Receiving_Detail (FV_R_RefID, FV_D_RefID, AmountReceived)
                    VALUES (@RcvID, @DetID, @Amt);",
                    new { RcvID = rcvId, DetID = line.DetailEntryID, Amt = line.ReceivingNow }, trans);
            }

            // FIFO Settlement: If payment was received against Pending (FV_T_RefID = 8), allocate to oldest unpaid months first
            int pendingPaid = lines.Where(l => l.FV_T_RefID == 8).Sum(l => l.ReceivingNow);
            if (pendingPaid > 0)
            {
                var olderPendingMonths = await GetStudentMonthWisePendingInternalAsync(
                    db, trans, voucher.StudentID, includeCurrentLatest: false, excludeMainId: voucher.MainEntryID);

                int remainingToAllocate = pendingPaid;
                foreach (var oldMonth in olderPendingMonths)
                {
                    if (remainingToAllocate <= 0) break;
                    int alloc = Math.Min(remainingToAllocate, oldMonth.RemainingPending);
                    if (alloc <= 0) continue;

                    await db.ExecuteAsync(@"
                        INSERT INTO dbo.FeeVouchers_Pending_FIFO_Allocations
                            (FV_R_RefID, SourceMainID, TargetMainID, StudentID, TargetMonthDT, AllocatedAmount)
                        VALUES (@RcvID, @SourceMainID, @TargetMainID, @StudentID, @TargetMonthDT, @Alloc);",
                        new
                        {
                            RcvID = rcvId,
                            SourceMainID = voucher.MainEntryID,
                            TargetMainID = oldMonth.MainEntryID,
                            voucher.StudentID,
                            TargetMonthDT = oldMonth.MonthDT,
                            Alloc = alloc
                        }, trans);

                    remainingToAllocate -= alloc;
                }
            }

            trans.Commit();
            return rcvId;
        }
        catch
        {
            trans.Rollback();
            throw;
        }
    }

    public async Task<List<AdvanceEntryDto>> GetRecentAdvancesAsync()
    {
        using var db = _dbFactory.CreateConnection();
        return (await db.QueryAsync<AdvanceEntryDto>(@"
            SELECT TOP 100 a.EntryID, a.StudentID, s.StudentName, ISNULL(c.ClassName, '') AS ClassName, a.DT, ISNULL(a.Amount, 0) AS Amount
            FROM dbo.Students_Advances_Received a
            INNER JOIN dbo.Students s ON s.EntryID = a.StudentID
            LEFT JOIN dbo.Classes c ON c.EntryID = s.ClassID
            ORDER BY a.DT DESC, a.EntryID DESC;")).ToList();
    }

    public async Task<int> GetStudentAdvanceBalanceAsync(int studentId)
    {
        using var db = _dbFactory.CreateConnection();
        return await db.ExecuteScalarAsync<int>(@"
            SELECT ISNULL((SELECT SUM(Amount) FROM dbo.Students_Advances_Received WHERE StudentID = @StudentID), 0)
                 - ISNULL((SELECT SUM(AdvanceAdjusted) FROM dbo.FeeVouchers_Main_Students_Advances_Adjustments WHERE StudentID = @StudentID), 0);",
            new { StudentID = studentId });
    }

    public async Task SaveAdvanceAsync(int studentId, DateTime dt, int amount)
    {
        if (studentId <= 0 || amount <= 0)
            throw new InvalidOperationException("Please select a student and enter a valid amount.");

        using var db = _dbFactory.CreateConnection();
        await db.ExecuteAsync(@"
            INSERT INTO dbo.Students_Advances_Received (StudentID, DT, Amount)
            VALUES (@StudentID, @DT, @Amount);",
            new { StudentID = studentId, DT = dt, Amount = amount });
    }
}
