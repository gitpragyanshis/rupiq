namespace Rupiq.Core.Bills;

public enum BillStage
{
    Uploaded,
    Extracting,
    Validating,
    Categorizing,
    AwaitingConfirmation,
    Persisting,
    Completed,
    Failed,
    NeedsClarification,
    ReadyToExtract,
    Rejected,
    Discarding
}
