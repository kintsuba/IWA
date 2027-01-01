# IWA

IWA は CardWirth REIWA の Windows クライアントです。[CardWirthRE](https://github.com/kintsuba/CardWirthRE) と組み合わせて、クラシック 1.50、NEXT 1.60、Py（WSN）のシナリオを同じパーティで遊べます。

## セット版で遊ぶ

Windows x64 向けのアルファ版を [GitHub Releases](https://github.com/kintsuba/IWA/releases) で配布しています。[利用条件とライセンス](https://kintsuba.github.io/cardwirth-reiwa-site/terms/)をご確認のうえ、同意いただける場合は本体の ZIP をダウンロードしてください。シナリオは別途ご用意ください。

1. ZIP をすべて展開し、`CardWirth REIWA.exe` を起動します。
2. 「スタート」で宿の選択画面を開きます。新しい宿を作るか、「取込」で[既存の宿を取り込みます](docs/guide.md#既存の宿を取り込む)。
3. 新しい宿では「パーティ編成」で冒険者を登録し、パーティを組みます。
4. 「貼紙を見る」を開き、シナリオのフォルダーや ZIP をドロップして追加します。遊びたい作品を選び、「依頼を受ける」を押します。

[荷物袋と技能カードの扱い](docs/alpha-guide.txt)もご確認ください。宿の取り込みや戦闘などで原作と異なる挙動に気づいたら、[GitHub Issues](https://github.com/kintsuba/IWA/issues) にご報告ください。

## 詳細ガイド

[操作方法・設定・開発手順の目次](docs/guide.md)から各項目を開けます。

- [宿とパーティ編成](docs/guide.md#宿でできること) · [NEXTの宿を引き継ぐときの注意点](docs/guide.md#nextの宿を引き継ぐときの注意点)
- [ビルドと同梱素材](docs/guide.md#windows-x64-でビルドする) · [画面テスト](docs/guide.md#コマンドから画面を確認する)

## Windows x64 でビルドする

.NET 10 SDK、Windows SDK、Rust 1.89 以降の MSVC ツールチェーンと C++ ビルドツールを用意し、IWA リポジトリで実行します。`-EngineRoot` には CardWirthRE のチェックアウト先を指定してください。

```powershell
$iwa = .\Build-REIWA.ps1 -EngineRoot ..\CardWirthRE
& $iwa
```

## 謝辞

CardWirth REIWA の開発にあたって、原作と先行エンジンの仕様や挙動を参考にしています。

- [CardWirth](https://cardwirth.net/office/message.php) の groupAsk の皆さん
- [CardWirthNext](https://lyna.space/cardwirth/) の Lyna さん
- [CardWirthPy](https://github.com/shiwano/cwpy/blob/master/ReadMe.txt) の logの中の人さんと開発に携わった皆さん
- [CardWirthPy Reboot](https://github.com/k4nagatsuki/CardWirthPy-Reboot) の長月さんとコントリビューターの皆さん
- [CardWirthPy_C](https://github.com/kaadowaasu/CardWirthPy_C) の kaadowaasu さんとコントリビューターの皆さん

CardWirth を作り、遊び続けられるように手を入れてきた皆さんに感謝します。シナリオ作者、検証や情報整理に携わってきた皆さんにも、ありがとうございます。

## ライセンス

IWA の自作コードとドキュメントは [MIT License](LICENSE) です。アプリ内通知の Community Toolkit とその依存ライブラリの利用条件は [TOOLKIT-LICENSES.txt](TOOLKIT-LICENSES.txt) に記載しています。
依存ライブラリ、同梱の [SoundFont](Audio/SoundFont.txt)、原作の画像・音声、フォント、第三者のシナリオには、それぞれの利用条件が適用されます。IWA の MIT License は、それらの再配布を許諾するものではありません。

配布には[Windows配布ZIPの作成手順](docs/release-zip.md)を参照してください。既定では参照用素材とテストシナリオを除外します。配布ZIPの依存ライブラリとライセンス原文は実ファイルと照合し、自動同梱します。Microsoftのコンポーネントの利用条件は自作コードのMITとは別です。配布ZIPの作成時には公式のAspirin DX Fairytale Edition（CC0 1.0）最新版を取得し、出典・ハッシュを記録します。従来のAspirin音源は同梱しません。
