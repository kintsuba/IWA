# IWA

IWAはCardWirth REIWAのWindowsクライアントです。C#、WinUI 3、Win2Dを使用する予定です。現在は設計段階です。

## 遊びたい方へ

Windows向けにはIWAと互換エンジンCardWirthREを同梱したREIWAセット版を配布する予定です。IWAを起動すると、組み合わせを確認した同梱エンジンが起動します。

## 開発する方へ

IWAは表示・再生・入力を担当します。宿や冒険者の登録、隊列の確定、保存はエンジンとの通信を通じて行います。接続先のエンジンは設定で変更できる設計とします。

宿や編成はWinUI 3の部品を使い、画面幅に合わせて一覧と詳細を配置します。選択と入力内容はリサイズ後も維持します。シナリオの背景やカードはWin2Dで描き、作品の論理座標、重なり順、当たり判定を保ちます。UIの演出は次の操作を待たせず、Windowsのアニメーション設定に従います。

最初の対象は宿の作成・選択、冒険者登録、1〜6人の編成、再起動後の復元です。

[CardWirthREの開発リポジトリ](https://github.com/kintsuba/cardwirth-reiwa) · [宿と編成の完了条件](https://github.com/kintsuba/cardwirth-reiwa/issues/2)
