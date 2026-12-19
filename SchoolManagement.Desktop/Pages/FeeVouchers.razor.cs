using Microsoft.AspNetCore.Components;
using SchoolManagement.Core.Models;
using SchoolManagement.Core.Services;
using SchoolManagement.Desktop.Services;

namespace SchoolManagement.Desktop.Pages;

public partial class FeeVouchers : ComponentBase
{
    [Inject] private IFeeVoucherService VoucherService { get; set; } = null!;
    [Inject] private IFeeTemplateService TemplateService { get; set; } = null!;
    [Inject] private IClassService ClassService { get; set; } = null!;
    [Inject] private IStudentService StudentService { get; set; } = null!;
    [Inject] private ISettingsService SettingsService { get; set; } = null!;
    [Inject] private IPdfReportService PdfReportService { get; set; } = null!;
    [Inject] private PdfViewerService PdfViewer { get; set; } = null!;
    [Inject] private ToastService ToastService { get; set; } = null!;

    private int selectedYear = DateTime.Today.Year;
    private int selectedMonth = DateTime.Today.Month;
    private int selectedClassId;
    private string selectedSection = string.Empty;
    private DateTime dueDate = DateTime.Today.AddDays(10);
    private int noOfMonths = 1;
    private string batchNote = string.Empty;

    private List<ClassModel> classes = new();
    private List<string> sections = new();
    private List<StudentVoucherDto> vouchers = new();
    private StudentVoucherDto? selectedVoucher;
    private string studentSearch = string.Empty;

    private bool isLoading = true;
    private bool isWorking;
    private bool batchExists;
    private int mainEntryId;
    private bool isMonthFinalized;

    private string MonthLabel => new DateTime(selectedYear, selectedMonth, 1).ToString("MMMM yyyy");

    private IEnumerable<StudentVoucherDto> FilteredVouchers =>
        string.IsNullOrWhiteSpace(studentSearch)
            ? vouchers
            : vouchers.Where(v => v.StudentName.Contains(studentSearch, StringComparison.OrdinalIgnoreCase)
                               || v.StudentID.ToString().Contains(studentSearch));

    protected override async Task OnInitializedAsync()
    {
        classes = await ClassService.GetClassesAsync();
        selectedClassId = classes.FirstOrDefault()?.EntryID ?? 0;
        await OnClassChangedAsync();
    }

    private async Task OnClassChangedAsync()
    {
        sections = await StudentService.GetSectionsAsync(selectedClassId);
        if (sections.Count == 0) sections.Add(string.Empty);
        selectedSection = sections[0];
        await LoadBatchAsync();
    }

    private async Task LoadBatchAsync()
    {
        isLoading = true;
        try
        {
            isMonthFinalized = await TemplateService.IsMonthlyTemplateFinalizedAsync(selectedYear, selectedMonth);
            if (selectedClassId > 0)
            {
                var res = await VoucherService.LoadClassVouchersAsync(selectedYear, selectedMonth, selectedClassId, selectedSection);
                batchExists = res.Exists;
                mainEntryId = res.MainEntryId;
                dueDate = res.DueDT;
                noOfMonths = res.NoOfMonths;
                batchNote = res.Note;
                vouchers = res.Vouchers;
                selectedVoucher = vouchers.FirstOrDefault();
            }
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

    private async Task GenerateBatchAsync()
    {
        if (isWorking) return;
        isWorking = true;
        try
        {
            await VoucherService.GenerateClassVouchersAsync(selectedYear, selectedMonth, selectedClassId, selectedSection, dueDate, noOfMonths, batchNote);
            ToastService.ShowSuccess("Generated", $"Fee vouchers generated for {MonthLabel}.");
            await LoadBatchAsync();
        }
        catch (Exception ex)
        {
            ToastService.ShowError("Generation Error", ex.Message);
        }
        finally
        {
            isWorking = false;
        }
    }

    private async Task SaveBatchHeaderAsync()
    {
        if (isWorking || mainEntryId <= 0) return;
        isWorking = true;
        try
        {
            await VoucherService.UpdateBatchHeaderAsync(mainEntryId, dueDate, batchNote);
            foreach (var v in vouchers)
            {
                v.DueDT = dueDate;
                v.Note = batchNote;
            }
            ToastService.ShowSuccess("Saved", "Due Date and Note updated for this batch.");
        }
        catch (Exception ex)
        {
            ToastService.ShowError("Save Error", ex.Message);
        }
        finally
        {
            isWorking = false;
        }
    }

    private void OnLineAmountChanged(VoucherLineDto line, ChangeEventArgs e)
    {
        if (selectedVoucher == null) return;
        line.Amount = int.TryParse(e.Value?.ToString(), out var val) ? val : 0;
        FeeVoucherService.RecalculateTotals(selectedVoucher.Lines);
        selectedVoucher.TotalAmount = selectedVoucher.Lines.FirstOrDefault(l => l.FV_T_RefID == 13)?.Amount ?? 0;
    }

    private async Task SaveSelectedStudentAsync()
    {
        if (isWorking || selectedVoucher == null) return;
        isWorking = true;
        try
        {
            await VoucherService.SaveStudentVoucherAsync(selectedVoucher);
            ToastService.ShowSuccess("Saved", $"Updated voucher for {selectedVoucher.StudentName}.");
        }
        catch (Exception ex)
        {
            ToastService.ShowError("Save Error", ex.Message);
        }
        finally
        {
            isWorking = false;
        }
    }

    private async Task PrintRegularVouchersAsync()
    {
        if (vouchers.Count == 0) return;
        var settings = await SettingsService.GetSettingsAsync();
        var nonSibling = vouchers.Where(v => !v.Sibling).ToList();
        var toPrint = nonSibling.Count > 0 ? nonSibling : vouchers;
        byte[] pdf = PdfReportService.GenerateFeeVouchersPdf(toPrint, settings);
        PdfViewer.SaveAndOpenPdf(pdf, $"FeeVouchers_{selectedYear}_{selectedMonth}");
    }

    private async Task PrintSingleVoucherAsync(StudentVoucherDto voucher)
    {
        var settings = await SettingsService.GetSettingsAsync();
        byte[] pdf = PdfReportService.GenerateFeeVouchersPdf(new List<StudentVoucherDto> { voucher }, settings);
        PdfViewer.SaveAndOpenPdf(pdf, $"FeeVoucher_{voucher.StudentID}_{selectedYear}_{selectedMonth}");
    }

    private async Task PrintSiblingVouchersAsync()
    {
        var sibs = await VoucherService.GetSiblingVouchersForMonthAsync(selectedYear, selectedMonth);
        if (sibs.Count == 0)
        {
            ToastService.ShowWarning("No Sibling Vouchers", $"No sibling vouchers found for {MonthLabel}.");
            return;
        }
        var settings = await SettingsService.GetSettingsAsync();
        byte[] pdf = PdfReportService.GenerateFeeVouchersPdf(sibs, settings);
        PdfViewer.SaveAndOpenPdf(pdf, $"SiblingVouchers_{selectedYear}_{selectedMonth}");
    }

    private async Task PrintClassStatusAsync()
    {
        if (vouchers.Count == 0) return;
        var settings = await SettingsService.GetSettingsAsync();
        var clsName = classes.FirstOrDefault(c => c.EntryID == selectedClassId)?.ClassName ?? "Class";
        byte[] pdf = PdfReportService.GenerateStatusReportPdf(
            $"Fee Voucher Status — {clsName} ({selectedSection})",
            $"Month: {MonthLabel}",
            vouchers,
            settings);
        PdfViewer.SaveAndOpenPdf(pdf, $"VoucherStatus_{clsName}_{selectedYear}_{selectedMonth}");
    }

    private async Task SendSingleWhatsApp(StudentVoucherDto v)
    {
        if (string.IsNullOrWhiteSpace(v.CellPhoneNo))
        {
            ToastService.ShowWarning("No Phone Number", $"No phone number on file for {v.StudentName}.");
            return;
        }
        var settings = await SettingsService.GetSettingsAsync();
        byte[] pdf = PdfReportService.GenerateFeeVouchersPdf(new List<StudentVoucherDto> { v }, settings);
        string pdfPath = PdfViewer.SavePdfOnly(pdf, $"FeeVoucher_{v.StudentName}_{selectedYear}_{selectedMonth}");
        string msg = $"Dear Parents,\n{v.StudentName}'s Fee Voucher for {MonthLabel} of Rs. {v.Payable:N0} has been generated. Due Date: {v.DueDT:dd-MMM-yyyy}.\nThank you.";
        PdfViewer.CopyFileToClipboardAndOpenWhatsApp(pdfPath, v.CellPhoneNo, msg);
        ToastService.ShowInfo("PDF Copied to Clipboard", "Press Ctrl+V in WhatsApp to attach the Fee Voucher PDF and send!");
    }
}
