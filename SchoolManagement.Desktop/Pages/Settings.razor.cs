using System.IO;
using Microsoft.AspNetCore.Components;
using SchoolManagement.Core.Models;
using SchoolManagement.Core.Services;
using SchoolManagement.Desktop.Services;

namespace SchoolManagement.Desktop.Pages;

public partial class Settings : ComponentBase
{
    [Inject] private ISettingsService SettingsService { get; set; } = null!;
    [Inject] private IWhatsAppGatewayService WhatsAppGateway { get; set; } = null!;
    [Inject] private ToastService ToastService { get; set; } = null!;

    private SchoolAppSettings settings = new();
    private bool isLoading = true;
    private bool isSaving;
    private bool isBackingUp;
    private bool isCheckingWa;
    private WhatsAppGatewayStatus? waStatus;

    protected override async Task OnInitializedAsync()
    {
        try
        {
            settings = await SettingsService.GetSettingsAsync();
        }
        catch (Exception ex)
        {
            ToastService.ShowError("Load Error", ex.Message);
        }
        finally
        {
            isLoading = false;
        }
    }

    private async Task SaveAsync()
    {
        if (isSaving) return;
        isSaving = true;
        try
        {
            await SettingsService.SaveSettingsAsync(settings);
            ToastService.ShowSuccess("Saved", "School settings updated successfully.");
        }
        catch (Exception ex)
        {
            ToastService.ShowError("Save Error", ex.Message);
        }
        finally
        {
            isSaving = false;
        }
    }

    private async Task BackupNowAsync()
    {
        if (isBackingUp) return;
        isBackingUp = true;
        try
        {
            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "SchoolBackups");
            string file = await SettingsService.BackupDatabaseAsync(folder);
            ToastService.ShowSuccess("Backup Complete", $"Saved to {file}");
        }
        catch (Exception ex)
        {
            ToastService.ShowError("Backup Failed", ex.Message);
        }
        finally
        {
            isBackingUp = false;
        }
    }

    private async Task CheckWhatsAppStatusAsync()
    {
        if (isCheckingWa) return;
        isCheckingWa = true;
        try
        {
            waStatus = await WhatsAppGateway.GetStatusAsync(settings.WhatsAppApiUrl);
            if (waStatus.IsConnected)
                ToastService.ShowSuccess("WhatsApp Connected", "WhatsApp service is online and ready to send fee vouchers.");
            else if (waStatus.Status == "QR_READY")
                ToastService.ShowWarning("Scan QR Code", "WhatsApp service is running. Scan the QR code shown below.");
            else
                ToastService.ShowWarning("WhatsApp Not Ready", waStatus.Error ?? $"Status: {waStatus.Status}");
        }
        finally
        {
            isCheckingWa = false;
        }
    }
}
