using Dapper;
using SchoolManagement.Core.Data;
using SchoolManagement.Core.Models;

namespace SchoolManagement.Core.Services;

public class StudentVoucherLedgerRow
{
    public int MainEntryID { get; set; }
    public DateTime FeeVoucherDT { get; set; }
    public DateTime DueDT { get; set; }
    public int NoOfMonths { get; set; } = 1;
    public string Note { get; set; } = string.Empty;
    public int PrevPending { get; set; }
    public int Discount { get; set; }
    public int TotalAmount { get; set; }
    public int OwnMonthCharges => Math.Max(0, TotalAmount - PrevPending);
    public int AdvanceAdjusted { get; set; }
    public int AdvanceBalance { get; set; }
    public int Payable => Math.Max(0, TotalAmount - AdvanceAdjusted);
    public int AmountReceived { get; set; }
    public int BalanceDue => Math.Max(0, Payable - AmountReceived);
    public bool IsSuperseded { get; set; }
    public List<VoucherLineDto> Lines { get; set; } = new();

    public string StatusLabel
    {
        get
        {
            if (BalanceDue == 0) return "Paid";
            if (IsSuperseded) return "Carried Fwd";
            if (AmountReceived > 0) return "Partial";
            return "Unpaid";
        }
    }

    public StudentVoucherDto ToStudentVoucherDto(StudentModel student) => new()
    {
        MainEntryID = MainEntryID,
        StudentID = student.EntryID,
        StudentName = student.StudentName,
        FatherName = student.FatherName ?? string.Empty,
        FatherCNIC = student.FatherCNIC ?? string.Empty,
        CellPhoneNo = student.CellPhoneNo ?? string.Empty,
        ClassID = student.ClassID,
        ClassName = student.ClassName ?? string.Empty,
        Section = student.Section ?? string.Empty,
        Sibling = student.Sibling,
        FeeVoucherDT = FeeVoucherDT,
        DueDT = DueDT,
        NoOfMonths = NoOfMonths,
        Note = Note,
        AdvanceAdjusted = AdvanceAdjusted,
        AdvanceBalance = AdvanceBalance,
        TotalAmount = TotalAmount,
        AmountReceived = AmountReceived,
        IsSuperseded = IsSuperseded,
        Lines = Lines
    };
}

public class StudentReceiptLedgerRow
{
    public int EntryID { get; set; }
    public int MainEntryID { get; set; }
    public DateTime ReceiveDate { get; set; }
    public DateTime VoucherMonthDT { get; set; }
    public int AmountReceived { get; set; }
    public string UserName { get; set; } = string.Empty;
}

public class StudentStatementRow
{
    public DateTime Date { get; set; }
    public int SortPriority { get; set; } // 0 = Opening, 1 = Voucher, 2 = Advance, 3 = Receipt
    public string EntryType { get; set; } = string.Empty; // Opening, Voucher, Payment, Advance
    public string Reference { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public int Debit { get; set; }
    public int Credit { get; set; }
    public int RunningBalance { get; set; }
}

public class StudentLedgerDto
{
    public StudentModel Student { get; set; } = new();
    public int OpeningPending { get; set; }
    public int TotalVouchersCount => Vouchers.Count;
    public long TotalOwnChargesBilled => OpeningPending + Vouchers.Sum(v => (long)v.OwnMonthCharges);
    public long TotalVoucherReceived => Receipts.Sum(r => (long)r.AmountReceived);
    public long TotalAdvanceDeposits => Advances.Sum(a => (long)a.Amount);
    public long TotalReceivedAll => TotalVoucherReceived + TotalAdvanceDeposits;
    public int CurrentBalanceDue { get; set; }
    public int AdvanceBalance { get; set; }

    public List<StudentVoucherLedgerRow> Vouchers { get; set; } = new();
    public List<StudentReceiptLedgerRow> Receipts { get; set; } = new();
    public List<AdvanceEntryDto> Advances { get; set; } = new();
    public List<MonthWisePendingItemDto> PendingMonths { get; set; } = new();
    public List<StudentStatementRow> Statement { get; set; } = new();
}

public interface IStudentLedgerService
{
    Task<StudentLedgerDto?> GetStudentLedgerAsync(int studentId);
}

public class StudentLedgerService : IStudentLedgerService
{
    private readonly IDbConnectionFactory _dbFactory;
    private readonly IStudentService _studentService;
    private readonly IFeeReceivingService _feeReceivingService;

    public StudentLedgerService(
        IDbConnectionFactory dbFactory,
        IStudentService studentService,
        IFeeReceivingService feeReceivingService)
    {
        _dbFactory = dbFactory;
        _studentService = studentService;
        _feeReceivingService = feeReceivingService;
    }

    public async Task<StudentLedgerDto?> GetStudentLedgerAsync(int studentId)
    {
        var student = await _studentService.GetByIdAsync(studentId);
        if (student == null) return null;

        using var db = _dbFactory.CreateConnection();

        // 1. Load all vouchers for this student (newest first for display)
        var vouchers = (await db.QueryAsync<StudentVoucherLedgerRow>(@"
            SELECT m.EntryID AS MainEntryID,
                   m.FeeVoucherDT,
                   ISNULL(m.DueDT, DATEADD(DAY, 10, m.FeeVoucherDT)) AS DueDT,
                   ISNULL(m.NoOfMonths, 1) AS NoOfMonths,
                   ISNULL(m.Note, '') AS Note,
                   ISNULL(pend.Amount, 0) AS PrevPending,
                   ISNULL(disc.Amount, 0) AS Discount,
                   ISNULL(tot.Amount, 0) AS TotalAmount,
                   ISNULL(adj.AdvanceAdjusted, 0) AS AdvanceAdjusted,
                   ISNULL(adj.AdvanceBalance, 0) AS AdvanceBalance,
                   ISNULL(rcv.AmtRcvd, 0) AS AmountReceived
            FROM dbo.FeeVouchers_Main m
            INNER JOIN dbo.FeeVouchers_Detail tot ON tot.FV_M_RefID = m.EntryID AND tot.StudentID = @StudentID AND tot.FV_T_RefID = 13
            LEFT JOIN dbo.FeeVouchers_Detail pend ON pend.FV_M_RefID = m.EntryID AND pend.StudentID = @StudentID AND pend.FV_T_RefID = 8
            LEFT JOIN dbo.FeeVouchers_Detail disc ON disc.FV_M_RefID = m.EntryID AND disc.StudentID = @StudentID AND disc.FV_T_RefID = 12
            LEFT JOIN dbo.FeeVouchers_Main_Students_Advances_Adjustments adj ON adj.FV_M_RefID = m.EntryID AND adj.StudentID = @StudentID
            LEFT JOIN (
                SELECT FV_M_RefID, SUM(ISNULL(AmountReceived_Total, 0)) AS AmtRcvd
                FROM dbo.FeeVouchers_Receiving
                WHERE StudentID = @StudentID
                GROUP BY FV_M_RefID
            ) rcv ON rcv.FV_M_RefID = m.EntryID
            ORDER BY m.FeeVoucherDT DESC, m.EntryID DESC;",
            new { StudentID = studentId })).ToList();

        // Mark superseded vouchers (any voucher older than the latest voucher)
        if (vouchers.Count > 1)
        {
            DateTime maxDt = vouchers.Max(v => v.FeeVoucherDT);
            int maxId = vouchers.Where(v => v.FeeVoucherDT == maxDt).Max(v => v.MainEntryID);
            foreach (var v in vouchers)
            {
                v.IsSuperseded = v.FeeVoucherDT < maxDt || (v.FeeVoucherDT == maxDt && v.MainEntryID < maxId);
            }
        }

        // 2. Load all voucher line items for this student in one query
        if (vouchers.Count > 0)
        {
            var allLines = (await db.QueryAsync(@"
                SELECT d.FV_M_RefID, d.EntryID, d.FV_T_RefID,
                       ISNULL(NULLIF(LTRIM(RTRIM(d.Description)), ''), t.Description) AS Description,
                       ISNULL(t.FieldType, 0) AS FieldType,
                       ISNULL(d.Amount, 0) AS Amount
                FROM dbo.FeeVouchers_Detail d
                LEFT JOIN dbo.FeeVoucher_Template t ON t.EntryID = d.FV_T_RefID
                WHERE d.StudentID = @StudentID
                ORDER BY d.FV_M_RefID, ISNULL(t.SortOrder, d.FV_T_RefID), d.FV_T_RefID;",
                new { StudentID = studentId })).ToList();

            var linesByMain = allLines
                .GroupBy(r => (int)r.FV_M_RefID)
                .ToDictionary(
                    g => g.Key,
                    g => g.Select(r => new VoucherLineDto
                    {
                        EntryID = (int)r.EntryID,
                        FV_T_RefID = (int)r.FV_T_RefID,
                        Description = (string)(r.Description ?? string.Empty),
                        FieldType = Convert.ToByte(r.FieldType),
                        Amount = Convert.ToInt32(r.Amount)
                    }).ToList());

            foreach (var v in vouchers)
            {
                if (linesByMain.TryGetValue(v.MainEntryID, out var lines))
                    v.Lines = lines;
            }
        }

        // 3. Load all payment receipts for this student
        var receipts = (await db.QueryAsync<StudentReceiptLedgerRow>(@"
            SELECT r.EntryID,
                   r.FV_M_RefID AS MainEntryID,
                   r.DT AS ReceiveDate,
                   m.FeeVoucherDT AS VoucherMonthDT,
                   ISNULL(r.AmountReceived_Total, 0) AS AmountReceived,
                   ISNULL(r.UserName, '') AS UserName
            FROM dbo.FeeVouchers_Receiving r
            INNER JOIN dbo.FeeVouchers_Main m ON m.EntryID = r.FV_M_RefID
            WHERE r.StudentID = @StudentID
            ORDER BY r.DT DESC, r.EntryID DESC;",
            new { StudentID = studentId })).ToList();

        // 4. Load all advance deposits for this student
        var advances = (await db.QueryAsync<AdvanceEntryDto>(@"
            SELECT a.EntryID, a.StudentID, s.StudentName, ISNULL(c.ClassName, '') AS ClassName,
                   a.DT, ISNULL(a.Amount, 0) AS Amount
            FROM dbo.Students_Advances_Received a
            INNER JOIN dbo.Students s ON s.EntryID = a.StudentID
            LEFT JOIN dbo.Classes c ON c.EntryID = s.ClassID
            WHERE a.StudentID = @StudentID
            ORDER BY a.DT DESC, a.EntryID DESC;",
            new { StudentID = studentId })).ToList();

        // 5. Load live month-wise pending arrears & advance balance
        var pendingMonths = await _feeReceivingService.GetStudentMonthWisePendingAsync(studentId);
        int advanceBalance = await _feeReceivingService.GetStudentAdvanceBalanceAsync(studentId);

        int currentBalanceDue = vouchers.Count > 0
            ? vouchers[0].BalanceDue
            : Math.Max(0, student.PendingCharges);

        // 6. Build chronological account statement (oldest -> newest)
        var vouchersAsc = vouchers.OrderBy(v => v.FeeVoucherDT).ThenBy(v => v.MainEntryID).ToList();
        int openingPending = vouchersAsc.Count > 0 ? vouchersAsc[0].PrevPending : Math.Max(0, student.PendingCharges);

        var statement = new List<StudentStatementRow>();
        if (openingPending > 0)
        {
            DateTime openDt = vouchersAsc.Count > 0 ? vouchersAsc[0].FeeVoucherDT : (student.DTAdmission ?? DateTime.Today);
            statement.Add(new StudentStatementRow
            {
                Date = openDt,
                SortPriority = 0,
                EntryType = "Opening",
                Reference = "-",
                Description = "Opening Pending Balance Carried Forward",
                Debit = openingPending,
                Credit = 0
            });
        }

        foreach (var v in vouchersAsc)
        {
            statement.Add(new StudentStatementRow
            {
                Date = v.FeeVoucherDT,
                SortPriority = 1,
                EntryType = "Voucher",
                Reference = $"FV #{v.MainEntryID}",
                Description = $"Fee Voucher — {v.FeeVoucherDT:MMMM yyyy}" + (v.Discount > 0 ? $" (Disc: {v.Discount:N0})" : ""),
                Debit = v.OwnMonthCharges,
                Credit = 0
            });
        }

        foreach (var a in advances)
        {
            statement.Add(new StudentStatementRow
            {
                Date = a.DT,
                SortPriority = 2,
                EntryType = "Advance",
                Reference = $"ADV #{a.EntryID}",
                Description = "Advance Fee Deposit",
                Debit = 0,
                Credit = a.Amount
            });
        }

        foreach (var r in receipts)
        {
            statement.Add(new StudentStatementRow
            {
                Date = r.ReceiveDate,
                SortPriority = 3,
                EntryType = "Payment",
                Reference = $"RCP #{r.EntryID}",
                Description = $"Fee Received (Against {r.VoucherMonthDT:MMM yyyy} Voucher)" + (string.IsNullOrWhiteSpace(r.UserName) ? "" : $" — {r.UserName}"),
                Debit = 0,
                Credit = r.AmountReceived
            });
        }

        statement = statement
            .OrderBy(x => x.Date)
            .ThenBy(x => x.SortPriority)
            .ToList();

        int running = 0;
        foreach (var row in statement)
        {
            running += row.Debit - row.Credit;
            row.RunningBalance = running;
        }

        return new StudentLedgerDto
        {
            Student = student,
            OpeningPending = openingPending,
            CurrentBalanceDue = currentBalanceDue,
            AdvanceBalance = advanceBalance,
            Vouchers = vouchers,
            Receipts = receipts,
            Advances = advances,
            PendingMonths = pendingMonths,
            Statement = statement
        };
    }
}
