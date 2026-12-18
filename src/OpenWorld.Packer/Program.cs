using OpenWorld.Engine.Security;
using OpenWorld.Server;

// OpenWorld data tools (Phase 5). Passphrases and account keys come from
// the environment, never from arguments (shell history is a leak) and
// never from loose key files (datakey.txt / packkey.txt are retired).
//
//   pack <soundsDir> <out.owv>          OWV_PASSPHRASE
//   list <file.owv>                     OWV_PASSPHRASE
//   rekey-players <playersDir>          OW_OLD_KEY, OW_NEW_KEY
//
// rekey-players is the rotation tool: every .plinfo is read with the old
// key (including the one-time legacy-format import) and written with the
// new one. Rotate at cut-over, because the historical loose keys have
// been in version control and must be treated as known.

if (args.Length < 1)
{
    Console.Error.WriteLine("Usage: pack <soundsDir> <out.owv> | list <file.owv> | rekey-players <playersDir>");
    return 2;
}

switch (args[0])
{
    case "pack":
    {
        string pass = Environment.GetEnvironmentVariable("OWV_PASSPHRASE") ?? "";
        if (pass.Length == 0 || args.Length < 3) { Console.Error.WriteLine("Set OWV_PASSPHRASE and give <soundsDir> <out.owv>."); return 2; }
        SoundVault.Create(args[1], args[2], pass);
        Console.WriteLine($"Packed {SoundVault.ListEntries(args[2], pass).Count} entries into {args[2]}.");
        return 0;
    }
    case "list":
    {
        string pass = Environment.GetEnvironmentVariable("OWV_PASSPHRASE") ?? "";
        if (pass.Length == 0 || args.Length < 2) { Console.Error.WriteLine("Set OWV_PASSPHRASE and give <file.owv>."); return 2; }
        foreach (string entry in SoundVault.ListEntries(args[1], pass)) Console.WriteLine(entry);
        return 0;
    }
    case "rekey-players":
    {
        string oldKey = Environment.GetEnvironmentVariable("OW_OLD_KEY") ?? "";
        string newKey = Environment.GetEnvironmentVariable("OW_NEW_KEY") ?? "";
        if (oldKey.Length == 0 || newKey.Length == 0 || args.Length < 2)
        { Console.Error.WriteLine("Set OW_OLD_KEY and OW_NEW_KEY and give <playersDir>."); return 2; }
        string dir = args[1].TrimEnd('/') + "/";
        var oldReg = new AccountRegistry(); oldReg.Init(oldKey, dir);
        var newReg = new AccountRegistry(); newReg.Init(newKey, dir);
        int done = 0, failed = 0;
        foreach (string file in Directory.EnumerateFiles(dir, "*.plinfo"))
        {
            string name = Path.GetFileNameWithoutExtension(file);
            if (oldReg.Load(name, out StoredAccount account) && newReg.Save(account)) done++;
            else { failed++; Console.Error.WriteLine("could not rekey " + file); }
        }
        Console.WriteLine($"Rekeyed {done} accounts, {failed} failed.");
        return failed == 0 ? 0 : 1;
    }
    default:
        Console.Error.WriteLine("Unknown verb: " + args[0]);
        return 2;
}
