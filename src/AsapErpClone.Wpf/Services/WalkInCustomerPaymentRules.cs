namespace AsapErpClone.Wpf.Services;

/// <summary>
/// Walk-in Customer is cash-only: cheque and bank transfer are not allowed (POS or sales).
/// </summary>
public static class WalkInCustomerPaymentRules
{
    public const string WalkInCustomerName = "Walk-in Customer";

    public static readonly string[] CashOnlyMethods = ["Cash"];

    public static readonly string[] AllPosMethods = ["Cash", "Card", "Bank Transfer", "Cheque"];

    public static bool IsWalkInCustomer(string? partyName) =>
        !string.IsNullOrWhiteSpace(partyName) &&
        partyName.Trim().Equals(WalkInCustomerName, StringComparison.OrdinalIgnoreCase);

    public static bool IsDisallowedForWalkIn(string? paymentMethod) =>
        DocumentPaymentStore.IsChequeMethod(paymentMethod) ||
        DocumentPaymentStore.IsBankTransferMethod(paymentMethod);

    public static string[] ResolveAllowedPaymentMethods(string? partyName) =>
        IsWalkInCustomer(partyName) ? CashOnlyMethods : AllPosMethods;

    public static string? TryValidate(string? partyName, string? paymentMethod)
    {
        if (!IsWalkInCustomer(partyName) || string.IsNullOrWhiteSpace(paymentMethod))
        {
            return null;
        }

        if (IsDisallowedForWalkIn(paymentMethod))
        {
            return "Walk-in Customer can only pay by Cash. Cheque and Bank Transfer are not allowed.";
        }

        // Keep walk-in strictly cash (no card/credit instruments).
        if (!paymentMethod.Trim().Equals("Cash", StringComparison.OrdinalIgnoreCase))
        {
            return "Walk-in Customer can only pay by Cash.";
        }

        return null;
    }
}
