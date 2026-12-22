using System.Text;

namespace Illyaverse.Transfiguration;

// The one value a player who installs the DLL by hand has to provide. It lives beside game.ini
// as a plain line, so it can also be written with a text editor when the in-game page is missing.
internal static class ServerSetting
{
    internal const string Filename = "illyaverse.ini";
    private const string key = "Server";
    private const int maximumBytes = 4096;

    // The DLL sits in <game data>/rulesets, so its own location identifies the data folder.
    internal static string? LibraryRoot(string assemblyLocation)
    {
        if (assemblyLocation.Length == 0) return null;
        var rulesets = Path.GetDirectoryName(Path.GetFullPath(assemblyLocation));
        return rulesets is not null && string.Equals(Path.GetFileName(rulesets), "rulesets", ClientAssemblyPath.Comparison)
            ? Path.GetDirectoryName(rulesets) : null;
    }

    // Null means that no server was chosen: the game stays exactly as the official build made it.
    internal static string? Read(string root)
    {
        var path = Path.Combine(root, Filename);
        if (!File.Exists(path)) return null;
        if (new FileInfo(path).Length > maximumBytes) throw SafeStartupDiagnostic.Rejection("server_endpoint_invalid");
        foreach (var line in File.ReadAllLines(path, Encoding.UTF8))
        {
            var equals = line.IndexOf('=');
            if (equals < 0 || line.TrimStart().StartsWith('#') || !line[..equals].Trim().Equals(key, StringComparison.OrdinalIgnoreCase)) continue;
            var value = line[(equals + 1)..].Trim();
            return value.Length == 0 ? null : Normalize(value);
        }
        return null;
    }

    internal static void Write(string root, string? origin)
    {
        var path = Path.Combine(root, Filename);
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, "# Illyaverse server used by the Transfiguration ruleset DLL. Leave empty to play on the official server.\n"
            + key + " = " + origin + "\n", new UTF8Encoding(false));
        File.Move(temporary, path, overwrite: true);
    }

    // People type "example.com". Everything beyond a missing scheme goes through the same strict
    // origin parser as a launcher session: HTTPS only and never an official osu! host.
    internal static string Normalize(string supplied)
    {
        var value = supplied.Trim();
        if (!value.Contains("://", StringComparison.Ordinal)) value = "https://" + value;
        return DeploymentOrigin.Parse(value).Origin;
    }
}
