namespace AllamErp.Wpf.Navigation;

/// <summary>
/// اختصار لشاشة جوه قسمها. الشاشات اللي مش في القائمة الجانبية بتتوصل من الليستة دي،
/// عشان كل شاشة مسجّلة يبقى ليها مدخل محمد يشوفه.
/// </summary>
public sealed record SectionShortcut(string Key, string Title);
