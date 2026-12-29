using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;

namespace AllamErp.Wpf.Views;

/// <summary>
/// شاشة كود الاسترجاع — أول حاجة العميل يشوفها بعد التثبيت.
/// الكود بيتعرض مرة واحدة، والزرار اللي بيدخل مبيشتغلش غير لما الكود يتنسخ أو يتحفظ
/// أو المستخدم يأكد إنه كتبه. نفس هوية البرنامج (كحلي/أسود + أحمر واحد).
/// </summary>
public partial class RecoveryCodeWindow : Window
{
    private readonly string _code;
    private bool _kept;

    public RecoveryCodeWindow(string code)
    {
        InitializeComponent();
        _code = code;
        CodeText.Text = code;
        Loaded += (_, _) => CopyButton.Focus();
    }

    /// <summary>لقطة الشاشة في أدوات التحقق: نفس المحتوى من غير ما يقفل.</summary>
    public RecoveryCodeWindow(string code, bool previewOnly) : this(code)
    {
        if (!previewOnly) return;
        _kept = true;
        EnterButton.IsEnabled = true;
        FeedbackText.Visibility = Visibility.Collapsed;
    }

    private void OnCopy(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(_code);
            Mark("الكود اتنسخ — الصقه في ملف أو رسالة لنفسك.");
        }
        catch
        {
            FeedbackText.Text = "النسخ مش شغال على الجهاز ده — استخدم «حفظ في ملف».";
            FeedbackText.Foreground = (Brush)FindResource("DangerBrush");
            FeedbackText.Visibility = Visibility.Visible;
        }
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "حفظ كود الاسترجاع",
            FileName = "كود-الاسترجاع-علام-تكستايل.txt",
            Filter = "ملف نصي (*.txt)|*.txt"
        };

        if (dialog.ShowDialog() != true) return;

        try
        {
            File.WriteAllText(dialog.FileName, BuildText(), new UTF8Encoding(true));
            Mark($"الكود اتحفظ في: {dialog.FileName}");
        }
        catch (Exception ex)
        {
            FeedbackText.Text = "الملف ماتحفظش: " + ex.Message;
            FeedbackText.Foreground = (Brush)FindResource("DangerBrush");
            FeedbackText.Visibility = Visibility.Visible;
        }
    }

    private void OnEnter(object sender, RoutedEventArgs e)
    {
        if (!_kept)
        {
            FeedbackText.Text = "انسخ الكود أو احفظه في ملف الأول — من غيره البيانات مش بترجع لو نسيت كلمة السر.";
            FeedbackText.Foreground = (Brush)FindResource("DangerBrush");
            FeedbackText.Visibility = Visibility.Visible;
            return;
        }

        DialogResult = true;
        Close();
    }

    private void Mark(string message)
    {
        _kept = true;
        EnterButton.IsEnabled = true;
        FeedbackText.Text = message;
        FeedbackText.Foreground = (Brush)FindResource("PrimaryBrush");
        FeedbackText.Visibility = Visibility.Visible;
    }

    private string BuildText() =>
        "كود الاسترجاع — علام تكستايل" + Environment.NewLine +
        "ده مفتاح استرجاع بياناتك. احفظه في مكان آمن — مش هنقدر نرجعه لك تاني." + Environment.NewLine +
        Environment.NewLine + _code + Environment.NewLine;
}
