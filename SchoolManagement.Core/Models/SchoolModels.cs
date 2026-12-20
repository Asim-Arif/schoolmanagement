namespace SchoolManagement.Core.Models;

public class UserSession
{
    public string UserName { get; set; } = string.Empty;
    public bool IsAuthenticated { get; set; }
}

public class SchoolAppSettings
{
    public string SchoolName { get; set; } = "Allied Schools, Pirmahal Campus";
    public string SchoolAddress { get; set; } = "Pirmahal";
    public string SchoolPhone { get; set; } = string.Empty;
    public string Bank1Title { get; set; } = "Askari Bank Ltd. Pirmahal";
    public string Bank1Account { get; set; } = "A/C # 1600100002770";
    public string Bank2Title { get; set; } = "Habib Bank Ltd. Pirmahal";
    public string Bank2Account { get; set; } = "A/C # 0174900674703";
    public int DefaultLateFine { get; set; } = 600;
    public int DefaultDueDay { get; set; } = 10;
    public string DefaultVoucherNote { get; set; } = string.Empty;
    public string WhatsAppApiUrl { get; set; } = "http://127.0.0.1:3001";
    public bool WhatsAppEnabled { get; set; }
    public string SmtpHost { get; set; } = string.Empty;
    public int SmtpPort { get; set; } = 587;
    public bool SmtpUseSsl { get; set; } = true;
    public string SmtpUsername { get; set; } = string.Empty;
    public string SmtpPassword { get; set; } = string.Empty;
    public string SmtpFromEmail { get; set; } = string.Empty;
    public string SmtpFromName { get; set; } = "Allied Schools, Pirmahal Campus";
    public bool EmailEnabled { get; set; }
    public bool MinimizeToTray { get; set; } = true;
}

public class DashboardKpiSummary
{
    public int ActiveYear { get; set; }
    public int ActiveMonth { get; set; }
    public string ActiveMonthLabel { get; set; } = string.Empty;
    public bool IsMonthlyTemplateFinalized { get; set; }

    // Student Counts (Full Fee vs Sibling)
    public int TotalActiveStudents { get; set; }
    public int FullFeeStudentsCount { get; set; }
    public int SiblingStudentsCount { get; set; }
    public int TotalClasses { get; set; }

    // Full Fee Billing & Collection (Current Month)
    public long FullFeeBilled { get; set; }
    public long FullFeeCollected { get; set; }
    public long FullFeePending => Math.Max(0, FullFeeBilled - FullFeeCollected);

    // Sibling Billing & Collection (Current Month)
    public long SiblingBilled { get; set; }
    public long SiblingCollected { get; set; }
    public long SiblingPending => Math.Max(0, SiblingBilled - SiblingCollected);

    // Combined Totals
    public long TotalBilled => FullFeeBilled + SiblingBilled;
    public long TotalCollected => FullFeeCollected + SiblingCollected;
    public long TotalPending => FullFeePending + SiblingPending;

    // Today's Cash Desk
    public long TodayFeeReceived { get; set; }
    public long TodayExpenses { get; set; }
    public long TodayNetCash => TodayFeeReceived - TodayExpenses;
}

public class ClassModel
{
    public int EntryID { get; set; }
    public string ClassName { get; set; } = string.Empty;
    public string? ClassID { get; set; }
    public int? Color { get; set; }
    public string? ClassDescription { get; set; }
    public int? ClassNo { get; set; }
    public int ActiveStudentCount { get; set; }
}

public class StudentModel
{
    public int EntryID { get; set; }
    public string StudentName { get; set; } = string.Empty;
    public DateTime? DOB { get; set; }
    public string? Gender { get; set; } = "Male";
    public string? MailingAddress { get; set; }
    public string? Email { get; set; }
    public string? ResidencyPhoneNo { get; set; }
    public string? CellPhoneNo { get; set; }
    public string? AlternatePhoneNo { get; set; }
    public string? FatherName { get; set; }
    public string? MotherName { get; set; }
    public string? FatherCNIC { get; set; }
    public string? MotherCNIC { get; set; }
    public string? FatherOccupation { get; set; }
    public string? FatherWorkAddress { get; set; }
    public string? FatherWorkPhoneNo { get; set; }
    public string? MotherOccupation { get; set; }
    public string? MotherWorkAddress { get; set; }
    public string? MotherWorkPhoneNo { get; set; }
    public string? GuardianName { get; set; }
    public string? GuardianCNIC { get; set; }
    public string? GuardianOccupation { get; set; }
    public string? GuardianWorkAddress { get; set; }
    public string? GuardianWorkPhoneNo { get; set; }
    public int ClassID { get; set; }
    public string? ClassName { get; set; }
    public string? Section { get; set; } = "A";
    public DateTime? DTAdmission { get; set; }
    public byte[]? StudentPic { get; set; }
    public bool Active { get; set; } = true;
    public int MonthlyTutionFee { get; set; }
    public int VanCharges { get; set; }
    public bool Sibling { get; set; }
    public int? Sibling_RefID { get; set; }
    public string? VanNo { get; set; }
    public int PendingCharges { get; set; }
    public DateTime? DiscontinuedOn { get; set; }
}

public class InActiveReasonModel
{
    public int EntryID { get; set; }
    public string Reason { get; set; } = string.Empty;
}

public class FeeTemplateItemModel
{
    public int EntryID { get; set; }
    public string Description { get; set; } = string.Empty;
    public byte FieldType { get; set; } // 0 = Add, 1 = Total/Sub-Total, 2 = Minus (Discount)
    public int DefaultAmount { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsSystem { get; set; }
}

public class MonthlyTemplateItemModel
{
    public int EntryID { get; set; }
    public int ApplyYear { get; set; }
    public int ApplyMonth { get; set; }
    public int FV_T_RefID { get; set; }
    public string Description { get; set; } = string.Empty;
    public byte FieldType { get; set; }
    public int DefaultAmount { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsFinalized { get; set; }
    public DateTime? FinalizedAt { get; set; }
    public string? FinalizedBy { get; set; }
    public bool IsSystem { get; set; }
}

public class MonthlyClassOverrideModel
{
    public int EntryID { get; set; }
    public int ApplyYear { get; set; }
    public int ApplyMonth { get; set; }
    public int ClassID { get; set; }
    public string ClassName { get; set; } = string.Empty;
    public int FV_T_RefID { get; set; }
    public string Description { get; set; } = string.Empty;
    public int Amount { get; set; }
    public bool IsActive { get; set; } = true;
    public byte FieldType { get; set; }
}

public class ExpensePurchaseModel
{
    public int EntryID { get; set; }
    public DateTime DT { get; set; } = DateTime.Today;
    public string? Purchased_From { get; set; }
    public string? Particulars { get; set; }
    public string? Purchaser { get; set; }
    public int Amount { get; set; }
    public string? Remarks { get; set; }
    public byte Type { get; set; } // 0 = Purchase, 1 = Expense
}

public class ScheduledAlertModel
{
    public int AlertID { get; set; }
    public string Title { get; set; } = string.Empty;
    public string ReportKey { get; set; } = "DAILY_SUMMARY";
    public bool SendEmail { get; set; }
    public string? EmailRecipients { get; set; }
    public bool SendWhatsApp { get; set; }
    public string? WhatsAppNumbers { get; set; }
    public string ScheduleType { get; set; } = "Daily";
    public string ScheduleTime { get; set; } = "17:00";
    public int? ScheduleDay { get; set; }
    public bool CatchUpOnStartup { get; set; } = true;
    public bool IsActive { get; set; } = true;
    public DateTime? LastRunAt { get; set; }
    public string? LastStatus { get; set; }
}

public class AlertExecutionLogModel
{
    public int LogID { get; set; }
    public int? AlertID { get; set; }
    public string Channel { get; set; } = string.Empty;
    public string Recipient { get; set; } = string.Empty;
    public string? Subject { get; set; }
    public string Status { get; set; } = string.Empty;
    public string? Details { get; set; }
    public DateTime ExecutedAt { get; set; }
}
