namespace AllamErp.Domain.Entities;

/// <summary>Logical account keys. No account codes are hard-coded in business code.</summary>
public static class AccountKeys
{
    public const string Cash = "Cash";
    public const string Bank = "Bank";
    public const string AccountsReceivable = "AccountsReceivable";
    public const string AccountsPayable = "AccountsPayable";
    public const string Inventory = "Inventory";
    public const string SalesRevenue = "SalesRevenue";
    public const string PrintingRevenue = "PrintingRevenue";
    public const string OtherRevenue = "OtherRevenue";
    public const string OutputVat = "OutputVat";
    public const string InputVat = "InputVat";
    public const string CostOfGoodsSold = "CostOfGoodsSold";
    public const string DirectWages = "DirectWages";
    public const string OperatingExpenses = "OperatingExpenses";
    public const string SalariesExpense = "SalariesExpense";
    public const string SalariesPayable = "SalariesPayable";
    public const string LoansReceivable = "LoansReceivable";
    public const string CustomerAdvances = "CustomerAdvances";
    public const string DepreciationExpense = "DepreciationExpense";
    public const string AccumulatedDepreciation = "AccumulatedDepreciation";
    public const string FixedAssets = "FixedAssets";
    public const string RetainedEarnings = "RetainedEarnings";
    public const string OpeningBalanceEquity = "OpeningBalanceEquity";
    public const string DiscountsAllowed = "DiscountsAllowed";
    public const string WithholdingTax = "WithholdingTax";
    public const string BankFees = "BankFees";
    public const string IncomeTaxPayable = "IncomeTaxPayable";
    public const string SocialInsurancePayable = "SocialInsurancePayable";
    public const string SocialInsuranceExpense = "SocialInsuranceExpense";
    public const string EndOfServiceProvision = "EndOfServiceProvision";
    public const string EndOfServiceExpense = "EndOfServiceExpense";
    public const string CashVariance = "CashVariance";
    public const string RoundingDifference = "RoundingDifference";
    public const string FxDifference = "FxDifference";
    public const string BankAdjustments = "BankAdjustments";
    public const string CommissionsExpense = "CommissionsExpense";
    public const string CommissionsPayable = "CommissionsPayable";
    public const string ScrapExpense = "ScrapExpense";

    /// <summary>حساب الربط بين الأقسام — مدين للقسم الطالب ودائن للقسم المنفّذ، وصافيه صفر على مستوى الشركة.</summary>
    public const string InterDepartment = "InterDepartment";

    public static readonly string[] All =
    {
        Cash, Bank, AccountsReceivable, AccountsPayable, Inventory, SalesRevenue, PrintingRevenue,
        OtherRevenue, OutputVat, InputVat, CostOfGoodsSold, DirectWages, OperatingExpenses,
        SalariesExpense, SalariesPayable, LoansReceivable, CustomerAdvances, DepreciationExpense,
        AccumulatedDepreciation, FixedAssets, RetainedEarnings, OpeningBalanceEquity,
        DiscountsAllowed,
        WithholdingTax,
        BankFees,
        IncomeTaxPayable,
        SocialInsurancePayable,
        SocialInsuranceExpense,
        EndOfServiceProvision,
        EndOfServiceExpense,
        CashVariance,
        RoundingDifference,
        FxDifference,
        BankAdjustments,
        CommissionsExpense,
        CommissionsPayable,
        ScrapExpense,
        InterDepartment
    };
}
