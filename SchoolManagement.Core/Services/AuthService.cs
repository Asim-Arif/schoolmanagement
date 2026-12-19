using Dapper;
using SchoolManagement.Core.Data;
using SchoolManagement.Core.Models;

namespace SchoolManagement.Core.Services;

public interface IAuthService
{
    UserSession CurrentUser { get; }
    event Action? OnAuthStateChanged;
    Task<(bool Success, string Message)> LoginAsync(string userName, string password);
    void Logout();
    Task<List<string>> GetUserNamesAsync();
}

public class AuthService : IAuthService
{
    private readonly IDbConnectionFactory _dbFactory;
    public UserSession CurrentUser { get; private set; } = new();
    public event Action? OnAuthStateChanged;

    public AuthService(IDbConnectionFactory dbFactory)
    {
        _dbFactory = dbFactory;
    }

    public async Task<List<string>> GetUserNamesAsync()
    {
        using var db = _dbFactory.CreateConnection();
        var users = await db.QueryAsync<string>("SELECT UserName FROM dbo.Users ORDER BY UserName");
        return users.ToList();
    }

    public async Task<(bool Success, string Message)> LoginAsync(string userName, string password)
    {
        if (string.IsNullOrWhiteSpace(userName))
            return (false, "Please enter a username.");

        using var db = _dbFactory.CreateConnection();
        var storedPwd = await db.QueryFirstOrDefaultAsync<string?>(
            "SELECT Password FROM dbo.Users WHERE UserName = @UserName",
            new { UserName = userName.Trim() });

        if (storedPwd == null)
            return (false, "Invalid username or password.");

        if (!string.Equals(storedPwd.Trim(), (password ?? string.Empty).Trim(), StringComparison.Ordinal))
            return (false, "Invalid username or password.");

        CurrentUser = new UserSession
        {
            UserName = userName.Trim(),
            IsAuthenticated = true
        };
        OnAuthStateChanged?.Invoke();
        return (true, "Login successful.");
    }

    public void Logout()
    {
        CurrentUser = new UserSession();
        OnAuthStateChanged?.Invoke();
    }
}
