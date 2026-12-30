using System.Windows;
using System.Windows.Controls;
using AllamErp.Shared;
using AllamErp.Wpf.Controls;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>أزرار الإضافة/التعديل/الحذف لازم تختفي لدور مش عنده الصلاحية.</summary>
public sealed class PermissionGateTests
{
    [Fact]
    public void Delete_button_is_collapsed_when_the_role_has_no_delete_permission()
    {
        UiTestThread.Run(() =>
        {
            var original = PermissionGate.Resolver;
            try
            {
                PermissionGate.Resolver = (module, action) =>
                    module == Modules.Sales && action is PermissionAction.View or PermissionAction.Create;

                var button = new Button { Content = "حذف" };
                PermissionGate.SetModule(button, Modules.Sales);
                PermissionGate.SetAction(button, nameof(PermissionAction.Delete));

                button.Visibility.Should().Be(Visibility.Collapsed);

                var addButton = new Button { Content = "إضافة" };
                PermissionGate.SetModule(addButton, Modules.Sales);
                PermissionGate.SetAction(addButton, nameof(PermissionAction.Create));
                addButton.Visibility.Should().Be(Visibility.Visible);
            }
            finally
            {
                PermissionGate.Resolver = original;
            }
        });
    }

    [Fact]
    public void Export_button_can_be_disabled_instead_of_hidden()
    {
        UiTestThread.Run(() =>
        {
            var original = PermissionGate.Resolver;
            try
            {
                PermissionGate.Resolver = (_, _) => false;

                var button = new Button { Content = "تصدير" };
                PermissionGate.SetModule(button, Modules.Reports);
                PermissionGate.SetAction(button, nameof(PermissionAction.Export));
                PermissionGate.SetDisableOnly(button, true);

                button.IsEnabled.Should().BeFalse();
                button.Visibility.Should().Be(Visibility.Visible);
            }
            finally
            {
                PermissionGate.Resolver = original;
            }
        });
    }
}
