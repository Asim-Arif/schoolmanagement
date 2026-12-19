using Microsoft.AspNetCore.Components;
using SchoolManagement.Core.Models;
using SchoolManagement.Core.Services;
using SchoolManagement.Desktop.Services;

namespace SchoolManagement.Desktop.Pages;

public partial class Dashboard : ComponentBase
{
    [Inject] private IDashboardService DashboardService { get; set; } = null!;
    [Inject] private ToastService ToastService { get; set; } = null!;

    private int selectedYear = DateTime.Today.Year;
    private int selectedMonth = DateTime.Today.Month;
    private bool isLoading = true;
    private DashboardKpiSummary kpi = new();

    protected override async Task OnInitializedAsync()
    {
        await LoadKpisAsync();
    }

    private async Task LoadKpisAsync()
    {
        isLoading = true;
        try
        {
            kpi = await DashboardService.GetKpiSummaryAsync(selectedYear, selectedMonth);
        }
        catch (Exception ex)
        {
            ToastService.ShowError("Dashboard Error", ex.Message);
        }
        finally
        {
            isLoading = false;
        }
    }

    private static string GetPercent(long collected, long billed)
    {
        if (billed <= 0) return "0";
        return Math.Round((double)collected * 100.0 / billed, 1).ToString("0.#");
    }
}
