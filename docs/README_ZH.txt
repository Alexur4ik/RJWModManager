RJW Mod Manager 2.1
===================

※ 本说明由 AI 翻译，可能有误。

适用于 RimWorld + RJW 整合包的工具，支持 Windows、Linux 和 macOS。可显示已安装的模组、
检查兼容性、更新通过 git 安装的模组，并搜索新的 RJW 附属模组（包括你已安装附属模组的附属）。

启动
  所需一切都已内置，无需另外安装（.NET 运行时已包含在程序中）。
  Windows   解压 zip，运行 RJWModManager.exe。
            更新和安装模组需要 Git。若未找到，程序会提议从 GitHub 上 Git for Windows
            官方页面下载便携版 Git（MinGit，约 35 MB）到程序数据文件夹，不会安装到系统。
            也可在“设置 → 更新”中操作。
  Linux     解压后运行 ./RJWModManager（x64）。Git 请用包管理器安装：
            sudo apt install git / sudo dnf install git / sudo pacman -S git。
            可识别 Steam、Flatpak 与 Snap 版 Steam，以及 Proton 下的 Windows 版游戏。
  macOS     解压对应你 Mac 的 zip（arm64 = Apple Silicon，x64 = Intel），将
            RJWModManager.app 移到“应用程序”。程序未经 Apple 公证：首次请右键 →“打开”→
            “打开”。若提示文件已损坏，请在终端运行：
              xattr -dr com.apple.quarantine /Applications/RJWModManager.app
            Git：xcode-select --install（或 brew install git）。
  首次启动时选择语言。RimWorld、创意工坊和 Config 文件夹的路径会通过 Steam 自动识别；
  若识别失败，请在设置中指定。

页面
  已安装
    Mods、创意工坊和游戏 Data 文件夹中的所有模组，按加载顺序排列。
    状态：最新 / 有更新 / 已更新 / 不可用 / 未检查 / 检查出错 / Workshop（Steam）/ 无 git。
    标记：✖ 与…不兼容，✗ 缺少依赖，⚠ 补丁/Def 冲突，↕ 加载顺序，⧉ 磁盘上的第二份副本。
    “检查更新”只与服务器比较（只读）。“更新已勾选”在所选模组文件夹中执行
    git fetch + reset；有本地修改的模组会跳过，除非勾选强制更新。
    “删除”将勾选（或选中）的本地模组移到回收站。创意工坊模组不会删除——程序会
    提议在 Steam 中取消订阅。ModsConfig 不会被修改。
    点击列标题排序；空格勾选当前行；Esc 取消。

  兼容性
    About.xml（依赖、incompatibleWith、游戏版本、重复、磁盘上缺失的模组）、加载顺序、
    你的规则、RJW 维基不兼容列表、补丁冲突和 Def 覆盖。XML 的读取方式与游戏相同。
    “保存报告”会写出 .txt。

  我的规则
    不兼容 / 需要 / 之后加载 / 备注。模组用 packageId、ws:<创意工坊 ID> 或
    name:<名称> 指定；* 为通配符。保存在 my_rules.json。
    “最先加载”/“最后加载”决定排序时模组的位置。

  找到的模组
    来源：Libidinous Loader 目录、GitGud / GitLab.com / Codeberg / GitHub 关键词搜索、
    RJW 维基中的链接、按你的附属模组名称搜索。相同 packageId 的分叉会分组：主仓库在前；
    ▶（或双击 / →）显示副本。没有 About.xml 的仓库几乎都不是模组，只在“没有 About.xml”
    分类中显示。
    “安装已勾选”= git clone 到 Mods（LL 的 zip 包会下载）。若模组已安装，可选择：
    跳过、替换（旧文件夹进回收站，新版本使用相同文件夹名，加载顺序不变；安装失败则恢复）
    或并列安装（文件夹 -2）。
    结果按来源分组（LL、维基、GitGud、GitLab、Codeberg、GitHub…）；在多处找到的模组
    会出现在每个组中。组默认展开，▼/▶ 折叠；标题上的勾选框会勾选整组。取消“按来源”
    即可关闭分组。

模组列表、排序、启动
  “已安装”页的第二行按钮用于操作已启用模组列表：
    启用 / 停用已勾选——会提示所需和依赖的模组。
    排序…——预览新顺序（原位置 / 新位置 / 原因）；只有点击“应用”才会修改
      ModsConfig.xml。可选算法：拓扑排序（同 RimSort）或字母顺序（同 RimPy）；默认尽量
      少移动模组。会考虑依赖、loadAfter / loadBefore、框架和你的规则。
    配置…——保存和加载启用模组的组合。
    备份…——每次修改前都会备份 ModsConfig.xml（保留最近 40 份），可随时恢复。
    Steam：取消订阅已勾选 / 订阅缺失的依赖。需要 Steam 正在运行且为 Steam 版游戏；
      否则程序会在 Steam 中打开模组页面。
  RimWorld 运行时不会写入模组列表（游戏退出时会覆盖它）。
  批量选择：Shift/Ctrl + 点击、Ctrl+A、空格勾选所选行、表头的勾选框、右键勾选菜单。
  “▶ 启动 RimWorld”：Steam 版通过 Steam 启动，其他版本（GOG、无 DRM）直接启动；方式、
  自定义 exe 和参数在“设置 → 启动游戏”。启动前会检查模组列表的错误（可关闭）。
  程序每 12 小时在 GitHub 上检查新版本（可关闭）。

磁盘上的更改
  程序自身不会更改任何内容。模组文件只会因“更新已勾选”“安装已勾选”和“删除”而改动。
  ModsConfig.xml 只会因启用/停用、排序中的“应用”、加载配置、恢复备份和取消订阅而改动，
  且每次都会先备份。存档和游戏文件只读取。

搜索过滤
  涉及将未成年人性化的项目始终隐藏（内置，无法关闭）。可在设置中添加自己的屏蔽词。
  每次搜索都会写入过滤日志。

数据、缓存、日志
  设置、规则、缓存和日志位于：
    Windows  程序旁边（若不可写则为 %APPDATA%\RJWModManager）
    Linux    ~/.config/RJWModManager
    macOS    ~/Library/Application Support/RJWModManager
  程序旁放一个 settings.json 即为便携模式。会话日志为俄语；出现问题请发送会话日志。

从源码构建
  .NET 8 SDK：dotnet publish src/App/App.csproj -c Release -r win-x64 --self-contained
  （或 linux-x64、osx-arm64、osx-x64）。build.sh 会构建全部四个版本并打包。
