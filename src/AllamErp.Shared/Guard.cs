namespace AllamErp.Shared;

public static class Guard
{
    public static void AgainstNull(object? value, string name)
    {
        if (value is null) throw new ArgumentNullException(name);
    }

    public static void AgainstEmpty(string? value, string name)
    {
        if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("value is required", name);
    }

    public static void AgainstNegative(decimal value, string name)
    {
        if (value < 0) throw new ArgumentOutOfRangeException(name, "value cannot be negative");
    }
}
