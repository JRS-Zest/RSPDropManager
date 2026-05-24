# RSPDropManager

RSPDropManagerApp.exe を再生成するためのソース一式です。

## 必要環境

- .NET SDK 10.0 以上
- Windows

## ビルド

```powershell
cd RSPDropManagerApp
dotnet restore
dotnet publish -c Release -r win-x64 --self-contained false
```

出力先:

- `RSPDropManagerApp/bin/Release/net10.0-windows/win-x64/publish/`

## GitHub Actions で EXE 化

- `Actions` タブから `Build EXE` を手動実行、または `main` への push で自動実行されます。
- 成果物は Artifact `RSPDropManagerApp-win-x64` として保存されます。
- Artifact には `RSPDropManagerApp-win-x64.zip` が含まれます。

## 主要構成

- `新しいフォルダー.sln`: ソリューション
- `RSPDropManagerApp/RSPDropManagerApp.csproj`: WPF プロジェクト
- `RSPDropManagerApp/*.xaml`, `RSPDropManagerApp/*.cs`: 画面・ロジック
- `RSPDropManagerApp/Converters/`, `RSPDropManagerApp/Models/`, `RSPDropManagerApp/Services/`: 機能実装
- `RSPDropManagerApp/2.ico`: アプリケーションアイコン
