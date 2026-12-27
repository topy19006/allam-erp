using AllamErp.Domain.Calculators;
using FluentAssertions;
using Xunit;

namespace AllamErp.Domain.Tests;

public class JournalRulesTests
{
    [Fact]
    public void Balanced_entry_is_valid()
    {
        var lines = new[]
        {
            new JournalLineInput(1, 100m, 0m, null, null),
            new JournalLineInput(2, 0m, 100m, null, null)
        };

        JournalRules.IsBalanced(lines).Should().BeTrue();
    }

    [Fact]
    public void Unbalanced_entry_is_rejected()
    {
        var lines = new[]
        {
            new JournalLineInput(1, 100m, 0m, null, null),
            new JournalLineInput(2, 0m, 99m, null, null)
        };

        JournalRules.Validate(lines).Should().Contain("القيد غير متوازن: المدين لا يساوي الدائن");
    }

    [Fact]
    public void Line_with_both_debit_and_credit_is_rejected()
    {
        var lines = new[]
        {
            new JournalLineInput(1, 100m, 100m, null, null),
            new JournalLineInput(2, 0m, 100m, null, null)
        };

        JournalRules.Validate(lines).Should().NotBeEmpty();
    }

    [Fact]
    public void Same_account_and_cost_center_twice_is_rejected()
    {
        var lines = new[]
        {
            new JournalLineInput(1, 50m, 0m, 7, null),
            new JournalLineInput(1, 50m, 0m, 7, null),
            new JournalLineInput(2, 0m, 100m, null, null)
        };

        JournalRules.Validate(lines).Should().Contain("the same account and cost centre cannot appear twice in one entry");
    }

    [Fact]
    public void Entry_needs_at_least_two_lines()
    {
        var lines = new[] { new JournalLineInput(1, 100m, 0m, null, null) };
        JournalRules.Validate(lines).Should().Contain("journal entry needs at least two lines");
    }
}
