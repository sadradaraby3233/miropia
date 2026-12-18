using Android.App;
using Android.Content.Res;

namespace OpenWorld.AndroidApp;

internal sealed class PackagedWorld(Activity activity)
{
    private static readonly object SoundsLock = new(), WorldLock = new();

    internal string Sounds() { lock (SoundsLock) return ExtractSounds(); }
    internal string Offline() { lock (WorldLock) return ExtractOffline(); }

    private string ExtractSounds()
    {
        string cache = activity.CacheDir!.AbsolutePath;
        string root = Path.Combine(cache, "miropia-sounds");
        string marker = Path.Combine(root, ".build");
        string build = File.GetLastWriteTimeUtc(activity.ApplicationInfo!.SourceDir!).Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (File.Exists(marker) && File.ReadAllText(marker) == build) return root;
        string staging = root + ".new";
        if (Directory.Exists(staging)) Directory.Delete(staging, true);
        CopyTree(activity.Assets!, "sounds", staging);
        File.WriteAllText(Path.Combine(staging, ".build"), build);
        if (Directory.Exists(root)) Directory.Delete(root, true);
        Directory.Move(staging, root);
        return root;
    }

    private string ExtractOffline()
    {
        string root = Path.Combine(activity.FilesDir!.AbsolutePath, "local-world");
        if (!Directory.Exists(root))
        {
            string staging = root + ".new";
            if (Directory.Exists(staging)) Directory.Delete(staging, true);
            CopyTree(activity.Assets!, "world", staging);
            Directory.Move(staging, root);
        }
        else
        {
            try { StockWorldUpgrade.AddCraftingBook(root, name => activity.Assets!.Open("world/" + name)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                global::Android.Util.Log.Warn("Miropia", "Local starter world upgrade was not completed: " + ex.GetType().Name);
            }
        }
        // Never overwrite a custom map, player, or key when the app updates.
        return root;
    }

    private static void CopyTree(AssetManager assets, string assetPath, string target)
    {
        Directory.CreateDirectory(target);
        foreach (string name in assets.List(assetPath) ?? [])
        {
            string source = assetPath + "/" + name;
            string destination = Path.Combine(target, name);
            if ((assets.List(source)?.Length ?? 0) > 0) { CopyTree(assets, source, destination); continue; }
            using Stream asset = assets.Open(source);
            using FileStream output = File.Create(destination);
            asset.CopyTo(output);
        }
    }
}
