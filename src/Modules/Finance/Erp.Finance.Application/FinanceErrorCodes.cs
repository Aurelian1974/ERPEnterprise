namespace Erp.Finance.Application;

/// <summary>Codurile API ale Finantelor (02.02, F1 7; NET-09), pentru erorile ridicate din C#. Cele din SQL sunt in FinanceSqlErrors.</summary>
public static class FinanceErrorCodes
{
    public const string TreasuryAccountNotFound = "FIN_TREASURY_ACCOUNT_NOT_FOUND";

    /// <summary>Linie de casa fara cont contabil, pe un tip de operatiune fara cont corespondent (F1 7).</summary>
    public const string CashLineAccountRequired = "FIN_CASH_LINE_ACCOUNT_REQUIRED";
}
