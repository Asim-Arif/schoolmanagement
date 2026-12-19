using Dapper;
using SchoolManagement.Core.Data;
using SchoolManagement.Core.Models;

namespace SchoolManagement.Core.Services;

public interface ISettingsService
{
    Task<SchoolAppSettings> GetSettingsAsync();
    Task SaveSettingsAsync(SchoolAppSettings settings);
    Task<string> BackupDatabaseAsync(string backupFolder);
}

public class SettingsService : ISettingsService
{
    private readonly IDbConnectionFactory _dbFactory;

    public SettingsService(IDbConnectionFactory dbFactory)
    {
        _dbFactory = dbFactory;
    }

    public async Task<SchoolAppSettings> GetSettingsAsync()
    {
        using var db = _dbFactory.CreateConnection();
        var rows = (await db.QueryAsync<(string SettingKey, string? SettingValue)>(
            "SELECT SettingKey, SettingValue FROM dbo.School_AppSettings")).ToDictionary(x => x.SettingKey, x => x.SettingValue ?? string.Empty, StringComparer.OrdinalIgnoreCase);

        string Get(string key, string fallback = "") => rows.TryGetValue(key, out var v) ? v : fallback;
        int GetInt(string key, int fallback) => int.TryParse(Get(key), out var n) ? n : fallback;
        bool GetBool(string key, bool fallback) => bool.TryParse(Get(key), out var b) ? b : fallback;

        return new SchoolAppSettings
        {
            SchoolName = Get("SchoolName", "Allied Schools, Pirmahal Campus"),
            SchoolAddress = Get("SchoolAddress", "Pirmahal"),
            SchoolPhone = Get("SchoolPhone"),
            Bank1Title = Get("Bank1Title", "Askari Bank Ltd. Pirmahal"),
            Bank1Account = Get("Bank1Account", "A/C # 1600100002770"),
            Bank2Title = Get("Bank2Title", "Habib Bank Ltd. Pirmahal"),
            Bank2Account = Get("Bank2Account", "A/C # 0174900674703"),
            DefaultLateFine = GetInt("DefaultLateFine", 600),
            DefaultDueDay = GetInt("DefaultDueDay", 10),
            DefaultVoucherNote = Get("DefaultVoucherNote"),
            WhatsAppApiUrl = Get("WhatsAppApiUrl", "http://localhost:3000"),
            WhatsAppEnabled = GetBool("WhatsAppEnabled", false),
            SmtpHost = Get("SmtpHost"),
            SmtpPort = GetInt("SmtpPort", 587),
            SmtpUseSsl = GetBool("SmtpUseSsl", true),
            SmtpUsername = Get("SmtpUsername"),
            SmtpPassword = Get("SmtpPassword"),
            SmtpFromEmail = Get("SmtpFromEmail"),
            SmtpFromName = Get("SmtpFromName", "Allied Schools, Pirmahal Campus"),
            EmailEnabled = GetBool("EmailEnabled", false),
            MinimizeToTray = GetBool("MinimizeToTray", true)
        };
    }

    public async Task SaveSettingsAsync(SchoolAppSettings s)
    {
        var pairs = new Dictionary<string, string>
        {
            ["SchoolName"] = s.SchoolName,
            ["SchoolAddress"] = s.SchoolAddress,
            ["SchoolPhone"] = s.SchoolPhone,
            ["Bank1Title"] = s.Bank1Title,
            ["Bank1Account"] = s.Bank1Account,
            ["Bank2Title"] = s.Bank2Title,
            ["Bank2Account"] = s.Bank2Account,
            ["DefaultLateFine"] = s.DefaultLateFine.ToString(),
            ["DefaultDueDay"] = s.DefaultDueDay.ToString(),
            ["DefaultVoucherNote"] = s.DefaultVoucherNote,
            ["WhatsAppApiUrl"] = s.WhatsAppApiUrl,
            ["WhatsAppEnabled"] = s.WhatsAppEnabled.ToString(),
            ["SmtpHost"] = s.SmtpHost,
            ["SmtpPort"] = s.SmtpPort.ToString(),
            ["SmtpUseSsl"] = s.SmtpUseSsl.ToString(),
            ["SmtpUsername"] = s.SmtpUsername,
            ["SmtpPassword"] = s.SmtpPassword,
            ["SmtpFromEmail"] = s.SmtpFromEmail,
            ["SmtpFromName"] = s.SmtpFromName,
            ["EmailEnabled"] = s.EmailEnabled.ToString(),
            ["MinimizeToTray"] = s.MinimizeToTray.ToString()
        };

        using var db = _dbFactory.CreateConnection();
        const string upsertSql = @"
            IF EXISTS (SELECT 1 FROM dbo.School_AppSettings WHERE SettingKey = @Key)
                UPDATE dbo.School_AppSettings SET SettingValue = @Val, UpdatedAt = GETDATE() WHERE SettingKey = @Key;
            ELSE
                INSERT INTO dbo.School_AppSettings (SettingKey, SettingValue) VALUES (@Key, @Val);";

        foreach (var kv in pairs)
        {
            await db.ExecuteAsync(upsertSql, new { Key = kv.Key, Val = kv.Value });
        }
    }

    public async Task<string> BackupDatabaseAsync(string backupFolder)
    {
        Directory.CreateDirectory(backupFolder);
        string fileName = $"POS_AWM_Backup_{DateTime.Now:yyyyMMdd_HHmmss}.bak";
        string fullPath = Path.Combine(backupFolder, fileName);

        using var db = _dbFactory.CreateConnection();
        string sql = $"BACKUP DATABASE [POS_AWM] TO DISK = @Path WITH FORMAT, INIT, NAME = 'POS_AWM-Full Backup'";
        await db.ExecuteAsync(sql, new { Path = fullPath }, commandTimeout: 180);
        return fullPath;
    }
}
