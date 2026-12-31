using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using AllamErp.Wpf.Views;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// بوابة كود الاسترجاع: زرار «حفظت الكود — دخول» ميفتحش غير بعد ما الكود يتنسخ أو يتحفظ.
/// أول تشغيل بعد المثبّت بيعرض الكود مرة واحدة، ولو المستخدم دخل من غير ما يحفظه مفيش طريقة
/// يرجّع بياناته لو نسيت كلمة السر — فالبوابة دي مهمة، والاختبار بيمسكها من غير أتمتة شاشة.
/// </summary>
public sealed class RecoveryCodeGateTests
{
    private const string Code = "ABCDE-FGHIJ-KLMNO-PQRST";

    [Fact]
    public void Enter_is_disabled_before_the_code_is_kept()
    {
        UiTestThread.Run(() =>
        {
            var window = new RecoveryCodeWindow(Code);
            var enter = EnterButtonOf(window);

            enter.IsEnabled.Should().BeFalse("الكود لسه ما اتنسخش ولا اتحفظ");

            // محاولة دخول من غير حفظ: ميفتحش الشاشة وميعديش
            ClickEnter(window, enter);
            enter.IsEnabled.Should().BeFalse();
            window.IsVisible.Should().BeFalse("الدخول من غير حفظ الكود ميفتحش البرنامج");

            window.Close();
        });
    }

    [Fact]
    public void Keeping_the_code_enables_entering()
    {
        UiTestThread.Run(() =>
        {
            var window = new RecoveryCodeWindow(Code);
            var enter = EnterButtonOf(window);

            // نفس اللي بيحصل لما الكود يتنسخ أو يتحفظ
            MarkKept(window, "الكود اتحفظ في: C:\\temp\\recovery.txt");

            enter.IsEnabled.Should().BeTrue("بعد ما الكود يتنسخ أو يتحفظ الدخول لازم يفتح");

            window.Close();
        });
    }

    private static Button EnterButtonOf(Window window) =>
        window.FindName("EnterButton") as Button
        ?? throw new InvalidOperationException("زرار الدخول مش موجود في شاشة كود الاسترجاع");

    private static void ClickEnter(Window window, Button enter) =>
        typeof(RecoveryCodeWindow)
            .GetMethod("OnEnter", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(window, new object?[] { enter, new RoutedEventArgs() });

    private static void MarkKept(Window window, string message) =>
        typeof(RecoveryCodeWindow)
            .GetMethod("Mark", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(window, new object?[] { message });
}
