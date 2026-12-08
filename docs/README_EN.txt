RJW Mod Manager 2.1
===================

A tool for a RimWorld + RJW modpack on Windows, Linux and macOS. It shows your
installed mods, checks compatibility, updates git-installed mods and finds new RJW
add-ons, including add-ons for the add-ons you already have.

START
  Everything is inside: nothing else to install (the .NET runtime is built in).
  Windows   unpack the zip, run RJWModManager.exe.
            Updating and installing mods need Git. If none is found, the program
            offers to download portable Git (MinGit, ~35 MB) from the official Git for
            Windows page on GitHub into its data folder; nothing is installed into the
            system. Also in Settings → Updates.
  Linux     unpack, run ./RJWModManager (x64). Git comes from your package manager:
            sudo apt install git / sudo dnf install git / sudo pacman -S git.
            Steam, Steam Flatpak and Snap, and the Windows build under Proton are found.
  macOS     unpack the zip for your Mac (arm64 = Apple Silicon, x64 = Intel), move
            RJWModManager.app to Applications. The app is not notarised by Apple: the
            first time, right-click it → Open → Open. If macOS says it is damaged, run
            in Terminal:  xattr -dr com.apple.quarantine /Applications/RJWModManager.app
            Git: xcode-select --install (or brew install git).
  On first start you choose the language. Paths to RimWorld, Workshop and the Config
  folder are detected through Steam; if that fails, set them in Settings.

PAGES
  Installed
    Every mod from Mods, Workshop and the game's Data folder, in load order.
    Status:  Up to date / Update available / Updated / Broken / Not checked /
             Check failed / Workshop (Steam) / No git.
    Markers: ✖ incompatible with, ✗ missing dependency, ⚠ patch/Def conflict,
             ↕ load order, ⧉ second copy on disk (and which one the game loads).
    "Check for updates" only compares with the server (read-only).
    "Update checked" runs git fetch + reset in the checked mods' folders; mods with
    local changes are skipped unless you tick the force option.
    Added / Updated: when the folder appeared and when it was last updated.
    "Delete" moves checked (or the selected) local mods to the Recycle Bin / Trash.
    Workshop mods are not deleted — the program offers to unsubscribe in Steam. ModsConfig is not changed.
    Click a column header to sort; Space ticks the selected row; Esc clears.

  Compatibility
    About.xml (dependencies, incompatibleWith, game version, duplicates, mods missing
    from disk), load order, your rules, the RJW wiki incompatibility list, patch
    conflicts and Def overrides. XML is read the way the game does it (LoadFolders,
    version folders, MayRequire, PatchOperationFindMod). "Save report" writes a .txt.

  My rules
    Incompatible / Requires / Load after / Note. A mod is given by packageId,
    ws:<Workshop ID> or name:<name>; * is a wildcard. Stored in my_rules.json.
    "Load first" / "Load last" say where sorting puts a mod.

  Found mods
    Sources: Libidinous Loader catalogue, GitGud / GitLab.com / Codeberg / GitHub
    keyword search, links from the RJW wiki, searches by the names of your add-ons.
    Forks with the same packageId are grouped: the main repository first; ▶ (or
    double-click / →) shows the copies. Repositories without About.xml are almost
    never mods; they are shown only in "Without About.xml".
    "Install checked" = git clone into Mods (LL zip packages are downloaded). If a
    mod is already installed you choose: Skip, Replace (old folder to the Recycle
    Bin / Trash, the new one under the same name, so load order is kept; put back if
    the install fails) or Install alongside (folder -2).
    Results are grouped by source (LL, wiki, GitGud, GitLab, Codeberg, GitHub…);
    a mod found in several places is in every group. Groups start expanded, ▼/▶
    collapses; the check box on a header checks the whole group. Untick "by source"
    to turn grouping off.

MOD LIST, SORTING, LAUNCH
  The second button row on "Installed" works with the list of enabled mods:
    Enable / Disable checked — with hints about needed and dependent mods.
    Sort… — a preview of the new order (Was / Will be / Why here); ModsConfig.xml
      changes only when you press "Apply". Choose the algorithm: topological (like
      RimSort) or alphabetical (like RimPy); by default as few mods as possible
      move. Dependencies, loadAfter / loadBefore, frameworks and your rules count.
    Profiles… — save and load sets of enabled mods.
    Backups… — ModsConfig.xml is copied before every change (the last 40 are
      kept); any copy can be restored.
    Steam: unsubscribe from checked / subscribe to missing dependencies. Needs
      Steam running and the Steam version of the game; otherwise the program opens
      the mod pages in Steam.
  While RimWorld is running the mod list is not written (the game would overwrite it).
  Mass selection: Shift/Ctrl + click, Ctrl+A, Space checks the selected rows, the
  check box in the table header, right-click for the check menu.
  "▶ Launch RimWorld": a Steam copy starts through Steam, others (GOG, DRM-free)
  directly; method, own exe and parameters are in Settings → Game launch. The mod
  list is checked for errors before launch (can be turned off).
  Every 12 hours the program checks GitHub for a new version (can be turned off).

WHAT IT CHANGES ON DISK
  Nothing on its own. Mod files change only through "Update checked", "Install
  checked" and "Delete". ModsConfig.xml changes only through enable/disable, "Apply"
  in sorting, loading a profile, restoring a backup and unsubscribing — always with
  a backup first. Saves and game files are only read.

SEARCH FILTER
  Projects that sexualise minors are always hidden (built-in, cannot be turned off).
  You can add your own words to hide (Settings). Every search writes a filter log.

DATA, CACHES, LOGS
  Settings, rules, caches and logs live in:
    Windows  next to the program (or %APPDATA%\RJWModManager if that is read-only)
    Linux    ~/.config/RJWModManager
    macOS    ~/Library/Application Support/RJWModManager
  A settings.json next to the program makes any copy portable.
  Settings → Logs and cache: open the folders, clear caches, list of logs.
  Session logs are in Russian; if something breaks, send the session log.

BUILD FROM SOURCE
  .NET 8 SDK:  dotnet publish src/App/App.csproj -c Release -r win-x64 --self-contained
  (or linux-x64, osx-arm64, osx-x64). build.sh builds all four and the archives.
