using AllamErp.Application.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AllamErp.Wpf.Services;

/// <summary>
/// مراقبة الترخيص في الخلفية: أول مرة بعد ٢٠ ثانية من فتح البرنامج، وبعد كده:
///   • كل ١٥ دقيقة: إعادة حساب الحالة المحلية (مهلة الأوفلاين، الساعة، التجربة) وتحديث بوابة الكتابة.
///   • كل ٦ ساعات: نبضة للسيرفر تجيب الحالة الحقيقية (ساري/ملغي/موقوف/منتهي).
///
/// ليه الاتنين؟ لأن البرنامج ممكن يفضل فاتح أسابيع. قبل كده الحالة كانت بتتحسب وقت الفتح بس،
/// فورشة سابت البرنامج مفتوح من غير نت كانت بتفضل بتكتب بعد ما المهلة تخلص.
///
/// كل حاجة هنا best-effort: أي فشل شبكة بيتسجل في اللوج وبس، والبرنامج بيكمّل شغل
/// بالترخيص المحلي ومهلته. الفحص بيفتح Scope خاص بيه عشان ميعتمدش على شاشة مفتوحة.
/// </summary>
public static class CloudLicenseMonitor
{
    private static readonly TimeSpan NetworkInterval = TimeSpan.FromHours(6);
    private static readonly TimeSpan LocalInterval = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan FirstRunDelay = TimeSpan.FromSeconds(20);

    public static void Start(IServiceScopeFactory scopes, ILogger logger)
    {
        _ = Task.Run(async () =>
        {
            await Task.Delay(FirstRunDelay).ConfigureAwait(false);
            var lastNetworkCheck = DateTime.MinValue;

            while (true)
            {
                try
                {
                    using var scope = scopes.CreateScope();
                    var license = scope.ServiceProvider.GetService<ILicenseService>();
                    if (license is not null)
                    {
                        var dueForNetwork = DateTime.UtcNow - lastNetworkCheck >= NetworkInterval;
                        if (dueForNetwork)
                        {
                            lastNetworkCheck = DateTime.UtcNow;
                            var result = await license.RefreshCloudAsync().ConfigureAwait(false);
                            if (result.IsSuccess)
                            {
                                logger.LogInformation("cloud license check ok");
                            }
                            else
                            {
                                // فشل الشبكة عادي — الترخيص المحلي شغال بمهلته.
                                logger.LogDebug("cloud license check skipped: {Reason}", result.Error.Code);
                            }
                        }
                        else
                        {
                            // إعادة حساب محلية بس: بتحدّث المهلة والبوابة من غير أي اتصال.
                            await license.GetStoredLicenseAsync().ConfigureAwait(false);
                        }
                    }
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "cloud license check failed");
                }

                await Task.Delay(LocalInterval).ConfigureAwait(false);
            }
        });
    }
}
