using Dapper;
using SchoolManagement.Core.Data;
using SchoolManagement.Core.Models;

namespace SchoolManagement.Core.Services;

public class StudentFilter
{
    public int? ClassID { get; set; }
    public string? Section { get; set; }
    public bool ShowInactive { get; set; }
    public string SiblingMode { get; set; } = "All"; // All, FullFee, Sibling
    public string? SearchText { get; set; }
}

public class AdmissionVoucherLineModel
{
    public int FV_T_RefID { get; set; }
    public string Description { get; set; } = string.Empty;
    public byte FieldType { get; set; }
    public int Amount { get; set; }
}

public interface IStudentService
{
    Task<List<StudentModel>> GetStudentsAsync(StudentFilter filter);
    Task<List<string>> GetSectionsAsync(int? classId = null);
    Task<StudentModel?> GetByIdAsync(int entryId);
    Task<int> SaveStudentAsync(StudentModel student);
    Task<List<InActiveReasonModel>> GetInActiveReasonsAsync();
    Task SetStudentActiveStateAsync(int studentId, bool active, DateTime date, string remarks, int reasonType, string userName);
    Task<(int MainEntryId, DateTime VoucherDate, DateTime DueDate, List<AdmissionVoucherLineModel> Lines)> GetAdmissionVoucherAsync(int studentId);
    Task<int> SaveAdmissionVoucherAsync(int studentId, DateTime voucherDate, DateTime dueDate, List<AdmissionVoucherLineModel> lines);
}

public class StudentService : IStudentService
{
    private readonly IDbConnectionFactory _dbFactory;

    public StudentService(IDbConnectionFactory dbFactory)
    {
        _dbFactory = dbFactory;
    }

    public async Task<List<StudentModel>> GetStudentsAsync(StudentFilter filter)
    {
        using var db = _dbFactory.CreateConnection();
        var sql = @"
            SELECT s.EntryID, s.StudentName, s.DOB, s.Gender, s.MailingAddress, s.Email,
                   s.ResidencyPhoneNo, s.CellPhoneNo, s.AlternatePhoneNo,
                   s.FatherName, s.MotherName, s.FatherCNIC, s.MotherCNIC,
                   s.FatherOccupation, s.FatherWorkAddress, s.FatherWorkPhoneNo,
                   s.MotherOccupation, s.MotherWorkAddress, s.MotherWorkPhoneNo,
                   s.GuardianName, s.GuardianCNIC, s.GuardianOccupation,
                   s.GuardianWorkAddress, s.GuardianWorkPhoneNo,
                   s.ClassID, c.ClassName, s.Section, s.DTAdmission,
                   ISNULL(s.Active, 0) AS Active,
                   ISNULL(s.MonthlyTutionFee, 0) AS MonthlyTutionFee,
                   ISNULL(s.VanCharges, 0) AS VanCharges,
                   ISNULL(s.Sibling, 0) AS Sibling,
                   s.Sibling_RefID, s.VanNo,
                   ISNULL(s.PendingCharges, 0) AS PendingCharges,
                   s.DiscontinuedOn
            FROM dbo.Students s
            LEFT JOIN dbo.Classes c ON c.EntryID = s.ClassID
            WHERE 1 = 1";

        var p = new DynamicParameters();

        if (!filter.ShowInactive)
            sql += " AND ISNULL(s.Active, 0) = 1";

        if (filter.ClassID.HasValue && filter.ClassID.Value > 0)
        {
            sql += " AND s.ClassID = @ClassID";
            p.Add("ClassID", filter.ClassID.Value);
        }

        if (!string.IsNullOrWhiteSpace(filter.Section))
        {
            sql += " AND ISNULL(s.Section, '') = @Section";
            p.Add("Section", filter.Section.Trim());
        }

        if (filter.SiblingMode == "FullFee")
            sql += " AND ISNULL(s.Sibling, 0) = 0";
        else if (filter.SiblingMode == "Sibling")
            sql += " AND ISNULL(s.Sibling, 0) = 1";

        if (!string.IsNullOrWhiteSpace(filter.SearchText))
        {
            sql += @" AND (
                s.StudentName LIKE @Q OR
                ISNULL(s.FatherName, '') LIKE @Q OR
                ISNULL(s.FatherCNIC, '') LIKE @Q OR
                ISNULL(s.CellPhoneNo, '') LIKE @Q OR
                CAST(s.EntryID AS VARCHAR(20)) LIKE @Q
            )";
            p.Add("Q", $"%{filter.SearchText.Trim()}%");
        }

        sql += " ORDER BY ISNULL(c.ClassNo, 999), s.ClassID, s.Section, s.StudentName;";

        return (await db.QueryAsync<StudentModel>(sql, p)).ToList();
    }

    public async Task<List<string>> GetSectionsAsync(int? classId = null)
    {
        using var db = _dbFactory.CreateConnection();
        string sql = "SELECT DISTINCT LTRIM(RTRIM(Section)) AS Section FROM dbo.Students WHERE Section IS NOT NULL AND LTRIM(RTRIM(Section)) <> ''";
        if (classId.HasValue && classId.Value > 0)
            sql += " AND ClassID = @ClassID";
        sql += " ORDER BY Section";
        return (await db.QueryAsync<string>(sql, new { ClassID = classId })).ToList();
    }

    public async Task<StudentModel?> GetByIdAsync(int entryId)
    {
        using var db = _dbFactory.CreateConnection();
        return await db.QueryFirstOrDefaultAsync<StudentModel>(
            @"SELECT s.*, c.ClassName
              FROM dbo.Students s
              LEFT JOIN dbo.Classes c ON c.EntryID = s.ClassID
              WHERE s.EntryID = @EntryID",
            new { EntryID = entryId });
    }

    public async Task<int> SaveStudentAsync(StudentModel student)
    {
        using var db = _dbFactory.CreateConnection();
        if (student.EntryID == 0)
        {
            const string insertSql = @"
                INSERT INTO dbo.Students (
                    StudentName, DOB, Gender, MailingAddress, Email,
                    ResidencyPhoneNo, CellPhoneNo, AlternatePhoneNo,
                    FatherName, MotherName, FatherCNIC, MotherCNIC,
                    FatherOccupation, FatherWorkAddress, FatherWorkPhoneNo,
                    MotherOccupation, MotherWorkAddress, MotherWorkPhoneNo,
                    GuardianName, GuardianCNIC, GuardianOccupation, GuardianWorkAddress, GuardianWorkPhoneNo,
                    ClassID, Section, DTAdmission, StudentPic, Active,
                    MonthlyTutionFee, VanCharges, Sibling, Sibling_RefID, VanNo, PendingCharges
                ) VALUES (
                    @StudentName, @DOB, @Gender, @MailingAddress, @Email,
                    @ResidencyPhoneNo, @CellPhoneNo, @AlternatePhoneNo,
                    @FatherName, @MotherName, @FatherCNIC, @MotherCNIC,
                    @FatherOccupation, @FatherWorkAddress, @FatherWorkPhoneNo,
                    @MotherOccupation, @MotherWorkAddress, @MotherWorkPhoneNo,
                    @GuardianName, @GuardianCNIC, @GuardianOccupation, @GuardianWorkAddress, @GuardianWorkPhoneNo,
                    @ClassID, @Section, @DTAdmission, @StudentPic, @Active,
                    @MonthlyTutionFee, @VanCharges, @Sibling, @Sibling_RefID, @VanNo, @PendingCharges
                );
                SELECT CAST(SCOPE_IDENTITY() AS INT);";
            return await db.ExecuteScalarAsync<int>(insertSql, student);
        }
        else
        {
            const string updateSql = @"
                UPDATE dbo.Students SET
                    StudentName = @StudentName, DOB = @DOB, Gender = @Gender,
                    MailingAddress = @MailingAddress, Email = @Email,
                    ResidencyPhoneNo = @ResidencyPhoneNo, CellPhoneNo = @CellPhoneNo, AlternatePhoneNo = @AlternatePhoneNo,
                    FatherName = @FatherName, MotherName = @MotherName, FatherCNIC = @FatherCNIC, MotherCNIC = @MotherCNIC,
                    FatherOccupation = @FatherOccupation, FatherWorkAddress = @FatherWorkAddress, FatherWorkPhoneNo = @FatherWorkPhoneNo,
                    MotherOccupation = @MotherOccupation, MotherWorkAddress = @MotherWorkAddress, MotherWorkPhoneNo = @MotherWorkPhoneNo,
                    GuardianName = @GuardianName, GuardianCNIC = @GuardianCNIC, GuardianOccupation = @GuardianOccupation,
                    GuardianWorkAddress = @GuardianWorkAddress, GuardianWorkPhoneNo = @GuardianWorkPhoneNo,
                    ClassID = @ClassID, Section = @Section, DTAdmission = @DTAdmission,
                    StudentPic = CASE WHEN @StudentPic IS NULL THEN StudentPic ELSE @StudentPic END,
                    Active = @Active, MonthlyTutionFee = @MonthlyTutionFee, VanCharges = @VanCharges,
                    Sibling = @Sibling, Sibling_RefID = @Sibling_RefID, VanNo = @VanNo, PendingCharges = @PendingCharges
                WHERE EntryID = @EntryID;";
            await db.ExecuteAsync(updateSql, student);
            return student.EntryID;
        }
    }

    public async Task<List<InActiveReasonModel>> GetInActiveReasonsAsync()
    {
        using var db = _dbFactory.CreateConnection();
        return (await db.QueryAsync<InActiveReasonModel>("SELECT EntryID, Reason FROM dbo.InActiveReasons ORDER BY EntryID")).ToList();
    }

    public async Task SetStudentActiveStateAsync(int studentId, bool active, DateTime date, string remarks, int reasonType, string userName)
    {
        using var db = _dbFactory.CreateConnection();
        db.Open();
        using var trans = db.BeginTransaction();
        try
        {
            if (active)
            {
                await db.ExecuteAsync(
                    "UPDATE dbo.Students SET Active = 1, DiscontinuedOn = NULL WHERE EntryID = @StudentID",
                    new { StudentID = studentId }, trans);
            }
            else
            {
                await db.ExecuteAsync(
                    "UPDATE dbo.Students SET Active = 0, DiscontinuedOn = @DT WHERE EntryID = @StudentID",
                    new { StudentID = studentId, DT = date }, trans);

                await db.ExecuteAsync(@"
                    INSERT INTO dbo.StudentInActiveDetails (StudentID, DT, InAciveRemarks, DTEntry, UserName, MachineName, InActiveType)
                    VALUES (@StudentID, @DT, @Remarks, GETDATE(), @UserName, @MachineName, @InActiveType);",
                    new
                    {
                        StudentID = studentId,
                        DT = date,
                        Remarks = remarks,
                        UserName = userName,
                        MachineName = Environment.MachineName,
                        InActiveType = (byte)reasonType
                    }, trans);
            }
            trans.Commit();
        }
        catch
        {
            trans.Rollback();
            throw;
        }
    }

    public async Task<(int MainEntryId, DateTime VoucherDate, DateTime DueDate, List<AdmissionVoucherLineModel> Lines)> GetAdmissionVoucherAsync(int studentId)
    {
        using var db = _dbFactory.CreateConnection();
        var main = await db.QueryFirstOrDefaultAsync<(int EntryID, DateTime FeeVoucherDT, DateTime DueDT)>(
            "SELECT TOP 1 EntryID, FeeVoucherDT, DueDT FROM dbo.Admission_FeeVouchers_Main WHERE StudentID = @StudentID ORDER BY EntryID DESC",
            new { StudentID = studentId });

        var templates = (await db.QueryAsync<FeeTemplateItemModel>(
            "SELECT EntryID, Description, FieldType, ISNULL(DefaultAmount, 0) AS DefaultAmount, ISNULL(SortOrder, EntryID) AS SortOrder, ISNULL(IsActive, 1) AS IsActive, ISNULL(IsSystem, 0) AS IsSystem FROM dbo.FeeVoucher_Template WHERE ISNULL(IsActive, 1) = 1 ORDER BY ISNULL(SortOrder, EntryID)")).ToList();

        Dictionary<int, int> existingAmounts = new();
        if (main.EntryID > 0)
        {
            existingAmounts = (await db.QueryAsync<(int FV_T_RefID, int Amount)>(
                "SELECT FV_T_RefID, ISNULL(Amount, 0) AS Amount FROM dbo.Admission_FeeVouchers_Detail WHERE FV_M_RefID = @MainID",
                new { MainID = main.EntryID })).ToDictionary(x => x.FV_T_RefID, x => x.Amount);
        }

        var student = await GetByIdAsync(studentId);
        var lines = new List<AdmissionVoucherLineModel>();
        foreach (var t in templates)
        {
            int amt = existingAmounts.TryGetValue(t.EntryID, out var ea) ? ea : 0;
            if (main.EntryID == 0 && student != null)
            {
                if (t.EntryID == 1) amt = student.MonthlyTutionFee;
                else if (t.EntryID == 5) amt = student.VanCharges;
            }
            lines.Add(new AdmissionVoucherLineModel
            {
                FV_T_RefID = t.EntryID,
                Description = t.Description,
                FieldType = t.FieldType,
                Amount = amt
            });
        }

        RecalculateAdmissionTotals(lines);
        return (
            main.EntryID,
            main.EntryID > 0 ? main.FeeVoucherDT : DateTime.Today,
            main.EntryID > 0 ? main.DueDT : DateTime.Today.AddDays(10),
            lines
        );
    }

    public async Task<int> SaveAdmissionVoucherAsync(int studentId, DateTime voucherDate, DateTime dueDate, List<AdmissionVoucherLineModel> lines)
    {
        RecalculateAdmissionTotals(lines);

        using var db = _dbFactory.CreateConnection();
        db.Open();
        using var trans = db.BeginTransaction();
        try
        {
            int mainId = await db.QueryFirstOrDefaultAsync<int>(
                "SELECT TOP 1 EntryID FROM dbo.Admission_FeeVouchers_Main WHERE StudentID = @StudentID AND MONTH(FeeVoucherDT) = @M AND YEAR(FeeVoucherDT) = @Y",
                new { StudentID = studentId, M = voucherDate.Month, Y = voucherDate.Year }, trans);

            if (mainId == 0)
            {
                mainId = await db.ExecuteScalarAsync<int>(@"
                    INSERT INTO dbo.Admission_FeeVouchers_Main (FeeVoucherDT, StudentID, DueDT)
                    VALUES (@DT, @StudentID, @DueDT);
                    SELECT CAST(SCOPE_IDENTITY() AS INT);",
                    new { DT = voucherDate, StudentID = studentId, DueDT = dueDate }, trans);
            }
            else
            {
                await db.ExecuteAsync(
                    "UPDATE dbo.Admission_FeeVouchers_Main SET FeeVoucherDT = @DT, DueDT = @DueDT WHERE EntryID = @EntryID",
                    new { EntryID = mainId, DT = voucherDate, DueDT = dueDate }, trans);
                await db.ExecuteAsync(
                    "DELETE FROM dbo.Admission_FeeVouchers_Detail WHERE FV_M_RefID = @MainID",
                    new { MainID = mainId }, trans);
            }

            foreach (var line in lines)
            {
                await db.ExecuteAsync(@"
                    INSERT INTO dbo.Admission_FeeVouchers_Detail (FV_M_RefID, FV_T_RefID, Amount)
                    VALUES (@MainID, @TId, @Amt);",
                    new { MainID = mainId, TId = line.FV_T_RefID, Amt = line.Amount }, trans);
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

    public static void RecalculateAdmissionTotals(List<AdmissionVoucherLineModel> lines)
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
