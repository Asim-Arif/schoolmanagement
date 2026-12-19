using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using SchoolManagement.Core.Models;
using SchoolManagement.Core.Services;
using SchoolManagement.Desktop.Services;

namespace SchoolManagement.Desktop.Pages;

public partial class Students : ComponentBase
{
    [Inject] private IStudentService StudentService { get; set; } = null!;
    [Inject] private IClassService ClassService { get; set; } = null!;
    [Inject] private IAuthService AuthService { get; set; } = null!;
    [Inject] private ISettingsService SettingsService { get; set; } = null!;
    [Inject] private IReportQueryService ReportQueryService { get; set; } = null!;
    [Inject] private IPdfReportService PdfReportService { get; set; } = null!;
    [Inject] private PdfViewerService PdfViewer { get; set; } = null!;
    [Inject] private ToastService ToastService { get; set; } = null!;

    private List<ClassModel> classes = new();
    private List<string> sections = new();
    private List<StudentModel> students = new();
    private List<InActiveReasonModel> inactiveReasons = new();

    private StudentFilter filter = new();
    private int selectedClassId;
    private bool isLoading = true;
    private bool isSaving;

    // Student Add/Edit Modal
    private bool showStudentModal;
    private string studentTab = "Basic";
    private StudentModel editingStudent = new();

    // Activate / Deactivate Modal
    private bool showInactiveModal;
    private StudentModel? targetStudent;
    private DateTime inactiveDate = DateTime.Today;
    private int inactiveReasonId;
    private string inactiveRemarks = string.Empty;

    // Admission Voucher Modal
    private bool showAdmissionModal;
    private DateTime admissionVoucherDate = DateTime.Today;
    private DateTime admissionDueDate = DateTime.Today.AddDays(10);
    private List<AdmissionVoucherLineModel> admissionLines = new();

    protected override async Task OnInitializedAsync()
    {
        try
        {
            classes = await ClassService.GetClassesAsync();
            sections = await StudentService.GetSectionsAsync();
            inactiveReasons = await StudentService.GetInActiveReasonsAsync();
            await LoadStudentsAsync();
        }
        catch (Exception ex)
        {
            ToastService.ShowError("Init Error", ex.Message);
            isLoading = false;
        }
    }

    private async Task OnClassFilterChangedAsync()
    {
        filter.ClassID = selectedClassId > 0 ? selectedClassId : null;
        filter.Section = string.Empty;
        sections = await StudentService.GetSectionsAsync(filter.ClassID);
        await LoadStudentsAsync();
    }

    private async Task OnSearchKeyDown(KeyboardEventArgs e)
    {
        if (e.Key == "Enter")
            await LoadStudentsAsync();
    }

    private async Task LoadStudentsAsync()
    {
        isLoading = true;
        try
        {
            students = await StudentService.GetStudentsAsync(filter);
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

    private async Task OpenStudentModal(int? studentId)
    {
        studentTab = "Basic";
        if (studentId.HasValue)
        {
            var existing = await StudentService.GetByIdAsync(studentId.Value);
            if (existing == null)
            {
                ToastService.ShowWarning("Not Found", "Student record not found.");
                return;
            }
            editingStudent = existing;
        }
        else
        {
            editingStudent = new StudentModel
            {
                Active = true,
                Gender = "Male",
                Section = "A",
                DTAdmission = DateTime.Today,
                ClassID = selectedClassId > 0 ? selectedClassId : (classes.FirstOrDefault()?.EntryID ?? 0)
            };
        }
        showStudentModal = true;
    }

    private async Task SaveStudentAsync()
    {
        if (isSaving) return;
        if (string.IsNullOrWhiteSpace(editingStudent.StudentName))
        {
            ToastService.ShowWarning("Validation", "Student Name is required.");
            return;
        }
        if (editingStudent.ClassID <= 0)
        {
            ToastService.ShowWarning("Validation", "Please select a Class.");
            return;
        }

        isSaving = true;
        try
        {
            await StudentService.SaveStudentAsync(editingStudent);
            ToastService.ShowSuccess("Saved", $"Student '{editingStudent.StudentName}' saved successfully.");
            showStudentModal = false;
            await LoadStudentsAsync();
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

    private void OpenToggleActiveModal(StudentModel student)
    {
        targetStudent = student;
        inactiveDate = DateTime.Today;
        inactiveReasonId = inactiveReasons.FirstOrDefault()?.EntryID ?? 0;
        inactiveRemarks = string.Empty;
        showInactiveModal = true;
    }

    private async Task ConfirmToggleActiveAsync()
    {
        if (isSaving || targetStudent == null) return;
        if (targetStudent.Active && string.IsNullOrWhiteSpace(inactiveRemarks))
        {
            ToastService.ShowWarning("Validation", "Please enter discontinuation remarks.");
            return;
        }

        isSaving = true;
        try
        {
            bool newActive = !targetStudent.Active;
            await StudentService.SetStudentActiveStateAsync(
                targetStudent.EntryID,
                newActive,
                inactiveDate,
                inactiveRemarks.Trim(),
                inactiveReasonId,
                AuthService.CurrentUser.UserName);

            ToastService.ShowSuccess("Updated", $"Student '{targetStudent.StudentName}' marked {(newActive ? "Active" : "Inactive")}.");
            showInactiveModal = false;
            await LoadStudentsAsync();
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

    private async Task OpenAdmissionVoucherModal(StudentModel student)
    {
        targetStudent = student;
        try
        {
            var data = await StudentService.GetAdmissionVoucherAsync(student.EntryID);
            admissionVoucherDate = data.VoucherDate;
            admissionDueDate = data.DueDate;
            admissionLines = data.Lines;
            showAdmissionModal = true;
        }
        catch (Exception ex)
        {
            ToastService.ShowError("Error", ex.Message);
        }
    }

    private void OnAdmissionAmountChanged(AdmissionVoucherLineModel line, ChangeEventArgs e)
    {
        line.Amount = int.TryParse(e.Value?.ToString(), out var val) ? val : 0;
        SchoolManagement.Core.Services.StudentService.RecalculateAdmissionTotals(admissionLines);
    }

    private async Task SaveAdmissionVoucherAsync(bool printAfterSave)
    {
        if (isSaving || targetStudent == null) return;
        isSaving = true;
        try
        {
            await StudentService.SaveAdmissionVoucherAsync(targetStudent.EntryID, admissionVoucherDate, admissionDueDate, admissionLines);
            ToastService.ShowSuccess("Saved", $"Admission Fee Voucher saved for {targetStudent.StudentName}.");

            if (printAfterSave)
            {
                var settings = await SettingsService.GetSettingsAsync();
                var dto = new StudentVoucherDto
                {
                    StudentID = targetStudent.EntryID,
                    StudentName = targetStudent.StudentName,
                    ClassName = targetStudent.ClassName ?? string.Empty,
                    Section = targetStudent.Section ?? string.Empty,
                    FeeVoucherDT = admissionVoucherDate,
                    DueDT = admissionDueDate,
                    NoOfMonths = 1,
                    Note = "Admission Fee Voucher",
                    TotalAmount = admissionLines.FirstOrDefault(l => l.FV_T_RefID == 13)?.Amount ?? 0,
                    Lines = admissionLines.Select(l => new VoucherLineDto
                    {
                        FV_T_RefID = l.FV_T_RefID,
                        Description = l.Description,
                        FieldType = l.FieldType,
                        Amount = l.Amount
                    }).ToList()
                };
                var pdf = PdfReportService.GenerateFeeVouchersPdf(new List<StudentVoucherDto> { dto }, settings);
                PdfViewer.SaveAndOpenPdf(pdf, $"AdmissionVoucher_{targetStudent.EntryID}");
            }

            showAdmissionModal = false;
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

    private async Task PrintStudentListAsync()
    {
        if (students.Count == 0) return;
        var settings = await SettingsService.GetSettingsAsync();
        string clsName = selectedClassId > 0
            ? (classes.FirstOrDefault(c => c.EntryID == selectedClassId)?.ClassName ?? "Selected Class")
            : "All Classes";
        string summary = $"Class: {clsName} | Section: {(string.IsNullOrWhiteSpace(filter.Section) ? "All" : filter.Section)} | Category: {filter.SiblingMode}";
        var pdf = PdfReportService.GenerateStudentListPdf(students, summary, settings);
        PdfViewer.SaveAndOpenPdf(pdf, "StudentList");
    }

    private async Task PrintStudentReceivingHistoryAsync(StudentModel student)
    {
        var rows = await ReportQueryService.GetStudentFeeReceivingDetailAsync(student.EntryID);
        if (rows.Count == 0)
        {
            ToastService.ShowInfo("No Receipts", $"No fee receiving records found for {student.StudentName}.");
            return;
        }
        var settings = await SettingsService.GetSettingsAsync();
        var pdf = PdfReportService.GenerateReceivingReportPdf(
            $"Fee Receiving Detail — {student.StudentName} (#{student.EntryID})",
            $"Class: {student.ClassName} {student.Section} | All Receipts ({rows.Count})",
            rows,
            settings);
        PdfViewer.SaveAndOpenPdf(pdf, $"FeeReceiving_{student.EntryID}");
    }
}
