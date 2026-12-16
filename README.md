# IWA

CardWirth REIWA の Windows クライアントです。プレイヤーは IWA と CardWirthRE が入った REIWA セット版のフォルダーから `IWA.exe` を起動します。現在は開発中です。

## 宿でできること

宿の左上にある「パーティ編成」で、最大6人のパーティを編成できます。冒険者をパーティと待機中の冒険者欄の間でドラッグ＆ドロップするか、ダブルクリックすると、編入したり待機に戻したりできます。パーティ内では、キャラクターカードを移動先のキャラクターカードにドロップすると順番が変わります。「新規」では基本情報、素質、特性を選んで冒険者を登録できます。特性は各組から1つまで選べ、選んだ項目をもう一度押すと解除できます。変更は操作ごとに CardWirthRE が保存します。次に起動したときは一覧から同じ宿を開けます。宿の保存先は `%LOCALAPPDATA%\CardWirth REIWA\Inns` です。

「荷物袋」でカードを右クリックすると、詳細を開いたり、カード名をコピーしたりできます。宿では共有の荷物袋から渡す相手を選び、冒険者の所有カードからは荷物袋に戻せます。

荷物袋と所有カードの表示サイズは共通です。「絞り込み」を開くと、種類やレア度などの条件を設定・解除できます。ウィンドウが狭いときは「共有の荷物袋」と「仲間の所有カード」を切り替えます。

カードの右下の「×N」は所持枚数です。アイテムカード・召喚獣カードの左下の数字は残り使用回数で、リサイクルできるカードでは黄色になります。使用回数の制限がないカードには数字が出ません。残り回数による並べ替えや絞り込みはありません。

所有カードと戦闘の手札では、技能カードの右下に残量を示す金縁の石が付きます。満タンのときは明るい赤で、残りが減ると暗くなり、使い切ると黒になります。荷物袋にある技能カードには付きません。

## 戦闘で見える情報

戦闘では、キャラクターカードの背景と名前欄が負傷時は青緑、重傷時は赤、意識不明時は青紫に変わります。CardWirthPy Reboot 5.3 の Classic スキンに合わせ、意識のある味方と暴露中で意識のある敵にだけ、5区切りのライフゲージを表示します。HP・能力値・ダメージの実数や効果の残りターン数は表示しません。レベル、所持金、ラウンド数や、シナリオ作者が本文やカードの説明に書いた数字はそのまま表示します。

カードの下部の丸いアイコンは、行動を妨げる状態を優先して最大3個まで表示します。4個以上あるときは2個と、残りの件数（「+2」など）を表示します。目は暴露、ドクロは中毒、鎖は呪縛です。行動力・回避力・抵抗力・防御力の一時的な変化は、上昇を青緑の上向き矢印、低下を赤の下向き矢印で示します。

キャラクターカードにカーソルを合わせると状態名と説明が表示されます。右クリックすると、省略されたものも含めてアイコンと説明を見比べられます。中毒は意識不明になっても残るため、ライフゲージが消えた後もアイコンで確認できます。

カードの使用回数の表示は CardWirth NEXT 1.60 のヘルプ「技能カード」「アイテムカード」「召喚獣カード」を参照しています。技能の残量の区切りは [CardWirthPy Reboot の判定](https://github.com/k4nagatsuki/CardWirthPy-Reboot/blob/9bb61f1afaf7ffe2dd3d1a7a1dffd6a4d71ddced/cw/header.py#L458-L477) に合わせています。NEXT で暴露中の敵を右クリックすると開く敵の手札一覧には未対応です。

宿の「貼紙を見る」では、展開済みの Classic・NEXT シナリオをフォルダーごとに探せます。最初は `IWA.exe` と同じ場所の `Scenario` を使います。「シナリオフォルダー…」で選んだ場所は次の起動でも使います。検索は開いているフォルダー以下の作品名・作者を対象とし、一覧は作品名または対象レベル順に並べられます。

作品を選ぶと依頼文・挿絵・作者・対象レベルが表示されます。シナリオに同梱された `.txt` や `.md` は「添付文書」で開けます。Readme があれば最初に開き、本文の選択やコピーもできます。開発時は `IWA_SCENARIO_DIRECTORY` で読み込み先を一時的に指定できます。

パーティを編成して「依頼を受ける」を押すと冒険が始まります。シナリオの背景、パーティ、冒頭の本文と選択肢が表示され、BGMが流れます。「交易都市リューン」では到着の地の文と「OK」が出ます。街の施設を利用する機能は今後実装します。

画面下部右端の歯車から「設定」を開けます。荷物袋など、縦の表示領域を優先する画面では下部バーを隠します。「サウンド」では、BGMと効果音の音量を個別に変更できます。初期値はどちらも30%です。チェックを外すと、音量を覚えたまま音を消せます。変更はその場で確認でき、「保存」を押すと次回の起動時にも適用されます。

同じ「サウンド」タブの「MIDI音源」で、手元のSoundFont（.sf2、256 MB以下）を選べます。「同梱音源に戻す」を選ぶと初期音源のAspirinに戻ります。音源の変更は「保存」後に新しく開始するMIDIに適用され、再生中の曲やWAVなどの音声には影響しません。設定済みのファイルを開けないときは、画面に知らせて同梱音源で再生します。

外部機器やソフト音源を使う場合は「Windows MIDI Services（MIDI 1.0互換ポート）」の「出力先を探す」から対応ポートを選べます。既定は「アプリ内音源」です。Windows 11 25H2以降でWindows MIDI Servicesの互換モードが有効な場合に使えます。[Microsoftの導入・プレビュー案内](https://microsoft.github.io/MIDI/)を参照し、必要な機器やソフト音源は各自で用意してください。IWAはMicrosoftのランタイムやプレビューを同梱・インストールしません。

外部出力はフェード指定のない新規の主MIDI BGMに限ります。副BGM、効果音、WAV等とフェード指定のある曲は今まで通りアプリ内で再生します。利用不可になったポートはアプリ内音源へ戻ります。外部では曲全体を指定回数繰り返し、標準のMIDI 1.0チャンネルメッセージのみを送ります。曲中のループ区間、SysExやMIDI 2.0専用機能、一部の旧式WinMM専用音源は対象外です。再生終了時に利用したチャンネルの音を止めるため、他のアプリと同じ出力先を共有せず、専用ポートの利用を勧めます。

「一般」では、起動時に最後に開いた宿に入るか、スクリーンショットにステータスバーを含めるかを選べます。最後に開いた宿が見つからない場合はタイトル画面が開きます。「画面」では起動時の全画面表示と、ライト・ダークの表示モードを選べます。テーマカラーは「色を選ぶ…」から指定できます。モードと色はその場で確認でき、「キャンセル」を押すと元の設定に戻ります。全画面表示は起動後も F11 で切り替えられます。

Classicの音声素材があるセット版では、タイトルと宿の選択で `DefOpen.mid`、入った宿とそのメニューで `DefInn.mid`、全滅時に `DefOver.mid` が流れます。冒険中はシナリオのBGM指定に従います。タイトルと宿のカード、冒険のカードや会話の選択、スクリーンショットの保存には効果音が付きます。

冒険のメニューから保存したスクリーンショットは、日時付きのPNGになります。保存先の初期値は `%LOCALAPPDATA%\CardWirth REIWA\Screenshots` です。変更するときは「設定」の「一般」で「スクリーンショットの保存先」の「変更…」を押し、フォルダーを選んでから設定を保存します。「既定に戻す」で初期値に戻せます。撮影時は設定したフォルダーに保存され、撮影画像付きのWindows通知が表示されます。作品名を画像に入れるかは撮影時に選べます。

Discord デスクトップ版でアクティビティの共有を有効にし、IWA の「設定」→「一般」で「Discord にプレイ状況を表示する」をオンにして保存すると、Discord に「CardWirth REIWA をプレイ中」と表示されます。IWA の初期設定はオフです。

宿の画面には WinUI 3 を使用します。シナリオ画面では Win2D で作品の論理座標とカードの重なりを再現する予定です。

## Windows x64 でビルドする

.NET 10 SDK、Windows SDK、Rust 1.89 以降の MSVC ツールチェーンと C++ ビルドツールを用意し、IWA リポジトリで実行します。`-EngineRoot` には CardWirthRE のチェックアウト先を指定してください。

```powershell
$iwa = .\Build-REIWA.ps1 -EngineRoot ..\CardWirthRE
& $iwa
```

ビルドのたびに `out/reiwa-builds/<ID>/REIWA` に新しいセット版を発行します。スクリプトは成功時に `IWA.exe` の絶対パスを返します。実行ファイルと同じ場所にある `versions.json` に、両リポジトリのコミットとビルド開始時の未コミット変更の有無を記録します。

エンジンの参照用 CardWirthPy に `Scenario/Ask` があれば、テスト用にセット版の `Scenario/Ask` にコピーします。初期設定のまま「貼紙を見る」を開けば、「ゴブリンの洞窟」「交易都市リューン」を選べます。別のテスト作品を同梱する場合は、ビルド時に `-TestScenarioRoot` で作品を収めたフォルダーを指定します。 参照用の画像・音声・サンプルを含めないセットを作る場合は `-WithoutReferenceAssets` を指定します。CAB/LZH対応エンジンのセットには、エンジンの依存関係に対応する `THIRD-PARTY-NOTICES-RE.txt` が含まれます。

開発時は `CARDWIRTHRE_ENGINE` 環境変数にビルド済みの `cardwirth-engine.exe` の絶対パスを指定して接続先を切り替えられます。通信には UTF-8 の JSON Lines を使用します。

## コマンドから画面を確認する

`Inspect-IWA.ps1` はビルド済みの IWA を起動し、標準入力で UTF-8 の JSON Lines を受け取り、標準出力に JSON で返します。起動時に `ready`、プロセス ID、実行ファイルのパス、`versions.json` の内容（存在する場合）が返ります。各コマンドには `ok` と結果またはエラーが返ります。PNG は `screenshot` を送ったときだけ保存します。

```powershell
$iwa = .\Build-REIWA.ps1 -EngineRoot ..\CardWirthRE
$OutputEncoding = [System.Text.UTF8Encoding]::new($false)
@'
{"command":"activate","name":"スタート","type":"Button"}
{"command":"wait","name":"宿を新規作成","type":"Button"}
{"command":"state"}
{"command":"screenshot","path":"out/inn-picker.png"}
{"command":"quit"}
'@ | powershell.exe -NoProfile -File .\Inspect-IWA.ps1 -Executable $iwa -InnDirectory out/inspect-inns
```

| コマンド | 操作 |
| --- | --- |
| `state` | ウィンドウのタイトルと、画面上の操作要素の `name`、`id`、`type`、`enabled`、`hasFocus` を取得する。タブは選択状態 `selected` も返す |
| `activate` | ボタンを押す、一覧項目を選ぶ、チェックを切り替える |
| `set` | 入力欄に文字列の `value` を設定する |
| `set-range` | スライダーに数値の `value` を設定する |
| `wait` | 指定した操作要素が見えて有効になるまで最大15秒待つ |
| `resize` | ウィンドウの外寸をピクセル単位の `width`、`height` で指定する |
| `focus` | 指定した操作要素にキーボードフォーカスを移す |
| `key` | 前面の IWA に `key` で指定した `Tab`、`Space`、`Enter`、`Escape` を送る。`"shift":true` で Shift を併用する |
| `left-click` | 右クリックと同じ座標指定で左クリックする |
| `right-click` | ウィンドウ左上を原点とする `x`、`y` をピクセルで指定して右クリックする |
| `wheel` | 同じ座標にポインターを置き、`direction` に `up` または `down` を指定してホイールを一目盛り回す |
| `screenshot` | IWAのウィンドウを `path` にPNGで保存し、絶対パス・ピクセル寸法・画像内のクライアント領域の左端と上下端・DPIを返す |
| `quit` | セッションを終了する。標準入力を閉じても終了する |

`activate`、`focus`、`set`、`wait` では `name` または `id` を完全一致で指定します。同じ名前の要素がある場合は、`type` に `Button`、`Edit`、`ListItem` などを指定して絞り込めます。画面を移動した後は、移動先のボタンなどを `wait` で確認してから撮影します。

次の例では、前面の IWA で対象にフォーカスが移ったことを確認してから Space を送ります。`wait` の `until` は `enabled`（既定）、`visible`（有効・無効を問わず表示）、`disabled`、`focused`、`absent`（画面上にない）から選びます。キー入力前に IWA が前面にない場合は、まず `left-click` で手前に出してください。

```jsonl
{"command":"focus","name":"前へ","type":"Button"}
{"command":"wait","name":"前へ","type":"Button","until":"focused"}
{"command":"key","key":"Space"}
```

Windowsのデスクトップセッションで実行し、撮影時は IWA を表示した状態にしてください。PNGの出力先フォルダーは先に作成してください。起動する実行ファイルは `-Executable` で指定します。宿を作成・変更する検証には `-InnDirectory` でテスト用の保存先を指定してください。省略時は通常の保存先を使用します。

`state` に `"bounds":true` を追加すると、ウィンドウと各操作要素の画面上の座標・寸法をピクセルで取得できます。ラベルや本文も取得する場合は `"text":true` を指定します。

`{"command":"right-click","x":320,"y":280}` のように、`screenshot` と同じウィンドウ左上からの座標を指定します。`state` の操作要素を基準にする場合は、その画面座標から `window.x` と `window.y` を引きます。クリック時は IWA が前面に移り、指定位置にマウスポインターが移動します。

起動済みの IWA を撮影する場合は、`-ProcessId` に `Get-Process IWA` で確認した ID を指定します。セッション終了時は、スクリプトから起動した IWA だけを閉じます。起動時に `-KeepOpen` を付けると終了後も残ります。

### ページの配置

下部バーのあるページでは `PageViewport` が外枠の上下位置を調整します。高さが足りないときは、外枠を下部バーより上に収め、スクロールするページでは表示領域を確保します。スクロールする画面の外枠は `LedgerTheme.ScrollPage` 内の全幅の `Grid` に置くと、最大幅に達した後も左右中央に並びます。

### パーティ編成の画面テスト

Windows デスクトップでセット版の実行ファイルを指定します。検索欄の文字位置を通常幅と狭い幅で測り、長い特性が欄の中でスクロールすることと、並べ替えで待機欄の検索・表示が維持されることを確認します。検証用の宿と全幅の画像は `out/formation-test` に保存されます。

```powershell
$iwa = .\Build-REIWA.ps1 -EngineRoot ..\CardWirthRE
powershell.exe -NoProfile -File .\Test-IWA-Formation.ps1 -Executable $iwa
```

### 検証する操作を絞る

`Test-IWA-Formation.ps1` の `-Case` で確認したい項目を一つ選びます。毎回、専用の宿と設定ファイルを作ります。失敗時はその時点の画面を `failure.png` に保存します。

| ケース | 確認内容 | 成功時の画像 |
| --- | --- | --- |
| `Formation`（既定） | 1600×700 と 480×820 での検索、特性欄、並べ替え | 文字位置の測定用に4枚 |
| `Settings` | 保存先を既定に戻し、キャンセルと保存の結果をファイルで確認 | なし |
| `Tabs` | 設定の各タブへの切り替えとカラーピッカーの開閉 | なし |
| `Input` | 実際のマウスの左クリックで人物を選び、前へボタンにフォーカスを移して Space で並べ替え | なし |
| `Appearance` | 編成のカードの比率と操作ボタンの位置・寸法、設定ボタンの高さ | 対象画面ごとに1枚 |

`Formation` 以外では `-Width` に 955（既定）、760、500、1600 を指定できます。高さは幅500のとき600、それ以外は700です。`Appearance` では `-Screen Formation` または `-Screen Settings` で片方だけ撮影できます。入力テスト中はマウスとキーボードを操作しないでください。

```powershell
.\Test-IWA-Formation.ps1 -Executable $iwa -Case Appearance -Screen Settings -Width 500
.\Test-IWA-Formation.ps1 -Executable $iwa -Case Input -KeepOpen
```

手順を調整するときは `-KeepOpen` を付け、表示された `Inspect-IWA.ps1 -ProcessId` のコマンドで再接続します。`state` で現在の画面とフォーカスを調べ、必要な操作だけを送ります。接続中もコマンドの失敗後にそのまま次の要求を送れます。調査後は残した検証用 IWA を閉じてください。

## 画面のフォントを変更する

設定の「会話」タブで、会話本文の表示方針と通常・等幅それぞれのフォントを選べます。既定の「作者の指定に従う」では、作者が等幅を指定した会話だけを等幅で表示します。通常フォントの「従来の会話フォント」は、これまでの `fonts.json` の `dialog` を引き続き使います。等幅フォントの既定は BIZ UD明朝（Medium）で、利用できない場合は MS 明朝、MS ゴシックの順に代替します。

冒険中に本文の桁をそろえて読みたいときは、「…」の「一時的に等幅フォントを使う」を選びます。もう一度選ぶと設定と作者指定に沿った表示に戻ります。一時指定は冒険の終了時や中断で宿に戻ると解除されます。会話ログは通常のログ表示で読めます。

通常起動では `%LOCALAPPDATA%\CardWirth REIWA\fonts.json` を読み込みます。UTF-8 の JSON に、変更したい箇所と PC に入っているフォントのファミリー名を書いてください。たとえば、手元に Zen Antique がある場合にメニューカードの文字だけを試す設定です。

```json
{
  "cardCaption": "Zen Antique"
}
```

文字サイズも調整する場合は、項目の値をオブジェクトにします。`scale` はその箇所の既定サイズに掛ける倍率です。`1.25` は125%を表し、`0.5` から `2` まで指定できます。範囲外の倍率は100%として扱います。`family` と `scale` はそれぞれ省略でき、以前のファミリー名だけの書き方も使えます。

```json
{
  "cardCaption": { "family": "Zen Antique", "scale": 1.25 },
  "button": { "scale": 1.5 }
}
```

| キー | 変更する箇所 |
| --- | --- |
| `heading` | 画面見出しと宿の名前の見出し |
| `body` | 説明文 |
| `button` | 「戻る」「次へ」「編入」などのボタン |
| `cardCaption` | タイトル・宿画面のメニューカードの文字 |
| `tab` | 冒険者登録の段階名 |
| `fieldLabel` | 「名前」「性別」「素質」などの項目名 |
| `input` | 宿名・冒険者名の入力文字 |
| `choice` | 冒険者登録の選択肢 |
| `listItem` | 宿の一覧とパーティの項目 |
| `rosterName` / `listDetail` | 宿帳の一覧に載る冒険者名 / レベル |
| `profileName` / `profileDetail` / `profileAptitude` | 冒険者カードの名前 / プロフィールと特性 / 素質名 |
| `status` | 確認・エラー・空一覧などのメッセージ |
| `menuItem` / `dialog` | 宿の管理メニュー / 確認ダイアログの見出しと本文 |

書体を省略した項目には游明朝を使います。ファイルは起動時に読み込むため、編集したあとは IWA を起動し直してください。テスト時は、前節の `Inspect-IWA.ps1` の起動コマンドに `-FontSettings out/fonts-review.json` を追加すると、普段の設定ファイルの代わりに比較用の設定を読み込めます。スクリプトを使わずに起動する場合は、環境変数 `IWA_FONT_SETTINGS_PATH` に比較用ファイルの絶対パスを指定できます。

[CardWirthRE](https://github.com/kintsuba/CardWirthRE) · [宿と編成の完了条件](https://github.com/kintsuba/CardWirthRE/issues/2)

エンジンの `references/CardWirthPy/Data/Skin/Classic` があれば、セット版の `ClassicTitle` に画面やカードの素材、`ClassicTable` に背景画像、`ClassicAudio` に音声を取り込みます。冒険中に指定された背景画像がシナリオ内にない場合は、`ClassicTable` から同名の画像を `.png`、`.bmp`、`.gif`、`.jpg` の順に探します。別の Classic 素材を使う場合は、`Build-REIWA.ps1` の `-ClassicSkinRoot` で `Data/Skin/Classic` を指定します。画像素材がない場合、宿やタイトルのメニューカードにはアイコンが表示されます。シナリオに同梱された音声は Classic 素材の有無にかかわらず再生できます。

## 謝辞

CardWirth REIWA の開発にあたって、原作と先行エンジンの仕様や挙動を参考にしています。

- [CardWirth](https://cardwirth.net/office/message.php) の groupAsk の皆さん
- [CardWirthNext](https://lyna.space/cardwirth/) の Lyna さん
- [CardWirthPy](https://github.com/shiwano/cwpy/blob/master/ReadMe.txt) の logの中の人さんと開発に携わった皆さん
- [CardWirthPy Reboot](https://github.com/k4nagatsuki/CardWirthPy-Reboot) の長月さんとコントリビューターの皆さん
- [CardWirthPy_C](https://github.com/kaadowaasu/CardWirthPy_C) の kaadowaasu さんとコントリビューターの皆さん

CardWirth を作り、遊び続けられるように手を入れてきた皆さんに感謝します。シナリオ作者、検証や情報整理に携わってきた皆さんにも、ありがとうございます。

## ライセンス

IWA の自作コードとドキュメントは [MIT License](LICENSE) です。
依存ライブラリ、同梱の [SoundFont](Audio/SoundFont.txt)、原作の画像・音声、フォント、第三者のシナリオには、それぞれの利用条件が適用されます。IWA の MIT License は、それらの再配布を許諾するものではありません。

権利を確認していない Classic 素材やシナリオを配布物に持ち込まないよう、配布用のセット版は `Build-REIWA.ps1 -WithoutReferenceAssets` で作ります。この指定は参照用素材とテストシナリオを除外するもので、同梱ライブラリや SoundFont の条件は別途確認してください。
