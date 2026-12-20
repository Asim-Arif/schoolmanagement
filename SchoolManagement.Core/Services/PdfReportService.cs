using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using SchoolManagement.Core.Models;

namespace SchoolManagement.Core.Services;

public class ReceivingReportRow
{
    public DateTime DT { get; set; }
    public int StudentID { get; set; }
    public string StudentName { get; set; } = string.Empty;
    public string ClassName { get; set; } = string.Empty;
    public string Section { get; set; } = string.Empty;
    public string VanNo { get; set; } = string.Empty;
    public string FeeMonth { get; set; } = string.Empty;
    public int AmountReceived { get; set; }
    public string VoucherType { get; set; } = "Regular";
}

public interface IPdfReportService
{
    byte[] GenerateFeeVouchersPdf(List<StudentVoucherDto> vouchers, SchoolAppSettings settings);
    byte[] GenerateStatusReportPdf(string title, string subtitle, List<StudentVoucherDto> vouchers, SchoolAppSettings settings);
    byte[] GenerateReceivingReportPdf(string title, string dateRange, List<ReceivingReportRow> rows, SchoolAppSettings settings, bool showVanColumn = false);
    byte[] GenerateDailySummaryPdf(DateTime date, DashboardKpiSummary kpi, List<ExpensePurchaseModel> expenses, SchoolAppSettings settings);
    byte[] GenerateMonthWiseArrearsPdf(List<MonthWisePendingItemDto> rows, SchoolAppSettings settings);
    byte[] GenerateStudentListPdf(List<StudentModel> students, string filterSummary, SchoolAppSettings settings);
    byte[] GenerateExpenseListPdf(List<ExpensePurchaseModel> expenses, string dateRange, string typeLabel, SchoolAppSettings settings);
    byte[] GenerateExpenseSlipPdf(ExpensePurchaseModel expense, SchoolAppSettings settings);
    byte[] GenerateStudentLedgerPdf(StudentLedgerDto ledger, SchoolAppSettings settings);
}

public class PdfReportService : IPdfReportService
{
    private static readonly string[] CopyLabels =
    {
        "Campus Copy",
        "Parent's Copy",
        "Head Office Copy",
        "Bank Copy"
    };

    private static byte[]? TryLoadLogo(string fileName)
    {
        string[] candidates =
        {
            Path.Combine(AppContext.BaseDirectory, "wwwroot", "images", fileName),
            Path.Combine(AppContext.BaseDirectory, "images", fileName),
            Path.Combine(@"C:\Custom Softwares\School Management System\Logos", fileName)
        };
        foreach (var path in candidates)
        {
            if (File.Exists(path))
                return File.ReadAllBytes(path);
        }
        return null;
    }

    /// <summary>
    /// Matches legacy FeeVoucher.rpt 100%: Letter Landscape, 4 side-by-side copies
    /// (Campus Copy, Parent's Copy, Head Office Copy, Bank Copy) with Allied dual logos,
    /// crisp black grid boxes, bold Note, and bottom Advance/Payable/Balance box.
    /// </summary>
    public byte[] GenerateFeeVouchersPdf(List<StudentVoucherDto> vouchers, SchoolAppSettings settings)
    {
        byte[]? leftLogo = TryLoadLogo("LeftLogo.jpg");
        byte[]? rightLogo = TryLoadLogo("RightLogo.jpg");

        return Document.Create(container =>
        {
            foreach (var v in vouchers)
            {
                container.Page(page =>
                {
                    page.Size(PageSizes.Letter.Landscape());
                    page.Margin(12);
                    page.DefaultTextStyle(x => x.FontFamily("Calibri").FontSize(8.2f).FontColor(Colors.Black));

                    page.Content().Row(row =>
                    {
                        for (int i = 0; i < 4; i++)
                        {
                            string copyLabel = CopyLabels[i];
                            row.RelativeItem().PaddingHorizontal(4).AlignTop().Border(0.9f).BorderColor(Colors.Black).Column(col =>
                            {
                                // 1. School Title Box
                                col.Item().BorderBottom(0.75f).BorderColor(Colors.Black).PaddingVertical(3).PaddingHorizontal(3)
                                    .AlignCenter().Text(settings.SchoolName).Bold().FontSize(9.5f);

                                // 2. Dual Logos Box (LeftLogo + RightLogo)
                                if (leftLogo != null || rightLogo != null)
                                {
                                    col.Item().BorderBottom(0.75f).BorderColor(Colors.Black).PaddingVertical(3).PaddingHorizontal(6).Row(lr =>
                                    {
                                        if (leftLogo != null)
                                            lr.RelativeItem().AlignLeft().Height(44).Image(leftLogo).FitHeight();
                                        if (rightLogo != null)
                                            lr.RelativeItem().AlignRight().Height(44).Image(rightLogo).FitHeight();
                                    });
                                }

                                // 3. Bank Account Box(es)
                                if (!string.IsNullOrWhiteSpace(settings.Bank1Title))
                                {
                                    col.Item().BorderBottom(0.75f).BorderColor(Colors.Black).PaddingVertical(2).PaddingHorizontal(3)
                                        .AlignCenter().Text($"{settings.Bank1Title}\n{settings.Bank1Account}").FontSize(7.8f);
                                }
                                if (!string.IsNullOrWhiteSpace(settings.Bank2Title))
                                {
                                    col.Item().BorderBottom(0.75f).BorderColor(Colors.Black).PaddingVertical(2).PaddingHorizontal(3)
                                        .AlignCenter().Text($"{settings.Bank2Title}\n{settings.Bank2Account}").FontSize(7.8f);
                                }

                                // 4. Student Metadata Rows (each in its own crisp bordered row)
                                string feeFor = FormatFeeFor(v.FeeVoucherDT, v.NoOfMonths);
                                col.Item().BorderBottom(0.75f).BorderColor(Colors.Black).PaddingHorizontal(4).PaddingVertical(2)
                                    .Text(t => { t.Span("Name: ").Bold(); t.Span(v.StudentName); });

                                col.Item().BorderBottom(0.75f).BorderColor(Colors.Black).PaddingHorizontal(4).PaddingVertical(2)
                                    .Text(t =>
                                    {
                                        t.Span("Class: ").Bold();
                                        t.Span(string.IsNullOrWhiteSpace(v.Section) ? v.ClassName : $"{v.ClassName} ({v.Section})");
                                    });

                                col.Item().BorderBottom(0.75f).BorderColor(Colors.Black).PaddingHorizontal(4).PaddingVertical(2)
                                    .Text($"Due Date: {v.DueDT:dd-MMM-yyyy}").Bold();

                                col.Item().BorderBottom(0.75f).BorderColor(Colors.Black).PaddingHorizontal(4).PaddingVertical(2)
                                    .Text($"Fee For: {feeFor}").Bold();

                                // 5. Fee Lines Table (exact black grid, centered Amount showing 0)
                                col.Item().Table(table =>
                                {
                                    table.ColumnsDefinition(cols =>
                                    {
                                        cols.RelativeColumn(2.6f);
                                        cols.ConstantColumn(58);
                                    });

                                    table.Header(h =>
                                    {
                                        h.Cell().BorderBottom(0.75f).BorderRight(0.75f).BorderColor(Colors.Black).PaddingVertical(3).AlignCenter().Text("Description").Bold().FontSize(9f);
                                        h.Cell().BorderBottom(0.75f).BorderColor(Colors.Black).PaddingVertical(3).AlignCenter().Text("Amount").Bold().FontSize(9f);
                                    });

                                    foreach (var line in v.Lines)
                                    {
                                        bool isTotal = line.FieldType == 1;
                                        var cellDesc = table.Cell().BorderBottom(0.6f).BorderRight(0.75f).BorderColor(Colors.Black).PaddingHorizontal(4).PaddingVertical(2);
                                        var cellAmt = table.Cell().BorderBottom(0.6f).BorderColor(Colors.Black).PaddingHorizontal(4).PaddingVertical(2).AlignCenter();

                                        if (isTotal)
                                        {
                                            cellDesc.Text(line.Description).Bold().FontSize(8.2f);
                                            cellAmt.Text(line.Amount.ToString("N0")).Bold().FontSize(8.2f);
                                        }
                                        else
                                        {
                                            cellDesc.Text(line.Description).FontSize(8f);
                                            cellAmt.Text(line.Amount.ToString("N0")).FontSize(8f);
                                        }
                                    }
                                });

                                // 6. Copy Label + Admin Officer + Bold Note Section
                                col.Item().BorderBottom(0.75f).BorderColor(Colors.Black).PaddingHorizontal(5).PaddingTop(12).PaddingBottom(6).Column(fc =>
                                {
                                    fc.Item().Row(f =>
                                    {
                                        f.RelativeItem().Text(copyLabel).FontSize(8.2f);
                                        f.RelativeItem().AlignRight().Text("Admin Officer").FontSize(8.2f);
                                    });

                                    string noteText = !string.IsNullOrWhiteSpace(v.Note)
                                        ? v.Note
                                        : settings.DefaultVoucherNote;
                                    if (!string.IsNullOrWhiteSpace(noteText))
                                    {
                                        fc.Item().PaddingTop(10).Text(noteText).Bold().FontSize(7.8f);
                                    }
                                });

                                // 7. Bottom 3-Row Box: Advance Adj. | Payable | Advances Balance
                                col.Item().Table(t =>
                                {
                                    t.ColumnsDefinition(c => { c.RelativeColumn(2.6f); c.ConstantColumn(58); });

                                    t.Cell().BorderBottom(0.6f).BorderRight(0.75f).BorderColor(Colors.Black).PaddingHorizontal(4).PaddingVertical(2.5f).Text("Advance Adj.").Bold().FontSize(8f);
                                    t.Cell().BorderBottom(0.6f).BorderColor(Colors.Black).PaddingHorizontal(4).PaddingVertical(2.5f).AlignCenter().Text(v.AdvanceAdjusted > 0 ? v.AdvanceAdjusted.ToString("N0") : "").FontSize(8f);

                                    t.Cell().BorderBottom(0.6f).BorderRight(0.75f).BorderColor(Colors.Black).PaddingHorizontal(4).PaddingVertical(2.5f).Text("Payable").Bold().FontSize(8f);
                                    t.Cell().BorderBottom(0.6f).BorderColor(Colors.Black).PaddingHorizontal(4).PaddingVertical(2.5f).AlignCenter().Text(v.Payable.ToString("N0")).Bold().FontSize(8f);

                                    t.Cell().BorderRight(0.75f).BorderColor(Colors.Black).PaddingHorizontal(4).PaddingVertical(2.5f).Text("Advances Balance").Bold().FontSize(8f);
                                    t.Cell().PaddingHorizontal(4).PaddingVertical(2.5f).AlignCenter().Text(v.AdvanceBalance > 0 ? v.AdvanceBalance.ToString("N0") : "").FontSize(8f);
                                });
                            });
                        }
                    });
                });
            }
        }).GeneratePdf();
    }

    public byte[] GenerateStatusReportPdf(string title, string subtitle, List<StudentVoucherDto> vouchers, SchoolAppSettings settings)
    {
        return Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(24);
                page.DefaultTextStyle(x => x.FontFamily("Calibri").FontSize(9f));

                page.Header().Column(col =>
                {
                    col.Item().Text(settings.SchoolName).Bold().FontSize(13f);
                    col.Item().Text(title).Bold().FontSize(11f).FontColor(Colors.Blue.Darken2);
                    col.Item().Text(subtitle).FontSize(8.5f).FontColor(Colors.Grey.Darken1);
                    col.Item().PaddingVertical(4).LineHorizontal(1).LineColor(Colors.Grey.Lighten1);
                });

                page.Content().Table(table =>
                {
                    table.ColumnsDefinition(cols =>
                    {
                        cols.ConstantColumn(28);
                        cols.RelativeColumn(3);
                        cols.RelativeColumn(2);
                        cols.ConstantColumn(65);
                        cols.ConstantColumn(65);
                        cols.ConstantColumn(65);
                    });

                    table.Header(h =>
                    {
                        h.Cell().Background(Colors.Grey.Lighten3).Padding(4).Text("#").Bold();
                        h.Cell().Background(Colors.Grey.Lighten3).Padding(4).Text("Student Name").Bold();
                        h.Cell().Background(Colors.Grey.Lighten3).Padding(4).Text("Class").Bold();
                        h.Cell().Background(Colors.Grey.Lighten3).Padding(4).AlignRight().Text("Payable").Bold();
                        h.Cell().Background(Colors.Grey.Lighten3).Padding(4).AlignRight().Text("Received").Bold();
                        h.Cell().Background(Colors.Grey.Lighten3).Padding(4).AlignRight().Text("Balance").Bold();
                    });

                    int idx = 1;
                    foreach (var v in vouchers)
                    {
                        table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).Text(idx++.ToString());
                        table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).Text(v.StudentName);
                        table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).Text($"{v.ClassName} {v.Section}".Trim());
                        table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).AlignRight().Text(v.Payable.ToString("N0"));
                        table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).AlignRight().Text(v.AmountReceived.ToString("N0"));
                        table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).AlignRight().Text(v.BalanceDue.ToString("N0")).Bold();
                    }

                    // Totals row
                    table.Cell().ColumnSpan(3).Background(Colors.Grey.Lighten4).Padding(4).AlignRight().Text("TOTAL:").Bold();
                    table.Cell().Background(Colors.Grey.Lighten4).Padding(4).AlignRight().Text(vouchers.Sum(x => x.Payable).ToString("N0")).Bold();
                    table.Cell().Background(Colors.Grey.Lighten4).Padding(4).AlignRight().Text(vouchers.Sum(x => x.AmountReceived).ToString("N0")).Bold();
                    table.Cell().Background(Colors.Grey.Lighten4).Padding(4).AlignRight().Text(vouchers.Sum(x => x.BalanceDue).ToString("N0")).Bold();
                });

                page.Footer().AlignRight().Text(t =>
                {
                    t.Span($"Printed: {DateTime.Now:dd-MMM-yyyy hh:mm tt}  |  Page ");
                    t.CurrentPageNumber();
                    t.Span(" of ");
                    t.TotalPages();
                });
            });
        }).GeneratePdf();
    }

    public byte[] GenerateReceivingReportPdf(string title, string dateRange, List<ReceivingReportRow> rows, SchoolAppSettings settings, bool showVanColumn = false)
    {
        return Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(24);
                page.DefaultTextStyle(x => x.FontFamily("Calibri").FontSize(9f));

                page.Header().Column(col =>
                {
                    col.Item().Text(settings.SchoolName).Bold().FontSize(13f);
                    col.Item().Text(title).Bold().FontSize(11f).FontColor(Colors.Blue.Darken2);
                    col.Item().Text(dateRange).FontSize(8.5f).FontColor(Colors.Grey.Darken1);
                    col.Item().PaddingVertical(4).LineHorizontal(1).LineColor(Colors.Grey.Lighten1);
                });

                page.Content().Table(table =>
                {
                    table.ColumnsDefinition(cols =>
                    {
                        cols.ConstantColumn(28);
                        cols.ConstantColumn(68);
                        cols.RelativeColumn(3);
                        cols.RelativeColumn(2);
                        if (showVanColumn) cols.ConstantColumn(55);
                        cols.ConstantColumn(65);
                        cols.ConstantColumn(70);
                    });

                    table.Header(h =>
                    {
                        h.Cell().Background(Colors.Grey.Lighten3).Padding(4).Text("#").Bold();
                        h.Cell().Background(Colors.Grey.Lighten3).Padding(4).Text("Date").Bold();
                        h.Cell().Background(Colors.Grey.Lighten3).Padding(4).Text("Student").Bold();
                        h.Cell().Background(Colors.Grey.Lighten3).Padding(4).Text("Class").Bold();
                        if (showVanColumn) h.Cell().Background(Colors.Grey.Lighten3).Padding(4).Text("Van #").Bold();
                        h.Cell().Background(Colors.Grey.Lighten3).Padding(4).Text("Type").Bold();
                        h.Cell().Background(Colors.Grey.Lighten3).Padding(4).AlignRight().Text("Amount").Bold();
                    });

                    int idx = 1;
                    foreach (var r in rows)
                    {
                        table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).Text(idx++.ToString());
                        table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).Text(r.DT.ToString("dd-MMM-yy"));
                        table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).Text(r.StudentName);
                        table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).Text($"{r.ClassName} {r.Section}".Trim());
                        if (showVanColumn) table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).Text(r.VanNo);
                        table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).Text(r.VoucherType);
                        table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).AlignRight().Text(r.AmountReceived.ToString("N0"));
                    }

                    uint span = showVanColumn ? 6u : 5u;
                    table.Cell().ColumnSpan(span).Background(Colors.Grey.Lighten4).Padding(4).AlignRight().Text("TOTAL RECEIVED:").Bold();
                    table.Cell().Background(Colors.Grey.Lighten4).Padding(4).AlignRight().Text(rows.Sum(x => x.AmountReceived).ToString("N0")).Bold();
                });

                page.Footer().AlignRight().Text(t =>
                {
                    t.Span($"Printed: {DateTime.Now:dd-MMM-yyyy hh:mm tt}  |  Page ");
                    t.CurrentPageNumber();
                    t.Span(" of ");
                    t.TotalPages();
                });
            });
        }).GeneratePdf();
    }

    public byte[] GenerateDailySummaryPdf(DateTime date, DashboardKpiSummary kpi, List<ExpensePurchaseModel> expenses, SchoolAppSettings settings)
    {
        return Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(24);
                page.DefaultTextStyle(x => x.FontFamily("Calibri").FontSize(9.5f));

                page.Header().Column(col =>
                {
                    col.Item().Text(settings.SchoolName).Bold().FontSize(14f);
                    col.Item().Text($"Daily School Summary — {date:dddd, dd-MMM-yyyy}").Bold().FontSize(11f).FontColor(Colors.Blue.Darken2);
                    col.Item().PaddingVertical(4).LineHorizontal(1).LineColor(Colors.Grey.Lighten1);
                });

                page.Content().Column(col =>
                {
                    col.Item().PaddingVertical(6).Text("1. Monthly Full Fee vs. Sibling Summary (" + kpi.ActiveMonthLabel + ")").Bold();
                    col.Item().Table(t =>
                    {
                        t.ColumnsDefinition(c => { c.RelativeColumn(2); c.RelativeColumn(); c.RelativeColumn(); c.RelativeColumn(); });
                        t.Header(h =>
                        {
                            h.Cell().Background(Colors.Grey.Lighten3).Padding(4).Text("Category").Bold();
                            h.Cell().Background(Colors.Grey.Lighten3).Padding(4).AlignRight().Text("Billed").Bold();
                            h.Cell().Background(Colors.Grey.Lighten3).Padding(4).AlignRight().Text("Collected").Bold();
                            h.Cell().Background(Colors.Grey.Lighten3).Padding(4).AlignRight().Text("Pending").Bold();
                        });
                        t.Cell().Padding(4).Text($"Full Fee ({kpi.FullFeeStudentsCount} students)");
                        t.Cell().Padding(4).AlignRight().Text($"Rs. {kpi.FullFeeBilled:N0}");
                        t.Cell().Padding(4).AlignRight().Text($"Rs. {kpi.FullFeeCollected:N0}");
                        t.Cell().Padding(4).AlignRight().Text($"Rs. {kpi.FullFeePending:N0}");

                        t.Cell().Padding(4).Text($"Sibling ({kpi.SiblingStudentsCount} students)");
                        t.Cell().Padding(4).AlignRight().Text($"Rs. {kpi.SiblingBilled:N0}");
                        t.Cell().Padding(4).AlignRight().Text($"Rs. {kpi.SiblingCollected:N0}");
                        t.Cell().Padding(4).AlignRight().Text($"Rs. {kpi.SiblingPending:N0}");

                        t.Cell().Background(Colors.Grey.Lighten4).Padding(4).Text("Combined Total").Bold();
                        t.Cell().Background(Colors.Grey.Lighten4).Padding(4).AlignRight().Text($"Rs. {kpi.TotalBilled:N0}").Bold();
                        t.Cell().Background(Colors.Grey.Lighten4).Padding(4).AlignRight().Text($"Rs. {kpi.TotalCollected:N0}").Bold();
                        t.Cell().Background(Colors.Grey.Lighten4).Padding(4).AlignRight().Text($"Rs. {kpi.TotalPending:N0}").Bold();
                    });

                    col.Item().PaddingTop(14).PaddingBottom(4).Text("2. Today's Cash Desk").Bold();
                    col.Item().Text($"Fee Collected Today: Rs. {kpi.TodayFeeReceived:N0}");
                    col.Item().Text($"Daily Expenses Today: Rs. {kpi.TodayExpenses:N0}");
                    col.Item().Text($"Net Cash Today: Rs. {kpi.TodayNetCash:N0}").Bold();

                    if (expenses.Count > 0)
                    {
                        col.Item().PaddingTop(12).PaddingBottom(4).Text("3. Today's Expense Details").Bold();
                        col.Item().Table(t =>
                        {
                            t.ColumnsDefinition(c => { c.RelativeColumn(2); c.RelativeColumn(2); c.ConstantColumn(80); });
                            t.Header(h =>
                            {
                                h.Cell().Background(Colors.Grey.Lighten3).Padding(4).Text("Particulars").Bold();
                                h.Cell().Background(Colors.Grey.Lighten3).Padding(4).Text("Purchased From / By").Bold();
                                h.Cell().Background(Colors.Grey.Lighten3).Padding(4).AlignRight().Text("Amount").Bold();
                            });
                            foreach (var e in expenses)
                            {
                                t.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).Text(e.Particulars ?? "");
                                t.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).Text($"{e.Purchased_From} ({e.Purchaser})");
                                t.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).AlignRight().Text(e.Amount.ToString("N0"));
                            }
                        });
                    }
                });
            });
        }).GeneratePdf();
    }

    private static string FormatFeeFor(DateTime dt, int noOfMonths)
    {
        if (noOfMonths == 2)
            return $"{dt:MMM},{dt.AddMonths(1):MMM}";
        if (noOfMonths > 2)
            return $"{dt:MMM}-{dt.AddMonths(noOfMonths - 1):MMM-yy}";
        return dt.ToString("MMM-yy");
    }

    public byte[] GenerateMonthWiseArrearsPdf(List<MonthWisePendingItemDto> rows, SchoolAppSettings settings)
    {
        return Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(24);
                page.DefaultTextStyle(x => x.FontFamily("Calibri").FontSize(9f));

                page.Header().Column(col =>
                {
                    col.Item().Text(settings.SchoolName).Bold().FontSize(13f);
                    col.Item().Text("Month-wise Pending Fee Arrears (FIFO Breakdown)").Bold().FontSize(11f).FontColor(Colors.Red.Darken2);
                    col.Item().Text($"As of {DateTime.Now:dd-MMM-yyyy} | Students with Arrears: {rows.Select(r => r.StudentID).Distinct().Count()} | Total Pending: Rs. {rows.Sum(r => r.RemainingPending):N0}")
                        .FontSize(8.5f).FontColor(Colors.Grey.Darken1);
                    col.Item().PaddingVertical(4).LineHorizontal(1).LineColor(Colors.Grey.Lighten1);
                });

                page.Content().Table(table =>
                {
                    table.ColumnsDefinition(cols =>
                    {
                        cols.RelativeColumn(3);
                        cols.RelativeColumn(2);
                        cols.ConstantColumn(75);
                        cols.ConstantColumn(65);
                        cols.ConstantColumn(65);
                        cols.ConstantColumn(70);
                    });

                    table.Header(h =>
                    {
                        h.Cell().Background(Colors.Grey.Lighten3).Padding(4).Text("Student").Bold();
                        h.Cell().Background(Colors.Grey.Lighten3).Padding(4).Text("Class").Bold();
                        h.Cell().Background(Colors.Grey.Lighten3).Padding(4).Text("Pending Month").Bold();
                        h.Cell().Background(Colors.Grey.Lighten3).Padding(4).AlignRight().Text("Month Fee").Bold();
                        h.Cell().Background(Colors.Grey.Lighten3).Padding(4).AlignRight().Text("Paid (FIFO)").Bold();
                        h.Cell().Background(Colors.Grey.Lighten3).Padding(4).AlignRight().Text("Pending Due").Bold();
                    });

                    foreach (var grp in rows.GroupBy(r => r.StudentID))
                    {
                        bool first = true;
                        foreach (var r in grp)
                        {
                            table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).Text(first ? $"{r.StudentName} (#{r.StudentID})" : "");
                            table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).Text(first ? $"{r.ClassName} {r.Section}".Trim() : "");
                            table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).Text(r.MonthLabel);
                            table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).AlignRight().Text(r.OwnMonthCharges.ToString("N0"));
                            table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).AlignRight().Text((r.DirectPaid + r.FifoPaid).ToString("N0"));
                            table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).AlignRight().Text(r.RemainingPending.ToString("N0")).Bold();
                            first = false;
                        }
                        if (grp.Count() > 1)
                        {
                            table.Cell().ColumnSpan(5).Background(Colors.Grey.Lighten4).Padding(3).AlignRight().Text($"Student Pending Total ({grp.Count()} months):").Bold().FontSize(8.2f);
                            table.Cell().Background(Colors.Grey.Lighten4).Padding(3).AlignRight().Text($"Rs. {grp.Sum(x => x.RemainingPending):N0}").Bold().FontSize(8.2f);
                        }
                    }

                    table.Cell().ColumnSpan(5).Background(Colors.Red.Lighten4).Padding(4).AlignRight().Text("GRAND TOTAL PENDING:").Bold();
                    table.Cell().Background(Colors.Red.Lighten4).Padding(4).AlignRight().Text($"Rs. {rows.Sum(x => x.RemainingPending):N0}").Bold();
                });

                page.Footer().AlignRight().Text(t =>
                {
                    t.Span($"Printed: {DateTime.Now:dd-MMM-yyyy hh:mm tt}  |  Page ");
                    t.CurrentPageNumber();
                    t.Span(" of ");
                    t.TotalPages();
                });
            });
        }).GeneratePdf();
    }

    public byte[] GenerateStudentListPdf(List<StudentModel> students, string filterSummary, SchoolAppSettings settings)
    {
        return Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4.Landscape());
                page.Margin(20);
                page.DefaultTextStyle(x => x.FontFamily("Calibri").FontSize(8.5f));

                page.Header().Column(col =>
                {
                    col.Item().Text(settings.SchoolName).Bold().FontSize(13f);
                    col.Item().Text("Student List").Bold().FontSize(11f).FontColor(Colors.Blue.Darken2);
                    col.Item().Text($"{filterSummary}  |  Total: {students.Count} (Full Fee: {students.Count(s => !s.Sibling)}, Sibling: {students.Count(s => s.Sibling)})")
                        .FontSize(8.2f).FontColor(Colors.Grey.Darken1);
                    col.Item().PaddingVertical(4).LineHorizontal(1).LineColor(Colors.Grey.Lighten1);
                });

                page.Content().Table(table =>
                {
                    table.ColumnsDefinition(cols =>
                    {
                        cols.ConstantColumn(34);
                        cols.RelativeColumn(2.2f);
                        cols.RelativeColumn(2f);
                        cols.RelativeColumn(1.5f);
                        cols.RelativeColumn(1.4f);
                        cols.RelativeColumn(1.3f);
                        cols.ConstantColumn(55);
                        cols.ConstantColumn(50);
                        cols.ConstantColumn(52);
                    });

                    table.Header(h =>
                    {
                        h.Cell().Background(Colors.Grey.Lighten3).Padding(3).Text("ID").Bold();
                        h.Cell().Background(Colors.Grey.Lighten3).Padding(3).Text("Student Name").Bold();
                        h.Cell().Background(Colors.Grey.Lighten3).Padding(3).Text("Father Name").Bold();
                        h.Cell().Background(Colors.Grey.Lighten3).Padding(3).Text("Father CNIC").Bold();
                        h.Cell().Background(Colors.Grey.Lighten3).Padding(3).Text("Class / Sec").Bold();
                        h.Cell().Background(Colors.Grey.Lighten3).Padding(3).Text("Phone").Bold();
                        h.Cell().Background(Colors.Grey.Lighten3).Padding(3).AlignRight().Text("Tuition").Bold();
                        h.Cell().Background(Colors.Grey.Lighten3).Padding(3).AlignRight().Text("Van").Bold();
                        h.Cell().Background(Colors.Grey.Lighten3).Padding(3).AlignCenter().Text("Type").Bold();
                    });

                    foreach (var s in students)
                    {
                        table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).Text(s.EntryID.ToString());
                        table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).Text(s.StudentName).Bold();
                        table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).Text(s.FatherName ?? "");
                        table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).Text(s.FatherCNIC ?? "");
                        table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).Text($"{s.ClassName} {s.Section}".Trim());
                        table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).Text(s.CellPhoneNo ?? "");
                        table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).AlignRight().Text(s.MonthlyTutionFee.ToString("N0"));
                        table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).AlignRight().Text(s.VanCharges > 0 ? s.VanCharges.ToString("N0") : "-");
                        table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).AlignCenter().Text(s.Sibling ? "Sibling" : "Full Fee");
                    }

                    table.Cell().ColumnSpan(6).Background(Colors.Grey.Lighten4).Padding(4).AlignRight().Text("TOTAL MONTHLY BILLING:").Bold();
                    table.Cell().Background(Colors.Grey.Lighten4).Padding(4).AlignRight().Text(students.Sum(x => x.MonthlyTutionFee).ToString("N0")).Bold();
                    table.Cell().Background(Colors.Grey.Lighten4).Padding(4).AlignRight().Text(students.Sum(x => x.VanCharges).ToString("N0")).Bold();
                    table.Cell().Background(Colors.Grey.Lighten4).Padding(4).Text("");
                });

                page.Footer().AlignRight().Text(t =>
                {
                    t.Span($"Printed: {DateTime.Now:dd-MMM-yyyy hh:mm tt}  |  Page ");
                    t.CurrentPageNumber();
                    t.Span(" of ");
                    t.TotalPages();
                });
            });
        }).GeneratePdf();
    }

    public byte[] GenerateExpenseListPdf(List<ExpensePurchaseModel> expenses, string dateRange, string typeLabel, SchoolAppSettings settings)
    {
        return Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(24);
                page.DefaultTextStyle(x => x.FontFamily("Calibri").FontSize(9f));

                page.Header().Column(col =>
                {
                    col.Item().Text(settings.SchoolName).Bold().FontSize(13f);
                    col.Item().Text($"Daily Expenses & Purchases Report ({typeLabel})").Bold().FontSize(11f).FontColor(Colors.Blue.Darken2);
                    col.Item().Text($"Period: {dateRange}  |  Entries: {expenses.Count}").FontSize(8.5f).FontColor(Colors.Grey.Darken1);
                    col.Item().PaddingVertical(4).LineHorizontal(1).LineColor(Colors.Grey.Lighten1);
                });

                page.Content().Table(table =>
                {
                    table.ColumnsDefinition(cols =>
                    {
                        cols.ConstantColumn(24);
                        cols.ConstantColumn(62);
                        cols.ConstantColumn(52);
                        cols.RelativeColumn(2.4f);
                        cols.RelativeColumn(1.5f);
                        cols.RelativeColumn(1.2f);
                        cols.ConstantColumn(65);
                    });

                    table.Header(h =>
                    {
                        h.Cell().Background(Colors.Grey.Lighten3).Padding(3).Text("#").Bold();
                        h.Cell().Background(Colors.Grey.Lighten3).Padding(3).Text("Date").Bold();
                        h.Cell().Background(Colors.Grey.Lighten3).Padding(3).Text("Type").Bold();
                        h.Cell().Background(Colors.Grey.Lighten3).Padding(3).Text("Particulars / Remarks").Bold();
                        h.Cell().Background(Colors.Grey.Lighten3).Padding(3).Text("From").Bold();
                        h.Cell().Background(Colors.Grey.Lighten3).Padding(3).Text("Purchaser").Bold();
                        h.Cell().Background(Colors.Grey.Lighten3).Padding(3).AlignRight().Text("Amount").Bold();
                    });

                    int idx = 1;
                    foreach (var e in expenses)
                    {
                        table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).Text(idx++.ToString());
                        table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).Text(e.DT.ToString("dd-MMM-yy"));
                        table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).Text(e.Type == 1 ? "Expense" : "Purchase");
                        table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).Text(
                            string.IsNullOrWhiteSpace(e.Remarks) ? (e.Particulars ?? "") : $"{e.Particulars} ({e.Remarks})");
                        table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).Text(e.Purchased_From ?? "");
                        table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).Text(e.Purchaser ?? "");
                        table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).AlignRight().Text(e.Amount.ToString("N0"));
                    }

                    long purchasesTotal = expenses.Where(x => x.Type == 0).Sum(x => (long)x.Amount);
                    long expensesTotal = expenses.Where(x => x.Type == 1).Sum(x => (long)x.Amount);

                    table.Cell().ColumnSpan(6).Background(Colors.Grey.Lighten4).Padding(3).AlignRight().Text("Total Purchases:").FontSize(8.5f);
                    table.Cell().Background(Colors.Grey.Lighten4).Padding(3).AlignRight().Text($"Rs. {purchasesTotal:N0}").FontSize(8.5f);

                    table.Cell().ColumnSpan(6).Background(Colors.Grey.Lighten4).Padding(3).AlignRight().Text("Total Expenses:").FontSize(8.5f);
                    table.Cell().Background(Colors.Grey.Lighten4).Padding(3).AlignRight().Text($"Rs. {expensesTotal:N0}").FontSize(8.5f);

                    table.Cell().ColumnSpan(6).Background(Colors.Grey.Lighten3).Padding(4).AlignRight().Text("GRAND TOTAL:").Bold();
                    table.Cell().Background(Colors.Grey.Lighten3).Padding(4).AlignRight().Text($"Rs. {(purchasesTotal + expensesTotal):N0}").Bold();
                });

                page.Footer().AlignRight().Text(t =>
                {
                    t.Span($"Printed: {DateTime.Now:dd-MMM-yyyy hh:mm tt}  |  Page ");
                    t.CurrentPageNumber();
                    t.Span(" of ");
                    t.TotalPages();
                });
            });
        }).GeneratePdf();
    }

    public byte[] GenerateExpenseSlipPdf(ExpensePurchaseModel e, SchoolAppSettings settings)
    {
        return Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A5.Landscape());
                page.Margin(24);
                page.DefaultTextStyle(x => x.FontFamily("Calibri").FontSize(10f));

                page.Content().Border(1).BorderColor(Colors.Grey.Darken1).Padding(16).Decoration(dec =>
                {
                    dec.Content().Column(col =>
                    {
                        col.Item().AlignCenter().Text(settings.SchoolName).Bold().FontSize(14f);
                        col.Item().AlignCenter().Text(e.Type == 1 ? "DAILY EXPENSE VOUCHER" : "DAILY PURCHASE SLIP")
                            .Bold().FontSize(11f).FontColor(Colors.Blue.Darken2);
                        col.Item().PaddingVertical(6).LineHorizontal(1).LineColor(Colors.Grey.Lighten1);

                        col.Item().Row(r =>
                        {
                            r.RelativeItem().Text(t => { t.Span("Voucher #: ").Bold(); t.Span(e.EntryID.ToString()); });
                            r.RelativeItem().AlignRight().Text(t => { t.Span("Date: ").Bold(); t.Span(e.DT.ToString("dd-MMM-yyyy")); });
                        });

                        col.Item().PaddingTop(10).Table(t =>
                        {
                            t.ColumnsDefinition(c => { c.ConstantColumn(120); c.RelativeColumn(); });
                            void AddRow(string label, string value, bool boldVal = false)
                            {
                                t.Cell().Border(0.5f).BorderColor(Colors.Grey.Lighten1).Background(Colors.Grey.Lighten4).Padding(5).Text(label).Bold();
                                var cell = t.Cell().Border(0.5f).BorderColor(Colors.Grey.Lighten1).Padding(5);
                                if (boldVal) cell.Text(value).Bold().FontSize(11f);
                                else cell.Text(value);
                            }

                            AddRow("Particulars", e.Particulars ?? "");
                            AddRow("Purchased From", e.Purchased_From ?? "-");
                            AddRow("Purchaser / Paid To", e.Purchaser ?? "-");
                            AddRow("Remarks", string.IsNullOrWhiteSpace(e.Remarks) ? "-" : e.Remarks);
                            AddRow("Amount", $"Rs. {e.Amount:N0}", boldVal: true);
                        });
                    });

                    dec.After().PaddingTop(24).Row(sig =>
                    {
                        sig.RelativeItem().AlignCenter().Column(c =>
                        {
                            c.Item().LineHorizontal(0.75f);
                            c.Item().PaddingTop(3).Text("Purchaser / Receiver").FontSize(8.5f);
                        });
                        sig.ConstantItem(25);
                        sig.RelativeItem().AlignCenter().Column(c =>
                        {
                            c.Item().LineHorizontal(0.75f);
                            c.Item().PaddingTop(3).Text("Accountant / Admin").FontSize(8.5f);
                        });
                        sig.ConstantItem(25);
                        sig.RelativeItem().AlignCenter().Column(c =>
                        {
                            c.Item().LineHorizontal(0.75f);
                            c.Item().PaddingTop(3).Text("Principal Approval").FontSize(8.5f);
                        });
                    });
                });
            });
        }).GeneratePdf();
    }

    public byte[] GenerateStudentLedgerPdf(StudentLedgerDto ledger, SchoolAppSettings settings)
    {
        var s = ledger.Student;
        return Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(24);
                page.DefaultTextStyle(x => x.FontFamily("Calibri").FontSize(9.2f));

                page.Header().Column(col =>
                {
                    col.Item().Row(r =>
                    {
                        r.RelativeItem().Column(c =>
                        {
                            c.Item().Text(settings.SchoolName).Bold().FontSize(14f);
                            c.Item().Text("STUDENT FEE LEDGER STATEMENT").Bold().FontSize(10.5f).FontColor(Colors.Blue.Darken2);
                        });
                        r.ConstantItem(140).AlignRight().Column(c =>
                        {
                            c.Item().Text($"Printed: {DateTime.Now:dd-MMM-yyyy}").FontSize(8.5f).FontColor(Colors.Grey.Darken1);
                            c.Item().Text($"Student ID: #{s.EntryID}").Bold().FontSize(9.5f);
                        });
                    });

                    col.Item().PaddingTop(6).Border(0.75f).BorderColor(Colors.Grey.Lighten1).Background(Colors.Grey.Lighten4).Padding(6).Row(r =>
                    {
                        r.RelativeItem().Column(c =>
                        {
                            c.Item().Text(t => { t.Span("Student: ").Bold(); t.Span(s.StudentName); });
                            c.Item().Text(t => { t.Span("Father: ").Bold(); t.Span(s.FatherName ?? "-"); });
                            c.Item().Text(t => { t.Span("Class: ").Bold(); t.Span($"{s.ClassName} ({s.Section}) | Phone: {s.CellPhoneNo ?? "-"}"); });
                        });
                        r.ConstantItem(200).AlignRight().Column(c =>
                        {
                            c.Item().Text(t => { t.Span("Total Billed: ").Bold(); t.Span($"Rs. {ledger.TotalOwnChargesBilled:N0}"); });
                            c.Item().Text(t => { t.Span("Total Received: ").Bold(); t.Span($"Rs. {ledger.TotalReceivedAll:N0}").FontColor(Colors.Green.Darken2); });
                            c.Item().Text(t => { t.Span("Current Balance Due: ").Bold(); t.Span($"Rs. {ledger.CurrentBalanceDue:N0}").Bold().FontColor(ledger.CurrentBalanceDue > 0 ? Colors.Red.Darken2 : Colors.Green.Darken2); });
                        });
                    });
                });

                page.Content().PaddingTop(10).Table(t =>
                {
                    t.ColumnsDefinition(c =>
                    {
                        c.ConstantColumn(68);
                        c.ConstantColumn(58);
                        c.ConstantColumn(62);
                        c.RelativeColumn();
                        c.ConstantColumn(68);
                        c.ConstantColumn(68);
                        c.ConstantColumn(74);
                    });

                    t.Header(h =>
                    {
                        void Hdr(string txt, bool right = false)
                        {
                            var cell = h.Cell().Background(Colors.Blue.Darken2).Padding(4);
                            if (right) cell.AlignRight().Text(txt).Bold().FontColor(Colors.White).FontSize(8.5f);
                            else cell.Text(txt).Bold().FontColor(Colors.White).FontSize(8.5f);
                        }
                        Hdr("Date");
                        Hdr("Type");
                        Hdr("Ref #");
                        Hdr("Description");
                        Hdr("Billed (Dr)", true);
                        Hdr("Received (Cr)", true);
                        Hdr("Balance", true);
                    });

                    foreach (var row in ledger.Statement)
                    {
                        var bg = row.EntryType == "Payment" || row.EntryType == "Advance" ? Colors.Green.Lighten5 : Colors.White;
                        t.Cell().Background(bg).BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4).Text(row.Date.ToString("dd-MMM-yyyy"));
                        t.Cell().Background(bg).BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4).Text(row.EntryType).Bold();
                        t.Cell().Background(bg).BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4).Text(row.Reference);
                        t.Cell().Background(bg).BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4).Text(row.Description);
                        t.Cell().Background(bg).BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4).AlignRight().Text(row.Debit > 0 ? row.Debit.ToString("N0") : "-");
                        t.Cell().Background(bg).BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4).AlignRight().Text(row.Credit > 0 ? row.Credit.ToString("N0") : "-").FontColor(Colors.Green.Darken2);
                        t.Cell().Background(bg).BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4).AlignRight().Text(row.RunningBalance.ToString("N0")).Bold();
                    }
                });

                page.Footer().AlignCenter().Text(x =>
                {
                    x.Span("Page ");
                    x.CurrentPageNumber();
                    x.Span(" of ");
                    x.TotalPages();
                });
            });
        }).GeneratePdf();
    }
}
