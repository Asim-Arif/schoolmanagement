namespace SchoolManagement.Desktop.Services;

public record ToastMessage(Guid Id, string Severity, string Title, string Detail);

public class ToastService
{
    private readonly List<ToastMessage> _messages = new();
    public IReadOnlyList<ToastMessage> Messages => _messages;
    public event Action? OnChange;

    public void ShowSuccess(string title, string detail) => Show("success", title, detail);
    public void ShowError(string title, string detail) => Show("danger", title, detail, 6000);
    public void ShowWarning(string title, string detail) => Show("warning", title, detail, 5000);
    public void ShowInfo(string title, string detail) => Show("info", title, detail);

    private void Show(string severity, string title, string detail, int durationMs = 3800)
    {
        var msg = new ToastMessage(Guid.NewGuid(), severity, title, detail);
        lock (_messages)
        {
            _messages.Add(msg);
        }
        OnChange?.Invoke();

        _ = Task.Run(async () =>
        {
            await Task.Delay(durationMs);
            Dismiss(msg.Id);
        });
    }

    public void Dismiss(Guid id)
    {
        bool removed;
        lock (_messages)
        {
            removed = _messages.RemoveAll(m => m.Id == id) > 0;
        }
        if (removed)
            OnChange?.Invoke();
    }
}
