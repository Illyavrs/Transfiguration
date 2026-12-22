<h1 align="center">Transfiguration</h1>

<p align="center">
  <strong>A managed authentication and API bridge for supported stock osu!lazer clients.</strong>
</p>

<p align="center">
  <a href="Transfiguration.csproj"><img src="https://img.shields.io/badge/C%23-.NET_10-512BD4?style=flat-square" alt="C# and .NET 10"></a>
  <a href="compatibility.json"><img src="https://img.shields.io/badge/Platform-Windows_x64-0078D4?style=flat-square" alt="Windows x64"></a>
  <a href="compatibility.linux-x64.json"><img src="https://img.shields.io/badge/Linux_x64-experimental-lightgrey?style=flat-square" alt="Linux x64 experimental"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-MIT-lightgrey?style=flat-square" alt="MIT License"></a>
</p>

Transfiguration connects an existing official lazer installation to
[Illyaverse](https://github.com/Illyavrs/Illyaverse) without rebuilding the game.
Its implementation and guards are original.

## Two ways to use it

**Kaleidoscope.** [The launcher](https://github.com/Illyavrs/Kaleidoscope) loads the DLL
from its own folder before the game starts and copies nothing into the game. The session
connects to the server chosen in the launcher or stops; it never falls back.

**Direct installation, no launcher.**

1. Put `osu.Game.Rulesets.Transfiguration.dll` in the `rulesets` folder of the osu! data
   folder (osu! settings can open that folder).
2. Start osu!lazer, search the settings for **Illyaverse** and enter the server address.
3. Restart osu!lazer and sign in with the account of that server.

The address is stored as `Server = https://…` in `illyaverse.ini` next to `game.ini`, and can
be written with a text editor. An empty address, an invalid one or an osu! release that the
DLL cannot protect starts an ordinary official session, and the settings page says so.
Official sign-in data stays in `game.ini` and is never sent to the private server; an
official session never receives private sign-in data. It adds no playable ruleset.

- **Check structure, not versions:** the DLL inspects the members it needs in the running
  client. If a required one is missing, no patch stays installed: a launcher session stops
  and a direct installation plays on the official servers. Conveniences such as previews,
  website links, Relax boards or the welcome message are switched off one by one instead.
  HTTP/WebSocket guards fix one private HTTPS origin per start, refuse other destinations
  and retain TLS verification. A direct installation also permits osu!'s own GitHub update check.
- **Isolate accounts:** private credentials use `auth.illyaverse.json`, partitioned
  by server origin. Shared `game.ini` preserves official account lines and gameplay
  preferences.
- **Reuse the library:** existing `client.realm` and `files/` need no copy or
  reimport. Use one game session per data directory; concurrent external
  configuration replacement is unsupported and in-game data migration is disabled.

Selected reads support Normal/Relax context. Explicit logout requests current-session
revocation; automatic failures and disconnects do not. See
[connection setup](https://github.com/Illyavrs/Illyaverse/blob/main/docs/connection.md)
and the [protocol contract](https://github.com/Illyavrs/Illyaverse/blob/main/docs/protocol-compatibility.md).

## Compatibility and verification

Any later lazer release may be used. [`compatibility.json`](compatibility.json) records the
build that the DLL is compiled against, which must be the **oldest** supported client: .NET
refuses a DLL that refers to a newer `osu.Game` than the one running.

| Dependency | Compiled against |
| --- | --- |
| Stock lazer (`osu.Game.dll` / `osu!.dll`) | `2026.1005.1.0` |
| .NET transport runtime | `10.0.12` |
| Ruleset API | `2026.818.0` |
| Harmony | `2.4.2` |

The same DLL passes the contract proof and the headless stock-game proof on `2026.1005.1`,
`2026.1215.0` (stable stream) and `2026.1222.0` (tachyon). A lazer update that renames a
required member still needs a new DLL. Managed contract/policy proofs do not
establish native GUI, real login/refresh/gameplay/logout or shared Realm-schema
compatibility. See the [current integration record](https://github.com/Illyavrs/Illyaverse/blob/main/docs/current-integration-20261010.md)
for evidence and deployment boundaries.

## Build from the parent checkout

Use the complete Illyaverse checkout, PowerShell, .NET 10 SDK and an existing
Windows x64 lazer `2026.1005.1`, the build baseline. From the parent directory:

```powershell
pwsh -File tools/transfiguration/build.ps1 -NativeRoot "<compatible-lazer-directory>"
```

The script checks hashes and writes the production DLL, metadata and notices to
`tools/transfiguration/artifacts/` without modifying the installation. Exclude
stock assemblies and proof fixtures from distribution.

The [manual CI producer](.github/workflows/build-production.yml) creates verified
production input and separate provenance on a dedicated Windows runner. See
[Release builds](https://github.com/Illyavrs/Illyaverse/blob/main/docs/launcher-release-builds.md)
for source bindings, runner configuration and proof scope. Actual CI builds remain
pending.

## Linux (lazer only, experimental)

The bridge also compiles for Linux x64 against the official osu!lazer
`2026.1005.1-tachyon` AppImage (`usr/bin`). [`compatibility.linux-x64.json`](compatibility.linux-x64.json)
pins that build's own assembly hashes, which equal the constants in Kaleidoscope.
Platform code is split at run time: Windows keeps its handle-based file guards, and Linux uses
`O_NOFOLLOW` descriptors opened relative to a verified directory chain, regular-file checks,
bounded reads and `fsync` plus `rename(2)` replacement (account store mode `0600`). The startup
progress observers pick `LinuxGameHost` with `SDL3LinuxWindow`/`SDL2LinuxWindow` instead of the
Windows types.

```sh
sh tools/transfiguration/build.sh "<extracted-appimage>/usr/bin"   # artifacts/linux-x64/
sh tools/transfiguration/test.sh  "<extracted-appimage>/usr/bin"   # unit and metadata proofs
```

**Status:** implemented, compiled, unit-tested on a Linux kernel (WSL2) and checked against the
stock Linux assemblies as metadata only. It has never run inside a real Linux lazer client:
login, refresh, native GUI, gameplay and logout, and the network and config guards under the
Linux runtime, are `pending_human_test`. Only x64 glibc is supported. Component signing and the
release workflows still produce Windows x64 packages only.

## Independent component updates

The signed DLL channel uses
[Illyavrs/Transfiguration](https://github.com/Illyavrs/Transfiguration), independently
of [Kaleidoscope](https://github.com/Illyavrs/Kaleidoscope) releases. Its manifest
binds the DLL, ZIP contents, source commit, native compatibility and launcher requirement.

[`release.example.env`](release.example.env) documents external channel settings.
The [workflow](.github/workflows/release.yml) defaults to unsigned review; signing
requires verified production input and an external Ed25519 key. GitHub publication,
public releases and signing-key configuration remain pending. The launcher test
package is unsigned.

## License and references

Licensed under [MIT](LICENSE), with [third-party notices](THIRD-PARTY-NOTICES.md).
Research references include pinned [osu! source](https://github.com/ppy/osu/tree/6cbcae7fbb764839a66c1adf564c2e1679242072)
and [osu-framework configuration](https://github.com/ppy/osu-framework/blob/ab102608f363f24e0e33ec629a9bf613e72c9950/osu.Framework/Configuration/IniConfigManager.cs).
