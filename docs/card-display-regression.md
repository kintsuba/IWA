# 共通カード表示の回帰テスト（IWA #44）

## 実行方法

RE と IWA を隣接したチェックアウトに置き、Python 3 と Pillow を用意します。通常の宿やシナリオは使用せず、テストごとに画像・6人パーティー・待機者・所持カード・WSNを生成します。

    $iwa = .\Build-REIWA.ps1 -EngineRoot ..\CardWirthRE | Select-Object -Last 1
    python -X utf8 tests/Test-CardRegression.py $iwa
    python -X utf8 tests/Test-CardRegression.py $iwa --dark --large-text
    python -X utf8 tests/Test-NumericDisplay.py $iwa --skip-physical
    python -X utf8 tests/Test-VisualDesign.py $iwa --dark --large-text --action-readout

955×700と500×600でタイトル、宿、編成、荷物袋・所有カード、冒険、キャンプ、戦闘を通します。編成は760×700・950×700・955×700の選択時も確認します。外枠の寸法はキャラクターカード95:130、その他のカード80:110を基準に検証します。画面ごとに全幅PNGとUIAで採寸した外寸（measurements.json）をout/card-regression-*に記録します。探索中のキャラクターカードの外枠はUIAに出ないため画像で確認します。

物理入力の検証には --physical を追加します。--only formation / inventory / adventure で範囲を絞れます。Windowsの前面ウィンドウ制約で入力できない場合は --pause-input で操作直前に一時停止し、検証用IWAだけを前面にして、表示されたinput-readyファイルを作成して進めます。操作できなかったときは成功扱いにしません。検証用アプリは終了時にforce-quitで終了を確認します。

## 2026-12-27の結果

IWA 2313cfcに今回の2件の修正を適用したビルド（RE 1c33db2）で再度検証しました。

| 画面 | ライト・標準 | ダーク・文字150% |
| --- | --- | --- |
| タイトル・宿 | 通過 | 通過 |
| 編成（760/950/955を含む） | 通過 | 通過 |
| 荷物袋・所有カード | 通過 | 通過 |
| 冒険・キャンプ | 通過 | 通過 |
| 戦闘・対象選択・取消 | 通過 | 通過 |

- 同一6人パーティーで画像あり・画像なし・短い名前・長い名前・左右端、選択枠、外寸を比較。編成で連続移動、待機へ戻す操作と再編入をUIAで実行して宿を確認。
- 荷物袋で所持数と使用不可を別表示し、狭幅で所有カードに切り替え可能。戦闘で味方の対象候補と敵の非対象を区別。
- Test-NumericDisplay.py --skip-physical と Test-VisualDesign.py --dark --large-text --action-readout 通過。標準・数値・デバッグの切替、未看破の敵の数値隠蔽、看破済みの敵の確認、対象選択と詳細閲覧の区別を再検証。
- Astraによる原寸画像レビューで、長いカード名が対象選択の案内を隠す問題と、文字拡大時に資金振り分けボタンが切れる問題を発見。対象指示を優先表示し、資金欄の折り返しを追加したバージョンで再撮影し、再レビューで修正を確認。

保存画像（ローカル、同じ出力ディレクトリにmeasurements.json）：

- ライト：out/card-regression-b812eaf2
- ダーク・文字150%：out/card-regression-f203e930
- 数値表示：out/numeric-display-test-810f4372
- 戦闘表示：out/visual-design-dark-63746bba

### 残る物理入力の確認

ホバー・右クリック・フォーカス操作は試行し、一部の撮影はできましたが、Windowsが前面ウィンドウへのキー入力を拒否したり、入力後の期待状態に到達しない例がありました。編成のTab・Space連続移動とドラッグ、荷物袋の長押し・物理ドラッグ往復、長い名前の実際のホバー・キーボードフォーカスによる全文展開と消去について、現行版ですべて通過したとは判断していません。旧版での検証記録と区別し、物理入力を再確認してから#44を閉じます。
