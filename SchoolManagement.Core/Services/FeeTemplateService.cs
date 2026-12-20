using Dapper;
using SchoolManagement.Core.Data;
using SchoolManagement.Core.Models;

namespace SchoolManagement.Core.Services;

public class ClassHeadMatrixRow
{
    public int ClassID { get; set; }
    public string ClassName { get; set; } = string.Empty;
    public int? ClassNo { get; set; }
    public int Amount { get; set; }
    public string Description { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
}

public interface IFeeTemplateService
{
    Task<List<FeeTemplateItemModel>> GetGlobalTemplateAsync(bool includeInactive = true);
    Task SaveGlobalTemplateItemAsync(FeeTemplateItemModel item);
    Task<List<MonthlyTemplateItemModel>> GetOrInitializeMonthlyTemplateAsync(int year, int month);
    Task SaveMonthlyTemplateAsync(int year, int month, List<MonthlyTemplateItemModel> items, bool finalize, string userName);
    Task UnlockMonthlyTemplateAsync(int year, int month);
    Task<bool> IsMonthlyTemplateFinalizedAsync(int year, int month);
    Task<List<MonthlyClassOverrideModel>> GetEffectiveClassTemplateAsync(int year, int month, int classId);
    Task SaveClassOverridesAsync(int year, int month, int classId, List<MonthlyClassOverrideModel> items, string userName);
    Task<List<ClassHeadMatrixRow>> GetAllClassesMatrixForHeadAsync(int year, int month, int fvTRefId);
    Task<int> SaveAllClassesMatrixForHeadAsync(int year, int month, int fvTRefId, string customDescription, List<ClassHeadMatrixRow> rows, bool applyToExistingVouchers, string userName);
}

public class FeeTemplateService : IFeeTemplateService
{
    private readonly IDbConnectionFactory _dbFactory;

    public FeeTemplateService(IDbConnectionFactory dbFactory)
    {
        _dbFactory = dbFactory;
    }

    public async Task<List<FeeTemplateItemModel>> GetGlobalTemplateAsync(bool includeInactive = true)
    {
        using var db = _dbFactory.CreateConnection();
        string sql = @"
            SELECT EntryID, Description, ISNULL(FieldType, 0) AS FieldType,
                   ISNULL(DefaultAmount, 0) AS DefaultAmount,
                   ISNULL(SortOrder, EntryID) AS SortOrder,
                   ISNULL(IsActive, 1) AS IsActive,
                   ISNULL(IsSystem, 0) AS IsSystem
            FROM dbo.FeeVoucher_Template";
        if (!includeInactive)
            sql += " WHERE ISNULL(IsActive, 1) = 1";
        sql += " ORDER BY ISNULL(SortOrder, EntryID), EntryID;";
        return (await db.QueryAsync<FeeTemplateItemModel>(sql)).ToList();
    }

    public async Task SaveGlobalTemplateItemAsync(FeeTemplateItemModel item)
    {
        using var db = _dbFactory.CreateConnection();
        if (item.EntryID == 0)
        {
            const string insertSql = @"
                INSERT INTO dbo.FeeVoucher_Template (Description, FieldType, DefaultAmount, SortOrder, IsActive, IsSystem)
                VALUES (@Description, @FieldType, @DefaultAmount, @SortOrder, @IsActive, 0);";
            await db.ExecuteAsync(insertSql, item);
        }
        else
        {
            const string updateSql = @"
                UPDATE dbo.FeeVoucher_Template
                SET Description = @Description,
                    FieldType = CASE WHEN ISNULL(IsSystem, 0) = 1 THEN FieldType ELSE @FieldType END,
                    DefaultAmount = @DefaultAmount,
                    SortOrder = @SortOrder,
                    IsActive = CASE WHEN ISNULL(IsSystem, 0) = 1 THEN 1 ELSE @IsActive END
                WHERE EntryID = @EntryID;";
            await db.ExecuteAsync(updateSql, item);
        }
    }

    public async Task<bool> IsMonthlyTemplateFinalizedAsync(int year, int month)
    {
        using var db = _dbFactory.CreateConnection();
        int cnt = await db.ExecuteScalarAsync<int>(
            "SELECT COUNT(1) FROM dbo.FeeVoucher_MonthlyTemplate WHERE ApplyYear = @Year AND ApplyMonth = @Month AND IsFinalized = 1",
            new { Year = year, Month = month });
        return cnt > 0;
    }

    public async Task<List<MonthlyTemplateItemModel>> GetOrInitializeMonthlyTemplateAsync(int year, int month)
    {
        using var db = _dbFactory.CreateConnection();

        // Sync any missing heads from Global General Template into this month's template
        // (fast-path: skip the 13 INSERT checks if this month already has all global heads)
        int existingTemplateRows = await db.ExecuteScalarAsync<int>(
            "SELECT COUNT(1) FROM dbo.FeeVoucher_MonthlyTemplate WHERE ApplyYear = @Year AND ApplyMonth = @Month",
            new { Year = year, Month = month });

        int globalHeadCount = await db.ExecuteScalarAsync<int>("SELECT COUNT(1) FROM dbo.FeeVoucher_Template");

        if (existingTemplateRows < globalHeadCount)
        {
            bool alreadyFinalized = await IsMonthlyTemplateFinalizedAsync(year, month);
            if (!alreadyFinalized && existingTemplateRows == 0)
            {
                // If legacy/existing vouchers already exist for this month, auto-finalize the monthly template
                int existingBatches = await db.ExecuteScalarAsync<int>(
                    "SELECT COUNT(1) FROM dbo.FeeVouchers_Main WHERE YEAR(FeeVoucherDT) = @Year AND MONTH(FeeVoucherDT) = @Month",
                    new { Year = year, Month = month });
                if (existingBatches > 0)
                    alreadyFinalized = true;
            }

            var globals = await GetGlobalTemplateAsync(includeInactive: true);
            foreach (var g in globals)
            {
                await db.ExecuteAsync(@"
                    IF NOT EXISTS (SELECT 1 FROM dbo.FeeVoucher_MonthlyTemplate WHERE ApplyYear = @Year AND ApplyMonth = @Month AND FV_T_RefID = @FV_T_RefID)
                    INSERT INTO dbo.FeeVoucher_MonthlyTemplate (ApplyYear, ApplyMonth, FV_T_RefID, Description, FieldType, DefaultAmount, SortOrder, IsActive, IsFinalized, FinalizedAt, FinalizedBy)
                    VALUES (@Year, @Month, @FV_T_RefID, @Description, @FieldType, @DefaultAmount, @SortOrder, @IsActive, @IsFinalized, CASE WHEN @IsFinalized = 1 THEN GETDATE() ELSE NULL END, CASE WHEN @IsFinalized = 1 THEN 'Existing Vouchers' ELSE NULL END);",
                    new
                    {
                        Year = year,
                        Month = month,
                        FV_T_RefID = g.EntryID,
                        g.Description,
                        g.FieldType,
                        g.DefaultAmount,
                        g.SortOrder,
                        g.IsActive,
                        IsFinalized = alreadyFinalized ? 1 : 0
                    });
            }
        }

        return (await db.QueryAsync<MonthlyTemplateItemModel>(@"
            SELECT m.EntryID, m.ApplyYear, m.ApplyMonth, m.FV_T_RefID, m.Description, m.FieldType,
                   m.DefaultAmount, m.SortOrder, m.IsActive, m.IsFinalized, m.FinalizedAt, m.FinalizedBy,
                   ISNULL(t.IsSystem, 0) AS IsSystem
            FROM dbo.FeeVoucher_MonthlyTemplate m
            LEFT JOIN dbo.FeeVoucher_Template t ON t.EntryID = m.FV_T_RefID
            WHERE m.ApplyYear = @Year AND m.ApplyMonth = @Month
            ORDER BY m.SortOrder, m.FV_T_RefID;",
            new { Year = year, Month = month })).ToList();
    }

    public async Task SaveMonthlyTemplateAsync(int year, int month, List<MonthlyTemplateItemModel> items, bool finalize, string userName)
    {
        using var db = _dbFactory.CreateConnection();
        db.Open();
        using var trans = db.BeginTransaction();
        try
        {
            foreach (var item in items)
            {
                await db.ExecuteAsync(@"
                    UPDATE dbo.FeeVoucher_MonthlyTemplate
                    SET Description = @Description,
                        DefaultAmount = @DefaultAmount,
                        SortOrder = @SortOrder,
                        IsActive = CASE WHEN @IsSystem = 1 THEN 1 ELSE @IsActive END,
                        IsFinalized = CASE WHEN @Finalize = 1 THEN 1 ELSE IsFinalized END,
                        FinalizedAt = CASE WHEN @Finalize = 1 THEN GETDATE() ELSE FinalizedAt END,
                        FinalizedBy = CASE WHEN @Finalize = 1 THEN @UserName ELSE FinalizedBy END
                    WHERE ApplyYear = @Year AND ApplyMonth = @Month AND FV_T_RefID = @FV_T_RefID;",
                    new
                    {
                        item.Description,
                        item.DefaultAmount,
                        item.SortOrder,
                        item.IsSystem,
                        item.IsActive,
                        Finalize = finalize ? 1 : 0,
                        UserName = userName,
                        Year = year,
                        Month = month,
                        item.FV_T_RefID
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

    public async Task UnlockMonthlyTemplateAsync(int year, int month)
    {
        using var db = _dbFactory.CreateConnection();
        await db.ExecuteAsync(
            "UPDATE dbo.FeeVoucher_MonthlyTemplate SET IsFinalized = 0 WHERE ApplyYear = @Year AND ApplyMonth = @Month",
            new { Year = year, Month = month });
    }

    public async Task<List<MonthlyClassOverrideModel>> GetEffectiveClassTemplateAsync(int year, int month, int classId)
    {
        var monthly = await GetOrInitializeMonthlyTemplateAsync(year, month);
        using var db = _dbFactory.CreateConnection();

        var overrides = (await db.QueryAsync<MonthlyClassOverrideModel>(@"
            SELECT EntryID, ApplyYear, ApplyMonth, ClassID, FV_T_RefID, Description, Amount, IsActive
            FROM dbo.FeeVoucher_MonthlyClassTemplate
            WHERE ApplyYear = @Year AND ApplyMonth = @Month AND ClassID = @ClassID;",
            new { Year = year, Month = month, ClassID = classId })).ToDictionary(x => x.FV_T_RefID);

        var className = await db.QueryFirstOrDefaultAsync<string>(
            "SELECT ClassName FROM dbo.Classes WHERE EntryID = @ClassID", new { ClassID = classId }) ?? string.Empty;

        return monthly.Select(m =>
        {
            bool hasOvr = overrides.TryGetValue(m.FV_T_RefID, out var ovr);
            return new MonthlyClassOverrideModel
            {
                EntryID = hasOvr ? ovr!.EntryID : 0,
                ApplyYear = year,
                ApplyMonth = month,
                ClassID = classId,
                ClassName = className,
                FV_T_RefID = m.FV_T_RefID,
                Description = hasOvr ? ovr!.Description : m.Description,
                Amount = hasOvr ? ovr!.Amount : m.DefaultAmount,
                IsActive = hasOvr ? ovr!.IsActive : m.IsActive,
                FieldType = m.FieldType
            };
        }).ToList();
    }

    public async Task SaveClassOverridesAsync(int year, int month, int classId, List<MonthlyClassOverrideModel> items, string userName)
    {
        using var db = _dbFactory.CreateConnection();
        db.Open();
        using var trans = db.BeginTransaction();
        try
        {
            const string upsertSql = @"
                IF EXISTS (SELECT 1 FROM dbo.FeeVoucher_MonthlyClassTemplate WHERE ApplyYear = @Year AND ApplyMonth = @Month AND ClassID = @ClassID AND FV_T_RefID = @FV_T_RefID)
                    UPDATE dbo.FeeVoucher_MonthlyClassTemplate
                    SET Description = @Description, Amount = @Amount, IsActive = @IsActive, UpdatedAt = GETDATE(), UpdatedBy = @UserName
                    WHERE ApplyYear = @Year AND ApplyMonth = @Month AND ClassID = @ClassID AND FV_T_RefID = @FV_T_RefID;
                ELSE
                    INSERT INTO dbo.FeeVoucher_MonthlyClassTemplate (ApplyYear, ApplyMonth, ClassID, FV_T_RefID, Description, Amount, IsActive, UpdatedAt, UpdatedBy)
                    VALUES (@Year, @Month, @ClassID, @FV_T_RefID, @Description, @Amount, @IsActive, GETDATE(), @UserName);";

            foreach (var item in items)
            {
                await db.ExecuteAsync(upsertSql, new
                {
                    Year = year,
                    Month = month,
                    ClassID = classId,
                    item.FV_T_RefID,
                    item.Description,
                    item.Amount,
                    item.IsActive,
                    UserName = userName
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

    public async Task<List<ClassHeadMatrixRow>> GetAllClassesMatrixForHeadAsync(int year, int month, int fvTRefId)
    {
        var monthly = await GetOrInitializeMonthlyTemplateAsync(year, month);
        var head = monthly.FirstOrDefault(m => m.FV_T_RefID == fvTRefId);
        string defaultDesc = head?.Description ?? string.Empty;
        int defaultAmt = head?.DefaultAmount ?? 0;

        using var db = _dbFactory.CreateConnection();
        var rows = await db.QueryAsync<ClassHeadMatrixRow>(@"
            SELECT c.EntryID AS ClassID, c.ClassName, c.ClassNo,
                   ISNULL(o.Amount, @DefaultAmt) AS Amount,
                   ISNULL(o.Description, @DefaultDesc) AS Description,
                   ISNULL(o.IsActive, 1) AS IsActive
            FROM dbo.Classes c
            LEFT JOIN dbo.FeeVoucher_MonthlyClassTemplate o
                ON o.ClassID = c.EntryID AND o.ApplyYear = @Year AND o.ApplyMonth = @Month AND o.FV_T_RefID = @HeadID
            ORDER BY ISNULL(c.ClassNo, 999), c.EntryID;",
            new { Year = year, Month = month, HeadID = fvTRefId, DefaultAmt = defaultAmt, DefaultDesc = defaultDesc });

        return rows.ToList();
    }

    public async Task<int> SaveAllClassesMatrixForHeadAsync(
        int year, int month, int fvTRefId, string customDescription,
        List<ClassHeadMatrixRow> rows, bool applyToExistingVouchers, string userName)
    {
        int updatedVouchers = 0;
        using var db = _dbFactory.CreateConnection();
        db.Open();
        using var trans = db.BeginTransaction();
        try
        {
            const string upsertSql = @"
                IF EXISTS (SELECT 1 FROM dbo.FeeVoucher_MonthlyClassTemplate WHERE ApplyYear = @Year AND ApplyMonth = @Month AND ClassID = @ClassID AND FV_T_RefID = @FV_T_RefID)
                    UPDATE dbo.FeeVoucher_MonthlyClassTemplate
                    SET Description = @Description, Amount = @Amount, IsActive = @IsActive, UpdatedAt = GETDATE(), UpdatedBy = @UserName
                    WHERE ApplyYear = @Year AND ApplyMonth = @Month AND ClassID = @ClassID AND FV_T_RefID = @FV_T_RefID;
                ELSE
                    INSERT INTO dbo.FeeVoucher_MonthlyClassTemplate (ApplyYear, ApplyMonth, ClassID, FV_T_RefID, Description, Amount, IsActive, UpdatedAt, UpdatedBy)
                    VALUES (@Year, @Month, @ClassID, @FV_T_RefID, @Description, @Amount, @IsActive, GETDATE(), @UserName);";

            foreach (var r in rows)
            {
                string desc = string.IsNullOrWhiteSpace(customDescription) ? r.Description : customDescription.Trim();
                await db.ExecuteAsync(upsertSql, new
                {
                    Year = year,
                    Month = month,
                    r.ClassID,
                    FV_T_RefID = fvTRefId,
                    Description = desc,
                    r.Amount,
                    r.IsActive,
                    UserName = userName
                }, trans);

                if (applyToExistingVouchers)
                {
                    // 1. Update existing UNPAID and NON-SUPERSEDED FeeVouchers_Detail rows for this class & month
                    int affected = await db.ExecuteAsync(@"
                        UPDATE d
                        SET d.Amount = @Amount,
                            d.Description = @Description
                        FROM dbo.FeeVouchers_Detail d
                        INNER JOIN dbo.FeeVouchers_Main m ON m.EntryID = d.FV_M_RefID
                        WHERE YEAR(m.FeeVoucherDT) = @Year
                          AND MONTH(m.FeeVoucherDT) = @Month
                          AND m.ClassID = @ClassID
                          AND d.FV_T_RefID = @FV_T_RefID
                          AND NOT EXISTS (
                              SELECT 1 FROM dbo.FeeVouchers_Receiving r
                              WHERE r.FV_M_RefID = d.FV_M_RefID AND r.StudentID = d.StudentID
                          )
                          AND NOT EXISTS (
                              SELECT 1 FROM dbo.FeeVouchers_Main m2
                              INNER JOIN dbo.FeeVouchers_Detail d2 ON d2.FV_M_RefID = m2.EntryID AND d2.StudentID = d.StudentID
                              WHERE m2.FeeVoucherDT > m.FeeVoucherDT
                          );",
                        new { Year = year, Month = month, r.ClassID, FV_T_RefID = fvTRefId, r.Amount, Description = desc }, trans);

                    // 2. Insert this head into existing UNPAID and NON-SUPERSEDED vouchers that don't have it yet (e.g. newly added fee head!)
                    if (r.IsActive && r.Amount != 0)
                    {
                        int inserted = await db.ExecuteAsync(@"
                            INSERT INTO dbo.FeeVouchers_Detail (FV_M_RefID, StudentID, FV_T_RefID, Amount, Description)
                            SELECT DISTINCT d.FV_M_RefID, d.StudentID, @FV_T_RefID, @Amount, @Description
                            FROM dbo.FeeVouchers_Detail d
                            INNER JOIN dbo.FeeVouchers_Main m ON m.EntryID = d.FV_M_RefID
                            WHERE YEAR(m.FeeVoucherDT) = @Year
                              AND MONTH(m.FeeVoucherDT) = @Month
                              AND m.ClassID = @ClassID
                              AND NOT EXISTS (
                                  SELECT 1 FROM dbo.FeeVouchers_Detail ex
                                  WHERE ex.FV_M_RefID = d.FV_M_RefID AND ex.StudentID = d.StudentID AND ex.FV_T_RefID = @FV_T_RefID
                              )
                              AND NOT EXISTS (
                                  SELECT 1 FROM dbo.FeeVouchers_Receiving r
                                  WHERE r.FV_M_RefID = d.FV_M_RefID AND r.StudentID = d.StudentID
                              )
                              AND NOT EXISTS (
                                  SELECT 1 FROM dbo.FeeVouchers_Main m2
                                  INNER JOIN dbo.FeeVouchers_Detail d2 ON d2.FV_M_RefID = m2.EntryID AND d2.StudentID = d.StudentID
                                  WHERE m2.FeeVoucherDT > m.FeeVoucherDT
                              );",
                            new { Year = year, Month = month, r.ClassID, FV_T_RefID = fvTRefId, r.Amount, Description = desc }, trans);
                        affected += inserted;
                    }

                    if (affected > 0)
                    {
                        updatedVouchers += affected;

                        // 3. Recalculate Sub-Total (10) by SortOrder and Grand Total (13) for affected vouchers
                        await db.ExecuteAsync(@"
                            DECLARE @SubTotalOrder INT = ISNULL((SELECT TOP 1 ISNULL(SortOrder, 10) FROM dbo.FeeVoucher_Template WHERE EntryID = 10), 10);

                            UPDATE sub
                            SET sub.Amount = calc.SubTotal
                            FROM dbo.FeeVouchers_Detail sub
                            INNER JOIN dbo.FeeVouchers_Main m ON m.EntryID = sub.FV_M_RefID
                            CROSS APPLY (
                                SELECT ISNULL(SUM(CASE WHEN ISNULL(t.FieldType, 0) = 0 THEN d.Amount WHEN t.FieldType = 2 THEN -d.Amount ELSE 0 END), 0) AS SubTotal
                                FROM dbo.FeeVouchers_Detail d
                                LEFT JOIN dbo.FeeVoucher_Template t ON t.EntryID = d.FV_T_RefID
                                WHERE d.FV_M_RefID = sub.FV_M_RefID
                                  AND d.StudentID = sub.StudentID
                                  AND ISNULL(t.FieldType, 0) IN (0, 2)
                                  AND ISNULL(t.SortOrder, d.FV_T_RefID) < @SubTotalOrder
                            ) calc
                            WHERE YEAR(m.FeeVoucherDT) = @Year AND MONTH(m.FeeVoucherDT) = @Month AND m.ClassID = @ClassID AND sub.FV_T_RefID = 10;

                            UPDATE tot
                            SET tot.Amount = calc.GrandTotal
                            FROM dbo.FeeVouchers_Detail tot
                            INNER JOIN dbo.FeeVouchers_Main m ON m.EntryID = tot.FV_M_RefID
                            CROSS APPLY (
                                SELECT ISNULL(SUM(CASE WHEN ISNULL(t.FieldType, 0) = 0 THEN d.Amount WHEN t.FieldType = 2 THEN -d.Amount ELSE 0 END), 0) AS GrandTotal
                                FROM dbo.FeeVouchers_Detail d
                                LEFT JOIN dbo.FeeVoucher_Template t ON t.EntryID = d.FV_T_RefID
                                WHERE d.FV_M_RefID = tot.FV_M_RefID AND d.StudentID = tot.StudentID AND ISNULL(t.FieldType, 0) IN (0, 2)
                            ) calc
                            WHERE YEAR(m.FeeVoucherDT) = @Year AND MONTH(m.FeeVoucherDT) = @Month AND m.ClassID = @ClassID AND tot.FV_T_RefID = 13;",
                            new { Year = year, Month = month, r.ClassID }, trans);
                    }
                }
            }

            trans.Commit();
            return updatedVouchers;
        }
        catch
        {
            trans.Rollback();
            throw;
        }
    }
}
