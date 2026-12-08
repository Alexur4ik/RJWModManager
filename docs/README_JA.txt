RJW Mod Manager 2.1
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
    MOD は削除しません（Steam での購読解除を提案します）。ModsConfig は変更しません。
    列見出しのクリックで並べ替え、スペースで行をチェック、Esc で解除。

  互換性
    About.xml（依存関係、incompatibleWith、ゲームバージョン、重複、ディスクにない MOD）、
    ロード順、マイルール、RJW Wiki の非互換リスト、パッチ競合、Def の上書き。XML は
    ゲームと同じ方法で読み込みます。「レポートを保存」で .txt を書き出します。

  マイルール
    非互換 / 必要 / 後にロード / メモ。MOD は packageId、ws:<Workshop ID>、name:<名前> で
    指定し、* はワイルドカードです。my_rules.json に保存されます。
    「最初に読み込む」/「最後に読み込む」で並べ替え時の位置を指定します。

  見つかった MOD
    ソース：Libidinous Loader カタログ、GitGud / GitLab.com / Codeberg / GitHub のキーワード
    検索、RJW Wiki のリンク、インストール済みアドオン名での検索。同じ packageId のフォークは
    グループ化され、メインリポジトリが先頭です。▶（またはダブルクリック / →）でコピーを表示。
    About.xml のないリポジトリはほぼ MOD ではなく、「About.xml なし」にのみ表示されます。
    「チェックした MOD をインストール」= Mods への git clone（LL の zip はダウンロード）。
    既にインストール済みなら、スキップ・置き換え（古いフォルダーはごみ箱へ、新しいものは
    同じフォルダー名でロード順を維持。失敗時は元に戻す）・並べてインストール（フォルダー -2）
    から選びます。
    結果はソース別（LL、Wiki、GitGud、GitLab、Codeberg、GitHub…）にまとめられます。
    複数の場所で見つかった MOD はそれぞれのグループに表示されます。グループは展開された
    状態で始まり、▼/▶ で折りたためます。見出しのチェックでグループ全体をチェックします。
    「ソース別」を外すとグループ化を解除します。

MOD リスト・並べ替え・起動
  「インストール済み」の 2 段目のボタンは有効な MOD のリストを操作します：
    チェックした MOD を有効化 / 無効化 — 必要な MOD や依存する MOD を案内します。
    並べ替え… — 新しい順序のプレビュー（元 / 新 / 理由）。ModsConfig.xml は「適用」を
      押したときだけ変更されます。アルゴリズムはトポロジカル（RimSort 方式）か
      アルファベット順（RimPy 方式）。既定では移動する MOD を最小限にします。依存関係、
      loadAfter / loadBefore、フレームワーク、マイルールが考慮されます。
    プロファイル… — 有効な MOD の組み合わせを保存・読み込み。
    バックアップ… — 変更のたびに ModsConfig.xml をコピー（最新 40 件）、いつでも復元可能。
    Steam：チェックした MOD の購読解除 / 不足依存 MOD の購読。Steam の起動と Steam 版の
      ゲームが必要です。うまくいかない場合は Steam で MOD ページを開きます。
  RimWorld の起動中は MOD リストを書き込みません（終了時にゲームが上書きするため）。
  一括選択：Shift/Ctrl + クリック、Ctrl+A、スペースで選択行をチェック、表の見出しの
  チェック、右クリックでチェックメニュー。
  「▶ RimWorld を起動」：Steam 版は Steam 経由、その他（GOG、DRM フリー）は直接起動。
  方法・実行ファイル・オプションは「設定 → ゲームの起動」。起動前に MOD リストの
  エラーをチェックします（無効化可）。
  12 時間ごとに GitHub で新バージョンを確認します（無効化可）。

ディスク上の変更
  プログラム自体は何も変更しません。MOD のファイルが変わるのは「チェックした MOD を更新」
  「チェックした MOD をインストール」「削除」のときだけです。ModsConfig.xml が変わるのは
  有効化/無効化、並べ替えの「適用」、プロファイルの読み込み、バックアップの復元、購読解除の
  ときだけで、必ず先にバックアップされます。セーブとゲームファイルは読み取りのみです。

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
