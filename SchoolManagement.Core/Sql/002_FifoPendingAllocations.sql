-- ============================================================================
-- FIFO Month-wise Pending Arrears Allocation Ledger
-- Tracks how payments received against the 'Pending' head (FV_T_RefID = 8)
-- on a student's latest voucher settle earlier unpaid months in FIFO order.
-- ============================================================================
IF NOT EXISTS (SELECT 1 FROM sys.tables WHERE name = 'FeeVouchers_Pending_FIFO_Allocations')
BEGIN
    CREATE TABLE dbo.FeeVouchers_Pending_FIFO_Allocations (
        EntryID         INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        FV_R_RefID      INT NOT NULL,       -- Receiving receipt (FeeVouchers_Receiving.EntryID)
        SourceMainID    INT NOT NULL,       -- Latest voucher where payment was received
        TargetMainID    INT NOT NULL,       -- Older month's voucher settled (0 = Opening Pending)
        StudentID       INT NOT NULL,
        TargetMonthDT   DATETIME NULL,      -- Older month's FeeVoucherDT
        AllocatedAmount INT NOT NULL,
        CreatedAt       DATETIME NOT NULL DEFAULT (GETDATE())
    );

    CREATE NONCLUSTERED INDEX IX_FV_Pending_FIFO_Student_Target
        ON dbo.FeeVouchers_Pending_FIFO_Allocations (StudentID, TargetMainID)
        INCLUDE (AllocatedAmount);
END
GO
