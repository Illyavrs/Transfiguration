using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using osu.Framework.Bindables;
using osu.Framework.Configuration;
using osu.Framework.Platform;
using osu.Game;
using osu.Game.Configuration;
using osu.Game.Online;
using osu.Game.Online.API;

namespace Illyaverse.Transfiguration;

internal static class AccountConfigIsolation
{
    internal const string Filename = AuthConfigFiles.Filename;
    private const BindingFlags instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly ConditionalWeakTable<OsuConfigManager, ConfigState> configs = new();
    private static readonly object fileGate = new();
    [ThreadStatic] private static ConfigScope? current;
    private static string libraryRoot = string.Empty;
    // Enum constants are compiled into this DLL as numbers. Resolve them by name so that a setting
    // added upstream can never make the bridge read or write a different one.
    private static readonly Dictionary<string, OsuSetting> settings = new(StringComparer.Ordinal);
    private static FieldInfo storageField = null!;
    private static FieldInfo valuesField = null!;
    private static MethodInfo filenameGetter = null!;
    internal static ConstructorInfo ConfigConstructor { get; private set; } = null!;
    // Found by what it takes, so an added or reordered parameter in a client update still matches.
    internal static ConstructorInfo ApiConstructor => typeof(APIAccess).GetConstructors().Single(candidate => candidate.GetParameters() is var parameters
        && parameters.Any(parameter => parameter.ParameterType == typeof(OsuConfigManager))
        && parameters.Any(parameter => parameter.ParameterType == typeof(EndpointConfiguration)));
    internal static MethodInfo PerformLoad { get; private set; } = null!;
    internal static MethodInfo PerformSave { get; private set; } = null!;
    internal static MethodInfo ReadStream { get; private set; } = null!;
    internal static MethodInfo SafeWriteStream { get; private set; } = null!;
    private sealed class ConfigState { internal bool Loaded, ReadIntercepted; }
    private sealed class ConfigScope(OsuConfigManager config, Storage storage, string root, bool saving, bool untracked) : IDisposable
    {
        internal readonly OsuConfigManager Config = config;
        internal readonly Storage Storage = storage;
        internal readonly string Root = root;
        internal readonly bool Saving = saving;
        // A hand-installed DLL loads after the official config: until the API is created its saves are stock.
        internal readonly bool Untracked = untracked;
        internal readonly ConfigScope? Previous = current;
        internal MemoryStream? Serialized;
        private bool disposed;
        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            current = Previous;
            Monitor.Exit(fileGate);
        }
    }

    internal static void VerifyContracts(string effectiveLibraryRoot)
    {
        libraryRoot = effectiveLibraryRoot;
        var closedIni = typeof(IniConfigManager<OsuSetting>);
        if (typeof(OsuConfigManager).BaseType != closedIni) fail("config_base_incompatible");
        filenameGetter = closedIni.GetProperty("Filename", instance)?.GetMethod!;
        storageField = closedIni.GetField("storage", instance)!;
        valuesField = typeof(ConfigManager<OsuSetting>).GetField("ConfigStore", instance)!;
        PerformLoad = closedIni.GetMethod("PerformLoad", instance)!;
        PerformSave = closedIni.GetMethod("PerformSave", instance)!;
        ReadStream = typeof(NativeStorage).GetMethod("GetStream", [typeof(string), typeof(FileAccess), typeof(FileMode)])!;
        SafeWriteStream = typeof(Storage).GetMethod("CreateFileSafely", [typeof(string)])!;
        ConfigConstructor = typeof(OsuConfigManager).GetConstructor([typeof(Storage)])!;
        if (filenameGetter?.ReturnType != typeof(string) || !filenameGetter.IsVirtual || filenameGetter.DeclaringType != closedIni
            || storageField?.FieldType != typeof(Storage) || !storageField.IsInitOnly
            || valuesField?.FieldType != typeof(Dictionary<OsuSetting, IBindable>) || !valuesField.IsInitOnly
            || PerformLoad?.ReturnType != typeof(void) || PerformLoad.DeclaringType != closedIni || !PerformLoad.IsVirtual || PerformLoad.GetParameters().Length != 0
            || PerformSave?.ReturnType != typeof(bool) || PerformSave.DeclaringType != closedIni || !PerformSave.IsVirtual || PerformSave.GetParameters().Length != 0
            || ReadStream?.ReturnType != typeof(Stream) || ReadStream.DeclaringType != typeof(NativeStorage) || !ReadStream.IsVirtual
            || SafeWriteStream?.ReturnType != typeof(Stream) || SafeWriteStream.DeclaringType != typeof(Storage) || SafeWriteStream.IsVirtual
            || ConfigConstructor is null || ApiConstructor is null) fail("config_contract_incompatible");
        settings.Clear();
        foreach (var key in AuthConfigFiles.Keys)
            settings.Add(key, Enum.TryParse<OsuSetting>(key, out var setting) ? setting : throw SafeStartupDiagnostic.Rejection("contract_validation_failed"));
    }

    private static void ConfigConstructorPrefix(OsuConfigManager __instance, Storage storage)
    {
        requireExactManager(__instance);
        requireStorage(storage);
        configs.Add(__instance, new ConfigState());
    }

    private static void ConfigConstructorPostfix(OsuConfigManager __instance)
    {
        requireStorage(storageField.GetValue(__instance) as Storage);
        if (!configs.TryGetValue(__instance, out var state) || !state.ReadIntercepted
            || filenameGetter.Invoke(__instance, null) as string != "game.ini") fail("config_not_isolated");
        state.Loaded = true;
    }

    private static void LoadPrefix(object __instance, ref ConfigScope? __state) => beginScope(__instance, false, ref __state);
    private static void SavePrefix(object __instance, ref ConfigScope? __state) => beginScope(__instance, true, ref __state);

    private static void beginScope(object configObject, bool saving, ref ConfigScope? state)
    {
        // Closed generic methods may share machine code with unrelated managers.
        if (configObject is not OsuConfigManager config) return;
        requireExactManager(config);
        var storage = storageField.GetValue(config) as Storage;
        // Without the launcher the player may still move the library, so follow the live storage.
        var root = Standalone.Active ? storageRoot(storage) : libraryRoot;
        if (!Standalone.Active) requireStorage(storage);
        Monitor.Enter(fileGate);
        var isTracked = configs.TryGetValue(config, out var tracked) && (!saving || tracked.Loaded);
        if (!isTracked && !Standalone.Active)
        {
            Monitor.Exit(fileGate);
            fail("config_not_isolated");
        }
        state = new ConfigScope(config, storage!, root, saving, !isTracked);
        current = state;
    }

    private static void ScopeFinalizer(ConfigScope? __state) => __state?.Dispose();

    private static bool ReadStreamPrefix(NativeStorage __instance, string __0, FileAccess __1, FileMode __2, ref Stream __result)
    {
        var scope = current;
        if (scope is null || scope.Saving || scope.Untracked) return true;
        if (!string.Equals(ClientAssemblyPath.Canonical(__instance.GetFullPath(__0)),
                ClientAssemblyPath.Canonical(Path.Combine(scope.Root, "game.ini")), ClientAssemblyPath.Comparison)) return true;
        if (__1 != FileAccess.Read || __2 != FileMode.OpenOrCreate) fail("config_load_unverified");
        var account = AuthConfigFiles.ReadAccount(scope.Root, NetworkPolicy.Website);
        var shared = AuthConfigFiles.Partition(AuthConfigFiles.Read(scope.Root, "game.ini"), accountKey);
        __result = new MemoryStream(AuthConfigFiles.ForLoad(shared, account), writable: false);
        configs.GetValue(scope.Config, _ => throw new InvalidOperationException()).ReadIntercepted = true;
        return false;
    }

    private static bool SafeWritePrefix(Storage __instance, string __0, ref Stream __result)
    {
        var scope = current;
        if (scope is null || !scope.Saving || scope.Untracked) return true;
        if (!ReferenceEquals(__instance, scope.Storage) || __0 != "game.ini" || scope.Serialized is not null) fail("config_save_unverified");
        scope.Serialized = new MemoryStream();
        __result = scope.Serialized;
        return false;
    }

    private static void SavePostfix(ConfigScope? __state, ref bool __result)
    {
        if (__state is null || __state.Untracked || !__result) return;
        var libraryRoot = __state.Root;
        try
        {
            if (__state.Serialized is null) fail("config_save_unverified");
            var oldAuth = AuthConfigFiles.Read(libraryRoot, Filename, 64 * 1024);
            _ = AuthConfigFiles.ReadAccount(libraryRoot, NetworkPolicy.Website); // malformed stores are never silently replaced.
            var shared = AuthConfigFiles.Partition(AuthConfigFiles.Read(libraryRoot, "game.ini"), accountKey);
            var config = __state.Config;
            var rememberUsername = config.Get<bool>(settings["SaveUsername"]);
            var rememberToken = config.Get<bool>(settings["SavePassword"]);
            // Native logout handlers can assign null to string bindables; the
            // stock serializer represents those values as an empty INI value.
            var account = new AuthConfigFiles.Account(rememberUsername ? config.Get<string>(settings["Username"]) ?? string.Empty : string.Empty,
                rememberToken ? config.Get<string>(settings["Token"]) ?? string.Empty : string.Empty, rememberUsername, rememberToken,
                config.Get<bool>(settings["WasSupporter"]), ((Dictionary<OsuSetting, IBindable>)valuesField.GetValue(config)!)[settings["UserOnlineStatus"]].ToString(null, System.Globalization.CultureInfo.InvariantCulture),
                config.Get<bool>(settings["PMFriendsOnly"]));
            var merged = AuthConfigFiles.ForSave(__state.Serialized!.ToArray(), shared, accountKey);
            AuthConfigFiles.Write(libraryRoot, Filename, AuthConfigFiles.Encode(libraryRoot, NetworkPolicy.Website, account), oldAuth);
            AuthConfigFiles.Write(libraryRoot, "game.ini", merged, shared.Bytes);
        }
        catch { __result = false; }
    }

    private static void ApiConstructorPrefix(object[] __args)
    {
        var config = __args.OfType<OsuConfigManager>().Single();
        var endpoints = __args.OfType<EndpointConfiguration>().Single();
        // Before APIAccess reads credentials or starts its background worker.
        requireExactManager(config);
        requireStorage(storageField.GetValue(config) as Storage);
        if (!configs.TryGetValue(config, out var state) || !state.Loaded || !state.ReadIntercepted
            || filenameGetter.Invoke(config, null) as string != "game.ini") fail("config_not_isolated");
        if (!privateEndpoints(endpoints)) fail("api_config_not_private");
    }

    private static bool privateEndpoints(EndpointConfiguration endpoints) => endpoints.APIUrl == NetworkPolicy.Api
        && endpoints.WebsiteUrl == NetworkPolicy.Website && endpoints.APIClientID == NetworkPolicy.ClientId
        && endpoints.APIClientSecret == NetworkPolicy.ClientSecret;

    // Hand-installed DLL: the stock config, including an official session, is already in memory.
    // Replace those values before APIAccess reads them. The official lines stay in game.ini because
    // every later save goes through the same partition as a launcher session.
    private static void StandaloneApiConstructorPrefix(object[] __args)
    {
        var config = __args.OfType<OsuConfigManager>().Single();
        if (!privateEndpoints(__args.OfType<EndpointConfiguration>().Single()))
        {
            Standalone.Release();
            return;
        }
        requireExactManager(config);
        lock (fileGate)
        {
            if (configs.TryGetValue(config, out _)) return;
            // An unreadable private store means signed out, never the official account.
            var account = AuthConfigFiles.Account.Empty;
            try { account = AuthConfigFiles.ReadAccount(storageRoot(storageField.GetValue(config) as Storage), NetworkPolicy.Website); }
            catch (Exception) { }
            configs.Add(config, new ConfigState { Loaded = true, ReadIntercepted = true });
            var values = (Dictionary<OsuSetting, IBindable>)valuesField.GetValue(config)!;
            foreach (var key in AuthConfigFiles.Keys)
                ((IParseable)values[settings[key]]).Parse(account.Value(key), System.Globalization.CultureInfo.InvariantCulture);
            // Fail closed: nothing after this point may still hold the official credentials.
            if (config.Get<string>(settings["Token"]) != account.Token || config.Get<string>(settings["Username"]) != account.Username)
                fail("config_not_isolated");
        }
    }

    private static string storageRoot(Storage? storage) => storage is null ? throw SafeStartupDiagnostic.Rejection("contract_validation_failed")
        : Path.TrimEndingDirectorySeparator(ClientAssemblyPath.Canonical(storage.GetFullPath(".")));

    private static string? accountKey(string key) => Enum.TryParse<OsuSetting>(key, out var setting)
        && AuthConfigFiles.Keys.Contains(setting.ToString(), StringComparer.Ordinal) ? setting.ToString() : null;

    private static void requireExactManager(OsuConfigManager config)
    {
        if (config is null || config.GetType() != typeof(OsuConfigManager)) fail("config_manager_unverified");
    }

    private static void requireStorage(Storage? storage)
    {
        if (storage is null || !string.Equals(ClientAssemblyPath.Canonical(storage.GetFullPath(".")),
                libraryRoot, ClientAssemblyPath.Comparison)) fail("config_storage_unverified");
    }

    [DoesNotReturn]
    private static void fail(string reason) => throw new InvalidOperationException("transfiguration_" + reason);
}
