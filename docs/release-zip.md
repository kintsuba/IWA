# Windows配布ZIPの作成

Windows x64で、Rust/Cargo、.NET 10 SDK、Windows SDK（10.0.19041.0のライセンス・第三者通知を含む）、Python 3.10以降、Gitを用意します。
IWAとCardWirthREの必要なコミットをそれぞれチェックアウトし、両方の作業ツリーをクリーンにしてください。
IWAのルートで次を実行します。

```powershell
.\New-REIWAReleaseZip.ps1 -EngineRoot ..\CardWirthRE -OutputZip ..\dist\CardWirthREIWA-alpha.zip
```

ZIPには「CardWirth REIWA」フォルダーが1つ入り、その中に起動用EXE、
「はじめに.txt」、実行ファイルやライセンスをまとめた `App` が入ります。
「著作権・利用条件.txt」は起動用EXEの隣にあります。原作画像を同梱するときは、このファイルに groupAsk の著作表示と画像一覧を載せ、原作とCardWirthPyのReadMeを `App` に収めます。
シナリオ、宿データ、デバッグシンボルは同梱しません。
ZIP全体を読み返して元ファイルとの一致を確認してから出力し、既存のZIPは上書きしません。
結果には保存先、SHA-256、IWAとRE双方のコミットが表示されます。

## α版に承認済み素材を加える場合

- `-LauncherIcon` にREIWA用の `.ico`、`-LauncherIconRights` に出典・権利者の再配布許諾と対象ICOのSHA-256を記載した文書を指定すると、起動用EXE、本体EXE、本体ウィンドウに同じアイコンを適用します。A4やA4を参考にした描き起こしは原作EXEの図案に由来するため、原作Data素材の配布条件とは区別し、許諾確認まで同梱しません。
- 開発用の `Build-REIWA.ps1` は、`-LauncherIcon` で指定したICO、指定がなければ `%USERPROFILE%\Downloads\REIWA-release-inputs\CardWirth-REIWA.ico` が存在する場合にそのICOを適用します。開発用アイコンはリポジトリに登録せず、配布ビルドにも自動では引き継ぎません。
- `-ApprovedClassicAssets` には、同梱を許可された画像とその出典・利用条件を置いたフォルダーを指定します。
  配布ZIPを展開した場合は `App` を指定し、隣の「著作権・利用条件.txt」も残してください。旧版では `app` 内の `CLASSIC-ASSET-NOTICES.txt` を読み込みます。
  指定したフォルダーからは、一覧にある画像と原文のReadMeだけをコピーします。
  この指定はα版で確認済みの素材に限り、後続の配布に流用する場合は利用条件を再確認してください。

- BGM・効果音・背景を加える場合は `-ApprovedClassicAssets` と `-IncludeClassicMedia` を併用します。エンジン側の `references/CardWirthPy/Data/Skin/Classic` 内で [同梱リスト](../tools/ClassicMedia.txt) にある素材を同梱します。SoundFontは下記の手順で取得します。

初期設定ではSoundFont以外の外部素材を使用しません。GitHub Actionsで実行する場合はWindowsランナーで
両リポジトリのコミットを固定してチェックアウトし、同じコマンドで生成したZIPを成果物にできます。
このスクリプトはGitHub ReleaseやBowlRollへの公開は行いません。

## 同梱ライブラリと利用条件

公開前に、配布元・再配布者は適用される各ライセンス原文と配布条件を確認してください。
Windows App SDKのNuGet同梱ライセンス§3とWindows SDKの再配布規約には、
配布者・外部利用者に所定の保護条件への同意を求める条項があります。
また、一定の補償義務など、利用者の同意では代替できない配布者自身の義務もあります。
利用者向けの画面があることだけで、法的にすべての配布条件を満たすとは判断しません。
初回配布・公開先変更時には、ダウンロード前にも
`App/DistributionLicenses/DistributionTerms.txt` の内容と原文を確認できるよう案内します。
他の配布者・ミラーについても原文を保持し、適用条件に同意して再配布する必要があります。
IWA/REの自作コードのMITとは、Microsoftのコンポーネントの条件を区別します。

生成時は `tools/collect-distribution-notices.py` が publish 出力を復元済みNuGetの原本と
SHA-256で照合します。.deps.jsonに直接現れないDWriteCoreなどのネイティブファイルも対象です。
未知の依存バージョン、出典不明のファイル、原文の欠落を検出した場合はZIPを作成しません。
`App/DistributionLicenses/inventory.json` に各ファイルのハッシュ、出典、原文の場所を記録します。
.NET Runtime 10.0.15、Windows App SDK 2.7.0、WebView2 1.0.3719.77、
Windows SDK.NET.Ref 10.0.19041.87、WinUIEx 2.9.3、Newtonsoft.Json 13.0.1などを含みます。
IWAで使わないWindows App SDKのAI・ML・Search・Widgetsと、MLの依存先である
Microsoft.Windows.AI.MachineLearning・System.Numerics.Tensorsは配布しません。
Community Toolkitがメタパッケージに依存するためNuGetの復元情報には残りますが、
`ExcludeAssets="all"` で無効化し、復元時の有効なアセット、publishの依存情報やコピーされたファイルに
混入した場合は配布を中止します。除外したバージョンもinventory.jsonに記載します。
参考：[DeskBoxのプロジェクト設定](https://github.com/Tianyu199509/DeskBox/blob/v1.6.5/src/DeskBox/DeskBox.csproj)、
[FluentCleanerの設定](https://github.com/builtbybel/FluentCleaner/blob/26.12.27/FluentCleaner/FluentCleaner.csproj)。
Windows SDK.NET.Refの2 DLLは下記公式REDISTの対象として記載されており、ZIPのDLLはNuGetの
lib/net9.0版と一致します。公式REDISTの例示パスはnet6.0/net8.0である点に注意します。

- [Windows SDK REDIST](https://learn.microsoft.com/en-us/legal/windows-sdk/redist#microsoftwindowssdknetref)
- [Windows SDK公式ライセンス原文](https://download.microsoft.com/download/0/F/F/0FF2B061-47DD-4F55-89B6-FD1D8C44F14D/sdk_license.rtf)
- [WinUIEx 2.9.3 のライセンス原文](https://github.com/dotMorten/WinUIEx/blob/72f2975d2a237c0d7ad1113fe617d5894e66feb6/LICENSE)
- [Windows App SDKの配布方式](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/deploy-overview)

セット版の起動用EXEは、利用条件の版ごとに初回だけ同意を求めます。拒否した場合は起動しません。
同意の記録はローカルの利用者プロファイルに保存し、外部送信は行いません。
App/IWA.exeを直接起動した場合も、未同意なら起動用EXEから確認するよう案内します。
開発用ビルドは配布用の条件ファイルを持たず、従来どおり動作します。
著作権表示は起動用EXEの同意画面・実行ファイルの詳細情報・「著作権・利用条件.txt」に記載します。

## SoundFont

配布ZIPを作成するたびに、[Aspirin DX Soundbank - Fairytale Edition](https://github.com/NeoSoundFonts/Aspirin-DX-Soundbank/releases) の公式最新安定版をダウンロードします。ネット接続が必要です。キャッシュや旧版への自動切り替えはありません。

公式リリースに掲載されたSHA-256・ファイルサイズ、SF2形式、音源名とCC0表記、GMの128音色および標準ドラムセットを照合します。LICENSE、Credits.md、Readme.md の内容が変わった場合は、差分を確認して `tools/fetch-fairytale-soundfont.py` の確認済みハッシュを更新してください。変更や取得失敗時はZIP作成を中止します。素材の出典とライセンス原文、取得した版・ハッシュは `App/Audio/Fairytale-*` に残します。

開発用のNEXT由来の旧Aspirinは出典不明のため配布ZIPに含めません。配布版の同梱音源は従来の `App/Audio/Aspirin.sf2` の位置に配置することで、既存のMIDI設定との互換性を保ちます。手持ちのSoundFontやWindows MIDI Servicesも引き続き選べます。

```powershell
python -X utf8 tests/Test-DistributionNotices.py
python -X utf8 tests/Test-DistributionNotices.py <作成したZIP>
```

後者ではZIPのCRC、ファイル・原文のハッシュ、配布対象外データの混入を再確認します。
