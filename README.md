# 時計ガジェット (watch_app)

WindowsとLinuxのデスクトップに置く時計です。発行: 医療法人慈善会

![アナログ15種類](docs/manual/faces-analog.png)
![デジタル15種類](docs/manual/faces-digital.png)

- **ダウンロード:** [最新のリリース](https://github.com/hidetako/watch_app/releases/latest) の `WatchApp-Setup-x.y.z.exe` (Windows) または `watchapp_x.y.z_all.deb` (Linux)
- **使い方:** [取扱説明書 (PDF)](docs/WatchApp-manual.pdf)
- **機能:** アナログ・デジタル各15デザイン、自分の写真を背景にするデザイン、タイマー、ストップウォッチ、アラーム、大きさの変更、Googleカレンダーの予定表示、自動更新
- **対応:** Windows 10 / 11 (64ビット)。管理者の権限はいりません。Linuxは Ubuntu 24.04・26.04 と Debian 13 で確認。`sudo apt install ./watchapp_x.y.z_all.deb` で入ります。

## 開発

- `build.bat` … Windows標準のC#コンパイラで `bin\WatchApp.exe` を作ります。
- `build.sh` … Linux用。Monoのコンパイラで `bin/linux/WatchApp.exe` と `dist/watchapp_x.y.z_all.deb` を作ります。
- `src/Linux.cs` … Linuxだけの処理(透ける窓、音、自動起動、更新)。ほかのソースはWindowsと共通です。
- `tests/linux.sh` … Linuxの画面テスト
- `src/Faces.cs` 盤面のデザイン / `src/Gadget.cs` 時計の本体 / `src/Settings.cs` 設定画面 / `src/Calendar.cs` カレンダーの読み込み / `src/Core.cs` 設定・アラーム・更新
- `installer/WatchApp.iss` … インストーラー (Inno Setup 6)
- `docs/manual/manual.html` … 説明書の元原稿。ブラウザーの印刷でPDFにします。
- `main` にpushするたびに、GitHub ActionsがWindowsとLinuxでビルドとテストを行います。

### 電子署名

`main` のビルドでは、GitHub Actions が本体・インストーラー・アンインストーラーに医療法人慈善会の電子署名を付けます(Azure Artifact Signing、鍵の登録は不要)。Pull Request と手元のビルドは署名なしです。署名が有効でなければ公開は止まります。

### 新しい版を出す

1. `src/Core.cs` の `AssemblyVersion` と `AssemblyFileVersion` を上げる(例: `1.1.0.0`)
2. `docs/release-notes/v1.1.0.md` に変更点を書く
3. `main` にpushする
4. GitHubの Actions → build → Run workflow で「リリースとして公開する」にチェックを入れて実行する

テストに通るとリリースが公開され、利用者の時計は自動で更新されます(6時間ごとに確認)。

## ライセンス

[MIT License](LICENSE) © 2026 医療法人慈善会
