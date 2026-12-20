using System.IO;
using System.Windows;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using QuestPDF.Infrastructure;
using SchoolManagement.Core.Data;
using SchoolManagement.Core.Services;
using SchoolManagement.Desktop.Services;

namespace SchoolManagement.Desktop;

public partial class App : System.Windows.Application
{
    public static IServiceProvider Services { get; private set; } = null!;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        QuestPDF.Settings.License = LicenseType.Community;

        var config = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: false, reloadOnChange: true)
            .Build();

        var serviceCollection = new ServiceCollection();
        serviceCollection.AddWpfBlazorWebView();
        serviceCollection.AddSingleton<IConfiguration>(config);
        serviceCollection.AddHttpClient();

        // Core Data & Services
        serviceCollection.AddSingleton<IDbConnectionFactory, DbConnectionFactory>();
        serviceCollection.AddSingleton<IAuthService, AuthService>();
        serviceCollection.AddSingleton<ISettingsService, SettingsService>();
        serviceCollection.AddSingleton<IDashboardService, DashboardService>();
        serviceCollection.AddSingleton<IClassService, ClassService>();
        serviceCollection.AddSingleton<IStudentService, StudentService>();
        serviceCollection.AddSingleton<IFeeTemplateService, FeeTemplateService>();
        serviceCollection.AddSingleton<IFeeVoucherService, FeeVoucherService>();
        serviceCollection.AddSingleton<IFeeReceivingService, FeeReceivingService>();
        serviceCollection.AddSingleton<IExpenseService, ExpenseService>();
        serviceCollection.AddSingleton<IReportQueryService, ReportQueryService>();
        serviceCollection.AddSingleton<IStudentLedgerService, StudentLedgerService>();
        serviceCollection.AddSingleton<IWhatsAppGatewayService, WhatsAppGatewayService>();
        serviceCollection.AddSingleton<IPdfReportService, PdfReportService>();
        serviceCollection.AddSingleton<IAlertSchedulerService, AlertSchedulerService>();

        // UI Services
        serviceCollection.AddSingleton<ToastService>();
        serviceCollection.AddSingleton<PdfViewerService>();

        Services = serviceCollection.BuildServiceProvider();

        // Start background Email/WhatsApp scheduler (with missed-schedule catch-up)
        Services.GetRequiredService<IAlertSchedulerService>().StartBackgroundLoop();
    }
}
