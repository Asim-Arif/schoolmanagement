using System.Net.Http.Json;
using System.Text.Json;
using SchoolManagement.Core.Models;

namespace SchoolManagement.Core.Services;

public class WhatsAppGatewayStatus
{
    public bool IsReachable { get; set; }
    public bool IsConnected => string.Equals(Status, "CONNECTED", StringComparison.OrdinalIgnoreCase);
    public string Status { get; set; } = "OFFLINE"; // CONNECTED, QR_READY, INITIALIZING, DISCONNECTED, OFFLINE
    public string? QrDataUrl { get; set; }
    public string? Error { get; set; }
}

public class WhatsAppSendResult
{
    public bool Success { get; set; }
    public string? Error { get; set; }
}

public interface IWhatsAppGatewayService
{
    string FormatPhoneNumber(string? rawPhone);
    Task<WhatsAppGatewayStatus> GetStatusAsync(string? overrideBaseUrl = null);
    Task<WhatsAppSendResult> SendMessageAsync(string phoneNumber, string message, List<string>? attachmentPaths = null, string? overrideBaseUrl = null, CancellationToken ct = default);
}

public class WhatsAppGatewayService : IWhatsAppGatewayService
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ISettingsService _settingsService;

    public WhatsAppGatewayService(IHttpClientFactory httpClientFactory, ISettingsService settingsService)
    {
        _httpClientFactory = httpClientFactory;
        _settingsService = settingsService;
    }

    public string FormatPhoneNumber(string? rawPhone)
    {
        if (string.IsNullOrWhiteSpace(rawPhone))
            return string.Empty;

        string digits = new string(rawPhone.Where(char.IsDigit).ToArray());
        if (digits.StartsWith("00", StringComparison.Ordinal))
            digits = digits[2..];

        // Pakistan local mobile format (e.g. 03001234567 -> 923001234567)
        if (digits.StartsWith("0", StringComparison.Ordinal) && digits.Length == 11)
            digits = "92" + digits[1..];
        else if (digits.StartsWith("3", StringComparison.Ordinal) && digits.Length == 10)
            digits = "92" + digits;

        return digits;
    }

    private async Task<string> ResolveBaseUrlAsync(string? overrideBaseUrl)
    {
        string? url = overrideBaseUrl;
        if (string.IsNullOrWhiteSpace(url))
        {
            var settings = await _settingsService.GetSettingsAsync();
            url = settings.WhatsAppApiUrl;
        }

        if (string.IsNullOrWhiteSpace(url))
            url = "http://127.0.0.1:3001";

        return url.Trim().TrimEnd('/');
    }

    public async Task<WhatsAppGatewayStatus> GetStatusAsync(string? overrideBaseUrl = null)
    {
        string baseUrl = await ResolveBaseUrlAsync(overrideBaseUrl);
        try
        {
            var client = _httpClientFactory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(6);

            using var statusResp = await client.GetAsync($"{baseUrl}/status");
            if (!statusResp.IsSuccessStatusCode)
            {
                return new WhatsAppGatewayStatus
                {
                    IsReachable = false,
                    Status = "OFFLINE",
                    Error = $"HTTP {(int)statusResp.StatusCode}"
                };
            }

            string statusJson = await statusResp.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(statusJson);
            string status = doc.RootElement.TryGetProperty("status", out var stProp) ? (stProp.GetString() ?? "UNKNOWN") : "UNKNOWN";
            string? err = doc.RootElement.TryGetProperty("error", out var errProp) ? errProp.GetString() : null;

            string? qr = null;
            if (string.Equals(status, "QR_READY", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    using var qrResp = await client.GetAsync($"{baseUrl}/qr");
                    if (qrResp.IsSuccessStatusCode)
                    {
                        string qrJson = await qrResp.Content.ReadAsStringAsync();
                        using var qrDoc = JsonDocument.Parse(qrJson);
                        if (qrDoc.RootElement.TryGetProperty("qr", out var qrProp))
                            qr = qrProp.GetString();
                    }
                }
                catch { }
            }

            return new WhatsAppGatewayStatus
            {
                IsReachable = true,
                Status = status,
                QrDataUrl = qr,
                Error = string.IsNullOrWhiteSpace(err) ? null : err
            };
        }
        catch (Exception ex)
        {
            return new WhatsAppGatewayStatus
            {
                IsReachable = false,
                Status = "OFFLINE",
                Error = $"Cannot reach {baseUrl}: {ex.Message}"
            };
        }
    }

    public async Task<WhatsAppSendResult> SendMessageAsync(
        string phoneNumber,
        string message,
        List<string>? attachmentPaths = null,
        string? overrideBaseUrl = null,
        CancellationToken ct = default)
    {
        string formatted = FormatPhoneNumber(phoneNumber);
        if (string.IsNullOrWhiteSpace(formatted) || formatted.Length < 10)
        {
            return new WhatsAppSendResult { Success = false, Error = "Invalid or missing phone number." };
        }

        string baseUrl = await ResolveBaseUrlAsync(overrideBaseUrl);
        try
        {
            var client = _httpClientFactory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(45);

            // Matches Impulse whatsapp-service/server.js POST /send contract:
            // { phoneNumber, message, attachments: [localFilePath, ...] }
            var payload = new
            {
                phoneNumber = formatted,
                message = message,
                attachments = attachmentPaths ?? new List<string>()
            };

            using var response = await client.PostAsJsonAsync($"{baseUrl}/send", payload, ct);
            string body = await response.Content.ReadAsStringAsync(ct);

            if (!response.IsSuccessStatusCode)
            {
                string errMsg = TryExtractError(body) ?? $"HTTP {(int)response.StatusCode}";
                return new WhatsAppSendResult { Success = false, Error = errMsg };
            }

            return new WhatsAppSendResult { Success = true };
        }
        catch (OperationCanceledException)
        {
            return new WhatsAppSendResult { Success = false, Error = "Cancelled." };
        }
        catch (Exception ex)
        {
            return new WhatsAppSendResult { Success = false, Error = ex.Message };
        }
    }

    private static string? TryExtractError(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("error", out var errProp))
                return errProp.GetString();
        }
        catch { }
        return json.Length > 180 ? json[..180] : json;
    }
}
