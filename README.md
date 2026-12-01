# IWA

CardWirth REIWA の Windows クライアントです。プレイヤーは IWA と CardWirthRE が入った REIWA セット版のフォルダーから `IWA.exe` を起動します。現在は開発中です。

## 宿でできること

宿の「宿帳を開く」から冒険者を登録できます。基本情報、素質、特性を選んで登録すると宿帳に載ります。特性は各組から1つまで選べ、選んだ項目をもう一度押すと解除できます。宿帳の「編入」で冒険者を隊列に加え、「パーティ情報」で最大6人の隊列を並べ替えられます。変更は操作ごとに CardWirthRE が保存します。次に起動したときは一覧から同じ宿を開けます。宿の保存先は `%LOCALAPPDATA%\CardWirth REIWA\Inns` です。

宿の画面には WinUI 3 を使用します。シナリオ画面では Win2D で作品の論理座標とカードの重なりを再現する予定です。

## Windows x64 でビルドする

.NET 9 SDK、Windows SDK、Rust 1.89 以降の MSVC ツールチェーンと C++ ビルドツールを用意し、IWA リポジトリで実行します。`-EngineRoot` には CardWirthRE のチェックアウト先を指定してください。

```powershell
.\Build-REIWA.ps1 -EngineRoot ..\CardWirthRE
.\out\REIWA\IWA.exe
```

開発時は `CARDWIRTHRE_ENGINE` 環境変数にビルド済みの `cardwirth-engine.exe` の絶対パスを指定して接続先を切り替えられます。通信には UTF-8 の JSON Lines を使用します。

[CardWirthRE](https://github.com/kintsuba/CardWirthRE) · [宿と編成の完了条件](https://github.com/kintsuba/CardWirthRE/issues/2)

タイトル画面に手元のCardWirthPy Classic素材を使う場合は、Build-REIWA.ps1 の -ClassicSkinRoot に Data/Skin/Classic のパスを渡してください。画像はビルド出力の ClassicTitle に取り込みます。素材の指定を省いた新規ビルドでも、文字付きカードで宿への移動と終了を操作できます。
