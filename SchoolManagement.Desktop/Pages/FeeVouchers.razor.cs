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
    [Inject] private IAuthService AuthService { get; set; } = null!;
    [Inject] private IPdfReportService PdfReportService { get; set; } = null!;
    [Inject] private IWhatsAppGatewayService WhatsAppGateway { get; set; } = null!;
    [Inject] private PdfViewerService PdfViewer { get; set; } = null!;
    [Inject] private ToastService ToastService { get; set; } = null!;

    private int selectedYear = DateTime.Today.Year;
    private int selectedMonth = DateTime.Today.Month;
    private int selectedClassId;
    private string selectedSection = string.Empty;
    private DateTime dueDate = DateTime.Today.AddDays(10);
    private int noOfMonths = 1;
    private string batchNote = string.Empty;

    // 3-Step Wizard State
    // Step 1: Finalize Monthly Template (All Classes)
    // Step 2: Select Class, Review/Adjust Class Template & Generate
    // Step 3: Review/Edit Generated Vouchers, Print & Send WhatsApp
    private int currentStep = 1;
    private List<MonthlyTemplateItemModel> monthlyItems = new();
    private List<MonthlyClassOverrideModel> classTemplateItems = new();
    private List<ClassMonthGenerationStatusDto> classGenSummaries = new();
    private bool classTemplateDirty;
    private bool hasVerifiedBeforeGenerate;

    private List<ClassModel> classes = new();
    private List<string> sections = new();
    private List<StudentVoucherDto> vouchers = new();
    private StudentVoucherDto? selectedVoucher;
    private string studentSearch = string.Empty;

    private bool isLoading = true;
    private int _loadVersion;
    private bool isWorking;
    private bool batchExists;
    private int mainEntryId;
    private bool isMonthFinalized;

    // Bulk WhatsApp Class Vouchers state
    private bool showBulkWaModal;
    private bool isCheckingBulkStatus;
    private bool isBulkSending;
    private bool bulkOnlyUnpaid = true;
    private int bulkDelaySeconds = 3;
    private string bulkMessageTemplate = "Dear Parents,\n{StudentName}'s Fee Voucher ({ClassName}) for {Month} of Rs. {Amount} has been generated.\nDue Date: {DueDate}.\n— {SchoolName}";
    private WhatsAppGatewayStatus? bulkWaStatus;
    private List<BulkWhatsAppQueueItem> bulkQueue = new();
    private int bulkProcessedCount;
    private string bulkProgressText = string.Empty;
    private CancellationTokenSource? bulkCts;

    private class BulkWhatsAppQueueItem
    {
        public StudentVoucherDto Voucher { get; set; } = null!;
        public string FormattedPhone { get; set; } = string.Empty;
        public string State { get; set; } = "Pending"; // Pending, Sending, Sent, Skipped, Failed
        public string Note { get; set; } = string.Empty;
    }

    private string CurrentUserName => AuthService.CurrentUser?.UserName ?? "Admin";
    private string MonthLabel => new DateTime(selectedYear, selectedMonth, 1).ToString("MMMM yyyy");
    private string SelectedClassName => classes.FirstOrDefault(c => c.EntryID == selectedClassId)?.ClassName ?? "Selected Class";
    private int GeneratedClassCount => classGenSummaries.Count(c => c.IsGenerated);
    private int TotalClassGroupCount => classGenSummaries.Count;
    private int RegularVoucherCount => vouchers.Count(v => !v.Sibling);
    private int SiblingVoucherCount => vouchers.Count(v => v.Sibling);
    private int LockedVoucherCount => vouchers.Count(v => v.IsLocked);
    private int UnlockedVoucherCount => vouchers.Count(v => !v.IsLocked);
    private bool CanDeleteBatch => batchExists && mainEntryId > 0 && vouchers.Count > 0 && LockedVoucherCount == 0;

    // Bulk Edit Class Charges & Delete Batch modals
    private bool showBulkEditClassModal;
    private List<MonthlyClassOverrideModel> bulkEditHeads = new();
    private bool showDeleteBatchModal;

    private ClassMonthGenerationStatusDto? SelectedClassSummary =>
        classGenSummaries.FirstOrDefault(c => c.ClassID == selectedClassId &&
            string.Equals(c.Section ?? string.Empty, selectedSection ?? string.Empty, StringComparison.OrdinalIgnoreCase));

    private IEnumerable<StudentVoucherDto> FilteredVouchers =>
        string.IsNullOrWhiteSpace(studentSearch)
            ? vouchers
            : vouchers.Where(v => v.StudentName.Contains(studentSearch, StringComparison.OrdinalIgnoreCase)
                               || v.StudentID.ToString().Contains(studentSearch));

    protected override async Task OnInitializedAsync()
    {
        classes = await ClassService.GetClassesAsync();
        selectedClassId = classes.FirstOrDefault()?.EntryID ?? 0;
        await LoadMonthContextAsync(autoSelectStep: true);
    }

    private async Task OnMonthOrYearChangedAsync()
    {
        await LoadMonthContextAsync(autoSelectStep: true);
    }

    private async Task LoadMonthContextAsync(bool autoSelectStep)
    {
        int version = ++_loadVersion;
        int yr = selectedYear;
        int mo = selectedMonth;

        isLoading = true;
        hasVerifiedBeforeGenerate = false;
        classTemplateDirty = false;
        // Clear any previous month's loaded batch so stale vouchers never leak across month/year changes
        batchExists = false;
        mainEntryId = 0;
        vouchers = new();
        selectedVoucher = null;
        try
        {
            var loadedMonthly = await TemplateService.GetOrInitializeMonthlyTemplateAsync(yr, mo);
            if (version != _loadVersion) return;

            var loadedSummaries = await VoucherService.GetMonthClassGenerationSummaryAsync(yr, mo);
            if (version != _loadVersion) return;

            monthlyItems = loadedMonthly;
            isMonthFinalized = monthlyItems.Any(m => m.IsFinalized);
            classGenSummaries = loadedSummaries;

            // Pick a sensible default class/section if none chosen or if switching months
            if (autoSelectStep)
            {
                if (!isMonthFinalized && GeneratedClassCount == 0)
                {
                    // Brand-new month with 0 generated vouchers -> force Step 1
                    currentStep = 1;
                }
                else if (GeneratedClassCount > 0 && !isMonthFinalized)
                {
                    // Legacy/existing vouchers already exist for this month -> open Step 3 directly
                    var firstGenerated = classGenSummaries.First(c => c.IsGenerated);
                    await SetSelectedClassAndSectionAsync(firstGenerated.ClassID, firstGenerated.Section, loadBatch: true, expectedVersion: version);
                    if (version != _loadVersion) return;
                    currentStep = 3;
                }
                else
                {
                    var firstPending = classGenSummaries.FirstOrDefault(c => !c.IsGenerated);
                    var firstGenerated = classGenSummaries.FirstOrDefault(c => c.IsGenerated);

                    if (firstGenerated != null && firstPending == null)
                    {
                        await SetSelectedClassAndSectionAsync(firstGenerated.ClassID, firstGenerated.Section, loadBatch: true, expectedVersion: version);
                        if (version != _loadVersion) return;
                        currentStep = 3;
                    }
                    else if (firstPending != null)
                    {
                        await SetSelectedClassAndSectionAsync(firstPending.ClassID, firstPending.Section, loadBatch: true, expectedVersion: version);
                        if (version != _loadVersion) return;
                        currentStep = 2;
                    }
                    else
                    {
                        await LoadSectionsForSelectedClassAsync();
                        if (version != _loadVersion) return;
                        await LoadBatchAndClassTemplateAsync(expectedVersion: version);
                        if (version != _loadVersion) return;
                        currentStep = batchExists ? 3 : 2;
                    }
                }
            }
            else
            {
                await LoadSectionsForSelectedClassAsync();
                if (version != _loadVersion) return;
                await LoadBatchAndClassTemplateAsync(expectedVersion: version);
            }
        }
        catch (Exception ex)
        {
            if (version == _loadVersion)
                ToastService.ShowError("Load Error", ex.Message);
        }
        finally
        {
            if (version == _loadVersion)
                isLoading = false;
        }
    }

    private async Task LoadSectionsForSelectedClassAsync()
    {
        sections = await StudentService.GetSectionsAsync(selectedClassId);
        if (sections.Count == 0) sections.Add(string.Empty);
        if (!sections.Contains(selectedSection))
            selectedSection = sections[0];
    }

    private async Task SetSelectedClassAndSectionAsync(int classId, string section, bool loadBatch, int? expectedVersion = null)
    {
        selectedClassId = classId;
        var loadedSections = await StudentService.GetSectionsAsync(selectedClassId);
        if (expectedVersion.HasValue && expectedVersion.Value != _loadVersion) return;
        sections = loadedSections;
        if (sections.Count == 0) sections.Add(string.Empty);
        selectedSection = sections.Contains(section) ? section : sections[0];
        if (loadBatch)
            await LoadBatchAndClassTemplateAsync(expectedVersion);
    }

    private async Task OnClassChangedAsync()
    {
        int version = ++_loadVersion;
        hasVerifiedBeforeGenerate = false;
        classTemplateDirty = false;
        await LoadSectionsForSelectedClassAsync();
        if (version != _loadVersion) return;
        await LoadBatchAndClassTemplateAsync(expectedVersion: version);
        if (version != _loadVersion) return;
        if (isMonthFinalized || GeneratedClassCount > 0)
            currentStep = batchExists ? 3 : 2;
    }

    private async Task OnSectionChangedAsync()
    {
        int version = ++_loadVersion;
        hasVerifiedBeforeGenerate = false;
        classTemplateDirty = false;
        await LoadBatchAndClassTemplateAsync(expectedVersion: version);
        if (version != _loadVersion) return;
        if (isMonthFinalized || GeneratedClassCount > 0)
            currentStep = batchExists ? 3 : 2;
    }

    private async Task LoadBatchAndClassTemplateAsync(int? expectedVersion = null)
    {
        if (selectedClassId <= 0) return;

        int yr = selectedYear;
        int mo = selectedMonth;
        int clsId = selectedClassId;
        string sec = selectedSection;

        var res = await VoucherService.LoadClassVouchersAsync(yr, mo, clsId, sec);
        if (expectedVersion.HasValue && expectedVersion.Value != _loadVersion) return;

        var effTemplate = await TemplateService.GetEffectiveClassTemplateAsync(yr, mo, clsId);
        if (expectedVersion.HasValue && expectedVersion.Value != _loadVersion) return;

        batchExists = res.Exists;
        mainEntryId = res.MainEntryId;
        dueDate = res.DueDT;
        noOfMonths = res.NoOfMonths;
        batchNote = res.Note;
        vouchers = res.Vouchers;
        selectedVoucher = vouchers.FirstOrDefault();

        classTemplateItems = effTemplate;
        classTemplateDirty = false;
        hasVerifiedBeforeGenerate = false;
    }

    // ==================== WIZARD NAVIGATION ====================

    private async Task GoToStepAsync(int step)
    {
        if (step == 1)
        {
            monthlyItems = await TemplateService.GetOrInitializeMonthlyTemplateAsync(selectedYear, selectedMonth);
            isMonthFinalized = monthlyItems.Any(m => m.IsFinalized);
            currentStep = 1;
            return;
        }

        if (step == 3)
        {
            if (!batchExists)
            {
                var firstGen = classGenSummaries.FirstOrDefault(c => c.IsGenerated);
                if (firstGen != null)
                {
                    await SetSelectedClassAndSectionAsync(firstGen.ClassID, firstGen.Section, loadBatch: true);
                    currentStep = 3;
                    return;
                }
                ToastService.ShowInfo("No Vouchers Yet", $"Generate at least one class in Step 2 for {MonthLabel} first.");
                currentStep = isMonthFinalized ? 2 : 1;
                return;
            }
            currentStep = 3;
            return;
        }

        if (!isMonthFinalized && GeneratedClassCount == 0)
        {
            ToastService.ShowWarning("Step 1 Required", $"Please finalize the Monthly Template for {MonthLabel} before continuing.");
            currentStep = 1;
            return;
        }

        if (step == 2)
        {
            if (batchExists)
            {
                var nextPending = classGenSummaries.FirstOrDefault(c => !c.IsGenerated);
                if (nextPending != null)
                    await SetSelectedClassAndSectionAsync(nextPending.ClassID, nextPending.Section, loadBatch: true);
                else
                    await LoadBatchAndClassTemplateAsync();
            }
            else
            {
                await LoadBatchAndClassTemplateAsync();
            }
            currentStep = 2;
            return;
        }
    }

    private async Task SelectClassFromChipAsync(ClassMonthGenerationStatusDto chip)
    {
        isLoading = true;
        try
        {
            await SetSelectedClassAndSectionAsync(chip.ClassID, chip.Section, loadBatch: true);
            currentStep = batchExists ? 3 : 2;
        }
        finally
        {
            isLoading = false;
        }
    }

    // ==================== STEP 1 ACTIONS ====================

    private async Task SaveStep1MonthlyTemplateAsync(bool finalize)
    {
        if (isWorking) return;
        isWorking = true;
        try
        {
            await TemplateService.SaveMonthlyTemplateAsync(selectedYear, selectedMonth, monthlyItems, finalize, CurrentUserName);
            monthlyItems = await TemplateService.GetOrInitializeMonthlyTemplateAsync(selectedYear, selectedMonth);
            isMonthFinalized = monthlyItems.Any(m => m.IsFinalized);

            if (finalize)
            {
                ToastService.ShowSuccess("Step 1 Complete", $"Monthly template for {MonthLabel} finalized. Now select a class to generate vouchers.");
                classGenSummaries = await VoucherService.GetMonthClassGenerationSummaryAsync(selectedYear, selectedMonth);
                var firstPending = classGenSummaries.FirstOrDefault(c => !c.IsGenerated);
                if (firstPending != null)
                    await SetSelectedClassAndSectionAsync(firstPending.ClassID, firstPending.Section, loadBatch: true);
                else
                    await LoadBatchAndClassTemplateAsync();

                currentStep = batchExists ? 3 : 2;
            }
            else
            {
                ToastService.ShowSuccess("Draft Saved", $"Monthly template draft saved for {MonthLabel}.");
            }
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

    private async Task UnlockStep1MonthlyTemplateAsync()
    {
        if (isWorking) return;
        isWorking = true;
        try
        {
            await TemplateService.UnlockMonthlyTemplateAsync(selectedYear, selectedMonth);
            monthlyItems = await TemplateService.GetOrInitializeMonthlyTemplateAsync(selectedYear, selectedMonth);
            isMonthFinalized = false;
            ToastService.ShowInfo("Unlocked", $"Monthly template for {MonthLabel} unlocked for editing.");
        }
        catch (Exception ex)
        {
            ToastService.ShowError("Unlock Error", ex.Message);
        }
        finally
        {
            isWorking = false;
        }
    }

    // ==================== STEP 2 ACTIONS ====================

    private void OnClassTemplateAmountChanged(MonthlyClassOverrideModel item, ChangeEventArgs e)
    {
        item.Amount = int.TryParse(e.Value?.ToString(), out var val) ? val : 0;
        classTemplateDirty = true;
    }

    private void OnClassTemplateActiveChanged(MonthlyClassOverrideModel item, ChangeEventArgs e)
    {
        item.IsActive = e.Value is bool b && b;
        classTemplateDirty = true;
    }

    private async Task GenerateBatchAsync()
    {
        if (isWorking || !hasVerifiedBeforeGenerate) return;
        isWorking = true;
        try
        {
            if (classTemplateDirty && classTemplateItems.Count > 0)
            {
                await TemplateService.SaveClassOverridesAsync(selectedYear, selectedMonth, selectedClassId, classTemplateItems, CurrentUserName);
                classTemplateDirty = false;
            }

            await VoucherService.GenerateClassVouchersAsync(selectedYear, selectedMonth, selectedClassId, selectedSection, dueDate, noOfMonths, batchNote);
            ToastService.ShowSuccess("Vouchers Generated", $"Fee vouchers generated for {SelectedClassName} ({(string.IsNullOrEmpty(selectedSection) ? "Default" : selectedSection)}) — {MonthLabel}.");

            classGenSummaries = await VoucherService.GetMonthClassGenerationSummaryAsync(selectedYear, selectedMonth);
            await LoadBatchAndClassTemplateAsync();
            currentStep = 3;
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

    // ==================== STEP 3 ACTIONS ====================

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

    private async Task OpenBulkEditClassModalAsync()
    {
        if (!batchExists || mainEntryId <= 0) return;
        var effective = await TemplateService.GetEffectiveClassTemplateAsync(selectedYear, selectedMonth, selectedClassId);
        bulkEditHeads = effective.Select(x => new MonthlyClassOverrideModel
        {
            EntryID = x.EntryID,
            ApplyYear = x.ApplyYear,
            ApplyMonth = x.ApplyMonth,
            ClassID = x.ClassID,
            ClassName = x.ClassName,
            FV_T_RefID = x.FV_T_RefID,
            Description = x.Description,
            Amount = x.Amount,
            IsActive = x.IsActive,
            FieldType = x.FieldType
        }).ToList();
        showBulkEditClassModal = true;
    }

    private async Task ApplyBulkEditClassAsync()
    {
        if (isWorking || mainEntryId <= 0) return;
        isWorking = true;
        try
        {
            await TemplateService.SaveClassOverridesAsync(selectedYear, selectedMonth, selectedClassId, bulkEditHeads, CurrentUserName);
            var (updated, skipped) = await VoucherService.BulkUpdateClassBatchChargesAsync(mainEntryId, bulkEditHeads);
            showBulkEditClassModal = false;
            await LoadBatchAndClassTemplateAsync();

            string msg = skipped > 0
                ? $"Updated {updated} students; {skipped} already-paid/locked students were safely skipped."
                : $"Updated all {updated} students in {SelectedClassName} and recalculated totals.";
            ToastService.ShowSuccess("Class Vouchers Updated", msg);
        }
        catch (Exception ex)
        {
            ToastService.ShowError("Bulk Update Error", ex.Message);
        }
        finally
        {
            isWorking = false;
        }
    }

    private async Task ConfirmDeleteBatchAsync()
    {
        if (isWorking || !CanDeleteBatch) return;
        isWorking = true;
        try
        {
            await VoucherService.DeleteClassBatchAsync(mainEntryId);
            showDeleteBatchModal = false;
            classGenSummaries = await VoucherService.GetMonthClassGenerationSummaryAsync(selectedYear, selectedMonth);
            await LoadBatchAndClassTemplateAsync();
            currentStep = 2;
            ToastService.ShowSuccess("Batch Deleted", $"Deleted {SelectedClassName} ({MonthLabel}). You can now review charges and regenerate.");
        }
        catch (Exception ex)
        {
            ToastService.ShowError("Delete Error", ex.Message);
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
        PdfViewer.SaveAndOpenPdf(pdf, $"FeeVouchers_{SelectedClassName}_{selectedYear}_{selectedMonth}");
    }

    private async Task PrintAllClassVouchersAsync()
    {
        if (vouchers.Count == 0) return;
        var settings = await SettingsService.GetSettingsAsync();
        byte[] pdf = PdfReportService.GenerateFeeVouchersPdf(vouchers, settings);
        PdfViewer.SaveAndOpenPdf(pdf, $"AllFeeVouchers_{SelectedClassName}_{selectedYear}_{selectedMonth}");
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
        var clsName = SelectedClassName;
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
        string pdfPath = PdfViewer.SavePdfOnly(pdf, $"FeeVoucher_{v.StudentID}_{v.StudentName}_{selectedYear}_{selectedMonth}");
        string msg = FormatVoucherWhatsAppMessage(bulkMessageTemplate, v, settings);

        if (settings.WhatsAppEnabled)
        {
            var status = await WhatsAppGateway.GetStatusAsync(settings.WhatsAppApiUrl);
            if (status.IsConnected)
            {
                var res = await WhatsAppGateway.SendMessageAsync(v.CellPhoneNo, msg, new List<string> { pdfPath }, settings.WhatsAppApiUrl);
                if (res.Success)
                {
                    ToastService.ShowSuccess("WhatsApp Sent", $"Fee voucher PDF sent to {v.StudentName} ({WhatsAppGateway.FormatPhoneNumber(v.CellPhoneNo)}).");
                    return;
                }
                ToastService.ShowWarning("Gateway Send Failed", $"{res.Error} — falling back to WhatsApp Web.");
            }
        }

        PdfViewer.CopyFileToClipboardAndOpenWhatsApp(pdfPath, v.CellPhoneNo, msg);
        ToastService.ShowInfo("PDF Copied to Clipboard", "Press Ctrl+V in WhatsApp to attach the Fee Voucher PDF and send!");
    }

    private string FormatVoucherWhatsAppMessage(string template, StudentVoucherDto v, SchoolAppSettings settings)
    {
        string clsLabel = string.IsNullOrWhiteSpace(v.Section) ? v.ClassName : $"{v.ClassName} ({v.Section})";
        return (template ?? string.Empty)
            .Replace("{StudentName}", v.StudentName)
            .Replace("{ClassName}", clsLabel)
            .Replace("{Month}", MonthLabel)
            .Replace("{Amount}", v.Payable.ToString("N0"))
            .Replace("{DueDate}", v.DueDT.ToString("dd-MMM-yyyy"))
            .Replace("{SchoolName}", settings.SchoolName);
    }

    private async Task OpenBulkWhatsAppModalAsync()
    {
        if (!batchExists || vouchers.Count == 0) return;
        showBulkWaModal = true;
        bulkProcessedCount = 0;
        bulkProgressText = string.Empty;
        RebuildBulkQueue();
        await RefreshBulkWhatsAppStatusAsync();
    }

    private void CloseBulkWhatsAppModal()
    {
        if (isBulkSending) return;
        showBulkWaModal = false;
    }

    private void RebuildBulkQueue()
    {
        var list = bulkOnlyUnpaid ? vouchers.Where(v => v.BalanceDue > 0).ToList() : vouchers.ToList();
        bulkQueue = list.Select(v =>
        {
            string formatted = WhatsAppGateway.FormatPhoneNumber(v.CellPhoneNo);
            bool hasPhone = !string.IsNullOrWhiteSpace(formatted) && formatted.Length >= 10;
            return new BulkWhatsAppQueueItem
            {
                Voucher = v,
                FormattedPhone = formatted,
                State = hasPhone ? "Pending" : "Skipped",
                Note = hasPhone ? string.Empty : "No valid phone number"
            };
        }).ToList();
    }

    private async Task RefreshBulkWhatsAppStatusAsync()
    {
        isCheckingBulkStatus = true;
        StateHasChanged();
        try
        {
            var settings = await SettingsService.GetSettingsAsync();
            bulkWaStatus = await WhatsAppGateway.GetStatusAsync(settings.WhatsAppApiUrl);
        }
        finally
        {
            isCheckingBulkStatus = false;
            StateHasChanged();
        }
    }

    private void CancelBulkWhatsApp()
    {
        bulkCts?.Cancel();
    }

    private async Task StartBulkWhatsAppAsync()
    {
        if (isBulkSending || bulkQueue.Count == 0) return;
        isBulkSending = true;
        bulkProcessedCount = 0;
        bulkCts = new CancellationTokenSource();
        var ct = bulkCts.Token;

        try
        {
            var settings = await SettingsService.GetSettingsAsync();
            int delayMs = Math.Clamp(bulkDelaySeconds, 1, 30) * 1000;

            for (int i = 0; i < bulkQueue.Count; i++)
            {
                var item = bulkQueue[i];

                if (ct.IsCancellationRequested)
                {
                    bulkProgressText = "Cancelled by user.";
                    break;
                }

                if (string.IsNullOrWhiteSpace(item.FormattedPhone) || item.FormattedPhone.Length < 10)
                {
                    item.State = "Skipped";
                    item.Note = "No valid phone number";
                    bulkProcessedCount++;
                    StateHasChanged();
                    continue;
                }

                item.State = "Sending";
                bulkProgressText = $"Sending to {item.Voucher.StudentName} ({item.FormattedPhone})...";
                StateHasChanged();

                try
                {
                    byte[] pdf = PdfReportService.GenerateFeeVouchersPdf(new List<StudentVoucherDto> { item.Voucher }, settings);
                    string pdfPath = PdfViewer.SavePdfOnly(pdf, $"FeeVoucher_{item.Voucher.StudentID}_{item.Voucher.StudentName}_{selectedYear}_{selectedMonth}");
                    string msg = FormatVoucherWhatsAppMessage(bulkMessageTemplate, item.Voucher, settings);

                    var res = await WhatsAppGateway.SendMessageAsync(item.Voucher.CellPhoneNo, msg, new List<string> { pdfPath }, settings.WhatsAppApiUrl, ct);
                    if (res.Success)
                    {
                        item.State = "Sent";
                        item.Note = $"Sent at {DateTime.Now:hh:mm:ss tt}";
                    }
                    else
                    {
                        item.State = "Failed";
                        item.Note = res.Error ?? "Send failed";
                    }
                }
                catch (Exception ex)
                {
                    item.State = "Failed";
                    item.Note = ex.Message;
                }

                bulkProcessedCount++;
                StateHasChanged();

                if (i < bulkQueue.Count - 1 && !ct.IsCancellationRequested)
                {
                    try { await Task.Delay(delayMs, ct); }
                    catch (OperationCanceledException) { }
                }
            }

            int sent = bulkQueue.Count(x => x.State == "Sent");
            int failed = bulkQueue.Count(x => x.State == "Failed");
            int skipped = bulkQueue.Count(x => x.State == "Skipped");
            if (!ct.IsCancellationRequested)
                bulkProgressText = $"Completed — Sent: {sent}, Failed: {failed}, Skipped: {skipped}";

            ToastService.ShowSuccess("WhatsApp Batch Finished", $"Sent: {sent} | Failed: {failed} | Skipped: {skipped}");
        }
        finally
        {
            isBulkSending = false;
            bulkCts?.Dispose();
            bulkCts = null;
            StateHasChanged();
        }
    }
}
