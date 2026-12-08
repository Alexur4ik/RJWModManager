# RJW Mod Manager

A mod manager for a RimWorld + RJW modpack on Windows, Linux and macOS. Shows installed mods, checks compatibility, updates git-installed mods and finds new RJW add-ons, including add-ons for the add-ons you already have.

My first project — made with the help of AI (AI as an assistant for certain matters).

## Download

Get the latest version from [Releases](https://github.com/Alexur4ik/RJWModManager/releases/latest):

| System | File |
|---|---|
| Windows | `RJWModManager-…-windows-x64.zip` |
| Linux | `RJWModManager-…-linux-x64.tar.gz` |
| macOS, Apple Silicon (M1 and newer) | `RJWModManager-…-macos-arm64.zip` |
| macOS, Intel | `RJWModManager-…-macos-x64.zip` |

No .NET install needed — everything is included.

- **Windows:** unpack and run `RJWModManager.exe`. If Git is missing or broken, the program offers to download portable Git.
- **Linux:** unpack and run `./RJWModManager`. Install git from your package manager.
- **macOS:** unpack and move `RJWModManager.app` to Applications. First launch: right-click → Open. If macOS says the app is damaged: `xattr -dr com.apple.quarantine /Applications/RJWModManager.app`

## How is it different from RimSort / RimPy?

It's not a replacement — it's made for the part of an RJW modpack that lives outside Steam.

**What it adds:**
- Finds new RJW mods on LoversLab (via the Libidinous Loader catalogue), the RJW wiki, GitGud, GitLab, Codeberg and GitHub — including add-ons for mods you already have
- Installs them and updates every git-installed mod in one click
- Compatibility checks tuned for the RJW ecosystem, plus your own rules

Both can sort the load order, launch the game, subscribe/unsubscribe in Steam and back up your mod list. You can use both: RimSort for Steam mods, this one for RJW mods from git.

## Features

- Installed mods with status (up to date / update available / broken) and markers for incompatibilities, missing dependencies and patch conflicts
- Updating git-installed mods; deleting mods to the Recycle Bin / Trash
- Compatibility check: About.xml, load order, your own rules, the RJW wiki list, patch conflicts and Def overrides
- Search for new mods: Libidinous Loader catalogue, GitGud / GitLab / Codeberg / GitHub, RJW wiki; results grouped by source, forks grouped
- Mod list: enable / disable, load order sorting with a preview (topological like RimSort or alphabetical like RimPy), profiles, ModsConfig.xml backups with one-click restore
- Launch RimWorld: Steam, GOG or DRM-free, with a pre-launch check of the mod list
- Steam: unsubscribe from Workshop mods, subscribe to missing dependencies
- Mass selection: Shift/Ctrl+click, Ctrl+A, Space, header check box, right-click menu
- Checks GitHub for new versions
- Themes; English, Russian, Chinese, Japanese and Korean interface

## What it changes on disk

Mod files change only when you press Update, Install or Delete. ModsConfig.xml changes only when you enable or disable mods, apply sorting, load a profile, restore a backup or unsubscribe — always after making a backup. Nothing is written while RimWorld is running. Saves and game files are only read.

More details: [docs](docs) (README in 5 languages).

## Build from source

Requires the .NET 8 SDK:

    dotnet publish src/App/App.csproj -c Release -r win-x64 --self-contained

(or `linux-x64`, `osx-arm64`, `osx-x64`). `build.sh` builds all four and the archives.

## Credits

The mod catalogue comes from [libidinous_loader_providers](https://gitgud.io/AblativeAbsolute/libidinous_loader_providers) by AblativeAbsolute and contributors, used by Libidinous Loader. RJW Mod Manager is not affiliated with these projects. Mods belong to their authors.
