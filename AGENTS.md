# IWA の開発ルール

CardWirthRE との通信を実装・変更するときは、組み合わせるエンジンのリビジョンにある [クライアントAPI](https://github.com/kintsuba/CardWirthRE/blob/main/docs/client-api.md) を参照する。ローカルで開発する場合は CardWirthRE チェックアウトの `docs/client-api.md` を使う。

コマンド名、要求・応答、エラー条件はこの文書に従う。通常の画面実装ではエンジンのソースを毎回調べない。必要な仕様が未記載の場合や実際の応答と食い違う場合だけ、通信例やエンジン側で該当箇所を確認し、CardWirthRE のリファレンスを補ってから IWA に反映する。
