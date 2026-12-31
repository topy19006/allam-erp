using System.Windows.Controls;
using AllamErp.Wpf.Views;
using AllamErp.Wpf.ViewModels;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

public sealed class InvoiceCompanyProfileWarningTests
{
    [Fact]
    public void Two_choice_dialog_shows_the_requested_actions_without_an_extra_cancel_button()
    {
        UiTestThread.Run(() =>
        {
            WpfThemeResources.Ensure();
            var dialog = ConfirmDialog.CreateChoiceDialog(null, "بيانات الشركة ناقصة", "بيانات ناقصة",
                "سجّله", "كمّل", danger: false, includeCancel: false);

            (dialog.FindName("ConfirmButton") as Button)!.Content.Should().Be("سجّله");
            var continueButton = dialog.FindName("AlternativeButton") as Button;
            continueButton!.Content.Should().Be("كمّل");
            continueButton.Visibility.Should().Be(System.Windows.Visibility.Visible);
            (dialog.FindName("CancelButton") as Button)!.Visibility.Should().Be(System.Windows.Visibility.Collapsed);

            dialog.Close();
        });
    }

    [Theory]
    [InlineData(true, false, "علام تكستايل", "512345678900001", false)]
    [InlineData(false, false, "علام تكستايل", "", false)]
    [InlineData(true, true, "علام تكستايل", "", false)]
    [InlineData(true, false, "", "512345678900001", true)]
    [InlineData(true, false, "علام تكستايل", "", true)]
    public void Warning_is_shown_only_for_a_tax_invoice_with_missing_company_data_and_before_seen(
        bool isTaxInvoice, bool alreadyShown, string companyName, string taxNumber, bool expected)
    {
        InvoiceCompanyProfileWarning.ShouldShow(isTaxInvoice, alreadyShown, companyName, taxNumber)
            .Should().Be(expected);
    }

    [Fact]
    public void Message_names_the_missing_company_fields()
    {
        InvoiceCompanyProfileWarning.Message("علام تكستايل", "")
            .Should().Be("الرقم الضريبي للشركة مش متسجل. الفاتورة هتطلع من غيره. تحب تسجله الأول؟");
        InvoiceCompanyProfileWarning.Message("", "512345678900001")
            .Should().Be("اسم الشركة مش متسجل. الفاتورة هتطلع من غيره. تحب تسجله الأول؟");
        InvoiceCompanyProfileWarning.Message("", "")
            .Should().Be("اسم الشركة والرقم الضريبي للشركة مش متسجلين. الفاتورة هتطلع من غيرهم. تحب تسجلهم الأول؟");
    }
}
