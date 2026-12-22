using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;

// Runs the real game with its real startup order in a windowless host: the stock ruleset store loads
// the DLL from the rulesets folder, exactly as it does for a player. All other traffic is sent to a
// local proxy address that only records it, so nothing can reach an official or public server.
internal static class StandaloneProof
{
    internal const string Origin = "http://127.0.0.1:18376";
    internal const string PrivateAccess = "proof-private-access", OfficialAccess = "proof-official-access-never-sent";
    internal static readonly ConcurrentQueue<(string Method, string Path, string? Authorization)> Requests = new();
    internal static readonly ConcurrentQueue<string> Escaped = new();

    internal static async Task<int> Run(string bridge, string native, string data, string scenario)
    {
        native = Path.GetFullPath(native);
        data = Path.GetFullPath(data);
        if (!Path.GetFileName(data).StartsWith("data-transfiguration-proof", StringComparison.Ordinal)) throw new ArgumentException("Proof data directory required");
        if (Directory.Exists(data)) Directory.Delete(data, recursive: true);
        Directory.CreateDirectory(Path.Combine(data, "rulesets"));
        var installed = Path.Combine(data, "rulesets", "osu.Game.Rulesets.Transfiguration.dll");
        File.Copy(bridge, installed);
        var expiry = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds();
        var officialLines = $"Username = proof-official-user\nToken = {OfficialAccess}|{expiry}|proof-official-refresh\nSaveUsername = True\nSavePassword = True\n";
        File.WriteAllText(Path.Combine(data, "game.ini"), officialLines + "ShowFirstRunSetup = False\n");
        if (scenario != "none") File.WriteAllText(Path.Combine(data, "illyaverse.ini"), "Server = " + (scenario == "invalid" ? "http://illya.test" : "illya.test") + "\n");
        File.WriteAllText(Path.Combine(data, "auth.illyaverse.json"), JsonSerializer.Serialize(new
        {
            protocol = 1,
            profiles = new Dictionary<string, object>
            {
                [Origin] = new { username = "proof-private-user", token = $"{PrivateAccess}|{expiry}|proof-private-refresh", saveUsername = true, savePassword = true, wasSupporter = false, userOnlineStatus = "Online", pmFriendsOnly = false }
            }
        }));
        Environment.SetEnvironmentVariable("HTTPS_PROXY", "http://127.0.0.1:18377");
        Environment.SetEnvironmentVariable("HTTP_PROXY", "http://127.0.0.1:18377");
        Environment.SetEnvironmentVariable("NO_PROXY", "127.0.0.1");
        Environment.SetEnvironmentVariable("OSU_DISABLE_ERROR_REPORTING", "1");
        Environment.SetEnvironmentVariable("ILLYAVERSE_FIXTURE_INCOMPATIBLE", scenario == "incompatible" ? "1" : null);

        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls(Origin);
        await using var server = builder.Build();
        server.Run(context =>
        {
            Requests.Enqueue((context.Request.Method, context.Request.Path, context.Request.Headers.Authorization));
            if (context.Request.Path.Value is "/api/v2/me/" or "/api/v2/me")
                return context.Response.WriteAsJsonAsync(new { id = 7, username = "proof-private-user", country_code = "TW", statistics = new { }, session_verified = true });
            context.Response.StatusCode = 404;
            return Task.CompletedTask;
        });
        await server.StartAsync();
        var proxy = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 18377);
        proxy.Start();
        _ = Task.Run(async () =>
        {
            while (true)
            {
                using var client = await proxy.AcceptTcpClientAsync();
                var buffer = new byte[512];
                var read = await client.GetStream().ReadAsync(buffer);
                Escaped.Enqueue(Encoding.ASCII.GetString(buffer, 0, read).Split('\r')[0]);
            }
        });

        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            var file = Path.Combine(native, name.Name + ".dll");
            return File.Exists(file) ? context.LoadFromAssemblyPath(file) : null;
        };
        foreach (var name in new[] { "Osu", "Taiko", "Catch", "Mania" })
            AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(native, $"osu.Game.Rulesets.{name}.dll"));
        var checks = StandaloneGame.Play(data, scenario);

        // The game has exited and written its preferences for the last time.
        var saved = File.ReadAllLines(Path.Combine(data, "game.ini"));
        void require(bool value, string name)
        {
            if (!value) throw new InvalidOperationException("FAIL " + name);
            checks++;
            Console.WriteLine("PASS " + name);
        }
        foreach (var line in officialLines.TrimEnd().Split('\n'))
            require(saved.Contains(line), "official account line is still in game.ini: " + line.Split(' ')[0]);
        require(!File.ReadAllText(Path.Combine(data, "game.ini")).Contains(PrivateAccess), "the private session is never written to game.ini");
        require(!Requests.Any(request => request.Authorization?.Contains("official") == true), "the official session never reaches the private server");
        require(!File.Exists(installed + ".broken") && File.Exists(installed), "the game did not disable the DLL");
        Console.WriteLine($"Blocked or proxied destinations: {string.Join(" | ", Escaped.Distinct().Take(8))}");
        if (scenario == "connected")
            require(Escaped.All(line => line.Contains("github", StringComparison.Ordinal)), "nothing except the client's own update check leaves for another host");
        Console.WriteLine($"PASS {checks} standalone checks ({scenario}); headless stock game, no window, player data or public network");
        return 0;
    }
}
