namespace AllamErp.Application.Security;

/// <summary>
/// توكن الجلسة المفتوحة على الجهاز ده: الدخول بيسجّله، والخروج وإغلاق البرنامج بيقفلوا الجلسة بيه.
/// من غير كده الجلسة كانت بتفضل «مفتوحة» على القاعدة بعد ما البرنامج يتقفل — وده خطر على جهاز
/// مشترك، والجلسة التانية كانت بتتشوف الجهاز ده لسه شغال لحد ما الـheartbeat يخلص.
/// </summary>
public static class ActiveSession
{
    private static readonly object Gate = new();
    private static string? _token;
    private static int? _userId;

    public static string? Token
    {
        get { lock (Gate) return _token; }
    }

    public static int? UserId
    {
        get { lock (Gate) return _userId; }
    }

    public static void Set(string token, int userId)
    {
        lock (Gate)
        {
            _token = token;
            _userId = userId;
        }
    }

    public static void Clear()
    {
        lock (Gate)
        {
            _token = null;
            _userId = null;
        }
    }
}
