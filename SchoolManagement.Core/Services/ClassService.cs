using Dapper;
using SchoolManagement.Core.Data;
using SchoolManagement.Core.Models;

namespace SchoolManagement.Core.Services;

public interface IClassService
{
    Task<List<ClassModel>> GetClassesAsync();
    Task<ClassModel?> GetByIdAsync(int entryId);
    Task<int> SaveClassAsync(ClassModel model);
}

public class ClassService : IClassService
{
    private readonly IDbConnectionFactory _dbFactory;

    public ClassService(IDbConnectionFactory dbFactory)
    {
        _dbFactory = dbFactory;
    }

    public async Task<List<ClassModel>> GetClassesAsync()
    {
        using var db = _dbFactory.CreateConnection();
        const string sql = @"
            SELECT c.EntryID, c.ClassName, c.ClassID, c.Color, c.ClassDescription, c.ClassNo,
                   (SELECT COUNT(1) FROM dbo.Students s WHERE s.ClassID = c.EntryID AND ISNULL(s.Active, 0) = 1) AS ActiveStudentCount
            FROM dbo.Classes c
            ORDER BY ISNULL(c.ClassNo, 999), c.EntryID;";
        return (await db.QueryAsync<ClassModel>(sql)).ToList();
    }

    public async Task<ClassModel?> GetByIdAsync(int entryId)
    {
        using var db = _dbFactory.CreateConnection();
        return await db.QueryFirstOrDefaultAsync<ClassModel>(
            "SELECT EntryID, ClassName, ClassID, Color, ClassDescription, ClassNo FROM dbo.Classes WHERE EntryID = @EntryID",
            new { EntryID = entryId });
    }

    public async Task<int> SaveClassAsync(ClassModel model)
    {
        using var db = _dbFactory.CreateConnection();
        if (model.EntryID == 0)
        {
            const string insertSql = @"
                INSERT INTO dbo.Classes (ClassName, ClassID, Color, ClassDescription, ClassNo)
                VALUES (@ClassName, @ClassID, @Color, @ClassDescription, @ClassNo);
                DECLARE @NewId INT = CAST(SCOPE_IDENTITY() AS INT);
                IF LTRIM(RTRIM(ISNULL(@ClassID, ''))) = ''
                    UPDATE dbo.Classes SET ClassID = CAST(@NewId AS VARCHAR(50)) WHERE EntryID = @NewId;
                SELECT @NewId;";
            return await db.ExecuteScalarAsync<int>(insertSql, model);
        }
        else
        {
            const string updateSql = @"
                UPDATE dbo.Classes
                SET ClassName = @ClassName,
                    ClassID = @ClassID,
                    Color = @Color,
                    ClassDescription = @ClassDescription,
                    ClassNo = @ClassNo
                WHERE EntryID = @EntryID;";
            await db.ExecuteAsync(updateSql, model);
            return model.EntryID;
        }
    }
}
