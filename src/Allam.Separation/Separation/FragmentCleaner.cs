using System.Globalization;
using Allam.Separation.Core;

namespace Allam.Separation.Separation;

/// <summary>
/// صفر شظايا: كل جزيرة حبر أصغر من الحد (٥٠ بكسل افتراضيًا) بتتشال، والبكسلات
/// المعزولة اللي مالهاش جار على المحاور بتتنضف — عشان الشبلونة ماتطلعش مليانة نقط
/// مالها معنى على المكبس.
/// </summary>
public static class FragmentCleaner
{
    public sealed record FragmentReport(
        int Channels,
        long PixelsBefore,
        long PixelsAfter,
        int IslandsBefore,
        int IslandsAfter,
        int IslandsRemoved,
        long PixelsRemoved,
        int MinIslandPixels)
    {
        public string Summary =>
            $"شظايا: {(IslandsRemoved).ToString("N0", CultureInfo.InvariantCulture)} جزيرة اتشالت (من {(IslandsBefore).ToString("N0", CultureInfo.InvariantCulture)} لـ{(IslandsAfter).ToString("N0", CultureInfo.InvariantCulture)}) · "
            + $"{(PixelsRemoved).ToString("N0", CultureInfo.InvariantCulture)} بكسل ({(PixelsBefore - PixelsRemoved).ToString("N0", CultureInfo.InvariantCulture)} باقي) · الحد {MinIslandPixels} بكسل";
    }

    /// <summary>بينضف قناع واحد ويرجّع عدد الجزر اللي اتشالت والبكسل اللي اتشال.</summary>
    public static Mask Clean(Mask source, int minIslandPixels, bool edgeCleanup,
        out int islandsBefore, out int islandsAfter, out long removedPixels)
    {
        var width = source.Width;
        var height = source.Height;
        var result = source.Clone();
        var seen = new bool[width * height];
        var stack = new Stack<int>();
        var island = new List<int>();
        islandsBefore = 0;
        islandsAfter = 0;
        removedPixels = 0;

        for (var start = 0; start < seen.Length; start++)
        {
            if (seen[start] || source.Data[start] == 0) continue;
            island.Clear();
            stack.Push(start);
            seen[start] = true;
            while (stack.Count > 0)
            {
                var index = stack.Pop();
                island.Add(index);
                var x = index % width;
                var y = index / width;
                if (x > 0) Push(index - 1);
                if (x < width - 1) Push(index + 1);
                if (y > 0) Push(index - width);
                if (y < height - 1) Push(index + width);
            }

            islandsBefore++;
            if (island.Count >= minIslandPixels)
            {
                islandsAfter++;
                continue;
            }

            foreach (var index in island)
            {
                result.Data[index] = 0;
                removedPixels++;
            }

            void Push(int neighbour)
            {
                if (seen[neighbour] || source.Data[neighbour] == 0) return;
                seen[neighbour] = true;
                stack.Push(neighbour);
            }
        }

        if (edgeCleanup)
        {
            // بكسل مالوش جار على المحاور = ضوضاء، حتى لو جزيرته كبيرة.
            for (var y = 1; y < height - 1; y++)
            {
                for (var x = 1; x < width - 1; x++)
                {
                    var index = y * width + x;
                    if (result.Data[index] == 0) continue;
                    if (result.Data[index - 1] != 0 || result.Data[index + 1] != 0
                        || result.Data[index - width] != 0 || result.Data[index + width] != 0) continue;
                    result.Data[index] = 0;
                    removedPixels++;
                }
            }
        }

        return result;
    }

    /// <summary>بينضف كل القنوات ويرجّع تقرير واحد.</summary>
    public static FragmentReport CleanAll(IReadOnlyList<SeparationChannel> channels,
        SeparationOptions.CleanupOptions options)
    {
        long before = 0;
        long after = 0;
        long removed = 0;
        var islandsBefore = 0;
        var islandsAfter = 0;
        var cleaned = 0;

        foreach (var channel in channels)
        {
            var pixels = channel.Coverage.CountNonZero();
            if (pixels == 0) continue;
            var mask = Clean(channel.Coverage, options.MinIslandPixels, options.EdgeCleanup,
                out var islandsIn, out var islandsOut, out var removedHere);
            Buffer.BlockCopy(mask.Data, 0, channel.Coverage.Data, 0, mask.Data.Length);
            before += pixels;
            after += pixels - removedHere;
            removed += removedHere;
            islandsBefore += islandsIn;
            islandsAfter += islandsOut;
            cleaned++;
        }

        return new FragmentReport(cleaned, before, after, islandsBefore, islandsAfter,
            islandsBefore - islandsAfter, removed, options.MinIslandPixels);
    }
}
