# Plex v2 読み書き検証

Plex形式バージョン2の独立実装をC#とPythonで1つずつ作り、互いに
読み合うことで検証した記録。片方の実装で書いたファイルをもう片方で
読むため、単一実装の読み書きに同じ誤りがあっても往復試験だけ
通ってしまう形は避けられる。ただし、2実装が仕様を同じように
読み違えた場合までは、この試験では検出できない。

## 形式（2026-12-16確定仕様）

- ファイル全体: 8バイトのグローバルヘッダー（マジック `PLEX`、
  メジャー uint16 = 2、マイナー uint16）。その後にチャンク列。
- 各チャンク: タイプ4バイト、ペイロード長 L（uint64）、
  Lバイトのペイロード、CRC32（uint32）。数値はリトルエンディアン。
- CRC32はCRC-32/ISO-HDLC、対象はチャンクタイプ・データ長・データ本体。
- チャンクの格納順序は任意、チャンク間にパディングなし。
- チャンク一覧:
  - `META`（必須）: 36バイト固定部分＋作成ソフトウェア名（UTF-8）。
    0x00 int32 次元数、0x04 uint32 予約（0）、0x08 uint64 頂点数、
    0x10 uint64 作成日時、0x18 uint64 最終更新日時（Unix Time Stamp）、
    0x20 uint32 作成ソフトウェア長、0x24 からソフトウェア名。
  - `VERT` / `VERD`（必須）: 頂点座標。頂点ごとにN成分を連続格納。
    単精度／倍精度。個数のメタデータは含まない。
  - `FACE`（必須）: 相対0x00に uint64 ファセット数F、
    相対0x08に uint32 配列・4FNバイトの各ファセットのN頂点インデックス。
    インデックスはVERT/VERDの格納順に0から付与。
  - `NORM` / `NRMD`（必須）: ファセット法線。FACEの格納順に、
    各ファセットN成分を連続格納。単精度／倍精度。
  - `CENT` / `CNTD`（任意）: ファセット重心。形式は法線と同じ。
    無い場合は各ファセットの頂点座標の平均で補う。
- 単精度／倍精度の選択はチャンクごとに独立。
- 未知チャンクは読み飛ばす。本実装では生データを保持し、
  書き直しのときにそのまま書き戻す。

## ファイル

- `PlexV2.cs` — C#版（Unity依存なし）。`PlexV2.csproj` で単体実行できる。
- `plex_v2.py` — Python版。
- `sample_data.json` — サンプル形状（Random、頂点16・ファセット53）の元データ。
- `sample_random.plex` — 上記形状のv2サンプルファイル（2951バイト）。
- `samples/Random4D.plex` — 公開用サンプル。4次元Random形状のv2ファイル。
- `samples/Random3D.plex` — 公開用サンプル。3次元Random形状のv2ファイル。
- `PLEX_SPEC.md` — 正式仕様。
- `run_tests.py` — 相互読み込み試験（20項目）。
- `run_json_tests.py` — JSON往復試験（上記20項目とは別の検証、14項目）。
- `run_validation_tests.py` — 異常系試験（Python、114項目）。
- `run_cs_validation_tests.py` — 異常系試験（C#、124項目）。
- `validation-tests/` — 異常系試験の入力データ。

## 公開用サンプル（samples/）

どちらもPlex v2形式（マジック `PLEX`、メジャー2、マイナー0）で、
頂点・法線・重心はいずれも単精度チャンク（`VERT` / `NORM` /
`CENT`）で格納し、重心チャンクを含む。

- `samples/Random4D.plex`（2951バイト）— 4次元、頂点16、
  ファセット53。`sample_random.plex` と同一内容で、頂点座標・
  インデックス・法線は元の4次元Random形状
  （`sample_data.json` の元データ）と単精度のビット列まで一致し、
  重心は元データの頂点座標から計算した各ファセットの平均と
  単精度のビット列まで一致する。
- `samples/Random3D.plex`（1351バイト）— 3次元、頂点16、
  ファセット28。既存の3次元Random形状ファイル
  （バージョン1形式の `Random.plex`）をv2形式へ変換したもの。
  頂点座標・インデックス・法線・重心の各チャンクの中身は
  変換前とバイト単位で同一で、次元数・頂点数・作成/更新日時・
  作成ソフトウェア名も引き継いでいる。v1との違いは、
  メジャーバージョン（1→2）、`META` の固定部分
  （40バイト→36バイト、精度フラグと詰め物を除いた分）、
  CRC32の対象範囲（ペイロードのみ→チャンクタイプ・データ長・
  データ本体）だけである。

両サンプルともC#版とPython版の両方で読み、頂点・インデックス・
法線・重心が元データと一致することを確認済み（2026-12-17）。

## 試験の回し方

```
dotnet build   # C#版のビルド（初回のみ）
python3 run_tests.py
python3 run_json_tests.py
python3 run_validation_tests.py
python3 run_cs_validation_tests.py
```

各実装単体でも使える:

```
python3 plex_v2.py write-sample out.plex [--no-center] [--double] [--unknown] [--order=FACE,META,...]
python3 plex_v2.py dump out.plex
dotnet bin/Debug/net10.0/PlexV2.dll write-sample out.plex [同じオプション]
dotnet bin/Debug/net10.0/PlexV2.dll dump out.plex
```

## 試験結果（2026-12-17実行）

20項目すべて合格。

- C#で書いたファイルをPythonで読む／Pythonで書いたファイルをC#で読む:
  頂点座標・インデックス・法線がサンプルデータと一致
  （単精度保存による丸めを除く）。
- 往復: 相手のファイルを読み直して書き直しても一致。
- CRC検証: ペイロードの1バイトを壊すと、両実装とも
  CRC不一致として検出し、読み込みを拒否する。
- 重心チャンク省略: 両実装とも頂点座標の平均で重心を補う。
- 未知チャンク（`xtra`）: 読み飛ばしてメッシュは intact、
  書き直しでも保持される。
- チャンク順序変更（FACEを先頭にする等）: 両方向とも読める。
- 倍精度チャンク（VERD/NRMD/CNTD）: 両方向とも一致。
- `sample_random.plex`: ヘッダーが `PLEX`＋メジャー2で、
  C#版で読んでサンプルデータと一致。

注意: 重心は書き出し側がサンプル頂点から計算しており、足し算の
順序の違いで最後のビットが違う場合がある（1成分で
0.0 と -1.4e-17 の差を観測）。形式の問題ではなく計算順序の差。

## JSON形式と往復試験（2026-12-17追加）

Python版にJSON変換（`to_json_dict` / `from_json_dict`、CLIは
`plex_v2.py to-json in.plex out.json` と
`plex_v2.py from-json in.json out.plex`）を追加した。C#版には
追加していない。JSONの項目は `dimension`、`softwarename`、
`creationtime`、`modifiedtime`、`vertexprecision`、
`normalprecision`、`centerprecision`（値は `"single"` /
`"double"`）、`vertices`、`facets`（各要素は `indices` /
`normal` / `center`）。重心チャンクが無い場合は `center` を
省略し、JSONから戻しても重心チャンクは作らない。未知チャンクと
チャンクの格納順序はJSONに置き場が無く、保存対象外。

`python3 run_json_tests.py` で .plex→JSON→.plex の往復を
14項目検証し、全項目合格した（上記20項目のバイナリ相互読み込み
試験とは別の検証）。確認したのは、通常サンプル（頂点16・
ファセット53）、`sample_random.plex` そのもの、倍精度、精度混在
（頂点・重心が倍精度、法線が単精度）、重心チャンク無し、
未知チャンク入り＋順序変更（未知チャンクが落ち、順序が通常の
順序に戻ること）、次元3と5の合成データ、CLI経由。いずれも
次元数・作成ソフトウェア名・作成/更新日時・チャンクごとの精度・
頂点座標と格納順序・ファセットのインデックスと順序・法線・
重心（ある場合）が、単精度はfloat32、倍精度はfloat64の
ビット列まで一致した。

## 仕様確定（2026-12-18）

正式仕様は PLEX_SPEC.md。未決定事項はすべて確定した:
重複・精度ペア共存・必須欠落・範囲外インデックス・
ペイロード長不一致・CRC不一致・非有限値・零法線は
読み込み拒否。頂点数上限2^32。メジャー違い拒否、
マイナーは読み飛ばし可能な変更のみ。未知チャンクは
バイナリ往復で生ペイロードと相対順序を保持し、JSONでは落とす。
日時・ソフトウェア名は単純変換で保持し、既定値は0・空。

異常系試験: run_validation_tests.py（Python、114項目）、
run_cs_validation_tests.py（C#、124項目）。
