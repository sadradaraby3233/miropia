namespace OpenWorld.Engine.Storage;

/// <summary>Install a complete replacement from the same directory, without
/// deleting the last good copy first. This protects against a failed write or
/// interrupted process, not hardware failures or loss of the whole disk.</summary>
public static class AtomicTextFile
{
    public static bool TryWrite(string path, string contents)
    {
        string staged = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream))
                writer.Write(contents);
            File.Move(staged, path, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        finally
        {
            try { File.Delete(staged); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
