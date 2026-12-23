using AllamErp.Application.Services;
using AllamErp.Shared;

namespace AllamErp.Application.Security;

/// <summary>
/// قواعد كلمة المرور (بند ٧): طول من الإعدادات، تعقيد (٣ أنواع حروف على الأقل)،
/// منع كلمات المرور الشائعة، ومنع كلمة السر اللي فيها اسم المستخدم.
/// إعادة استخدام آخر كلمات سر بتتفحص في الخدمة نفسها لأنها محتاجة سجل كلمات السر.
/// </summary>
public static class PasswordRules
{
    public const int DefaultMinClasses = 3;
    public const int MaxRepeatedRun = 3;

    /// <summary>أشهر كلمات المرور — أرقام وحروف وأشكال عربية/إنجليزية مستخدمة فعلاً في مصر.</summary>
    private static readonly HashSet<string> Blocklist = new(StringComparer.OrdinalIgnoreCase)
    {
        "password", "password1", "password123", "passw0rd", "p@ssw0rd", "p@ssword", "pass1234", "passwd",
        "123456", "1234567", "12345678", "123456789", "1234567890", "12345", "123456a", "12345678a",
        "qwerty", "qwerty123", "qwertyuiop", "asdfghjkl", "zxcvbnm", "1q2w3e4r", "1qaz2wsx", "qazwsx",
        "iloveyou", "admin", "admin123", "admin1234", "admin@123", "admin@1234", "administrator",
        "welcome", "welcome1", "welcome123", "letmein", "letmein1", "monkey", "dragon", "sunshine",
        "football", "baseball", "superman", "batman", "master", "shadow", "michael", "jennifer",
        "trustno1", "abc123", "abcd1234", "abcdef123", "a1b2c3d4", "111111", "000000", "121212",
        "654321", "666666", "888888", "123123", "112233", "1q2w3e", "qwe123", "asd123", "zaq12wsx",
        "root", "toor", "test", "test123", "guest", "user", "user123", "default", "changeme",
        "company", "company123", "allam", "allam123", "allam@123", "علام", "علام123", "مطبعة",
        "egypt", "egypt123", "cairo", "cairo123", "tanta", "tanta123", "ahmed", "ahmed123",
        "mohamed", "mohamed123", "mohammed", "mahmoud", "mostafa", "ibrahim", "khaled", "hassan",
        "iloveyou1", "princess", "starwars", "whatever", "freedom", "computer", "internet",
        "secret", "secret123", "mypassword", "newpassword", "temppassword", "temporary",
        "payroll", "invoice", "accounting", "erp", "erp123", "erp12345"
    };

    /// <summary>عدد أنواع الحروف الموجودة في كلمة السر: صغير، كبير، أرقام، رموز.</summary>
    public static int CountClasses(string password)
    {
        var classes = 0;
        if (password.Any(char.IsLower)) classes++;
        if (password.Any(char.IsUpper)) classes++;
        if (password.Any(char.IsDigit)) classes++;
        if (password.Any(c => !char.IsLetterOrDigit(c))) classes++;
        return classes;
    }

    public static bool IsCommon(string password) => Blocklist.Contains(password.Trim());

    /// <summary>الفحص الكامل: الطول والتعقيد والقائمة السوداء واسم المستخدم.</summary>
    public static Result Validate(string? password, PasswordPolicy policy, string? userName = null)
    {
        if (string.IsNullOrWhiteSpace(password))
            return Result.Failure(new Error("password.empty", "كلمة المرور مطلوبة"));

        var value = password.Trim();
        var minLength = Math.Max(6, policy.MinLength);
        if (value.Length < minLength)
            return Result.Failure(new Error("password.short",
                $"كلمة المرور لازم تكون {minLength} حرف على الأقل"));

        if (!value.Any(char.IsLetter) || !value.Any(char.IsDigit))
            return Result.Failure(new Error("password.weak", "كلمة المرور لازم تحتوي حروف وأرقام"));

        var requiredClasses = policy.MinClasses > 0 ? policy.MinClasses : DefaultMinClasses;
        if (CountClasses(value) < requiredClasses)
            return Result.Failure(new Error("password.complexity",
                $"كلمة المرور لازم تحتوي {requiredClasses} أنواع على الأقل من: حروف صغيرة، حروف كبيرة، أرقام، رموز"));

        if (policy.RequireSymbol && !value.Any(c => !char.IsLetterOrDigit(c)))
            return Result.Failure(new Error("password.symbol", "كلمة المرور لازم تحتوي رمز"));

        if (IsCommon(value))
            return Result.Failure(new Error("password.common",
                "كلمة المرور دي من أشهر الكلمات المستخدمة وممكن تتخمّن بسهولة. اختر كلمة تانية"));

        if (HasRepeatedRun(value, MaxRepeatedRun))
            return Result.Failure(new Error("password.repeat",
                $"ممنوع تكرار نفس الحرف {MaxRepeatedRun} مرات ورا بعض في كلمة المرور"));

        if (!string.IsNullOrWhiteSpace(userName) && userName.Trim().Length >= 3
            && value.Contains(userName.Trim(), StringComparison.OrdinalIgnoreCase))
            return Result.Failure(new Error("password.username", "كلمة المرور ممنوع تحتوي اسم المستخدم"));

        return Result.Success();
    }

    private static bool HasRepeatedRun(string value, int run)
    {
        var count = 1;
        for (var i = 1; i < value.Length; i++)
        {
            if (value[i] == value[i - 1])
            {
                count++;
                if (count >= run) return true;
            }
            else
            {
                count = 1;
            }
        }

        return false;
    }
}
