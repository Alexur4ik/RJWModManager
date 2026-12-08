# RJW Mod Manager

A mod manager for a RimWorld + RJW modpack on Windows, Linux and macOS.
Shows installed mods, checks compatibility, updates git-installed mods and finds
new RJW add-ons, including add-ons for the add-ons you already have.  
Sorting with preview, profiles, backups, game launch and Steam subscribe/unsubscribe (2.1)

*My first project — made with the help of AI. (AI as an assistant for certain matters)*

## Download

Get the latest version from **[Releases](https://github.com/Alexur4ik/RJWModManager/releases/latest)**:

| System | File |
|---|---|
| Windows | `RJWModManager-2.0.0-windows-x64.zip` |
| Linux | `RJWModManager-2.0.0-linux-x64.tar.gz` |
| macOS, Apple Silicon (M1 and newer) | `RJWModManager-2.0.0-macos-arm64.zip` |
| macOS, Intel | `RJWModManager-2.0.0-macos-x64.zip` |

No .NET install needed — everything is included.

- **Windows:** unpack and run `RJWModManager.exe`. If Git is missing, the program offers to download portable Git.
- **Linux:** unpack and run `./RJWModManager`. Install git from your package manager.
- **macOS:** unpack and move `RJWModManager.app` to Applications. First launch: right-click → Open.
  If macOS says the app is damaged: `xattr -dr com.apple.quarantine /Applications/RJWModManager.app`

## Features

- Installed mods with status (up to date / update available / broken) and markers for incompatibilities, missing dependencies and patch conflicts
- Updating git-installed mods; deleting mods to the Recycle Bin / Trash
- Compatibility check: About.xml, load order, your own rules, the RJW wiki list, patch conflicts and Def overrides
- Search for new mods: Libidinous Loader catalogue, GitGud / GitLab / Codeberg / GitHub, RJW wiki; forks grouped
- Themes; English, Russian, Chinese, Japanese and Korean interface

The program only reads your mods and ModsConfig.xml. Files change only when you press
Update, Install or Delete.

More details: [docs](docs) (README in 5 languages).

## Build from source

Requires the .NET 8 SDK:

    dotnet publish src/App/App.csproj -c Release -r win-x64 --self-contained

(or `linux-x64`, `osx-arm64`, `osx-x64`). `build.sh` builds all four and the archives.

## Credits
The mod catalogue comes from [libidinous_loader_providers](https://gitgud.io/AblativeAbsolute/libidinous_loader_providers)
by AblativeAbsolute and contributors, used by [Libidinous Loader](https://gitgud.io/AblativeAbsolute/libidinous_loader).
RJW Mod Manager is not affiliated with these projects. Mods belong to their authors.
