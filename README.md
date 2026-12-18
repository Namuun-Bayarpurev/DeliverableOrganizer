# 納品物整理ツール（DeliverableOrganizer）

Azure DevOps の Pull Request（PR）の URL を入力するだけで、納品用の「コード（修正前後）」「仕様書」「テスト仕様書」をフォルダに自動で整理する Windows 向けデスクトップツール。

- 設計書：`納品物整理ツール UI・機能設計書.docx`（SharePoint、2026-11-24 版）
- 技術構成：C#（.NET 8）＋ WPF、MVVM（CommunityToolkit.Mvvm 8.4.0）、Excel 出力（ClosedXML 0.104.2）
- 対象リポジトリ：Azure DevOps Repos（dev.azure.com、*.visualstudio.com）

## 現在の状態

**土台・画面、PR 情報の取得（C1）、ソースの整理（F1）、仕様書の整理（F2）・テスト結果整理（F3）を実装済み（2026-11-30 時点）。**
［確認］は Azure DevOps から PR 情報を取得して PR 一覧に表示する。PR の分類は PR のリポジトリ名で決める（`_Doc` で終わる → 仕様書、`_Test` で終わる → テスト、それ以外 → ソース。改善⑦でタブを廃止）。［実行］はソースの PR を `<出力先>\コード\Pull Request {id}\before`／`after` に、仕様書・テストの PR を `<出力先>\仕様書`／`デバッグ\Pull Request {id}` の直下に（修正後の版だけを、対象パターンで絞り込んで）出力する。

## 起動方法

```powershell
dotnet run --project C:\MOON_WORK\01_Tools\DeliverableOrganizer
```

### コマンドラインで実行（画面を出さない）

```powershell
DeliverableOrganizer.exe --urls <URL のファイル> --out <出力先> [--combine code,spec,test] [--local <ローカルリポジトリ>]... [--existing recreate|overwrite|skip] [--no-prinfo] [--no-zip] [--links] [--log <ログ>]
```

［実行］と同じ出力をして終わる（`CommandLine.cs`）。`--links` で出力先に「レビュー議事録リンク集.xlsx」も出す。ログは `--log`（既定 `%TEMP%\DeliverableOrganizer_cli.log`）に書く。PAT は画面と同じ（資格情報マネージャー → `AZDO_PAT`）。settings.json は読み書きしない。終了コードは 0（エラーなし）／1（エラーあり）／2（引数が正しくない）。

ビルドのみの場合は `dotnet build`。.NET 8 SDK が必要。Visual Studio では `DeliverableOrganizer.sln`（本体とテスト）を開く。

PR 情報の取得には、対象リポジトリの読み取り権限（Code: Read）を持つ PAT が要る。画面の PAT 欄に入れるか、環境変数 `AZDO_PAT` に設定しておく（画面の入力が優先）。
「条件で検索」のプロジェクト一覧には Project and Team: Read も要る（なくてもプロジェクト名を直接入力すれば検索できる）。
「保存する」をオンにすると、PAT を Windows 資格情報マネージャー（汎用資格情報 `DeliverableOrganizer:AzureDevOpsPat`）に保存し、次回起動時に PAT 欄へ自動で入る。保存はオンにした時点・［確認］［実行］時・終了時、オフにすると削除。

## exe の作成

```powershell
dotnet publish DeliverableOrganizer.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish
```

`publish\DeliverableOrganizer.exe`（単一ファイル、約 0.4 MB）ができる。実行には .NET 8 デスクトップ ランタイムが要る。ランタイムなしで動かす場合は `--self-contained true` にする（サイズが大きくなる。どちらにするかは設計書 10 章の確認事項）。

## テスト

```powershell
dotnet test tests\DeliverableOrganizer.Tests
```

URL 解析、偽の HTTP 応答を使った PR 情報取得（ページング、再試行、認証エラー）、PR の条件検索（組織の入力、条件の確認、作成者・期間の絞り込み、検索モードの出力対象）、ソース出力（振り分け・既存フォルダ・パス変換）、出力先の確認、PAT 保存の単体テスト。Azure DevOps には接続しない（PAT 保存の 1 件だけ、テスト専用の名前で資格情報マネージャーを読み書きする）。

## フォルダ構成

```
DeliverableOrganizer/
├─ App.xaml / App.xaml.cs        起動処理（MainWindow と MainViewModel の生成）
├─ Views/
│  ├─ MainWindow.xaml(.cs)       メイン画面（画面項目 ①〜⑯）
│  ├─ MultiSelectBox.xaml(.cs)   複数選べる入力欄（▼の一覧でチェック。検索のリポジトリ・作成者）
│  └─ PreviewWindow.xaml(.cs)    プレビュー画面（出力予定ツリー）
├─ ViewModels/
│  ├─ MainViewModel.cs           共通設定、実行／中止、進捗、ログ
│  ├─ PrInputViewModel.cs        PR の URL・検索・パターン・PR 一覧
│  ├─ PrItemViewModel.cs         PR 一覧の 1 行
│  ├─ PrSearchViewModel.cs       条件で検索（組織・プロジェクト・作成者・期間・状態と検索結果）
│  └─ PreviewViewModel.cs        プレビューのツリー（TreeNode）
├─ Models/
│  ├─ Enums.cs                   Category, ExistingFolderMode, ChangeType, LogLevel
│  └─ PrModels.cs                PrRef, PrData, FileChange, CommitInfo, ExportOptions, LogEntry
├─ Services/
│  ├─ IDialogService.cs          ViewModel から画面操作するための窓口
│  ├─ DialogService.cs           フォルダ選択、プレビュー表示、エラー表示、エクスプローラー起動
│  ├─ PrUrlParser.cs             PR URL の解析（C1）
│  ├─ PrSearch.cs                PR の条件検索（組織の入力の解釈、条件の確認、作成者・期間の絞り込み、変更ファイル数）
│  ├─ CredentialProvider.cs      PAT の決定（C2。画面 → 環境変数 AZDO_PAT）
│  ├─ PatStore.cs                PAT の保存・復元（Windows 資格情報マネージャー）
│  ├─ AzureDevOpsClient.cs       REST API 呼び出し（C1。ページング、再試行 3 回）
│  ├─ PrLoader.cs                PR 情報を PrData にまとめる（C1。同じ PR は 1 回だけ取得）
│  ├─ ContentSource.cs           ファイル内容の取得（C3。Items API）
│  ├─ GitContentSource.cs        ローカルリポジトリからの取得（C3。git cat-file、なければ fetch、だめなら API）
│  ├─ LocalRepositoriesContentSource.cs  ローカルリポジトリが複数のとき、PR ごとに使うリポジトリを選ぶ
│  ├─ CodeExporter.cs            ソースの整理（F1。before／after）と F1〜F3 共通の出力処理（既存フォルダの扱い C6、_PR情報.txt）
│  ├─ CombinedExporter.cs        まとめて出力（PR フォルダに分けず、分類ごとに全 PR の変更をまとめる）
│  ├─ DocumentExporter.cs        仕様書の整理（F2）・テスト結果整理（F3）。修正後の版を PR フォルダ直下に出力
│  ├─ PathPattern.cs             対象パターン（⑧）の一致判定
│  ├─ PrInfoWriter.cs            _PR情報.txt（C4）
│  ├─ ReviewLinkListExporter.cs  レビュー議事録リンク集（xlsx）の出力（改善⑤）
│  ├─ OutputFolderValidator.cs   出力先フォルダの確認（書式・ドライブ・書き込み可否。なければ作成）
│  └─ SettingsStore.cs           画面の設定の保存・復元（settings.json。出力先フォルダとローカルリポジトリ）
└─ tests/
   └─ DeliverableOrganizer.Tests/  xUnit（本体の csproj は tests\ 配下を取り込まない設定にしている）
```

## 実装できたこと

### 土台
- [x] .NET 8 / WPF / CommunityToolkit.Mvvm のプロジェクト作成
- [x] 設計書 7 章のクラス構成に合わせた View / ViewModel / Model / Service の分割
- [x] 設計書のデータ構造を Model として定義（PrRef, PrData, FileChange, ExportOptions など。中身の処理は未実装）

### 画面（設計書 3・4 章）
| No | 項目 | 状態 |
|----|------|------|
| 1 | 出力先フォルダ＋［参照］ | 実装済み（フォルダ選択ダイアログ） |
| 2 | PAT（PasswordBox）＋「保存する」 | 実装済み（Windows 資格情報マネージャーに保存、起動時に復元） |
| 3 | ローカルリポジトリ＋［追加］ | 実装済み（1 行に 1 フォルダで複数指定可。［追加...］で選んだフォルダを 1 行追加。PR ごとに、そのリポジトリを指す git リモートがあるフォルダ → コミットを持つフォルダ → API の順に使う。前回の値を復元） |
| 4 | 機能タブ | 改善⑦で廃止。PR 一覧は 1 つにし、分類（コード／仕様書／デバッグ）はリポジトリ名で決めて「分類」列に出す。PR 一覧の見出しに登録件数を表示（空行・重複は数えない） |
| 5 | PR URL 入力（複数行） | 実装済み。「PR の指定方法」で「URL を貼り付け」と「条件で検索」を切り替える |
| 5' | 条件で検索 | 実装済み。組織（組織名か URL。入力済みの URL と前回の値を候補に出す）・プロジェクト（組織から一覧を取得）・リポジトリ（空欄なら全リポジトリ。候補はプロジェクトのリポジトリ一覧。ローカルリポジトリ欄とは別）・作成者（表示名かメールの部分一致、空白は無視。候補はプロジェクトの最近の PR の作成者）。リポジトリと作成者は▼の一覧でチェックして複数選べる（`Views/MultiSelectBox`）。直接入力するときの区切りはリポジトリがカンマ、作成者がセミコロン（表示名にカンマが入ることがあるため）。検索に使ったプロジェクト・作成者・リポジトリ（リポジトリは組織とプロジェクトごと）は最大 20 件まで覚え、次から候補の一番上に出す（一覧では「前回」と表示）・期間（作成日／完了日、両端の日を含む。既定は先月）・状態（完了／アクティブ／破棄をチェックで複数選べる。API は 1 回に 1 つしか指定できないので状態ごとに検索してまとめ、3 つとも選んだときは all で 1 回にする）で、プロジェクト内の全リポジトリの PR を最大 1000 件検索する。結果はすべてチェック済みで出し、変更ファイル数は後から 4 件ずつ取得する。検索モードでは、チェックした PR を［実行］［プレビュー］の対象にする（URL 入力欄は使わない）。組織・プロジェクト・リポジトリ・作成者は次回起動時に復元。検索条件は 3 行にまとめ、ログ欄を低くして PR 一覧の高さを確保している |
| 7' | ［リンク集を出力...］ | 実装済み（改善⑤）。検索モードでチェックした PR を「レビュー議事録リンク集.xlsx」の形で保存する（保存先は毎回選ぶ。最初は出力先フォルダ）。シート「レビュー議事録のリンク集」の 2 行目から、A 列に見出し（太字）、B 列に「Pull Request {番号}: {タイトル}」（PR へのリンク。Azure DevOps の「Copy to clipboard」と同じ）。見出しはリポジトリ名で決める：_Doc で終わる → FS:、_Test で終わる → UTFT:、それ以外 → GI:。GI → FS → UTFT の順、グループ内は PR 番号順、グループの間は 1 行空ける。Excel で開いているなどで保存できないときはエラーを表示する |
| 6 | ［確認］ | 実装済み（URL 解析と PR 情報取得。認証エラーはその場で中断してダイアログ表示） |
| 7 | PR 一覧 | 実装済み（PR 番号・タイトル・ブランチ・状態・変更ファイル数、エラー行は赤） |
| 8 | 対象パターン | 実装済み（仕様書用・テスト用の 2 つ。_Doc・_Test のリポジトリの PR に使う） |
| 9 | 出力範囲 | 不要のため削除（テストも PR の変更分だけを出力する。「PR 時点の全テスト仕様書」は作らない） |
| 10 | _PR情報.txt を出力 | 実装済み（既定 ON） |
| 10'' | コードを zip に | 実装済み（既定 ON）。コードを PR ごとに `コード\Pull Request {id}.zip` にする（zip の中は `Pull Request {id}\before`・`after`。_PR情報.txt を出力するときはそれも入る）。PR フォルダは残さない。既存の zip は既存フォルダと同じ扱い（スキップなら残し、それ以外は作り直す）。まとめて出力するときは zip にしない。コマンドラインでは `--no-zip` で zip にしない |
| 10' | まとめて出力 | 実装済み。コード・仕様書・デバッグごとにチェックする（既定 OFF）。チェックした分類は PR フォルダに分けず、コードは `コード\before\{リポジトリ}`（修正前）・`コード\after\{リポジトリ}`（修正後）、仕様書は `仕様書` の直下に修正後を出す（リポジトリのフォルダは作らず、先頭の `Contents` フォルダも外す。例：`/Contents/Project/a.md` → `仕様書\Project\a.md`。別のリポジトリに同じパスがあれば 1 つしか出ないので警告をログに出す）、デバッグは `デバッグ\{リポジトリ}` に修正後を出す。同じファイルを複数の PR が変更していれば、修正後は最後の PR、修正前は最初の PR のもの（最初の PR で追加したファイルは修正前を出さない。最後の PR で削除・名前変更したファイルは修正後を出さない）。PR の先後は完了日（未完了の PR はその後で、最後のコミット日時の順）。_PR情報.txt は出さない。既存フォルダの扱いは before／after（デバッグはリポジトリのフォルダ、仕様書は直下に書くフォルダ・ファイル）ごとで、PR フォルダは消さない |
| 11 | 既存フォルダ | 実装済み（上書き／削除して再作成／スキップ、既定は削除して再作成） |
| 12 | ［プレビュー］ | 実装済み。ツリーはカテゴリ／PR フォルダまで（変更ファイルは未表示） |
| 13 | ［実行］／［中止］ | 実装済み（ソースの整理のみ出力。仕様書・テストはスキップ） |
| 14 | ［出力先を開く］ | 実装済み（完了後に有効、エクスプローラーで開く） |
| 15 | 進捗バー | 実装済み（処理済み件数／全体） |
| 16 | ログ | 画面表示は実装済み（警告はオレンジ、エラーは赤、自動スクロール）。ファイル出力は未実装 |

- ［実行］［プレビュー］は、出力先が入力されていて URL が 1 件以上あるときだけ有効
- 実行中は［確認］［プレビュー］［出力先を開く］を無効化

### 動作確認
- UI Automation で入力・タブ切替・確認・実行・中止・プレビューを操作し、期待どおり動くことを確認済み

## 今後実装するべきこと

推奨する順番で並べている。

### 1. PR 情報の取得（C1）
- [x] `PrUrlParser`：dev.azure.com／*.visualstudio.com（DefaultCollection 付き、プロジェクト省略形も可）の URL から組織・プロジェクト・リポジトリ・PR 番号を取り出す
- [ ] 形式が正しくない URL を PR 一覧の件数から外す（［実行］ではエラーとしてログに出し、スキップ済み）
- [x] `AzureDevOpsClient`：REST API（api-version 7.1、Basic 認証）、HttpClient、再試行 3 回（通信エラー・5xx・429）
  - `pullrequests/{id}`、`iterations`、`iterations/{n}/changes?$compareTo=0`（2000 件ごとのページング、フォルダは除外）、`commits`（継続トークンでページング）
  - `items`（ファイル内容）は追加済み。全ファイル一覧（`recursionLevel=Full`）は F3 の確認事項が決まってから
- [x] `PrLoader`：PR・修正前 SHA（commonRefCommit）・修正後 SHA（sourceRefCommit）・変更一覧・コミット履歴（古い順）を `PrData` にまとめる
- [x] ［確認］を本実装に置き換え、PR 一覧にタイトル・ブランチ・状態・変更ファイル数を表示
- [x] 同じ PR は 1 回だけ取得する（`PrLoader` が 1 回の操作の中で結果を使い回す。［実行］でも 1 回の実行につき `PrLoader` を 1 つ作って使うこと）

### 2. 認証（C2）
- [x] `CredentialProvider`：画面の PAT → 環境変数 `AZDO_PAT` の順に使う
- [ ] `git credential fill` を 3 番目の手段として追加する
- [x] 認証エラー（401／403／203）で処理を中断し、「PAT の権限（Code: Read）を確認」ダイアログを出す（［確認］［実行］とも）
- [x] PAT をログに出さない（例外メッセージ・ログに PAT を含めていない）

### 3. ファイル取得（C3）
- [x] `IContentSource`
- [x] `GitContentSource`：`git cat-file blob {SHA}:{path}` で取得。コミットが無ければ PR のリポジトリを指すリモート（origin 優先）から `git fetch {remote} {SHA}`（ソースの整理のみ対応）
  - Git LFS のファイルは git にはポインタしかないため、ポインタ（`version https://git-lfs.github.com/spec/v1` で始まる 1024 バイト未満の内容）なら API で実体を取得する
  - 作業ツリー・ブランチ・HEAD は変更しない。SHA 指定なので、別のリポジトリを指定しても内容を取り違えない
  - 完了時に「ローカル git n 件、API m 件」をログに出す
- [x] `ApiContentSource`：`items?path=…&versionDescriptor.version={SHA}&resolveLfs=true&$format=octetStream`（`resolveLfs=true` で Git LFS のファイルも実体を返す）
- [x] git を優先し、失敗したら API で取得（git リポジトリでない・git がない場合は最初から API）
- [x] 同時取得を 4 件までに制限（`Parallel.ForEachAsync`、`ExportOptions.MaxParallel`）

### 4. 出力（F1〜F3、C4、C6）
- [x] `CodeExporter`（F1）：`コード\Pull Request {id}\before`／`after` に出力
  - 修正＝両方、追加＝after のみ、削除＝before のみ、名前変更＝旧パスで before／新パスで after
- [x] `DocumentExporter`（F2・F3）：修正後のファイルを PR フォルダ直下に出力（削除ファイルは出力しない。名前変更は新しいパスで出力）
  - 仕様書 → `仕様書\`、テスト → `デバッグ\`
  - 仕様書は先頭の `Contents` フォルダを外す（`/Contents/MVE/a.docx` → `仕様書\Pull Request {id}\MVE\a.docx`。まとめて出力と同じ）
  - 対象パターン（カンマ区切り。空欄なら変更ファイルすべて）で絞り込み。`PathPattern` の規則：
    - `/` を含まない（`*.xlsx`）→ ファイル名と比べる
    - `/` で終わる（`/テスト仕様書/`）→ そのフォルダの下にあれば一致
    - その他の `/` を含むもの（`*/テスト仕様書/*`、`/docs/*.xlsx`）→ パス全体と比べる。`/` で始まらなければどの階層からでもよい
    - `*` は任意の文字列、`?` は任意の 1 文字。大文字・小文字は区別しない
- [x] `_PR情報.txt`（C4）：PR の概要、コミット履歴（古い順）と変更一覧。UTF-8（BOM 付き）・CRLF
- [x] 既存フォルダの扱い（C6）：上書き／削除して再作成／スキップ
- [x] リポジトリ内のフォルダ構成を維持し、内容はそのまま書き込む（文字コード・改行コードは変換しない）
- [x] 仮実装の `MainViewModel.RunAsync` を本実装に置き換える（F1〜F3）

### 5. ログ・設定（C7）
- [ ] `FileLogger`：画面と同じ内容を `<出力先>\_log\yyyyMMdd_HHmmss.log`（UTF-8）に出力
- [ ] 設定の保存（`Services/SettingsStore.cs`）：`%APPDATA%\納品物整理ツール\settings.json` に保存し、次回起動時に復元（PAT は保存しない）
  - [x] OutputFolder：［実行］時（出力先の確認が通った後）と終了時に保存。空欄のときは前回の値を残す
  - [x] LocalRepositories：同じタイミングで保存（空欄なら空で保存）
  - [ ] 残りのキー：SpecPatterns, TestPatterns, WritePrInfo, ExistingFolder, PrFolderFormat, MaxParallel（`AppSettings` に項目を足して `MainViewModel` で復元・保存する）

### 6. エラー処理（設計書 9 章）
- [x] 1 件の PR や 1 ファイルの失敗で全体を止めず、完了時にエラー件数を報告
- [x] PR が存在しない（404）・通信エラー → その PR をスキップしてログにエラー
- [x] ファイル取得失敗 → そのファイルだけスキップしてログに警告
- [x] 出力先に書き込めない → 中断してエラーダイアログ（［実行］前に `OutputFolderValidator` で確認。絶対パスでない・使えない文字・ドライブがない・ファイル・書き込めない場合。フォルダがなければ作成する）
- [x] ［中止］時は処理中のファイルを書き終えてから停止

### 7. その他
- [ ] C5 プレビュー：PR 情報取得後の変更ファイルまでツリーに表示し、実際のファイル数を出す
- [x] PAT を Windows 資格情報マネージャーに保存（「保存する」チェック。`Services/PatStore.cs`）
- [ ] 260 文字を超えるパスへの対応（`\\?\` 形式）
- [ ] PR フォルダ名の書式設定（既定 `Pull Request {id}`）
- [ ] 単体テスト（URL 解析、PR 情報取得、出力パスの組み立ては作成済み。パターン一致が残り）
- [ ] 配布設定（単一 exe）

### 確認事項が決まってから実装するもの（設計書 10 章）
- [ ] コミット単位の before／after 出力（`Pull Request XXXX/コミット連番_SHA/before, after`）
- [ ] 対象パターンの既定値（仕様書・テスト仕様書の置き場所が決まってから）

## 確認事項が決まるまでの仮の動き

| 確認事項 | 仮の動き |
|----------|----------|
| 既存フォルダがある場合の既定動作 | 「削除して再作成」 |
| 配布形態 | .NET 8 ランタイムが入っている前提で作成 |
