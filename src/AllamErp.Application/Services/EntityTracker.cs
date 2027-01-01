using AllamErp.Application.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>
/// شيل كيانات من الـtracker بعد rollback.
/// التراجع بيرجّع الصفوف في القاعدة، بس الكيان بيفضل متتبَّع بالـId اللي القاعدة أدّته له قبل
/// التراجع. من غير ما يتشال، أول مستند تاني في نفس الـcontext بياخد نفس الـId ويقع بخطأ تتبّع
/// بدل سبب الفشل الحقيقي.
/// </summary>
public static class EntityTracker
{
    public static void Detach(IAppDbContext db, params object?[] entities)
    {
        if (db is not DbContext context) return;
        foreach (var entity in entities)
        {
            if (entity is null) continue;
            context.Entry(entity).State = EntityState.Detached;
        }
    }
}
