using System;
using System.Windows;
using System.Windows.Input;

namespace AllamErp.Wpf.Views;

/// <summary>
/// شريط العنوان بتاع نوافذ الدخول والتفعيل.
///
/// النافذتين <c>WindowStyle="None"</c> عشان الشريط يبقى من تصميمنا، ومعناها إن ويندوز
/// مابقاش بيعمل السحب ولا أزرار التصغير والقفل — فبنعملهم هنا.
/// </summary>
internal static class AuthWindowBar
{
    /// <summary>
    /// سحب النافذة. <c>DragMove</c> بيرمي <see cref="InvalidOperationException"/> لو الزرار
    /// اترفع بين ما الحدث وصل وبين ما السحب بدأ، وده بيحصل فعلًا مع الكليك السريع.
    /// </summary>
    public static void Drag(Window window, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed) return;

        try
        {
            window.DragMove();
        }
        catch (InvalidOperationException)
        {
            // الزرار اترفع في النص — مفيش حاجة تتعمل.
        }
    }

    public static void ToggleMaximize(Window window) =>
        window.WindowState = window.WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;

    public static void Minimize(Window window) => window.WindowState = WindowState.Minimized;

    public static void Close(Window window) => window.Close();
}
