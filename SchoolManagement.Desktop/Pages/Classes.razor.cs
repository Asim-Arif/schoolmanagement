using Microsoft.AspNetCore.Components;
using SchoolManagement.Core.Models;
using SchoolManagement.Core.Services;
using SchoolManagement.Desktop.Services;

namespace SchoolManagement.Desktop.Pages;

public partial class Classes : ComponentBase
{
    [Inject] private IClassService ClassService { get; set; } = null!;
    [Inject] private ToastService ToastService { get; set; } = null!;

    private List<ClassModel> classes = new();
    private bool isLoading = true;
    private bool showModal;
    private bool isSaving;
    private ClassModel editing = new();

    protected override async Task OnInitializedAsync()
    {
        await LoadClassesAsync();
    }

    private async Task LoadClassesAsync()
    {
        isLoading = true;
        try
        {
            classes = await ClassService.GetClassesAsync();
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

    private void OpenModal(ClassModel? cls)
    {
        editing = cls == null
            ? new ClassModel()
            : new ClassModel
            {
                EntryID = cls.EntryID,
                ClassName = cls.ClassName,
                ClassID = cls.ClassID,
                ClassNo = cls.ClassNo,
                ClassDescription = cls.ClassDescription,
                Color = cls.Color
            };
        showModal = true;
    }

    private void CloseModal() => showModal = false;

    private async Task SaveAsync()
    {
        if (isSaving) return;
        if (string.IsNullOrWhiteSpace(editing.ClassName))
        {
            ToastService.ShowWarning("Validation", "Class Name is required.");
            return;
        }

        isSaving = true;
        try
        {
            await ClassService.SaveClassAsync(editing);
            ToastService.ShowSuccess("Saved", $"Class '{editing.ClassName}' saved successfully.");
            showModal = false;
            await LoadClassesAsync();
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
