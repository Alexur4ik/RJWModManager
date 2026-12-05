RJW Mod Manager 2.0
===================

※ この説明は AI による翻訳で、誤りを含む可能性があります。

RimWorld + RJW モッドパック用のツールです（Windows・Linux・macOS 対応）。インストール済み
MOD の表示、互換性チェック、git でインストールした MOD の更新、新しい RJW アドオン
（インストール済みアドオンのアドオンを含む）の検索ができます。

起動
  必要なものはすべて同梱されています（.NET ランタイム内蔵）。追加のインストールは不要です。
  Windows   zip を展開し、RJWModManager.exe を実行します。
            MOD の更新とインストールには Git が必要です。見つからない場合、GitHub 上の
            Git for Windows 公式ページからポータブル Git（MinGit、約 35 MB）をプログラムの
            データフォルダーにダウンロードするか尋ねます。システムには何もインストール
            されません。「設定 → 更新」からも行えます。
  Linux     展開して ./RJWModManager（x64）を実行します。Git はパッケージマネージャーから：
            sudo apt install git / sudo dnf install git / sudo pacman -S git。
            Steam、Flatpak 版・Snap 版 Steam、Proton 上の Windows 版を検出します。
  macOS     お使いの Mac 用の zip（arm64 = Apple Silicon、x64 = Intel）を展開し、
            RJWModManager.app を「アプリケーション」へ移動します。Apple の公証を受けて
            いないため、初回は右クリック →「開く」→「開く」。壊れていると表示される場合は
            ターミナルで実行してください：
              xattr -dr com.apple.quarantine /Applications/RJWModManager.app
            Git：xcode-select --install（または brew install git）。
  初回起動時に言語を選びます。RimWorld、Workshop、Config フォルダーのパスは Steam から
  検出されます。失敗した場合は設定で指定してください。

ページ
  インストール済み
    Mods、Workshop、ゲームの Data フォルダーの全 MOD をロード順に表示します。
    状態：最新 / 更新あり / 更新済み / 動作不可 / 未確認 / 確認エラー / Workshop（Steam）/ git なし。
    マーカー：✖ 非互換、✗ 依存関係不足、⚠ パッチ/Def の競合、↕ ロード順、⧉ ディスク上の別コピー。
    「更新を確認」はサーバーと比較するだけです（読み取りのみ）。「チェックした MOD を更新」は
    git fetch + reset を実行します。ローカル変更のある MOD は強制オプションなしでは
    スキップされます。
    「削除」はチェックした（または選択した）ローカル MOD をごみ箱へ移動します。Workshop の
    MOD は削除しません（Steam で購読解除してください）。ModsConfig は変更しません。
    列見出しのクリックで並べ替え、スペースで行をチェック、Esc で解除。

  互換性
    About.xml（依存関係、incompatibleWith、ゲームバージョン、重複、ディスクにない MOD）、
    ロード順、マイルール、RJW Wiki の非互換リスト、パッチ競合、Def の上書き。XML は
    ゲームと同じ方法で読み込みます。「レポートを保存」で .txt を書き出します。

  マイルール
    非互換 / 必要 / 後にロード / メモ。MOD は packageId、ws:<Workshop ID>、name:<名前> で
    指定し、* はワイルドカードです。my_rules.json に保存されます。

  見つかった MOD
    ソース：Libidinous Loader カタログ、GitGud / GitLab.com / Codeberg / GitHub のキーワード
    検索、RJW Wiki のリンク、インストール済みアドオン名での検索。同じ packageId のフォークは
    グループ化され、メインリポジトリが先頭です。▶（またはダブルクリック / →）でコピーを表示。
    About.xml のないリポジトリはほぼ MOD ではなく、「About.xml なし」にのみ表示されます。
    「チェックした MOD をインストール」= Mods への git clone（LL の zip はダウンロード）。
    既にインストール済みなら、スキップ・置き換え（古いフォルダーはごみ箱へ、新しいものは
    同じフォルダー名でロード順を維持。失敗時は元に戻す）・並べてインストール（フォルダー -2）
    から選びます。

ディスク上の変更
  プログラム自体は何も変更しません。ファイルが変わるのは「チェックした MOD を更新」
  「チェックした MOD をインストール」「削除」のときだけです。ModsConfig.xml、セーブ、
  ゲームファイルは読み取りのみです。

検索フィルター
  未成年者を性的に扱うプロジェクトは常に非表示です（内蔵、無効化不可）。設定で独自の
  非表示ワードを追加できます。検索ごとにフィルターログが書き出されます。

データ・キャッシュ・ログ
  設定、ルール、キャッシュ、ログの保存先：
    Windows  プログラムの隣（書き込めない場合は %APPDATA%\RJWModManager）
    Linux    ~/.config/RJWModManager
    macOS    ~/Library/Application Support/RJWModManager
  プログラムの隣に settings.json を置くとポータブルになります。セッションログはロシア語
  です。問題があればセッションログを送ってください。

ソースからのビルド
  .NET 8 SDK：dotnet publish src/App/App.csproj -c Release -r win-x64 --self-contained
  （または linux-x64、osx-arm64、osx-x64）。build.sh で 4 つすべてとアーカイブを作成します。
