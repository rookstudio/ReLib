# ReLib.Samples.ConsoleLauncher

[![License](https://img.shields.io/badge/license-Apache--2.0-blue.svg)](https://github.com/rookstudio/ReLib/blob/main/LICENSE)

A minimal, realistic Minecraft launcher built on ReLib — the reference consumer. It demonstrates the full pipeline (resolve → install → launch), version listing, launch-tier dispatch, Java runtime management, and pre/post-launch hooks.

## Prerequisites

- .NET 10 SDK (the exact supported feature band is pinned in `global.json`).
- Network access for metadata and game-file installation.

Start with the built-in help. Running without arguments uses the offline authenticator and
creates a `sample_launcher/` directory under the current working directory; no account token is
required or printed.

## Run

```bash
dotnet run --project samples/ReLib.Samples.ConsoleLauncher -- --help
dotnet run --project samples/ReLib.Samples.ConsoleLauncher -- --mc 1.20.4
dotnet run --project samples/ReLib.Samples.ConsoleLauncher -- --list
dotnet run --project samples/ReLib.Samples.ConsoleLauncher -- --mc 1.20.4 --print
```

`--print` is the safe smoke path: it resolves and installs prerequisites as needed, prints the JVM
command, and does not start Minecraft. Expect progress messages followed by either the resolved
command or a specific metadata/download/Java error. The command may contain an offline access
token; treat terminal logs as potentially sensitive even though the sample uses no online account.

## Options

| Option | Meaning |
|---|---|
| `--mc <version>` | Minecraft version (default 1.20.4) |
| `--loader <uid:version>` | Loader (e.g. net.minecraftforge:47.4.21) |
| `--source <name>` | metalauncher (default), mojang, upstream |
| `--list` | List available Minecraft versions |
| `--memory <size>` | Max heap (default 2G) |
| `--server / --port` | Auto-join server (port default 25565) |
| `--width / --height <px>` | Window size |
| `--fullscreen` | Start in fullscreen |
| `--prelaunch / --postexit <cmd>` | Shell hooks before/after the game |
| `--print` | Resolve + print the JVM command without launching |

## Contributing

See [CONTRIBUTING](https://github.com/rookstudio/ReLib/blob/main/CONTRIBUTING.md).

## License

[Apache-2.0](https://github.com/rookstudio/ReLib/blob/main/LICENSE) © Hoxiee

## Legal

NOT AN OFFICIAL MINECRAFT PRODUCT. NOT APPROVED BY OR ASSOCIATED WITH MOJANG OR MICROSOFT.

Minecraft is a trademark of Mojang Synergies AB. This is an independent project; Mojang and
Microsoft are named only to describe the services it interoperates with.
