# Windows配布ZIPの作成

Windows x64で、Rust/Cargo、.NET 10 SDK、Windows SDK、Gitを用意します。
IWAとCardWirthREの必要なコミットをそれぞれチェックアウトし、両方の作業ツリーをクリーンにしてください。
IWAのルートで次を実行します。

```powershell
.\New-REIWAReleaseZip.ps1 -EngineRoot ..\CardWirthRE -OutputZip ..\dist\CardWirthREIWA-alpha.zip
```

ZIPには「CardWirth REIWA」フォルダーが1つ入り、その中に起動用EXE、
「はじめに.txt」、実行ファイルやライセンスをまとめた `app` が入ります。
原作画像を同梱する場合は「はじめに・著作表示.txt」に名前を変え、冒頭に groupAsk の著作表示を載せます。画像一覧と原文のReadMeは `app` に収めます。
シナリオ、宿データ、デバッグシンボルは同梱しません。
ZIP全体を読み返して元ファイルとの一致を確認してから出力し、既存のZIPは上書きしません。
結果には保存先、SHA-256、IWAとRE双方のコミットが表示されます。

## α版に承認済み素材を加える場合

- `-LauncherIcon` にREIWA用の `.ico` を指定すると、起動用EXEと本体ウィンドウの両方に適用します。
- `-ApprovedClassicAssets` には、同梱を許可された画像とその出典・利用条件を置いたフォルダーを指定します。
  現行α版を展開した場合は、その中の `app` が入力です。
  `CLASSIC-ASSET-NOTICES.txt` に列挙された画像と原文のReadMeだけを追加し、旧版のバイナリや他のファイルはコピーしません。
  この指定はα版で確認済みの素材に限り、後続の配布に流用する場合は利用条件を再確認してください。

- BGM・効果音・背景を加える場合は `-ApprovedClassicAssets` と `-IncludeClassicMedia` を併用します。エンジン側の `references/CardWirthPy/Data/Skin/Classic` 内で [同梱リスト](../tools/ClassicMedia.txt) にある素材 と IWA の `Audio/Aspirin.sf2` を同梱します。

初期設定では外部素材を使用しません。GitHub Actionsで実行する場合はWindowsランナーで
両リポジトリのコミットを固定してチェックアウトし、同じコマンドで生成したZIPを成果物にできます。
このスクリプトはGitHub ReleaseやBowlRollへの公開は行いません。
