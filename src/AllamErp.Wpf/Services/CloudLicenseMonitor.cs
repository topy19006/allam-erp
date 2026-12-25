using AllamErp.Application.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AllamErp.Wpf.Services;

/// <summary>
/// الفحص الدوري للسيريال السحابي في الخلفية: أول مرة بعد ٢٠ ثانية من فتح البرنامج،
/// وبعد كده كل ٦ ساعات.
///
/// كل حاجة هنا best-effort: أي فشل شبكة بيتسجل في اللوج وبس، والبرنامج بيكمّل شغل
/// بالترخيص المحلي ومهلته. الفحص بيفتح Scope خاص بيه عشان ميعتمدش على شاشة مفتوحة.
/// </summary>
public static class CloudLicenseMonitor
{
    private static readonly TimeSpan Interval = TimeSpan.FromHours(6);
    private static readonly TimeSpan FirstRunDelay = TimeSpan.FromSeconds(20);

    public static void Start(IServiceScopeFactory scopes, ILogger logger)
    {
        _ = Task.Run(async () =>
        {
            await Task.Delay(FirstRunDelay).ConfigureAwait(false);
            while (true)
            {
                try
                {
                    using var scope = scopes.CreateScope();
                    var license = scope.ServiceProvider.GetService<ILicenseService>();
                    if (license is not null)
                    {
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
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "cloud license check failed");
                }

                await Task.Delay(Interval).ConfigureAwait(false);
            }
        });
    }
}
