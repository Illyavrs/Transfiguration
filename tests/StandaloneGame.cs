using System.Reflection;
using osu.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Platform;
using osu.Framework.Testing;
using osu.Game;
using osu.Game.Configuration;
using osu.Game.Graphics.UserInterfaceV2;
using osu.Game.Online.API;
using osu.Game.Overlays;
using osu.Game.Overlays.Settings;
using osu.Game.Overlays.Toolbar;
using osu.Game.Rulesets;

internal static class StandaloneGame
{
    private static int checks;
    private static void require(bool value, string name)
    {
        if (!value) throw new InvalidOperationException("FAIL " + name);
        checks++;
        Console.WriteLine("PASS " + name);
    }

    internal static int Play(string data, string scenario)
    {
        // Release builds upgrade every address to TLS; the loopback fixture has no certificate.
        typeof(Game).Assembly.GetType("osu.Framework.FrameworkEnvironment", true)!.GetProperty("AllowInsecureRequests")!.SetValue(null, true);
        using var host = new ProofHost(data);
        var game = new ProofGame(data, scenario);
        host.Run(game);
        if (game.Failure is not null) throw new InvalidOperationException("standalone game check failed", game.Failure);
        if (!game.Finished) throw new InvalidOperationException("FAIL the game ended before its checks");
        return checks;
    }

    private sealed class ProofHost(string data) : HeadlessGameHost(Path.GetFileName(data), new HostOptions(), realtime: false)
    {
        public override IEnumerable<string> UserStoragePaths => [Path.GetDirectoryName(data)!];
    }

    private sealed partial class ProofGame(string data, string scenario) : OsuGame
    {
        private const string shortName = "illyaverse-transfiguration";
        internal Exception? Failure;
        internal bool Finished;
        private DateTime started;
        private int stage;

        protected override void LoadComplete()
        {
            base.LoadComplete();
            started = DateTime.UtcNow;
        }

        protected override void Update()
        {
            base.Update();
            if (Finished || Failure is not null) return;
            try
            {
                if (DateTime.UtcNow - started > TimeSpan.FromSeconds(25)) throw new TimeoutException("stage " + stage + "; API " + API.State.Value);
                step();
            }
            catch (Exception exception) { Failure = exception; Exit(); }
        }

        private void step()
        {
            var connected = scenario == "connected";
            switch (stage)
            {
                case 0:
                    var info = RulesetStore.AvailableRulesets.Single(ruleset => ruleset.ShortName == shortName);
                    require(info.Available && RulesetStore.AvailableRulesets.Count() == 5, "the stock ruleset store accepts the DLL beside the four game modes");
                    require(API.Endpoints.APIUrl == (connected ? StandaloneProof.Origin : "https://osu.ppy.sh"), "API address is " + (connected ? "the configured server" : "official"));
                    require(API.Endpoints.SpectatorUrl.StartsWith(connected ? StandaloneProof.Origin : "https://spectator.osu.ppy.sh/"), "real-time address follows the same choice");
                    require(LocalConfig.Get<string>(OsuSetting.Token).StartsWith(connected ? StandaloneProof.PrivateAccess : StandaloneProof.OfficialAccess), "the matching saved session is active");
                    require(LocalConfig.Get<string>(OsuSetting.Username) == (connected ? "proof-private-user" : "proof-official-user"), "the matching account name is active");
                    var bridge = AppDomain.CurrentDomain.GetAssemblies().Single(assembly => assembly.GetName().Name == "osu.Game.Rulesets.Transfiguration");
                    var status = bridge.GetType("Illyaverse.Transfiguration.Standalone", true)!.GetProperty("Status", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!.ToString();
                    require(status == scenario switch { "connected" => "Connected", "none" => "NoServer", "invalid" => "InvalidServer", _ => "Incompatible" }, "status is " + status);
                    var guard = bridge.GetType("Illyaverse.Transfiguration.Guard", true)!;
                    var skipped = (List<string>)guard.GetField("SkippedFeatures", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
                    require(skipped.Count == 0, "no optional feature was skipped" + string.Concat(skipped.Select(name => " " + name)));
                    require(connected == (((System.Collections.ICollection)guard.GetField("patched", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!).Count > 0),
                        connected ? "connection patches are installed" : "no connection patch remains in an official client");
                    // A changed preference makes the game save its whole configuration.
                    LocalConfig.SetValue(OsuSetting.ShowStoryboard, false);
                    stage++;
                    break;
                case 1:
                    if (connected && API.State.Value != APIState.Online) return;
                    if (this.ChildrenOfType<ToolbarRulesetSelector>().SingleOrDefault() is not { IsLoaded: true } selector || selector.Items.Count == 0
                        || this.ChildrenOfType<SettingsOverlay>().SingleOrDefault() is not { IsLoaded: true } settings) return;
                    require(selector.Items.Count == 4 && selector.Items.All(item => item.ShortName != shortName), "the mode selector lists only the four game modes");
                    if (connected)
                    {
                        require(API.LocalUser.Value.Id == 7, "the remembered private session signs in on the configured server");
                        require(StandaloneProof.Requests.Any(request => request.Path.StartsWith("/api/v2/me") && request.Authorization == "Bearer " + StandaloneProof.PrivateAccess), "the private token was used");
                    }
                    settings.Show();
                    stage++;
                    break;
                case 2:
                    var page = this.ChildrenOfType<RulesetSettingsSubsection>().SingleOrDefault(section => section.GetType().Name == "ServerSettingsSubsection");
                    var box = page?.ChildrenOfType<FormTextBox>().SingleOrDefault();
                    if (box is not { IsLoaded: true }) return;
                    var input = box.ChildrenOfType<TextBox>().Single();
                    var note = page!.ChildrenOfType<SettingsItemV2>().Single().Note;
                    require(box.Current.Value == (scenario is "connected" or "incompatible" ? "https://illya.test" : string.Empty), "the settings page shows the configured server");
                    Console.WriteLine("Note: " + note.Value?.Text);
                    commit(input, "http://play.example.test");
                    require(note.Value?.Type == SettingsNote.Type.Warning && !saved().Contains("play.example"), "an address without TLS is refused and not saved");
                    commit(input, "https://osu.ppy.sh");
                    require(note.Value?.Type == SettingsNote.Type.Warning && !saved().Contains("ppy.sh"), "an official address is refused");
                    commit(input, "Play.Example.test");
                    require(note.Value?.Type == SettingsNote.Type.Informational && saved().Contains("Server = https://play.example.test\n"), "a plain host name is saved as an HTTPS origin");
                    require(API.Endpoints.APIUrl == (connected ? StandaloneProof.Origin : "https://osu.ppy.sh"), "a running game never changes its server");
                    commit(input, "");
                    require(saved().Contains("Server = \n"), "an empty address returns to the official server");
                    stage++;
                    started = DateTime.UtcNow;
                    break;
                case 3:
                    if (DateTime.UtcNow - started < TimeSpan.FromSeconds(2)) return;
                    Finished = true;
                    Exit();
                    break;
            }
        }

        private string saved() => File.Exists(Path.Combine(data, "illyaverse.ini")) ? File.ReadAllText(Path.Combine(data, "illyaverse.ini")) : string.Empty;

        private static void commit(TextBox box, string value)
        {
            box.Text = value;
            typeof(TextBox).GetMethod("Commit", BindingFlags.Instance | BindingFlags.NonPublic, null, Type.EmptyTypes, null)!.Invoke(box, null);
        }
    }
}
