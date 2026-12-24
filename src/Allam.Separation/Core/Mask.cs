namespace Allam.Separation.Core;

/// <summary>Ink coverage map: 0 = no ink, 255 = solid ink.</summary>
public sealed class Mask
{
    public Mask(int width, int height)
    {
        if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height));
        Width = width;
        Height = height;
        Data = new byte[width * height];
    }

    public Mask(int width, int height, byte[] data) : this(width, height)
    {
        if (data.Length != Data.Length) throw new ArgumentException("mask length mismatch", nameof(data));
        Buffer.BlockCopy(data, 0, Data, 0, data.Length);
    }

    public int Width { get; }
    public int Height { get; }
    public byte[] Data { get; }

    public byte this[int x, int y]
    {
        get => Data[y * Width + x];
        set => Data[y * Width + x] = value;
    }

    public static Mask FromPredicate(int width, int height, Func<int, int, byte> valueAt)
    {
        var m = new Mask(width, height);
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                m.Data[y * width + x] = valueAt(x, y);
        return m;
    }

    public long CountNonZero()
    {
        long n = 0;
        for (int i = 0; i < Data.Length; i++) if (Data[i] != 0) n++;
        return n;
    }

    public bool IsEmpty => CountNonZero() == 0;

    /// <summary>Percentage of the whole map that carries ink.</summary>
    public double CoveragePercent => Data.Length == 0 ? 0 : CountNonZero() * 100.0 / Data.Length;

    public Mask Clone() => new(Width, Height, Data);

    public Mask Or(Mask other)
    {
        RequireSameSize(other);
        var r = new Mask(Width, Height);
        for (int i = 0; i < Data.Length; i++) r.Data[i] = Data[i] > other.Data[i] ? Data[i] : other.Data[i];
        return r;
    }

    public Mask And(Mask other)
    {
        RequireSameSize(other);
        var r = new Mask(Width, Height);
        for (int i = 0; i < Data.Length; i++) r.Data[i] = Data[i] < other.Data[i] ? Data[i] : other.Data[i];
        return r;
    }

    /// <summary>this minus other (clamped at zero).</summary>
    public Mask Minus(Mask other)
    {
        RequireSameSize(other);
        var r = new Mask(Width, Height);
        for (int i = 0; i < Data.Length; i++) r.Data[i] = (byte)Math.Max(0, Data[i] - other.Data[i]);
        return r;
    }

    /// <summary>
    /// نفس نتيجة <see cref="Minus"/> بالظبط، لكن بيتكتب جوّه الماسك ده من غير ماسك جديد.
    /// بيوفر بايت/بكسل لكل قناة في التخويش (اللي كان بيطلع ماسك جديد لكل قناة).
    /// </summary>
    public void SubtractInPlace(Mask other)
    {
        RequireSameSize(other);
        for (int i = 0; i < Data.Length; i++)
        {
            int value = Data[i] - other.Data[i];
            Data[i] = value > 0 ? (byte)value : (byte)0;
        }
    }

    public Mask Inverted()
    {
        var r = new Mask(Width, Height);
        for (int i = 0; i < Data.Length; i++) r.Data[i] = (byte)(255 - Data[i]);
        return r;
    }

    public static Mask UnionAll(IEnumerable<Mask> masks)
    {
        Mask? acc = null;
        foreach (var m in masks)
        {
            if (acc is null) { acc = m.Clone(); continue; }
            if (acc.Width != m.Width || acc.Height != m.Height) throw new ArgumentException("mask size mismatch");
            for (int i = 0; i < acc.Data.Length; i++) if (m.Data[i] > acc.Data[i]) acc.Data[i] = m.Data[i];
        }
        if (acc is null) throw new ArgumentException("no masks", nameof(masks));
        return acc;
    }

    /// <summary>Pixels that are fully solid (255).</summary>
    public long CountSolid()
    {
        long n = 0;
        for (int i = 0; i < Data.Length; i++) if (Data[i] == 255) n++;
        return n;
    }

    public BoundingBox Box()
    {
        int minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1;
        for (int y = 0; y < Height; y++)
        {
            int row = y * Width;
            for (int x = 0; x < Width; x++)
            {
                if (Data[row + x] == 0) continue;
                if (x < minX) minX = x;
                if (x > maxX) maxX = x;
                if (y < minY) minY = y;
                if (y > maxY) maxY = y;
            }
        }
        return maxX < 0 ? BoundingBox.Empty : new BoundingBox(minX, minY, maxX - minX + 1, maxY - minY + 1);
    }

    private void RequireSameSize(Mask other)
    {
        if (other.Width != Width || other.Height != Height) throw new ArgumentException("mask size mismatch");
    }
}

public readonly record struct BoundingBox(int X, int Y, int Width, int Height)
{
    public static BoundingBox Empty => new(0, 0, 0, 0);
    public bool IsEmpty => Width <= 0 || Height <= 0;
    public int Right => X + Width;
    public int Bottom => Y + Height;
}
