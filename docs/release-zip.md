# Windows配布ZIPの作成

## リリース指示から公開まで

「リリースして」で **IWA の GitHub Releases に下書きを作成**します。一般公開には別の「公開して」という指示が必要です。通常の push でリリースは始まりません。

下記のビルド環境に加え、PowerShell 7、Node.js、GitHub CLI（gh）を用意します。Git で CardWirthRE に push でき、gh で RE の Actions を参照、IWA の Releases を編集できるアカウントを使います。IWA と隣の CardWirthRE はどちらも main で変更をコミットし、IWA は origin/main とそろえます。コマンドは IWA のルートから実行します。

### 1. リリースを指示されたとき

まず `python -X utf8 tools/release.py next` で版番号を確認し、`docs/releases/<版>.md`に前回からの変更点や注意点をプレイヤー向けに短くまとめ、コミットして push します。タイトルは GitHub 側に表示され、ダウンロード案内・報告先・折りたたみの SHA-256 は自動で付きます。操作手順の全文は ZIP 内の「はじめに.txt」に残します。

対応形式と宿の移行条件は [操作ガイド](guide.md) と実際の「取込」画面で確認します。配布用の案内は [alpha-guide.txt](alpha-guide.txt)、起動手順は [New-REIWAReleaseZip.ps1](../New-REIWAReleaseZip.ps1) から生成します。過去の下書きは流用せず、更新があれば配布サイトと両リポジトリの README にも反映します。

```powershell
python -X utf8 tools/release.py release
```

1. IWA のタグと下書きを含むリリースから次の版を決めます。初回は `0.1.0-alpha.1`、以降は最大のα版の末尾を1増やします。既にα版の下書きがあれば自動採番での作成は止まります。版を指定する場合は `release --version 0.1.0-alpha.2` の形式です。既存の版は上書きしません。
2. 毎回 `out/releases/<版>-<固有ID>/` に本体 ZIP、利用条件 ZIP、本文用 Markdown を作ります。原作画像は既定で `~/Downloads/REIWA-release-inputs`、音声・追加背景は RE の Classic スキンから同梱します。必要なら `--assets` で画像のフォルダーを指定します。
3. ZIP と同梱通知を検査し、展開したエンジンと独立クライアントでテスト用の宿作成・受注・帰宿を確認します。`candidate.json` に版と3ファイルの SHA-256 を保存します。公開が済むまでこのフォルダーを保管してください。
4. RE の main に対象コミットまで通常の push を行い、同じコミットの Tests が成功するまで最大20分待ちます。既にリモートと一致する場合は push を省きます。失敗や時間切れの場合は下書きを作りません。
5. IWA の対象コミットに対して `v<版>` のプレリリース下書きを作り、両 ZIP と本文を照合します。GitHub には ZIP 2点だけを添付します。下書き URL と候補フォルダーを記録し、下の「公開前の確認」を進めます。

画像フォルダーに配布許諾を確認済みの `CardWirth-REIWA.ico` と `CardWirth-REIWA-rights.txt`（対象ICOのSHA-256を含む）がそろっていれば、リリース時に自動で適用します。それ以外の場所にある許諾済みアイコンは、同じリリースコマンドに両方の引数を指定します。開発用の出典メモだけでは配布しません。

```powershell
python -X utf8 tools/release.py release --launcher-icon <ICOのパス> --launcher-icon-rights <許諾文書のパス>
```

起動用EXEとApp内のIWA.exeの両方に同じ多解像度ICOを埋め込み、ウィンドウにも適用します。許諾文書は本体ZIPと利用条件ZIPの両方に含めます。

### 2. 公開を別途指示されたとき

公開前の確認結果と対象の下書きを照合し、先ほど出力されたパスを指定します。

```powershell
$candidate = 'out/releases/<版>-<固有ID>/candidate.json'
python -X utf8 tools/release.py publish $candidate
```

再ビルドや RE の push はしません。ローカルの3ファイル、下書きの本文と両 ZIP の SHA-256、IWA の対象コミット、同梱 RE の CI 成功を再確認し、該当する下書きだけをプレリリースとして公開します。公開後にタグの参照先と添付内容を確認します。下書きがない場合や内容が違う場合は公開しません。

公開後は[配布サイト](https://kintsuba.github.io/cardwirth-reiwa-site/)の上下にあるダウンロードボタンも更新します。`publish` では自動で切り替わりません。[index.html](https://github.com/kintsuba/cardwirth-reiwa-site/blob/main/index.html) の両方のリンク先に、公開した本体 ZIP（`REIWA-win-x64-<版>.zip`）の `browser_download_url` を指定します。各ボタン下の「利用規約」がその版の条件を示していることを確認し、サイト反映後に両方のリンクから本体 ZIP を直接取得できることを確認します。

### 確認だけ行う場合と中断後の再開

- `python -X utf8 tools/release.py next` は版番号の確認、`prepare` はローカル候補の作成までです。どちらも GitHub への書き込みはありません。
- `python -X utf8 tools/release.py check $candidate` は下書き作成前は両 main と CI を読み取り確認します。下書き作成後は main が進んでも、下書きに固定した版の本文・添付ファイルと同梱 RE の CI を確認します。
- リリース指示後に CI 待ちなどで止まったら、同じ候補で `python -X utf8 tools/release.py draft $candidate --push-engine` を実行します。完全に一致する既存の下書きは再利用します。添付漏れや差異がある下書きは自動削除・上書きせず、GitHub 上の状態を確認します。
- 公開処理の通信が途切れたら、再試行前に GitHub 側の公開状態とタグを確認します。

## アプリ内更新

版を指定した ZIP には `App/release-version.txt` が入ります。配布版は起動時に公開リリース一覧から新しい α 版を探します。タグと本体 ZIP 名が一致し、GitHub が SHA-256 とサイズを返すことが条件です。署名は付けていません。配布元リポジトリと GitHub の信頼性に依存します。

選択後に ZIP を照合して同じドライブ上に展開し、新版のランチャーを `--apply-update` で起動します。この起動方法は旧版にも必要なので維持してください。ゲームの終了後に本体を差し替え、次の起動時には通常の利用条件確認を通ります。旧版は更新ごとに配布フォルダーの `.update-<ID>/previous` に残ります。手動で追加したファイルがないか確認し、新版での動作確認後に不要な退避フォルダーを整理できます。

`python tests/Test-ReleaseUpdate.py` で更新判定、ZIP の照合、終了待ち、シナリオの引き継ぎと失敗時の復元を確認します。開発版は GitHub に問い合わせません。環境変数 `IWA_UPDATE_PREVIEW=1` を指定して起動すると表示だけを確認できます。

## ビルド環境と ZIP 単体の作成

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

## Windows α版の候補を作る

PowerShell 7 で実行します。原作画像の出典一覧と両 ReadMe があるフォルダーを指定し、RE の references に CardWirthPy Classic を用意します。起動アイコンは含めません。

```powershell
$version = python -X utf8 tools/release.py next
$zip = "out/alpha/REIWA-win-x64-$version.zip"
$assets = "$HOME/Downloads/REIWA-release-inputs"
.\New-REIWAReleaseZip.ps1 -EngineRoot ..\CardWirthRE -OutputZip $zip -ReleaseVersion $version -ApprovedClassicAssets $assets -IncludeClassicMedia
python -X utf8 tools/prepare-alpha-release.py $zip
```

最後のコマンドで本体 ZIP を検査します。合格すると同じ場所に、保存用の `-terms.zip` とリリースノート `.md` ができます。IWA Releases には本体と条件の両方を添付します。全通知は本体にあります。公開は自動では行いません。

リリースノートからは[利用条件とライセンス](https://kintsuba.github.io/cardwirth-reiwa-site/terms/)に案内します。別冊のファイル名や内容が変わった場合は、代わりに別冊を案内します。条件を更新するときは、旧版のリンク先を残し、配布サイトに新しいページを用意します。公開内容と同梱文書を照合してから `tools/prepare-alpha-release.py` の `TERMS_URL` と `PUBLISHED_TERMS`（`terms_digest` の戻り値）を更新してください。

再ビルドでは本体の `App/versions.json` の両コミット、同じ画像と Classic スキンを用意し、出力先を別のディレクトリに変え、上のビルドに `-SoundFontReceipt "展開先/CardWirth REIWA/App/Audio/Fairytale-Release.json"` を加えます。記録したタグと SHA-256 を公式配布物と照合します。生成日時やコンパイラーの出力が変わり得るので、再ビルドごとに台帳のファイル一覧と差分を確認します。

### 公開前の確認

- RE の該当コミットで GitHub Actions の Tests を確認し、[カードの消費と自動選択](https://github.com/kintsuba/CardWirthRE/issues/17)の残る差異を評価します。
- [配布条件の確認](https://github.com/kintsuba/CardWirthRE/issues/9)では、公開者自身が Microsoft の原文、補償義務や輸出関連の条件、配布先、ミラーの扱いを確認します。公開 Git の旧音源についても出典を確認します。利用者向けの案内にはギルドの通信と任意の Discord 連携を記載しています。
- 開発環境や既存の設定がない Windows x64 で、公開予定の ZIP の SHA-256 を照合して展開します。最初に「いいえ」で起動せず終了することを確認します。内容を確認して同意する場合のみ、再度起動して続けます。
- 試遊用の宿を新規作成し、冒険者を登録して編成します。別途用意したクラシック作品で購入して帰宿し、アプリを終了します。同じ宿を開き、隊列・残金・購入品を照合します。NEXT作品を受注して帰宿し、再起動後にクラシック側でもう一度確認します。
- Windows の版、両作品の版、ZIP のハッシュ、各段階の結果を記録します。進行不能や宿の破損があれば公開を見送ります。

### 公開済みのアルファ版

[v0.1.0-alpha.1](https://github.com/kintsuba/IWA/releases/tag/v0.1.0-alpha.1) は2027年1月1日に公開しました。IWA `44bc7c1`、[RE `adde559` の CI](https://github.com/kintsuba/CardWirthRE/actions/runs/53095435156) と両 ZIP のハッシュを照合済みです。公開時の本文と SHA-256 はリリースページにあります。

この版の「はじめに.txt」には、Py専用シナリオと宿の取り込みについて古い記述があります。現在の案内は [README](../README.md) を参照してください。公開済みの ZIP は変更していません。

### 公開前の別ビルドでの検証記録

2027-01-01、IWA `da5c5c8` と RE `adde559` で作成。本体 ZIP の SHA-256 は `507cc3f9323c2b004b32395b6b489f0548645ddc88674216746738e84defef43`。起動アイコンは未収録です。

- ZIP 全673件、publish 出力511件、23パッケージの通知を検査。出典一覧の原作画像67件と追加の Classic 素材61件（BGM 10、効果音45、背景6）を同梱。Fairytale 2026-12-22 を指定した再ビルドでも検査に合格し、内容差は起動用 EXE とそのハッシュを含む release-inventory.json のみでした。
- RE のローカル検査は Rust 97件成功・1件除外、結合101組、Node.js 10件成功。API と依存通知を照合。IWA は配布通知15件、音源11件、合成データでの同意処理5件成功。
- 展開したエンジンで『アトリエ・オリヴィニス』v1.01.2 →『リューン大通りの探偵たち』v1.00.2 → 前者の順で、購入、帰宿、再起動後の残金と購入品、保存競合を確認。別途、技能習得と異なる形式での使用も確認。
- この記録にはクリーンな Windows での GUI 確認や #9 の公開者判断の結果は含まれません。

## α版に承認済み素材を加える場合

- `-LauncherIcon` にREIWA用の `.ico`、`-LauncherIconRights` に出典・権利者の再配布許諾と対象ICOのSHA-256を記載した文書を指定すると、起動用EXE、本体EXE、本体ウィンドウに同じアイコンを適用します。A4やA4を参考にした描き起こしは原作EXEの図案に由来するため、原作Data素材の配布条件とは区別し、許諾確認まで同梱しません。
- 開発用の `Build-REIWA.ps1` は、`-LauncherIcon` で指定したICO、指定がなければ `%USERPROFILE%\Downloads\REIWA-release-inputs\CardWirth-REIWA.ico` が存在する場合にそのICOを適用します。開発用アイコンはリポジトリに登録せず、配布ビルドにも自動では引き継ぎません。
- `-ApprovedClassicAssets` には、同梱を許可された画像とその出典・利用条件を置いたフォルダーを指定します。
  配布ZIPを展開した場合は `App` を指定し、隣の「著作権・利用条件.txt」も残してください。旧版では `app` 内の `CLASSIC-ASSET-NOTICES.txt` を読み込みます。
  指定したフォルダーからは、一覧にある画像と原文のReadMeだけをコピーします。
  この指定はα版で確認済みの素材に限り、後続の配布に流用する場合は利用条件を再確認してください。

- BGM・効果音・背景を加える場合は `-ApprovedClassicAssets` と `-IncludeClassicMedia` を併用します。エンジン側の `references/CardWirthPy/Data/Skin/Classic` 内で [同梱リスト](../tools/ClassicMedia.txt) にある素材を同梱します。SoundFontは下記の手順で取得します。

`New-REIWAReleaseZip.ps1` を素材指定なしで直接実行した場合、SoundFont以外の外部素材は使用しません。GitHub Actionsで実行する場合はWindowsランナーで
両リポジトリのコミットを固定してチェックアウトし、同じコマンドで生成したZIPを成果物にできます。
ZIPの作成だけでは GitHub Releases に公開されません。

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

既定では配布ZIPを作成するたびに、[Aspirin DX Soundbank - Fairytale Edition](https://github.com/NeoSoundFonts/Aspirin-DX-Soundbank/releases) の公式最新安定版をダウンロードします。版を指定した場合もネット接続が必要です。キャッシュや旧版への自動切り替えはありません。

公式リリースに掲載されたSHA-256・ファイルサイズ、SF2形式、音源名とCC0表記、GMの128音色および標準ドラムセットを照合します。LICENSE、Credits.md、Readme.md の内容が変わった場合は、差分を確認して `tools/fetch-fairytale-soundfont.py` の確認済みハッシュを更新してください。変更や取得失敗時はZIP作成を中止します。素材の出典とライセンス原文、取得した版・ハッシュは `App/Audio/Fairytale-*` に残します。

開発用のNEXT由来の旧Aspirinは出典不明のため配布ZIPに含めません。配布版の同梱音源は従来の `App/Audio/Aspirin.sf2` の位置に配置することで、既存のMIDI設定との互換性を保ちます。手持ちのSoundFontやWindows MIDI Servicesも引き続き選べます。

```powershell
python -X utf8 tests/Test-DistributionNotices.py
python -X utf8 tests/Test-DistributionNotices.py <作成したZIP>
```

後者ではZIPのCRC、ファイル・原文のハッシュ、配布対象外データの混入を再確認します。
