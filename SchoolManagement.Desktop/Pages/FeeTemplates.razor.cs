using Microsoft.AspNetCore.Components;
using SchoolManagement.Core.Models;
using SchoolManagement.Core.Services;
using SchoolManagement.Desktop.Services;

namespace SchoolManagement.Desktop.Pages;

public partial class FeeTemplates : ComponentBase
{
    [Inject] private IFeeTemplateService TemplateService { get; set; } = null!;
    [Inject] private IClassService ClassService { get; set; } = null!;
    [Inject] private IAuthService AuthService { get; set; } = null!;
    [Inject] private ToastService ToastService { get; set; } = null!;

    private int selectedYear = DateTime.Today.Year;
    private int selectedMonth = DateTime.Today.Month;
    private string activeTab = "Monthly";
    private bool isLoading = true;
    private bool isSaving;

    private List<MonthlyTemplateItemModel> monthlyItems = new();
    private bool isFinalized;

    private List<ClassModel> classes = new();
    private int selectedMatrixHeadId = 4;
    private string matrixCustomDescription = string.Empty;
    private bool applyMatrixToExistingVouchers = true;
    private List<ClassHeadMatrixRow> matrixRows = new();

    private int selectedOverrideClassId;
    private List<MonthlyClassOverrideModel> perClassItems = new();

    private List<FeeTemplateItemModel> globalItems = new();
    private bool showGlobalModal;
    private FeeTemplateItemModel editingGlobal = new();

    private string MonthLabel => new DateTime(selectedYear, selectedMonth, 1).ToString("MMM yyyy");

    protected override async Task OnInitializedAsync()
    {
        classes = await ClassService.GetClassesAsync();
        selectedOverrideClassId = classes.FirstOrDefault()?.EntryID ?? 0;
        await LoadAllForMonthAsync();
    }

    private async Task LoadAllForMonthAsync()
    {
        isLoading = true;
        try
        {
            monthlyItems = await TemplateService.GetOrInitializeMonthlyTemplateAsync(selectedYear, selectedMonth);
            isFinalized = monthlyItems.Any(x => x.IsFinalized);

            if (activeTab == "Matrix")
                await LoadMatrixAsync();
            else if (activeTab == "PerClass" && selectedOverrideClassId > 0)
                await LoadPerClassOverridesAsync();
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

    private async Task SaveMonthlyAsync(bool finalize)
    {
        if (isSaving) return;
        isSaving = true;
        try
        {
            await TemplateService.SaveMonthlyTemplateAsync(selectedYear, selectedMonth, monthlyItems, finalize, AuthService.CurrentUser.UserName);
            ToastService.ShowSuccess(finalize ? "Finalized" : "Saved",
                finalize ? $"Monthly template for {MonthLabel} is now finalized." : $"Draft saved for {MonthLabel}.");
            await LoadAllForMonthAsync();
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

    private async Task UnlockMonthlyAsync()
    {
        if (isSaving) return;
        isSaving = true;
        try
        {
            await TemplateService.UnlockMonthlyTemplateAsync(selectedYear, selectedMonth);
            ToastService.ShowInfo("Unlocked", $"Monthly template for {MonthLabel} unlocked for editing.");
            await LoadAllForMonthAsync();
        }
        catch (Exception ex)
        {
            ToastService.ShowError("Error", ex.Message);
        }
        finally
        {
            isSaving = false;
        }
    }

    private async Task SwitchToMatrixTabAsync()
    {
        activeTab = "Matrix";
        await LoadMatrixAsync();
    }

    private async Task LoadMatrixAsync()
    {
        var head = monthlyItems.FirstOrDefault(x => x.FV_T_RefID == selectedMatrixHeadId)
            ?? monthlyItems.FirstOrDefault(x => x.FieldType != 1);
        if (head != null)
        {
            selectedMatrixHeadId = head.FV_T_RefID;
            matrixCustomDescription = head.Description;
            matrixRows = await TemplateService.GetAllClassesMatrixForHeadAsync(selectedYear, selectedMonth, selectedMatrixHeadId);
        }
    }

    private async Task SaveMatrixAsync()
    {
        if (isSaving) return;
        isSaving = true;
        try
        {
            int updated = await TemplateService.SaveAllClassesMatrixForHeadAsync(
                selectedYear, selectedMonth, selectedMatrixHeadId, matrixCustomDescription,
                matrixRows, applyMatrixToExistingVouchers, AuthService.CurrentUser.UserName);

            string detail = applyMatrixToExistingVouchers && updated > 0
                ? $"Class amounts saved and applied to {updated} existing voucher line(s) (totals recalculated)."
                : "Class-wise amounts saved for upcoming voucher generation.";
            ToastService.ShowSuccess("Saved", detail);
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

    private async Task SwitchToPerClassTabAsync()
    {
        activeTab = "PerClass";
        if (selectedOverrideClassId > 0)
            await LoadPerClassOverridesAsync();
    }

    private async Task LoadPerClassOverridesAsync()
    {
        if (selectedOverrideClassId <= 0) return;
        perClassItems = await TemplateService.GetEffectiveClassTemplateAsync(selectedYear, selectedMonth, selectedOverrideClassId);
    }

    private async Task SavePerClassOverridesAsync()
    {
        if (isSaving || selectedOverrideClassId <= 0) return;
        isSaving = true;
        try
        {
            await TemplateService.SaveClassOverridesAsync(selectedYear, selectedMonth, selectedOverrideClassId, perClassItems, AuthService.CurrentUser.UserName);
            ToastService.ShowSuccess("Saved", "Per-class monthly template saved.");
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

    private async Task SwitchToGlobalTabAsync()
    {
        activeTab = "Global";
        globalItems = await TemplateService.GetGlobalTemplateAsync(includeInactive: true);
    }

    private void OpenGlobalModal(FeeTemplateItemModel? item)
    {
        editingGlobal = item == null
            ? new FeeTemplateItemModel { IsActive = true, FieldType = 0, SortOrder = 9 }
            : new FeeTemplateItemModel
            {
                EntryID = item.EntryID,
                Description = item.Description,
                FieldType = item.FieldType,
                DefaultAmount = item.DefaultAmount,
                SortOrder = item.SortOrder,
                IsActive = item.IsActive,
                IsSystem = item.IsSystem
            };
        showGlobalModal = true;
    }

    private async Task SaveGlobalModalAsync()
    {
        if (isSaving) return;
        if (string.IsNullOrWhiteSpace(editingGlobal.Description))
        {
            ToastService.ShowWarning("Validation", "Description is required.");
            return;
        }
        isSaving = true;
        try
        {
            await TemplateService.SaveGlobalTemplateItemAsync(editingGlobal);
            ToastService.ShowSuccess("Saved", "Global template updated.");
            showGlobalModal = false;
            globalItems = await TemplateService.GetGlobalTemplateAsync(includeInactive: true);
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
