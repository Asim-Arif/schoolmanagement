using System.Net;
using System.Net.Http.Json;
using System.Net.Mail;
using Dapper;
using SchoolManagement.Core.Data;
using SchoolManagement.Core.Models;

namespace SchoolManagement.Core.Services;

public interface IAlertSchedulerService
{
    void StartBackgroundLoop();
    Task<List<ScheduledAlertModel>> GetAlertsAsync();
    Task SaveAlertAsync(ScheduledAlertModel alert);
    Task DeleteAlertAsync(int alertId);
    Task<List<AlertExecutionLogModel>> GetRecentLogsAsync();
    Task<string> ExecuteAlertNowAsync(ScheduledAlertModel alert);
}

public class AlertSchedulerService : IAlertSchedulerService, IDisposable
{
    private readonly IDbConnectionFactory _dbFactory;
    private readonly ISettingsService _settingsService;
    private readonly IDashboardService _dashboardService;
    private readonly IExpenseService _expenseService;
    private readonly IReportQueryService _reportQueryService;
    private readonly IPdfReportService _pdfReportService;
    private readonly IWhatsAppGatewayService _whatsAppGateway;
    private CancellationTokenSource? _cts;

    public AlertSchedulerService(
        IDbConnectionFactory dbFactory,
        ISettingsService settingsService,
        IDashboardService dashboardService,
        IExpenseService expenseService,
        IReportQueryService reportQueryService,
        IPdfReportService pdfReportService,
        IWhatsAppGatewayService whatsAppGateway)
    {
        _dbFactory = dbFactory;
        _settingsService = settingsService;
        _dashboardService = dashboardService;
        _expenseService = expenseService;
        _reportQueryService = reportQueryService;
        _pdfReportService = pdfReportService;
        _whatsAppGateway = whatsAppGateway;
    }

    public void StartBackgroundLoop()
    {
        if (_cts != null) return;
        _cts = new CancellationTokenSource();
        _ = RunLoopAsync(_cts.Token);
    }

    private async Task RunLoopAsync(CancellationToken ct)
    {
        // Initial startup delay, then check every 60 seconds (including missed-schedule catch-up)
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(15), ct);
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await CheckAndRunDueAlertsAsync();
                }
                catch { }

                await Task.Delay(TimeSpan.FromSeconds(60), ct);
            }
        }
        catch (OperationCanceledException) { }
    }

    private async Task CheckAndRunDueAlertsAsync()
    {
        var alerts = (await GetAlertsAsync()).Where(a => a.IsActive).ToList();
        var now = DateTime.Now;

        foreach (var alert in alerts)
        {
            if (!IsDue(alert, now)) continue;
            await ExecuteAlertNowAsync(alert);
        }
    }

    private static bool IsDue(ScheduledAlertModel alert, DateTime now)
    {
        if (!TimeSpan.TryParse(alert.ScheduleTime, out var scheduledTime))
            return false;

        DateTime todayScheduled = now.Date.Add(scheduledTime);
        if (alert.LastRunAt.HasValue && alert.LastRunAt.Value.Date == now.Date)
            return false; // Already ran today

        if (alert.ScheduleType == "Weekly" && alert.ScheduleDay.HasValue && (int)now.DayOfWeek != alert.ScheduleDay.Value)
            return false;

        if (alert.ScheduleType == "Monthly" && alert.ScheduleDay.HasValue && now.Day != alert.ScheduleDay.Value)
            return false;

        if (alert.CatchUpOnStartup)
            return now >= todayScheduled;

        return now >= todayScheduled && now <= todayScheduled.AddMinutes(5);
    }

    public async Task<List<ScheduledAlertModel>> GetAlertsAsync()
    {
        using var db = _dbFactory.CreateConnection();
        return (await db.QueryAsync<ScheduledAlertModel>("SELECT * FROM dbo.School_ScheduledAlerts ORDER BY AlertID")).ToList();
    }

    public async Task SaveAlertAsync(ScheduledAlertModel alert)
    {
        using var db = _dbFactory.CreateConnection();
        if (alert.AlertID == 0)
        {
            await db.ExecuteAsync(@"
                INSERT INTO dbo.School_ScheduledAlerts (Title, ReportKey, SendEmail, EmailRecipients, SendWhatsApp, WhatsAppNumbers, ScheduleType, ScheduleTime, ScheduleDay, CatchUpOnStartup, IsActive)
                VALUES (@Title, @ReportKey, @SendEmail, @EmailRecipients, @SendWhatsApp, @WhatsAppNumbers, @ScheduleType, @ScheduleTime, @ScheduleDay, @CatchUpOnStartup, @IsActive);",
                alert);
        }
        else
        {
            await db.ExecuteAsync(@"
                UPDATE dbo.School_ScheduledAlerts
                SET Title = @Title, ReportKey = @ReportKey, SendEmail = @SendEmail, EmailRecipients = @EmailRecipients,
                    SendWhatsApp = @SendWhatsApp, WhatsAppNumbers = @WhatsAppNumbers, ScheduleType = @ScheduleType,
                    ScheduleTime = @ScheduleTime, ScheduleDay = @ScheduleDay, CatchUpOnStartup = @CatchUpOnStartup, IsActive = @IsActive
                WHERE AlertID = @AlertID;",
                alert);
        }
    }

    public async Task DeleteAlertAsync(int alertId)
    {
        using var db = _dbFactory.CreateConnection();
        await db.ExecuteAsync("DELETE FROM dbo.School_ScheduledAlerts WHERE AlertID = @AlertID", new { AlertID = alertId });
    }

    public async Task<List<AlertExecutionLogModel>> GetRecentLogsAsync()
    {
        using var db = _dbFactory.CreateConnection();
        return (await db.QueryAsync<AlertExecutionLogModel>("SELECT TOP 100 * FROM dbo.School_AlertExecutionLog ORDER BY ExecutedAt DESC")).ToList();
    }

    public async Task<string> ExecuteAlertNowAsync(ScheduledAlertModel alert)
    {
        var settings = await _settingsService.GetSettingsAsync();
        var (subject, bodyText, pdfBytes, fileName) = await BuildReportPayloadAsync(alert.ReportKey, settings);

        int emailOk = 0, emailTotal = 0, waOk = 0, waTotal = 0;

        if (alert.SendEmail && settings.EmailEnabled && !string.IsNullOrWhiteSpace(alert.EmailRecipients))
        {
            var emails = alert.EmailRecipients.Split(new[] { ',', ';', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            emailTotal = emails.Length;
            foreach (var to in emails)
            {
                try
                {
                    await SendEmailAsync(settings, to, subject, bodyText, pdfBytes, fileName);
                    emailOk++;
                    await LogDeliveryAsync(alert.AlertID, "Email", to, subject, "Sent", "Delivered");
                }
                catch (Exception ex)
                {
                    await LogDeliveryAsync(alert.AlertID, "Email", to, subject, "Failed", ex.Message);
                }
            }
        }

        if (alert.SendWhatsApp && settings.WhatsAppEnabled && !string.IsNullOrWhiteSpace(alert.WhatsAppNumbers))
        {
            var numbers = alert.WhatsAppNumbers.Split(new[] { ',', ';', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            waTotal = numbers.Length;
            foreach (var num in numbers)
            {
                try
                {
                    await SendWhatsAppPdfAsync(settings, num, bodyText, pdfBytes, fileName);
                    waOk++;
                    await LogDeliveryAsync(alert.AlertID, "WhatsApp", num, subject, "Sent", "Delivered");
                }
                catch (Exception ex)
                {
                    await LogDeliveryAsync(alert.AlertID, "WhatsApp", num, subject, "Failed", ex.Message);
                }
            }
        }

        string status = $"Email {emailOk}/{emailTotal} | WA {waOk}/{waTotal}";
        using var db = _dbFactory.CreateConnection();
        await db.ExecuteAsync(
            "UPDATE dbo.School_ScheduledAlerts SET LastRunAt = GETDATE(), LastStatus = @Status WHERE AlertID = @AlertID",
            new { Status = status, alert.AlertID });

        return status;
    }

    private async Task<(string Subject, string Body, byte[] PdfBytes, string FileName)> BuildReportPayloadAsync(string reportKey, SchoolAppSettings settings)
    {
        var today = DateTime.Today;
        if (reportKey == "FEE_RECEIVING")
        {
            var rows = await _reportQueryService.GetFeeReceivingDetailAsync(today, today);
            var pdf = _pdfReportService.GenerateReceivingReportPdf("Daily Fee Receiving Detail", $"Date: {today:dd-MMM-yyyy}", rows, settings);
            return ($"Fee Receiving Detail — {today:dd-MMM-yyyy}", $"Total Fee Received Today: Rs. {rows.Sum(x => x.AmountReceived):N0} ({rows.Count} receipts).", pdf, $"FeeReceiving_{today:yyyyMMdd}.pdf");
        }
        if (reportKey == "VAN_CHARGES")
        {
            var rows = await _reportQueryService.GetVanChargesReceivedAsync(new DateTime(today.Year, today.Month, 1), today);
            var pdf = _pdfReportService.GenerateReceivingReportPdf("Van Charges Received", $"Period: {today:MMM yyyy}", rows, settings, showVanColumn: true);
            return ($"Van Charges Received — {today:MMM yyyy}", $"Total Van Charges Received ({today:MMM yyyy}): Rs. {rows.Sum(x => x.AmountReceived):N0}.", pdf, $"VanCharges_{today:yyyyMM}.pdf");
        }
        if (reportKey == "DEFAULTERS")
        {
            var rows = await _reportQueryService.GetDefaultersAsync(today.Year, today.Month);
            var pdf = _pdfReportService.GenerateStatusReportPdf($"Pending Fee Defaulters — {today:MMMM yyyy}", $"As of {today:dd-MMM-yyyy}", rows, settings);
            return ($"Pending Fee Defaulters — {today:MMMM yyyy}", $"Total Defaulters: {rows.Count} students | Pending Balance: Rs. {rows.Sum(x => x.BalanceDue):N0}.", pdf, $"Defaulters_{today:yyyyMM}.pdf");
        }
        else
        {
            var kpi = await _dashboardService.GetKpiSummaryAsync(today.Year, today.Month);
            var expenses = await _expenseService.GetExpensesAsync(today, today);
            var pdf = _pdfReportService.GenerateDailySummaryPdf(today, kpi, expenses, settings);
            string body = $"{settings.SchoolName} — Daily Summary ({today:dd-MMM-yyyy})\n" +
                          $"Today In: Rs. {kpi.TodayFeeReceived:N0} | Expenses: Rs. {kpi.TodayExpenses:N0} | Net: Rs. {kpi.TodayNetCash:N0}\n" +
                          $"Full Fee ({kpi.ActiveMonthLabel}): Collected Rs. {kpi.FullFeeCollected:N0} / Billed Rs. {kpi.FullFeeBilled:N0}\n" +
                          $"Sibling ({kpi.ActiveMonthLabel}): Collected Rs. {kpi.SiblingCollected:N0} / Billed Rs. {kpi.SiblingBilled:N0}";
            return ($"Daily School Summary — {today:dd-MMM-yyyy}", body, pdf, $"DailySummary_{today:yyyyMMdd}.pdf");
        }
    }

    private static async Task SendEmailAsync(SchoolAppSettings settings, string toEmail, string subject, string body, byte[] pdfBytes, string fileName)
    {
        using var message = new MailMessage
        {
            From = new MailAddress(settings.SmtpFromEmail, settings.SmtpFromName),
            Subject = subject,
            Body = body,
            IsBodyHtml = false
        };
        message.To.Add(toEmail);

        using var ms = new MemoryStream(pdfBytes);
        message.Attachments.Add(new Attachment(ms, fileName, "application/pdf"));

        using var client = new SmtpClient(settings.SmtpHost, settings.SmtpPort)
        {
            EnableSsl = settings.SmtpUseSsl,
            DeliveryMethod = SmtpDeliveryMethod.Network
        };

        if (!string.IsNullOrWhiteSpace(settings.SmtpUsername))
            client.Credentials = new NetworkCredential(settings.SmtpUsername, settings.SmtpPassword);

        await client.SendMailAsync(message);
    }

    private async Task SendWhatsAppPdfAsync(SchoolAppSettings settings, string number, string caption, byte[] pdfBytes, string fileName)
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "SchoolManagement_WhatsApp");
        Directory.CreateDirectory(tempDir);
        string safeName = string.Concat(fileName.Where(c => char.IsLetterOrDigit(c) || c == '_' || c == '-' || c == '.'));
        string filePath = Path.Combine(tempDir, $"{DateTime.Now:yyyyMMdd_HHmmss}_{safeName}");
        await File.WriteAllBytesAsync(filePath, pdfBytes);

        var res = await _whatsAppGateway.SendMessageAsync(
            number,
            caption,
            new List<string> { filePath },
            settings.WhatsAppApiUrl);

        if (!res.Success)
            throw new Exception(res.Error ?? "WhatsApp send failed.");
    }

    private async Task LogDeliveryAsync(int alertId, string channel, string recipient, string subject, string status, string details)
    {
        using var db = _dbFactory.CreateConnection();
        await db.ExecuteAsync(@"
            INSERT INTO dbo.School_AlertExecutionLog (AlertID, Channel, Recipient, Subject, Status, Details)
            VALUES (@AlertID, @Channel, @Recipient, @Subject, @Status, @Details);",
            new { AlertID = alertId, Channel = channel, Recipient = recipient, Subject = subject, Status = status, Details = details });
    }

    public void Dispose()
    {
        _cts?.Cancel();
        _cts?.Dispose();
    }
}
