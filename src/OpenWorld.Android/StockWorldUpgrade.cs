using System.Security.Cryptography;
using System.Text;

namespace OpenWorld.AndroidApp;

/// <summary>Installs the crafting book into the exact Android build 3 stock
/// world, without overwriting a player, custom map, or custom recipe.</summary>
internal static class StockWorldUpgrade
{
    private const string Build3StockMap = "ffc5429efc8f21e7b904c11a31f88fda39b69241c32d967dd84d0e73d871bcc8";
    private const string BookAsset = "items/crafting_book.json";
    private const string MapAnchor = "wall 0 1 1 3 0 4 wood a wardrobe\r\n";
    private const string Addition = "# Find the crafting book on the bedroom floor, one step north of spawn.\r\nitem crafting_book 6 5 0\r\n";
    private static readonly (string Id, string Hash, string Category)[] Recipes =
    [
        ("arm_splint", "747206e1754cf76ea3681a5947c3f08e442434cfcb0a0ce77e2ae89219437772", "First aid"),
        ("clay", "4f6b36f649133aa9dc5c6883a1551888c4298f0fff16638431c7c4a32791b6c1", "Materials"),
        ("head_support", "ff96847673b437443f6be6204be323658880a08efa58bf9a6395dfc2e2e88ed3", "First aid"),
        ("leg_brace", "efd3dcba2169c2189dd7c082e241bf11eb793a4c8dfbd48df8ab1a12e0e08d5c", "First aid"),
        ("pot", "be1b44d9abd9d35cf7c32ca021ff936ac141c6fdca53d648e3f5e46be990366e", "Containers"),
        ("rib_support", "0239f4157536607b5b3824cb9b855adf3ec8f6e6caa7a1cc97da7f148cdf7a14", "First aid"),
    ];

    internal static bool AddCraftingBook(string root, Func<string, Stream> openAsset)
    {
        string map = Path.Combine(root, "map", "starting.map");
        byte[]? oldMap = ReadStock(map, Build3StockMap);
        if (oldMap is null) return false;
        string oldText = Encoding.UTF8.GetString(oldMap);
        if (!oldText.Contains(MapAnchor, StringComparison.Ordinal)) return false;

        using Stream bookStream = openAsset(BookAsset);
        using var buffer = new MemoryStream();
        bookStream.CopyTo(buffer);
        byte[] book = buffer.ToArray();
        string bookPath = Path.Combine(root, "items", "crafting_book.json");
        if (File.Exists(bookPath) && !File.ReadAllBytes(bookPath).AsSpan().SequenceEqual(book)) return false;
        if (!File.Exists(bookPath)) ReplaceFile(bookPath, book);

        foreach (var (id, hash, category) in Recipes)
        {
            string path = Path.Combine(root, "recipes", id + ".json");
            if (ReadStock(path, hash) is not { } original) continue;
            string text = Encoding.UTF8.GetString(original);
            string anchor = $"\"recipe\": \"{id}\",\r\n";
            if (text.Contains(anchor, StringComparison.Ordinal))
                ReplaceFile(path, Encoding.UTF8.GetBytes(text.Replace(anchor, anchor + $"  \"category\": \"{category}\",\r\n", StringComparison.Ordinal)));
        }

        // Finish with the map. If the interruption happened earlier, the next
        // launch sees the original map and can safely resume missing work.
        ReplaceFile(map, Encoding.UTF8.GetBytes(oldText.Replace(MapAnchor, MapAnchor + Addition, StringComparison.Ordinal)));
        return true;
    }

    private static byte[]? ReadStock(string path, string expectedSha)
    {
        if (!File.Exists(path)) return null;
        byte[] bytes = File.ReadAllBytes(path);
        return Convert.ToHexString(SHA256.HashData(bytes)).Equals(expectedSha, StringComparison.OrdinalIgnoreCase) ? bytes : null;
    }

    private static void ReplaceFile(string path, byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string staging = path + ".crafting-upgrade";
        using (var file = new FileStream(staging, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            file.Write(bytes);
            file.Flush(flushToDisk: true);
        }
        File.Move(staging, path, overwrite: true);
    }
}
