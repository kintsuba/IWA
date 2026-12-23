# Windows配布ZIPの作成

Windows x64で、Rust/Cargo、.NET 10 SDK、Windows SDK、Gitを用意します。
IWAとCardWirthREの必要なコミットをそれぞれチェックアウトし、両方の作業ツリーをクリーンにしてください。
IWAのルートで次を実行します。

```powershell
.\New-REIWAReleaseZip.ps1 -EngineRoot ..\CardWirthRE -OutputZip ..\dist\CardWirthREIWA-alpha.zip
```

ZIPには「CardWirth REIWA」フォルダーが1つ入り、その中に起動用EXE、
「はじめに.txt」、実行ファイルやライセンスをまとめた `app` が入ります。
シナリオ、宿データ、デバッグシンボルは同梱しません。

原作画像を同梱するときは、起動用EXEの隣に次のファイルとフォルダーを追加します。

- `原作素材の著作表示（groupAsk）.txt` に画像の著作権者と出典を記載します。音楽・効果音・追加背景を同梱するときは、その出典も記載します。
- `素材の出典と利用条件` に原作とCardWirthPy ClassicのReadMeを原文のまま収めます。画像一覧の `CLASSIC-ASSET-NOTICES.txt` もここに置きます。画像のパスは `app` が基準です。

ZIP全体を読み返して元ファイルとの一致を確認してから出力し、既存のZIPは上書きしません。
結果には保存先、SHA-256、IWAとRE双方のコミットが表示されます。

## α版に承認済み素材を加える場合

- `-LauncherIcon` にREIWA用の `.ico` を指定すると、起動用EXEと本体ウィンドウの両方に適用します。
- `-ApprovedClassicAssets` には、同梱を許可された画像とその出典・利用条件を置いたフォルダーを指定します。
  配布ZIPを展開した場合は `app` を指定し、隣の `素材の出典と利用条件` も残してください。旧版のように資料が `app` 内にある場合はそちらを優先します。
  `CLASSIC-ASSET-NOTICES.txt` に列挙された画像と原文のReadMeだけを追加し、旧版のバイナリや他のファイルはコピーしません。
  この指定はα版で確認済みの素材に限り、後続の配布に流用する場合は利用条件を再確認してください。

- BGM・効果音・背景を加える場合は `-ApprovedClassicAssets` と `-IncludeClassicMedia` を併用します。エンジン側の `references/CardWirthPy/Data/Skin/Classic` 内で [同梱リスト](../tools/ClassicMedia.txt) にある素材 と IWA の `Audio/Aspirin.sf2` を同梱します。

初期設定では外部素材を使用しません。GitHub Actionsで実行する場合はWindowsランナーで
両リポジトリのコミットを固定してチェックアウトし、同じコマンドで生成したZIPを成果物にできます。
このスクリプトはGitHub ReleaseやBowlRollへの公開は行いません。
