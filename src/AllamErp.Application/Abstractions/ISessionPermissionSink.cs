using System.Collections.Generic;
using AllamErp.Shared;

namespace AllamErp.Application.Abstractions;

/// <summary>
/// الجلسة اللي بتقدر تحدّث صلاحياتها وهي شغالة: لو المدير شال صلاحية من مستخدم،
/// التغيير يتطبق عليه من غير ما يخرج ويدخل تاني.
/// </summary>
public interface ISessionPermissionSink
{
    void ApplyPermissions(IReadOnlyDictionary<string, ModulePermission> permissions);
}
