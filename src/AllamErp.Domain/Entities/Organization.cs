namespace AllamErp.Domain.Entities;

/// <summary>
/// فرع / ورشة (بند ١٨٣): الوحدة التنظيمية اللي بتتجمّع تحتها المخازن والخزائن،
/// والتقارير بتطلع لكل فرع وللشركة كلها.
/// </summary>
public class Branch
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Address { get; set; }
    public string? Phone { get; set; }
    public string? ManagerName { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
}
