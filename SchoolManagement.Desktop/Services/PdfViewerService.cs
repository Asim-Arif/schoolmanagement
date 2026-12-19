using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Windows;

namespace SchoolManagement.Desktop.Services;

public class PdfViewerService
{
    public string SavePdfOnly(byte[] pdfBytes, string filePrefix)
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "SchoolManagement_PDFs");
        Directory.CreateDirectory(tempDir);
        string safePrefix = string.Concat(filePrefix.Where(c => char.IsLetterOrDigit(c) || c == '_' || c == '-'));
        string filePath = Path.Combine(tempDir, $"{safePrefix}_{DateTime.Now:yyyyMMdd_HHmmss}.pdf");
        File.WriteAllBytes(filePath, pdfBytes);
        return filePath;
    }

    public string SaveAndOpenPdf(byte[] pdfBytes, string filePrefix)
    {
        string filePath = SavePdfOnly(pdfBytes, filePrefix);
        Process.Start(new ProcessStartInfo
        {
            FileName = filePath,
            UseShellExecute = true
        });
        return filePath;
    }

    public void OpenWhatsAppWeb(string phoneNumber, string message)
    {
        string digits = new string((phoneNumber ?? string.Empty).Where(char.IsDigit).ToArray());
        if (digits.StartsWith("0") && digits.Length == 11)
            digits = "92" + digits.Substring(1);

        string url = $"https://wa.me/{digits}?text={Uri.EscapeDataString(message)}";
        Process.Start(new ProcessStartInfo
        {
            FileName = url,
            UseShellExecute = true
        });
    }

    public void CopyFileToClipboardAndOpenWhatsApp(string filePath, string phoneNumber, string message)
    {
        System.Windows.Application.Current.Dispatcher.Invoke(() =>
        {
            var files = new StringCollection { filePath };
            System.Windows.Clipboard.SetFileDropList(files);
        });

        OpenWhatsAppWeb(phoneNumber, message);
    }
}
