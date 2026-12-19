using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using SchoolManagement.Core.Models;
using SchoolManagement.Core.Services;
using SchoolManagement.Desktop.Services;

namespace SchoolManagement.Desktop.Pages;

public partial class ReceiveFee : ComponentBase
{
    [Inject] private IFeeReceivingService ReceivingService { get; set; } = null!;
    [Inject] private IClassService ClassService { get; set; } = null!;
    [Inject] private IAuthService AuthService { get; set; } = null!;
    [Inject] private NavigationManager NavigationManager { get; set; } = null!;
    [Inject] private PdfViewerService PdfViewer { get; set; } = null!;
    [Inject] private ToastService ToastService { get; set; } = null!;

    private bool IsSiblingMode => NavigationManager.Uri.Contains("receive-fee-sibling", StringComparison.OrdinalIgnoreCase);

    private List<ClassModel> classes = new();
    private List<ReceivableVoucherDto> unpaidVouchers = new();
    private int selectedClassId;
    private string searchText = string.Empty;
    private DateTime receiveDate = DateTime.Today;
    private bool isLoading = true;
    private bool isSaving;

    private bool showModal;
    private ReceivableVoucherDto? selectedVoucher;
    private List<ReceivableLineDto> receivableLines = new();
    private List<MonthWisePendingItemDto> monthWisePending = new();
    private int amountToReceive;
    private bool openWhatsAppAfterSave;
    private bool? _lastSiblingMode;

    protected override async Task OnInitializedAsync()
    {
        classes = await ClassService.GetClassesAsync();
    }

    protected override async Task OnParametersSetAsync()
    {
        if (_lastSiblingMode != IsSiblingMode)
        {
            _lastSiblingMode = IsSiblingMode;
            await LoadVouchersAsync();
        }
    }

    private async Task OnKeyDown(KeyboardEventArgs e)
    {
        if (e.Key == "Enter")
            await LoadVouchersAsync();
    }

    private async Task LoadVouchersAsync()
    {
        isLoading = true;
        try
        {
            unpaidVouchers = await ReceivingService.SearchUnpaidVouchersAsync(
                IsSiblingMode, searchText, selectedClassId > 0 ? selectedClassId : null);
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

    private async Task OpenReceiveModal(ReceivableVoucherDto v)
    {
        selectedVoucher = v;
        openWhatsAppAfterSave = false;
        try
        {
            receivableLines = await ReceivingService.GetReceivableLinesAsync(v.MainEntryID, v.StudentID, v.BalanceDue);
            monthWisePending = await ReceivingService.GetStudentMonthWisePendingAsync(v.StudentID);
            amountToReceive = receivableLines.Sum(l => l.ReceivingNow);
            showModal = true;
        }
        catch (Exception ex)
        {
            ToastService.ShowError("Load Error", ex.Message);
        }
    }

    private void OnTotalAmountChanged(ChangeEventArgs e)
    {
        int maxDue = selectedVoucher?.BalanceDue ?? 0;
        int entered = int.TryParse(e.Value?.ToString(), out var val) ? Math.Clamp(val, 0, maxDue) : 0;
        int remaining = entered;
        foreach (var line in receivableLines)
        {
            int alloc = Math.Min(remaining, line.PendingAmount);
            line.ReceivingNow = alloc;
            remaining -= alloc;
        }
        amountToReceive = receivableLines.Sum(l => l.ReceivingNow);
    }

    private void OnLineReceivingChanged(ReceivableLineDto line, ChangeEventArgs e)
    {
        int maxDue = selectedVoucher?.BalanceDue ?? 0;
        int otherSum = receivableLines.Where(l => l != line).Sum(l => l.ReceivingNow);
        int maxForThisLine = Math.Min(line.PendingAmount, Math.Max(0, maxDue - otherSum));
        int val = int.TryParse(e.Value?.ToString(), out var parsed) ? Math.Max(0, parsed) : 0;
        line.ReceivingNow = Math.Min(val, maxForThisLine);
        amountToReceive = receivableLines.Sum(l => l.ReceivingNow);
    }

    private void FillAllPending()
    {
        int remaining = selectedVoucher?.BalanceDue ?? 0;
        foreach (var l in receivableLines)
        {
            int alloc = Math.Min(remaining, l.PendingAmount);
            l.ReceivingNow = alloc;
            remaining -= alloc;
        }
        amountToReceive = receivableLines.Sum(l => l.ReceivingNow);
    }

    private void ClearAllAllocations()
    {
        foreach (var l in receivableLines) l.ReceivingNow = 0;
        amountToReceive = 0;
    }

    private async Task ConfirmReceiveAsync()
    {
        if (isSaving || selectedVoucher == null) return;
        amountToReceive = receivableLines.Sum(l => l.ReceivingNow);
        if (amountToReceive <= 0)
        {
            ToastService.ShowWarning("Validation", "Enter a valid amount greater than 0.");
            return;
        }

        isSaving = true;
        try
        {
            await ReceivingService.ReceiveFeeAsync(selectedVoucher, receiveDate, receivableLines, AuthService.CurrentUser.UserName);
            ToastService.ShowSuccess("Payment Recorded", $"Received Rs. {amountToReceive:N0} from {selectedVoucher.StudentName}.");

            if (openWhatsAppAfterSave && !string.IsNullOrWhiteSpace(selectedVoucher.CellPhoneNo))
            {
                string msg = $"Dear Parents,\n{selectedVoucher.StudentName}'s Fee Voucher for {selectedVoucher.FeeVoucherDT:MMMM yyyy} of Rs. {amountToReceive:N0} has been received.\nThank you for your cooperation.";
                PdfViewer.OpenWhatsAppWeb(selectedVoucher.CellPhoneNo, msg);
            }

            showModal = false;
            await LoadVouchersAsync();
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
}
