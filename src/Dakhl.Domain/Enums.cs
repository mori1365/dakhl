namespace Dakhl.Domain;

public enum AccountType
{
    Asset = 1,
    Liability = 2,
    Equity = 3,
    Revenue = 4,
    Expense = 5
}

public enum PartyType
{
    Customer = 1,
    Supplier = 2,
    Both = 3,
    Employee = 4,
    Shareholder = 5,
    Other = 6
}

public enum InvoiceType
{
    Sale = 1,
    Purchase = 2,
    SaleReturn = 3,
    PurchaseReturn = 4
}

public enum PaymentType
{
    Cash = 1,
    Cheque = 2,
    Installment = 3,
    Combined = 4,
    Credit = 5
}

public enum InvoiceStatus
{
    Draft = 0,
    Posted = 1,
    Cancelled = 2
}

public enum JournalStatus
{
    Draft = 0,
    Posted = 1,
    Reversed = 2
}

public enum JournalSource
{
    Manual = 1,
    Opening = 2,
    Invoice = 3,
    Transaction = 4,
    Cheque = 5,
    Installment = 6,
    Closing = 7,
    Depreciation = 8,
    Payroll = 9,
    Inventory = 10
}

public enum ChequeDirection
{
    Received = 1,
    Issued = 2
}

public enum ChequeStatus
{
    Pending = 1,
    Cleared = 2,
    Bounced = 3,
    Cancelled = 4
}

public enum InstallmentPlanStatus
{
    Active = 1,
    Completed = 2,
    Cancelled = 3
}

public enum InstallmentStatus
{
    Pending = 1,
    PartiallyPaid = 2,
    Paid = 3,
    Overdue = 4,
    ChequePending = 5,
    Cancelled = 6
}

public enum CashTransactionType
{
    Receipt = 1,
    Payment = 2,
    Transfer = 3,
    Deposit = 4,
    Withdrawal = 5
}

public enum PaymentMethod
{
    Cash = 1,
    Bank = 2,
    Cheque = 3
}

public enum InventoryMovementType
{
    In = 1,
    Out = 2
}
