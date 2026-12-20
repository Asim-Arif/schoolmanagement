using Microsoft.AspNetCore.Components;
using SchoolManagement.Core.Models;
using SchoolManagement.Core.Services;
using SchoolManagement.Desktop.Services;

namespace SchoolManagement.Desktop.Pages;

public partial class StudentLedger : ComponentBase
{
    [Parameter] public int? StudentId { get; set; }

    [Inject] private IClassService ClassService { get; set; } = null!;
    [Inject] private IStudentService StudentService { get; set; } = null!;
    [Inject] private IStudentLedgerService LedgerService { get; set; } = null!;
    [Inject] private ISettingsService SettingsService { get; set; } = null!;
    [Inject] private IPdfReportService PdfReportService { get; set; } = null!;
    [Inject] private PdfViewerService PdfViewer { get; set; } = null!;
    [Inject] private ToastService ToastService { get; set; } = null!;

    private List<ClassModel> classes = new();
    private List<StudentModel> allStudents = new();
    private int selectedClassId;
    private bool showInactive;
    private string searchText = string.Empty;
    private int selectedStudentId;

    private StudentLedgerDto? ledger;
    private StudentVoucherLedgerRow? inspectedVoucher;
    private string activeTab = "vouchers";
    private bool isLoadingStudents = true;
    private bool isLoadingLedger;

    private List<StudentModel> FilteredStudents
    {
        get
        {
            if (string.IsNullOrWhiteSpace(searchText))
                return allStudents;

            string q = searchText.Trim();
            return allStudents.Where(s =>
                s.StudentName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                (s.FatherName?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (s.FatherCNIC?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (s.CellPhoneNo?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false) ||
                s.EntryID.ToString().Contains(q, StringComparison.OrdinalIgnoreCase)
            ).ToList();
        }
    }

    protected override async Task OnInitializedAsync()
    {
        try
        {
            classes = await ClassService.GetClassesAsync();
            if (StudentId.HasValue && StudentId.Value > 0)
            {
                // Ensure inactive student can also be loaded if linked directly
                var directStudent = await StudentService.GetByIdAsync(StudentId.Value);
                if (directStudent != null && !directStudent.Active)
                    showInactive = true;
                selectedStudentId = StudentId.Value;
            }
            await LoadStudentListAsync();
        }
        catch (Exception ex)
        {
            ToastService.ShowError("Load Error", ex.Message);
        }
        finally
        {
            isLoadingStudents = false;
        }
    }

    private async Task LoadStudentListAsync()
    {
        isLoadingStudents = true;
        try
        {
            allStudents = await StudentService.GetStudentsAsync(new StudentFilter
            {
                ClassID = selectedClassId > 0 ? selectedClassId : null,
                ShowInactive = showInactive
            });

            var filtered = FilteredStudents;
            if (selectedStudentId > 0 && filtered.Any(s => s.EntryID == selectedStudentId))
            {
                await LoadLedgerAsync(selectedStudentId);
            }
            else if (filtered.Count > 0)
            {
                selectedStudentId = filtered[0].EntryID;
                await LoadLedgerAsync(selectedStudentId);
            }
            else
            {
                selectedStudentId = 0;
                ledger = null;
            }
        }
        finally
        {
            isLoadingStudents = false;
        }
    }

    private async Task OnFilterChangedAsync()
    {
        await LoadStudentListAsync();
    }

    private async Task OnSearchInputAsync(ChangeEventArgs e)
    {
        searchText = e.Value?.ToString() ?? string.Empty;
        var filtered = FilteredStudents;
        if (filtered.Count == 0)
        {
            selectedStudentId = 0;
            ledger = null;
            return;
        }

        // Auto-select & immediately load the first matching student if current selection is no longer in results
        if (!filtered.Any(s => s.EntryID == selectedStudentId))
        {
            selectedStudentId = filtered[0].EntryID;
            await LoadLedgerAsync(selectedStudentId);
        }
    }

    private async Task OnStudentDropdownChangedAsync(ChangeEventArgs e)
    {
        if (int.TryParse(e.Value?.ToString(), out int id) && id > 0)
        {
            selectedStudentId = id;
            await LoadLedgerAsync(id);
        }
    }

    private async Task RefreshLedgerAsync()
    {
        if (selectedStudentId > 0)
            await LoadLedgerAsync(selectedStudentId);
    }

    private async Task LoadLedgerAsync(int studentId)
    {
        isLoadingLedger = true;
        inspectedVoucher = null;
        try
        {
            ledger = await LedgerService.GetStudentLedgerAsync(studentId);
        }
        catch (Exception ex)
        {
            ToastService.ShowError("Ledger Error", ex.Message);
        }
        finally
        {
            isLoadingLedger = false;
        }
    }

    private async Task PrintLedgerPdfAsync()
    {
        if (ledger == null) return;
        var settings = await SettingsService.GetSettingsAsync();
        byte[] pdf = PdfReportService.GenerateStudentLedgerPdf(ledger, settings);
        PdfViewer.SaveAndOpenPdf(pdf, $"StudentLedger_{ledger.Student.EntryID}_{ledger.Student.StudentName}");
    }

    private async Task PrintVoucherAsync(StudentVoucherLedgerRow v)
    {
        if (ledger == null) return;
        var settings = await SettingsService.GetSettingsAsync();
        var dto = v.ToStudentVoucherDto(ledger.Student);
        byte[] pdf = PdfReportService.GenerateFeeVouchersPdf(new List<StudentVoucherDto> { dto }, settings);
        PdfViewer.SaveAndOpenPdf(pdf, $"FeeVoucher_{ledger.Student.EntryID}_{v.FeeVoucherDT:yyyy_MM}");
    }
}
