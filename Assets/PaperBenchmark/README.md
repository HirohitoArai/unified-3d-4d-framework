# Paper Benchmark

論文の表5（3D・4Dブーリアン演算の処理時間）・表6（4Dの体積・境界評価）・
表7（統合描画性能）と図9（6パネル）を測り直し、査読回答書用の
グリッド4方式対照実験を行うための測定コード。

## 使い方

Unity Editor のメニューから実行する。いずれも Play モードで実行し、
開始時に Console へ `START`、終了時に `DONE`（失敗時は
`DONE (FAILED)`）が出る。

- `Tools > Paper Benchmark > Create/Open Dedicated Render Benchmark Scene`
  表7・図9用の専用シーンを作成して開く（作成された
  `RenderBenchmarkScene.unity` は実行時生成物で、`.gitignore` で除外済み）。
  表7・図9はこのシーンで Play してから下のメニューを実行する。
- `Tools > Paper Benchmark > Run D Remeasure (Table5+6, Play mode)`
  表5（3D・4D各10組）→表6書き出し（全30演算）の順に実行する。
  専用シーンでも SampleScene でもよい。
- `Tools > Paper Benchmark > Run Unified Render Benchmark (Table 7, Play mode)`
  統合描画性能（表7、8条件）。事前ゲート（1920×1080、画質 PC、
  VSync なし、フレームレート上限なし、回転が断面生成に届くこと）を
  満たさない場合は計測せず、直すべき設定をログとダイアログに出して
  `DONE (FAILED)` で終わる。
- `Tools > Paper Benchmark > Capture Figure 9 (dedicated scene, Play mode)`
  図9の6パネルを、掲載時の角度で1枚ずつ撮影する。
- `Tools > Paper Benchmark > Run Grid Ablation Benchmark (Play mode)`
  4D代表3組の4方式比較（査読回答書用。論文の表には載せていない）。
- `Tools > Paper Benchmark > Open Results Log`
  直近の `paper_benchmark_results_*.csv` を開く。

結果はプロジェクト直下に日時付きで書かれる（上書きしない）:
`paper_benchmark_results_日時.csv`（表5）、
`paper_mesh_export_日時.csv`＋`.bin`（表6）、
`paper_render_unified_日時.csv`（表7）、
`paper_figure_capture_日時.csv`＋`paper_figure_*.png`（図9）、
`paper_grid_ablation_日時.csv`（対照実験）。
いずれも `.gitignore` で除外済みの実行出力である。
1組合せ／1試行終わるごとにファイルへ書き出して flush するので、
途中で失敗しても、そこまでの結果と失敗の行がログに残る。

## 計測条件

- 標準実装は D（広域 All-pairs＋AABB、内外全探索、候補順序を
  入力番号で統一）。グリッドを使う方式 A〜C は対照実験でのみ使う。
- 計時対象は、各集合演算に共通する処理である
  `BooleanManager3D/4D.CutMeshes()` の中だけ（Stopwatch）。交差判定、
  再分割、内外分類を含み、和・積・差ごとの結果構築、精度集計、
  ファイル出力は計時に入らない。時間は組合せごとに1つで、
  ログの `common_time_ms_*` 列に書かれる。
- 組合せごとにウォームアップ3回（計時なし）のあと10回計時し、
  中央値（表に載せる値）・IQR・平均・最小・最大・標準偏差と各試行の
  時間をログに出す。各試行の前に `GC.Collect()` を呼ぶ（計時の外）。
- 精度集計は、最後の計時試行の出力をそのまま使う。精度のために
  別途 `CutMeshes()` は実行しない。試行ごとにファセット数を確認し、
  変わったらログに警告を出す。
- ログ冒頭に環境と条件を記録する: Unityの版、OS、CPU、メモリ、
  Editorかどうか、GitのコミットID、各種EPS、配置
  （ObjAは原点・回転なし、ObjBは各軸+0.5・回転なし）。
  入力の頂点数・ファセット数は各行に書かれる。
- ObjB は各軸 +0.5 ずらして配置。差集合は B − A。
- `CELLSIZE = 0.1` はグリッド対照実験の条件であり、標準実装 D
  （グリッド不使用）の条件ではない。ベンチマークコードは対照実験と
  条件を揃えるため各マネージャへ 0.1 を設定してログにも記録するが、
  D の計測結果はこの値に依存しない。
- 4Dの精度集計: 体積と参照値の差、面積ベクトル和のノルム |S|、
  共有されていないリッジ数、3,000点の内外判定の不一致数
  （点は [-2.6, 2.6]^4 一様分布、System.Random シード0、
  全30演算で同じ点を使う）。

条件を変えたいときは `PaperBenchmark.cs` 冒頭の
`WarmupTrials` / `Trials` / `CellSize` を編集する。

## ファイル

- `PaperBenchmark.cs` — 表5・表6の測定本体
- `RemeasureBenchmark.cs` — 表5→表6の連続実行
- `RenderBenchmark.cs` — 表7の描画計測と図9撮影
- `GridAblationBenchmark.cs` — グリッド4方式対照実験
- `PaperBenchmarkCommon.cs` — 共通の入力生成・出力選択
- `PaperObjects4D.cs` / `PaperObjects3D.cs` — 基本オブジェクト4種のデータ
- `TmpUiFix.cs` — 描画計測時の FPS 表示
- `Editor/PaperBenchmarkEntry.cs` — メニュー項目
- `Editor/RenderBenchmarkSceneBuilder.cs` — 専用シーン作成

## デバッグ

- 失敗した組合せはログに `# ... FAILED:` の行が残り、Console に
  例外が出る。他の組合せは続行する。全体が失敗した場合は
  Console に `DONE (FAILED)` が出る。
- ブレークポイントは `PaperBenchmark.Run4D` / `Run3D` の
  `TimeCut(cut)` の前後、または `BooleanManager4D.CutMeshes` に置く。
