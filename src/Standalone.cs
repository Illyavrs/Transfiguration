using System.Runtime.CompilerServices;
using osu.Framework.Logging;

namespace Illyaverse.Transfiguration;

internal enum StandaloneStatus { NotLoaded, NoServer, Connected, InvalidServer, Incompatible, NotApplicable }

// Used when the DLL was placed in the game's rulesets folder and lazer was started normally. The
// ruleset store constructs BridgeRuleset before the game creates its endpoints and API client, so
// the server can still be selected here. Any problem before that point leaves the game official.
internal static class Standalone
{
    private static readonly object gate = new();
    internal static StandaloneStatus Status { get; private set; }
    internal static string? LibraryRoot { get; private set; }
    internal static bool Active { get => NetworkPolicy.Standalone; private set => NetworkPolicy.Standalone = value; }

    internal static void Start()
    {
        lock (gate)
        {
            // A launcher session is already protected; the store also constructs the ruleset repeatedly.
            if (LaunchState.Active || Status != StandaloneStatus.NotLoaded) return;
            Status = StandaloneStatus.NoServer;
            try
            {
                StartupHook.ResolveEmbeddedHarmony();
                hideRuleset();
                LibraryRoot = ServerSetting.LibraryRoot(typeof(Standalone).Assembly.Location);
                if (LibraryRoot is null) return;
                string? server;
                try { server = ServerSetting.Read(LibraryRoot); }
                catch (Exception exception)
                {
                    Status = StandaloneStatus.InvalidServer;
                    log("The configured server address was not accepted; staying on the official server.", exception);
                    return;
                }
                if (server is null) return;
                NetworkPolicy.Select(server);
                Active = true;
                install();
                Status = StandaloneStatus.Connected;
                log("Using " + NetworkPolicy.Website);
            }
            catch (Exception exception)
            {
                stop(StandaloneStatus.Incompatible);
                log("This game version is not compatible; staying on the official server.", exception);
            }
        }
    }

    // Another client that shares the rulesets folder (the tournament client) supplies its own
    // endpoints. No account was replaced yet, so removing every patch restores it completely.
    internal static void Release()
    {
        lock (gate) stop(StandaloneStatus.NotApplicable);
        log("The game did not take the configured server; staying on its own server.");
    }

    private static void stop(StandaloneStatus status)
    {
        Active = false;
        LaunchState.Active = false;
        Status = status;
        try { uninstall(); } catch { }
    }

    // Harmony types must not be resolved before the embedded resolver is registered.
    [MethodImpl(MethodImplOptions.NoInlining)] private static void install() => Guard.InitializeStandalone();
    [MethodImpl(MethodImplOptions.NoInlining)] private static void uninstall() => Guard.Uninstall();

    private static void hideRuleset()
    {
        // Cosmetic only: without it the entry is an additional, unplayable mode in the toolbar.
        try { install(); } catch (Exception exception) { log("The connection entry stays visible in the mode selector.", exception); }

        [MethodImpl(MethodImplOptions.NoInlining)] static void install() => RulesetVisibility.Install();
    }

    private static void log(string message, Exception? exception = null)
    {
        try { Logger.Log("[Illyaverse] " + message + (exception is null ? string.Empty : "\n" + exception)); }
        catch { }
    }
}
