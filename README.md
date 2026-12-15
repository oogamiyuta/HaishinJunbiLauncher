# 配信準備ランチャー (無料版)

OBS、読み上げソフト、Discordなど、配信で使うソフトを登録しておき、
ワンクリックでまとめて起動・まとめて終了できるWindowsツールです。

- 言語/環境: VB.NET、.NET 10(net10.0-windows、LTS)WinForms
- 無料版はGPL-3.0で公開しています([LICENSE](LICENSE))。
  有料版は別ライセンス(EULA)でBOOTH販売予定です。

## 機能

- 起動・終了セットの登録(1セット)
  - ソフト名、実行ファイル(.exe / .bat / .cmd / .lnk)、引数、作業フォルダ、
    起動前待機秒数(0から600秒)、有効/無効を登録できます
  - 並び順がそのまま起動順になります(上へ/下へで入れ替え)
- 「まとめて起動!」で有効なソフトを順番に起動
  - すでに起動中のソフトはスキップできます(設定で切替)
  - 1つ失敗しても残りは起動を続け、結果をログに表示します
- 「起動したものをまとめて終了」で、このアプリが起動したものだけを逆順に終了
- 「登録ソフトをまとめて終了(確認あり)」で、登録パスと一致するプロセスだけを終了
  - 同じ名前でも別の場所のソフトは対象にしません
- 強制終了は確認ダイアログを経た場合だけ実行します
  - 通常終了できないソフト向けです。未保存データが失われる場合があるため、
    先に通常終了を試してください

## 無料版/有料版の違い

| 機能 | 無料版 | 有料版 |
| --- | --- | --- |
| 起動・終了セット登録とワンクリック実行(1セット) | ○ | ○ |
| 複数プロファイル切替(ゲーム別・雑談別など) | - | ○ |
| 配信開始時の告知文生成(Discord/X投稿文の生成とコピー) | - | ○ |
| タイマー起動(指定時刻にまとめて起動) | - | ○ |

有料版の告知文生成は投稿文を作ってコピーするだけです。
Discord/Xへ自動送信はしません(Webhook URLの任意設定欄はありますが、
テスト送信も含め送信機能は含みません)。

## 使い方

1. 「ソフトを追加...」でOBSなどの実行ファイルを選ぶか、
   「空の登録を追加」してパスを入力します。
2. 必要なら引数・作業フォルダ・起動前待機秒数を設定し、「入力を反映」します。
3. 「設定を保存」します(終了時にも自動保存されます)。
4. 配信前に「まとめて起動!」、配信後に「起動したものをまとめて終了」を押します。

`samples/sample_settings.json` は架空パスのサンプルです。
設定ファイルの形の参考にしてください。

## 動作環境

- Windows 10 / 11 (64bit)
- .NET 10 Desktop Runtime (x64)
  未導入の場合は Microsoft 公式サイトから「.NET Desktop Runtime 10」を
  インストールしてください。

## ビルド手順

.NET 10 SDK が必要です。

```powershell
git clone https://github.com/oogamiyuta/HaishinJunbiLauncher.git
cd HaishinJunbiLauncher
dotnet build HaishinJunbiLauncher.vbproj -c Release
.\bin\Release\net10.0-windows\HaishinJunbiLauncher.exe --selftest selftest-output
```

`--selftest` は登録検証、起動・終了計画、モックによる起動・終了
(実アプリは起動・終了しません)、強制終了の確認ガード、設定の往復を検証し、
全合格で終了コード0を返します。

## インストーラー

Inno Setup用のスクリプトを用意しています。

1. `Installer\build.ps1` を実行する(publishして `publish\` に出力し、selftestも実行)。
2. Inno Setupで `Installer\HaishinJunbiLauncher.iss` をコンパイルする
   (`Installer\Output\HaishinJunbiLauncher-Setup.exe` ができます)。

## 設定とデータの場所

- 設定: `%AppData%\HaishinJunbiLauncher\settings.json`
- クラッシュログ: `%AppData%\HaishinJunbiLauncher\logs\`

## ライセンス

GPL-3.0([LICENSE](LICENSE))です。
有料版は著作権者が別条件(EULA)で許諾するデュアルライセンス方式のため、
外部コントリビューションを取り込む場合は権利関係の確認が必要になります。
