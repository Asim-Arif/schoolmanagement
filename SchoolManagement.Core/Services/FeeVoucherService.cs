using Dapper;
using SchoolManagement.Core.Data;
using SchoolManagement.Core.Models;

namespace SchoolManagement.Core.Services;

public class VoucherLineDto
{
    public int EntryID { get; set; }
    public int FV_T_RefID { get; set; }
    public string Description { get; set; } = string.Empty;
    public byte FieldType { get; set; }
    public int Amount { get; set; }
}

public class StudentVoucherDto
{
    public int MainEntryID { get; set; }
    public int StudentID { get; set; }
    public string StudentName { get; set; } = string.Empty;
    public string FatherName { get; set; } = string.Empty;
    public string FatherCNIC { get; set; } = string.Empty;
    public string CellPhoneNo { get; set; } = string.Empty;
    public int ClassID { get; set; }
    public string ClassName { get; set; } = string.Empty;
    public string Section { get; set; } = string.Empty;
    public bool Sibling { get; set; }
    public DateTime FeeVoucherDT { get; set; }
    public DateTime DueDT { get; set; }
    public int NoOfMonths { get; set; } = 1;
    public string Note { get; set; } = string.Empty;
    public int AdvanceAdjusted { get; set; }
    public int AdvanceBalance { get; set; }
    public int TotalAmount { get; set; }
    public int AmountReceived { get; set; }
    public bool IsSuperseded { get; set; }
    public bool IsLocked => AmountReceived > 0 || IsSuperseded;
    public int Payable => Math.Max(0, TotalAmount - AdvanceAdjusted);
    public int BalanceDue => Math.Max(0, Payable - AmountReceived);
    public List<VoucherLineDto> Lines { get; set; } = new();
}

public interface IFeeVoucherService
{
    Task<(bool Exists, int MainEntryId, DateTime DueDT, int NoOfMonths, string Note, List<StudentVoucherDto> Vouchers)> LoadClassVouchersAsync(int year, int month, int classId, string section);
    Task<int> GenerateClassVouchersAsync(int year, int month, int classId, string section, DateTime dueDate, int noOfMonths, string note);
    Task SaveStudentVoucherAsync(StudentVoucherDto voucher);
    Task UpdateBatchHeaderAsync(int mainEntryId, DateTime dueDate, string note);
    Task<List<StudentVoucherDto>> GetSiblingVouchersForMonthAsync(int year, int month);
}

public class FeeVoucherService : IFeeVoucherService
{
    private readonly IDbConnectionFactory _dbFactory;
    private readonly IFeeTemplateService _templateService;
    private readonly ISettingsService _settingsService;

    public FeeVoucherService(IDbConnectionFactory dbFactory, IFeeTemplateService templateService, ISettingsService settingsService)
    {
        _dbFactory = dbFactory;
        _templateService = templateService;
        _settingsService = settingsService;
    }

    public async Task<(bool Exists, int MainEntryId, DateTime DueDT, int NoOfMonths, string Note, List<StudentVoucherDto> Vouchers)> LoadClassVouchersAsync(
        int year, int month, int classId, string section)
    {
        using var db = _dbFactory.CreateConnection();
        var main = await db.QueryFirstOrDefaultAsync<(int EntryID, DateTime FeeVoucherDT, DateTime DueDT, int NoOfMonths, string? Note)>(@"
            SELECT TOP 1 m.EntryID, m.FeeVoucherDT, ISNULL(m.DueDT, DATEADD(DAY, 10, m.FeeVoucherDT)) AS DueDT,
                   ISNULL(m.NoOfMonths, 1) AS NoOfMonths, m.Note
            FROM dbo.FeeVouchers_Main m
            LEFT JOIN dbo.FeeVouchers_Main_Months mm ON mm.FV_M_RefID = m.EntryID
            WHERE m.ClassID = @ClassID AND ISNULL(m.Section, '') = @Section
              AND (
                  (YEAR(m.FeeVoucherDT) = @Year AND MONTH(m.FeeVoucherDT) = @Month)
                  OR (YEAR(mm.FeeVoucherDT) = @Year AND MONTH(mm.FeeVoucherDT) = @Month)
              )
            ORDER BY m.EntryID DESC;",
            new { Year = year, Month = month, ClassID = classId, Section = section ?? string.Empty });

        if (main.EntryID == 0)
        {
            var settings = await _settingsService.GetSettingsAsync();
            int dueDay = Math.Clamp(settings.DefaultDueDay, 1, DateTime.DaysInMonth(year, month));
            return (false, 0, new DateTime(year, month, dueDay), 1, settings.DefaultVoucherNote, new List<StudentVoucherDto>());
        }

        var rows = (await db.QueryAsync(@"
            SELECT d.EntryID, d.FV_M_RefID, d.StudentID, d.FV_T_RefID,
                   ISNULL(NULLIF(LTRIM(RTRIM(d.Description)), ''), t.Description) AS Description,
                   ISNULL(t.FieldType, 0) AS FieldType,
                   ISNULL(d.Amount, 0) AS Amount,
                   s.StudentName, ISNULL(s.FatherName, '') AS FatherName, ISNULL(s.FatherCNIC, '') AS FatherCNIC,
                   ISNULL(s.CellPhoneNo, '') AS CellPhoneNo, ISNULL(s.Sibling, 0) AS Sibling,
                   c.ClassName,
                   ISNULL(adj.AdvanceAdjusted, 0) AS AdvanceAdjusted,
                   ISNULL(adj.AdvanceBalance, 0) AS AdvanceBalance,
                   ISNULL(rcv.AmtRcvd, 0) AS AmountReceived,
                   CASE WHEN EXISTS (
                       SELECT 1 FROM dbo.FeeVouchers_Main m2
                       INNER JOIN dbo.FeeVouchers_Detail d2 ON d2.FV_M_RefID = m2.EntryID AND d2.StudentID = d.StudentID
                       WHERE m2.FeeVoucherDT > @CurrentDT
                   ) THEN CAST(1 AS BIT) ELSE CAST(0 AS BIT) END AS IsSuperseded
            FROM dbo.FeeVouchers_Detail d
            INNER JOIN dbo.Students s ON s.EntryID = d.StudentID
            LEFT JOIN dbo.Classes c ON c.EntryID = @ClassID
            LEFT JOIN dbo.FeeVoucher_Template t ON t.EntryID = d.FV_T_RefID
            LEFT JOIN dbo.FeeVouchers_Main_Students_Advances_Adjustments adj ON adj.FV_M_RefID = d.FV_M_RefID AND adj.StudentID = d.StudentID
            LEFT JOIN (
                SELECT FV_M_RefID, StudentID, SUM(ISNULL(AmountReceived_Total, 0)) AS AmtRcvd
                FROM dbo.FeeVouchers_Receiving
                GROUP BY FV_M_RefID, StudentID
            ) rcv ON rcv.FV_M_RefID = d.FV_M_RefID AND rcv.StudentID = d.StudentID
            WHERE d.FV_M_RefID = @MainID
            ORDER BY s.StudentName, ISNULL(t.SortOrder, d.FV_T_RefID), d.FV_T_RefID;",
            new { MainID = main.EntryID, ClassID = classId, CurrentDT = main.FeeVoucherDT })).ToList();

        var grouped = rows
            .GroupBy(r => (int)r.StudentID)
            .Select(g =>
            {
                var first = g.First();
                var lines = g.Select(r => new VoucherLineDto
                {
                    EntryID = (int)r.EntryID,
                    FV_T_RefID = (int)r.FV_T_RefID,
                    Description = (string)(r.Description ?? string.Empty),
                    FieldType = (byte)r.FieldType,
                    Amount = (int)r.Amount
                }).ToList();

                int total = lines.FirstOrDefault(l => l.FV_T_RefID == 13)?.Amount
                    ?? lines.Where(l => l.FieldType == 0).Sum(l => l.Amount) - lines.Where(l => l.FieldType == 2).Sum(l => l.Amount);

                return new StudentVoucherDto
                {
                    MainEntryID = main.EntryID,
                    StudentID = g.Key,
                    StudentName = (string)(first.StudentName ?? string.Empty),
                    FatherName = (string)(first.FatherName ?? string.Empty),
                    FatherCNIC = (string)(first.FatherCNIC ?? string.Empty),
                    CellPhoneNo = (string)(first.CellPhoneNo ?? string.Empty),
                    ClassID = classId,
                    ClassName = (string)(first.ClassName ?? string.Empty),
                    Section = section ?? string.Empty,
                    Sibling = (bool)first.Sibling,
                    FeeVoucherDT = main.FeeVoucherDT,
                    DueDT = main.DueDT,
                    NoOfMonths = main.NoOfMonths,
                    Note = main.Note ?? string.Empty,
                    AdvanceAdjusted = (int)first.AdvanceAdjusted,
                    AdvanceBalance = (int)first.AdvanceBalance,
                    TotalAmount = total,
                    AmountReceived = (int)first.AmountReceived,
                    IsSuperseded = (bool)first.IsSuperseded,
                    Lines = lines
                };
            })
            .OrderBy(v => v.StudentName)
            .ToList();

        return (true, main.EntryID, main.DueDT, main.NoOfMonths, main.Note ?? string.Empty, grouped);
    }

    public async Task<int> GenerateClassVouchersAsync(
        int year, int month, int classId, string section, DateTime dueDate, int noOfMonths, string note)
    {
        bool finalized = await _templateService.IsMonthlyTemplateFinalizedAsync(year, month);
        if (!finalized)
            throw new InvalidOperationException($"Please finalize the Monthly General Template for {new DateTime(year, month, 1):MMMM yyyy} before generating vouchers.");

        if (noOfMonths < 1) noOfMonths = 1;

        var settings = await _settingsService.GetSettingsAsync();
        var effectiveTemplate = (await _templateService.GetEffectiveClassTemplateAsync(year, month, classId))
            .Where(t => t.IsActive)
            .ToList();

        DateTime voucherDate = new DateTime(year, month, 1);

        using var db = _dbFactory.CreateConnection();
        db.Open();
        using var trans = db.BeginTransaction();
        try
        {
            // Prevent duplicate or overlapping multi-month batch generation (checks both FeeVouchers_Main and FeeVouchers_Main_Months)
            for (int m = 0; m < noOfMonths; m++)
            {
                DateTime targetDt = voucherDate.AddMonths(m);
                int existingId = await db.QueryFirstOrDefaultAsync<int>(@"
                    SELECT TOP 1 m.EntryID
                    FROM dbo.FeeVouchers_Main m
                    LEFT JOIN dbo.FeeVouchers_Main_Months mm ON mm.FV_M_RefID = m.EntryID
                    WHERE m.ClassID = @ClassID AND ISNULL(m.Section, '') = @Section
                      AND (
                          (YEAR(m.FeeVoucherDT) = @Year AND MONTH(m.FeeVoucherDT) = @Month)
                          OR (YEAR(mm.FeeVoucherDT) = @Year AND MONTH(mm.FeeVoucherDT) = @Month)
                      );",
                    new { Year = targetDt.Year, Month = targetDt.Month, ClassID = classId, Section = section ?? string.Empty }, trans);

                if (existingId > 0)
                    throw new InvalidOperationException($"Vouchers have already been generated covering {targetDt:MMMM yyyy} for this Class and Section.");
            }

            var activeStudents = (await db.QueryAsync<StudentModel>(@"
                SELECT EntryID, StudentName, ISNULL(MonthlyTutionFee, 0) AS MonthlyTutionFee,
                       ISNULL(VanCharges, 0) AS VanCharges, ISNULL(PendingCharges, 0) AS PendingCharges,
                       ISNULL(Sibling, 0) AS Sibling
                FROM dbo.Students
                WHERE ClassID = @ClassID AND ISNULL(Section, '') = @Section AND ISNULL(Active, 0) = 1
                ORDER BY StudentName;",
                new { ClassID = classId, Section = section ?? string.Empty }, trans)).ToList();

            if (activeStudents.Count == 0)
                throw new InvalidOperationException("No active students found for the selected Class and Section.");

            int mainId = await db.ExecuteScalarAsync<int>(@"
                INSERT INTO dbo.FeeVouchers_Main (FeeVoucherDT, ClassID, Section, DueDT, Note, NoOfMonths)
                VALUES (@DT, @ClassID, @Section, @DueDT, @Note, @NoOfMonths);
                SELECT CAST(SCOPE_IDENTITY() AS INT);",
                new { DT = voucherDate, ClassID = classId, Section = section ?? string.Empty, DueDT = dueDate, Note = note ?? string.Empty, NoOfMonths = noOfMonths }, trans);

            for (int m = 0; m < noOfMonths; m++)
            {
                await db.ExecuteAsync(
                    "INSERT INTO dbo.FeeVouchers_Main_Months (FV_M_RefID, FeeVoucherDT) VALUES (@MainID, @DT);",
                    new { MainID = mainId, DT = voucherDate.AddMonths(m) }, trans);
            }

            foreach (var st in activeStudents)
            {
                int prevCount = await db.ExecuteScalarAsync<int>(
                    "SELECT COUNT(1) FROM dbo.FeeVouchers_Detail WHERE StudentID = @StudentID",
                    new { StudentID = st.EntryID }, trans);

                int pendingCharges = 0;
                int fine = 0;

                if (prevCount == 0)
                {
                    pendingCharges = st.PendingCharges;
                }
                else
                {
                    var lastVoucher = await db.QueryFirstOrDefaultAsync<(int MainID, DateTime FeeVoucherDT, int TotalAmount, int TotalReceived)>(@"
                        SELECT TOP 1
                               m.EntryID AS MainID,
                               m.FeeVoucherDT,
                               ISNULL(tot.Amount, 0) AS TotalAmount,
                               ISNULL((SELECT SUM(ISNULL(r.AmountReceived_Total, 0)) FROM dbo.FeeVouchers_Receiving r WHERE r.FV_M_RefID = m.EntryID AND r.StudentID = @StudentID), 0) AS TotalReceived
                        FROM dbo.FeeVouchers_Main m
                        INNER JOIN dbo.FeeVouchers_Detail tot ON tot.FV_M_RefID = m.EntryID AND tot.StudentID = @StudentID AND tot.FV_T_RefID = 13
                        WHERE m.FeeVoucherDT < @CurrentDT
                        ORDER BY m.FeeVoucherDT DESC, m.EntryID DESC;",
                        new { StudentID = st.EntryID, CurrentDT = voucherDate }, trans);

                    if (lastVoucher.MainID > 0)
                    {
                        int lastAdvAdj = await db.ExecuteScalarAsync<int>(@"
                            SELECT ISNULL(SUM(AdvanceAdjusted), 0)
                            FROM dbo.FeeVouchers_Main_Students_Advances_Adjustments
                            WHERE StudentID = @StudentID AND FV_M_RefID = @MainID;",
                            new { StudentID = st.EntryID, MainID = lastVoucher.MainID }, trans);

                        pendingCharges = Math.Max(0, lastVoucher.TotalAmount - lastVoucher.TotalReceived - lastAdvAdj);
                        if (lastVoucher.TotalReceived == 0 && lastAdvAdj == 0 && pendingCharges > 0)
                        {
                            fine = settings.DefaultLateFine;
                        }
                    }
                }

                // Build lines from effective Monthly + Per-Class Template
                var lines = new List<VoucherLineDto>();
                foreach (var t in effectiveTemplate)
                {
                    int amt = t.Amount;
                    if (t.FV_T_RefID == 1) amt = st.MonthlyTutionFee * noOfMonths;
                    else if (t.FV_T_RefID == 5) amt = st.VanCharges;
                    else if (t.FV_T_RefID == 8) amt = pendingCharges;
                    else if (t.FV_T_RefID == 11) amt = fine;

                    lines.Add(new VoucherLineDto
                    {
                        FV_T_RefID = t.FV_T_RefID,
                        Description = t.Description,
                        FieldType = t.FieldType,
                        Amount = amt
                    });
                }

                RecalculateTotals(lines);

                foreach (var line in lines)
                {
                    await db.ExecuteAsync(@"
                        INSERT INTO dbo.FeeVouchers_Detail (FV_M_RefID, StudentID, FV_T_RefID, Amount, Description)
                        VALUES (@MainID, @StudentID, @TId, @Amt, @Desc);",
                        new { MainID = mainId, StudentID = st.EntryID, TId = line.FV_T_RefID, Amt = line.Amount, Desc = line.Description }, trans);
                }

                // Adjust available student advance balance automatically
                int availAdv = await db.ExecuteScalarAsync<int>(@"
                    SELECT ISNULL((SELECT SUM(Amount) FROM dbo.Students_Advances_Received WHERE StudentID = @StudentID), 0)
                         - ISNULL((SELECT SUM(AdvanceAdjusted) FROM dbo.FeeVouchers_Main_Students_Advances_Adjustments WHERE StudentID = @StudentID), 0);",
                    new { StudentID = st.EntryID }, trans);

                int grandTotal = lines.FirstOrDefault(l => l.FV_T_RefID == 13)?.Amount ?? 0;
                if (availAdv > 0 && grandTotal > 0)
                {
                    int adj = Math.Min(availAdv, grandTotal);
                    int rem = availAdv - adj;
                    await db.ExecuteAsync(@"
                        INSERT INTO dbo.FeeVouchers_Main_Students_Advances_Adjustments (FV_M_RefID, StudentID, AdvanceAdjusted, AdvanceBalance)
                        VALUES (@MainID, @StudentID, @Adj, @Bal);",
                        new { MainID = mainId, StudentID = st.EntryID, Adj = adj, Bal = rem }, trans);
                }
            }

            trans.Commit();
            return mainId;
        }
        catch
        {
            trans.Rollback();
            throw;
        }
    }

    public async Task SaveStudentVoucherAsync(StudentVoucherDto voucher)
    {
        RecalculateTotals(voucher.Lines);
        voucher.TotalAmount = voucher.Lines.FirstOrDefault(l => l.FV_T_RefID == 13)?.Amount ?? 0;

        using var db = _dbFactory.CreateConnection();
        db.Open();
        using var trans = db.BeginTransaction();
        try
        {
            // Guard: Block edits if payment has already been received or a newer month's voucher exists
            int paidCount = await db.ExecuteScalarAsync<int>(
                "SELECT COUNT(1) FROM dbo.FeeVouchers_Receiving WHERE FV_M_RefID = @MainID AND StudentID = @StudentID",
                new { MainID = voucher.MainEntryID, voucher.StudentID }, trans);
            if (paidCount > 0)
                throw new InvalidOperationException("Cannot edit this voucher because fee payment has already been received against it.");

            int newerCount = await db.ExecuteScalarAsync<int>(@"
                SELECT COUNT(1)
                FROM dbo.FeeVouchers_Main m2
                INNER JOIN dbo.FeeVouchers_Detail d2 ON d2.FV_M_RefID = m2.EntryID AND d2.StudentID = @StudentID
                WHERE m2.FeeVoucherDT > (SELECT FeeVoucherDT FROM dbo.FeeVouchers_Main WHERE EntryID = @MainID);",
                new { MainID = voucher.MainEntryID, voucher.StudentID }, trans);
            if (newerCount > 0)
                throw new InvalidOperationException("Cannot edit this voucher because a newer month's voucher has already carried its balance forward.");

            foreach (var line in voucher.Lines)
            {
                int rows = await db.ExecuteAsync(@"
                    UPDATE dbo.FeeVouchers_Detail
                    SET Amount = @Amount, Description = @Description
                    WHERE FV_M_RefID = @MainID AND StudentID = @StudentID AND FV_T_RefID = @TId;",
                    new { line.Amount, line.Description, MainID = voucher.MainEntryID, voucher.StudentID, TId = line.FV_T_RefID }, trans);

                if (rows == 0)
                {
                    await db.ExecuteAsync(@"
                        INSERT INTO dbo.FeeVouchers_Detail (FV_M_RefID, StudentID, FV_T_RefID, Amount, Description)
                        VALUES (@MainID, @StudentID, @TId, @Amount, @Description);",
                        new { MainID = voucher.MainEntryID, voucher.StudentID, TId = line.FV_T_RefID, line.Amount, line.Description }, trans);
                }
            }
            trans.Commit();
        }
        catch
        {
            trans.Rollback();
            throw;
        }
    }

    public async Task UpdateBatchHeaderAsync(int mainEntryId, DateTime dueDate, string note)
    {
        using var db = _dbFactory.CreateConnection();
        await db.ExecuteAsync(
            "UPDATE dbo.FeeVouchers_Main SET DueDT = @DueDT, Note = @Note WHERE EntryID = @EntryID",
            new { EntryID = mainEntryId, DueDT = dueDate, Note = note ?? string.Empty });
    }

    public async Task<List<StudentVoucherDto>> GetSiblingVouchersForMonthAsync(int year, int month)
    {
        using var db = _dbFactory.CreateConnection();
        var rows = (await db.QueryAsync(@"
            SELECT d.FV_M_RefID, d.StudentID, d.FV_T_RefID,
                   ISNULL(NULLIF(LTRIM(RTRIM(d.Description)), ''), t.Description) AS Description,
                   ISNULL(t.FieldType, 0) AS FieldType,
                   ISNULL(d.Amount, 0) AS Amount,
                   s.StudentName, ISNULL(s.FatherName, '') AS FatherName, ISNULL(s.FatherCNIC, '') AS FatherCNIC,
                   ISNULL(s.CellPhoneNo, '') AS CellPhoneNo,
                   c.ClassName, ISNULL(s.Section, '') AS Section,
                   m.FeeVoucherDT, ISNULL(m.DueDT, DATEADD(DAY, 10, m.FeeVoucherDT)) AS DueDT,
                   ISNULL(m.NoOfMonths, 1) AS NoOfMonths, ISNULL(m.Note, '') AS Note
            FROM dbo.FeeVouchers_Main m
            INNER JOIN dbo.FeeVouchers_Detail d ON d.FV_M_RefID = m.EntryID
            INNER JOIN dbo.Students s ON s.EntryID = d.StudentID
            LEFT JOIN dbo.Classes c ON c.EntryID = s.ClassID
            LEFT JOIN dbo.FeeVoucher_Template t ON t.EntryID = d.FV_T_RefID
            WHERE YEAR(m.FeeVoucherDT) = @Year AND MONTH(m.FeeVoucherDT) = @Month
              AND ISNULL(s.Sibling, 0) = 1
              AND LTRIM(RTRIM(ISNULL(s.FatherCNIC, ''))) <> ''
            ORDER BY s.FatherCNIC, s.StudentName, ISNULL(t.SortOrder, d.FV_T_RefID);",
            new { Year = year, Month = month })).ToList();

        return rows
            .GroupBy(r => (string)r.FatherCNIC)
            .Select(family =>
            {
                var first = family.First();
                var names = family.Select(x => $"{x.StudentName} ({x.ClassName})").Distinct().ToList();
                var summedLines = family
                    .GroupBy(x => new { TId = (int)x.FV_T_RefID, FieldType = (byte)x.FieldType })
                    .Select(lg => new VoucherLineDto
                    {
                        FV_T_RefID = lg.Key.TId,
                        Description = (string)(lg.First().Description ?? string.Empty),
                        FieldType = lg.Key.FieldType,
                        Amount = lg.Sum(x => (int)x.Amount)
                    })
                    .OrderBy(l => l.FV_T_RefID)
                    .ToList();

                RecalculateTotals(summedLines);
                int total = summedLines.FirstOrDefault(l => l.FV_T_RefID == 13)?.Amount ?? 0;

                return new StudentVoucherDto
                {
                    MainEntryID = (int)first.FV_M_RefID,
                    StudentID = (int)first.StudentID,
                    StudentName = string.Join(" + ", names),
                    FatherName = (string)(first.FatherName ?? string.Empty),
                    FatherCNIC = family.Key,
                    CellPhoneNo = (string)(first.CellPhoneNo ?? string.Empty),
                    ClassName = "Sibling Group",
                    Section = string.Empty,
                    Sibling = true,
                    FeeVoucherDT = (DateTime)first.FeeVoucherDT,
                    DueDT = (DateTime)first.DueDT,
                    NoOfMonths = (int)first.NoOfMonths,
                    Note = (string)(first.Note ?? string.Empty),
                    TotalAmount = total,
                    Lines = summedLines
                };
            })
            .ToList();
    }

    public static void RecalculateTotals(List<VoucherLineDto> lines)
    {
        int running = 0;
        foreach (var l in lines)
        {
            if (l.FieldType == 0) running += l.Amount;
            else if (l.FieldType == 2) running -= l.Amount;
            else if (l.FieldType == 1) l.Amount = running;
        }
    }
}
