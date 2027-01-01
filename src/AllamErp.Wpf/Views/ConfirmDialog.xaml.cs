using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace AllamErp.Wpf.Views;

/// <summary>نتيجة الديالوج: الزر الأساسي، ولا الزر البديل (زي «Excel» جنب «ملخص»)، ولا إلغاء.</summary>
public enum ConfirmChoice
{
    Confirm,
    Alternative,
    Cancel
}

/// <summary>
/// ديالوج تأكيد واحد لكل البرنامج: نفس الشكل ونفس الأزرار ونفس الكيبورد في كل الشاشات.
/// الاستخدام: <c>if (!await ConfirmDialog.ConfirmDeleteAsync(this, "صنف", name)) return;</c>
/// </summary>
public partial class ConfirmDialog : Window
{
    private ConfirmChoice _choice = ConfirmChoice.Cancel;

    public ConfirmDialog()
    {
        InitializeComponent();
    }

    /// <summary>تأكيد حذف: بيقول اسم العنصر اللي هيتشال، وزر التأكيد أحمر.</summary>
    public static Task<bool> ConfirmDeleteAsync(Window? owner, string itemKind, string itemName,
        string confirmText = "احذف") =>
        AskAsync(owner, $"متأكد من حذف {itemKind}؟",
            $"«{itemName}» هيتشال من القايمة. العملية دي مش بترجع بعد التأكيد.",
            confirmText, danger: true);

    /// <summary>أي تأكيد تاني (طباعة، اعتماد، إلغاء…). بيرجع true لو المستخدم أكد.</summary>
    public static async Task<bool> AskAsync(Window? owner, string title, string body, string confirmText,
        bool danger = false)
    {
        var choice = await AskChoiceAsync(owner, title, body, confirmText, null, danger);
        return choice == ConfirmChoice.Confirm;
    }

    /// <summary>
    /// سؤال باختيارين + إلغاء. بيستخدمه سقف الطباعة: «اطبع ملخص» ولا «Excel بكل الصفوف»؟
    /// الزر البديل بيظهر بس لما يتبعتله نص.
    /// </summary>
    public static Task<ConfirmChoice> AskChoiceAsync(Window? owner, string title, string body,
        string confirmText, string? alternativeText, bool danger = false, bool focusCancel = false)
    {
        var dialog = new ConfirmDialog
        {
            Owner = owner ?? System.Windows.Application.Current?.MainWindow,
            Title = title
        };

        dialog.TitleText.Text = title;
        dialog.BodyText.Text = body;
        dialog.ConfirmButton.Content = confirmText;

        if (!danger)
        {
            if (dialog.TryFindResource("PrimaryButton") is Style primary) dialog.ConfirmButton.Style = primary;
            if (dialog.TryFindResource("InfoBrush") is System.Windows.Media.Brush info)
                dialog.IconText.Foreground = info;
            dialog.IconText.Text = "\uE946";
        }

        if (!string.IsNullOrWhiteSpace(alternativeText))
        {
            dialog.AlternativeButton.Content = alternativeText;
            dialog.AlternativeButton.Visibility = Visibility.Visible;
        }

        // التركيز الآمن: ديالوج الخطر (حذف) بيفتح والتركيز على «إلغاء» مش على الزر الأحمر،
        // عشان Enter واحدة بالغلط ماتحذفش. وغير الخطر بيفضل على زر التأكيد زي ما المستخدم متعوّد.
        // و«الافتراضي» بيتحدد مع التركيز: في الخطر Enter = إلغاء (الآمن) حتى لو التركيز اتحرك،
        // وفي غير الخطر Enter = تأكيد. زر واحد بس بيكون افتراضي عشان مايتعارضوش.
        // «الافتراضي» بيتحدد هنا مش في Loaded: عشان لقطة الشاشة في ScreenshotMode تشوف نفس
        // الحالة الحقيقية (الزر معلّم افتراضي) من غير ما النافذة تتعرض.
        // focusCancel: سؤال زي «فيه تعديلات مش محفوظة» — التأكيد مش خطر، بس التركيز
        // لازم يبقى على «رجوع» عشان الزر اللي بيضيّع الشغل مايبقاش تحت الإصبع.
        dialog.ConfirmButton.IsDefault = !danger && !focusCancel;
        dialog.CancelButton.IsDefault = danger || focusCancel;

        dialog.Loaded += (_, _) =>
        {
            if (danger || focusCancel) dialog.CancelButton.Focus();
            else dialog.ConfirmButton.Focus();
        };

        dialog.ShowDialog();
        return Task.FromResult(dialog._choice);
    }

    private void OnConfirm(object sender, RoutedEventArgs e)
    {
        _choice = ConfirmChoice.Confirm;
        DialogResult = true;
        Close();
    }

    private void OnAlternative(object sender, RoutedEventArgs e)
    {
        _choice = ConfirmChoice.Alternative;
        DialogResult = true;
        Close();
    }

    private void OnCancel(object sender, RoutedEventArgs e)
    {
        _choice = ConfirmChoice.Cancel;
        DialogResult = false;
        Close();
    }
}
