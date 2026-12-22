using System.Globalization;
using osu.Framework.Allocation;
using osu.Game.Graphics.UserInterfaceV2;
using osu.Game.Overlays.Settings;
using osu.Game.Rulesets;

namespace Illyaverse.Transfiguration;

// Settings > Illyaverse. The choice is applied at the next start: a running client never moves an
// authenticated session from one server to another.
internal sealed partial class ServerSettingsSubsection(Ruleset ruleset) : RulesetSettingsSubsection(ruleset)
{
    private static bool chinese => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh";
    private static string text(string english, string translated) => chinese ? translated : english;

    [BackgroundDependencyLoader]
    private void load()
    {
        var root = Standalone.LibraryRoot!;
        string? configured = null;
        try { configured = ServerSetting.Read(root); } catch { }
        var box = new FormTextBox
        {
            Caption = text("Server address", "伺服器位置"),
            HintText = text("Leave empty to play on the official osu! server.", "留空則使用 osu! 官方伺服器。"),
            PlaceholderText = "https://example.com",
        };
        box.Current.Value = configured ?? string.Empty;
        var item = new SettingsItemV2(box) { ShowRevertToDefaultButton = false };
        item.Note.Value = status();
        box.OnCommit += (_, _) => item.Note.Value = save(root, box.Current.Value);
        Add(item);
    }

    private static SettingsNote.Data status() => Standalone.Status switch
    {
        StandaloneStatus.Connected => info(text("Connected to ", "目前使用 ") + NetworkPolicy.Website),
        StandaloneStatus.InvalidServer => warn(text("The saved address is not valid. Playing on the official server.", "已儲存的位置無效，目前使用官方伺服器。")),
        StandaloneStatus.Incompatible => warn(text("This DLL does not support this osu! version. Playing on the official server; check for a newer DLL.",
            "這個 DLL 不支援目前的 osu! 版本，已改用官方伺服器。請確認是否有新版 DLL。")),
        StandaloneStatus.NotApplicable => warn(text("The game kept its own server.", "遊戲仍使用自己的伺服器。")),
        _ => info(text("Playing on the official server.", "目前使用官方伺服器。")),
    };

    private static SettingsNote.Data save(string root, string? supplied)
    {
        string? origin = null;
        if (!string.IsNullOrWhiteSpace(supplied))
        {
            try { origin = ServerSetting.Normalize(supplied); }
            catch { return warn(text("Not saved. Enter an HTTPS address such as https://example.com.", "尚未儲存。請輸入 HTTPS 位置，例如 https://example.com。")); }
        }
        try { ServerSetting.Write(root, origin); }
        catch { return warn(text("Not saved: the game data folder could not be written.", "尚未儲存：無法寫入遊戲資料夾。")); }
        return origin is null
            ? info(text("Saved. Restart osu! to return to the official server.", "已儲存。重新啟動 osu! 後會回到官方伺服器。"))
            : info(text("Saved. Restart osu! to connect to ", "已儲存。重新啟動 osu! 後會連線到 ") + origin);
    }

    private static SettingsNote.Data info(string value) => new(value, SettingsNote.Type.Informational);
    private static SettingsNote.Data warn(string value) => new(value, SettingsNote.Type.Warning);
}
