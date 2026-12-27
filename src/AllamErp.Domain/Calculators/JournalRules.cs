using AllamErp.Domain.Common;

namespace AllamErp.Domain.Calculators;

public sealed record JournalLineInput(int AccountId, decimal Debit, decimal Credit, int? CostCenterId, string? Description);

/// <summary>Balanced, double-entry validation. Every posting path goes through this.</summary>
public static class JournalRules
{
    public static IReadOnlyList<string> Validate(IReadOnlyList<JournalLineInput> lines)
    {
        var errors = new List<string>();
        if (lines is null || lines.Count < 2)
        {
            errors.Add("القيد لازم يكون فيه سطرين على الأقل");
            return errors;
        }

        var debit = 0m;
        var credit = 0m;
        var seen = new HashSet<(int, int?)>();

        foreach (var line in lines)
        {
            if (line.Debit < 0m || line.Credit < 0m)
                errors.Add("المدين والدائن مايكونوش سالبين");
            if ((line.Debit > 0m) == (line.Credit > 0m))
                errors.Add("كل سطر لازم يكون مدين أو دائن — مش الاتنين ومش من غير حاجة");
            if (!seen.Add((line.AccountId, line.CostCenterId)))
                errors.Add("نفس الحساب ومركز التكلفة ما يتكرروش في نفس القيد");

            debit += line.Debit;
            credit += line.Credit;
        }

        if (RoundingPolicy.Money(debit) != RoundingPolicy.Money(credit))
            errors.Add("القيد غير متوازن: المدين لا يساوي الدائن");

        return errors;
    }

    public static bool IsBalanced(IReadOnlyList<JournalLineInput> lines) => Validate(lines).Count == 0;
}
