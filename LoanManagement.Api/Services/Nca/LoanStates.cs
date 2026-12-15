using LoanManagement.Api.Models;

namespace LoanManagement.Api.Services.Nca;

public static class LoanStates
{
    // Money can still be paid on these. A consumer may always pay, including during debt review or enforcement.
    public static bool AcceptsPayments(LoanStatus status) =>
        status is LoanStatus.Active or LoanStatus.Defaulted or LoanStatus.InArrears or LoanStatus.DefaultNoticeSent
            or LoanStatus.UnderDebtReview or LoanStatus.Restructured or LoanStatus.SuspendedByCourt or LoanStatus.InEnforcement;

    public static bool IsClosed(LoanStatus status) =>
        status is LoanStatus.Settled or LoanStatus.WrittenOff or LoanStatus.Terminated or LoanStatus.Closed;
}
