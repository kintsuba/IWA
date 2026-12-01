# IWA の開発ルール

CardWirthRE との通信を実装・変更するときは、組み合わせるエンジンのリビジョンにある [クライアントAPI](https://github.com/kintsuba/CardWirthRE/blob/main/docs/client-api.md) を参照する。ローカルで開発する場合は CardWirthRE チェックアウトの `docs/client-api.md` を使う。

コマンド名、要求・応答、エラー条件はこの文書に従う。通常の画面実装ではエンジンのソースを毎回調べない。必要な仕様が未記載の場合や実際の応答と食い違う場合だけ、通信例やエンジン側で該当箇所を確認し、CardWirthRE のリファレンスを補ってから IWA に反映する。

## 画面テスト

IWA の画面テストでは、[`Inspect-IWA.ps1` の使い方](README.md#コマンドから画面を確認する)に従い、JSON コマンドで操作と状態確認を行う。見た目の確認が必要な画面に着いたときだけ `screenshot` で PNG を保存する。スクリプトで操作や確認ができない箇所に限り、Computer Use を使う。

宿データを作成・変更するテストでは、`-InnDirectory` でテスト用の保存先を指定する。

## コミットとpush

IWAでは、変更内容に応じた確認を済ませたらコミットし、その都度、作業中のブランチを origin にpushする。個別のpush指示は不要とする。この方針の対象はIWAリポジトリに限る。
