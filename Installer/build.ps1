# 配信準備ランチャー (無料版) publish手順
# 実行後、Inno Setupで HaishinJunbiLauncher.iss をコンパイルするとインストーラーができる。
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot

Push-Location $root
try {
    dotnet publish HaishinJunbiLauncher.vbproj -c Release -r win-x64 --self-contained false `
        -p:PublishSingleFile=false -o publish
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }

    $proc = Start-Process -FilePath ".\publish\HaishinJunbiLauncher.exe" `
        -ArgumentList "--selftest", "selftest-output" -Wait -PassThru
    if ($proc.ExitCode -ne 0) { throw "selftest failed" }

    Write-Host "publish完了: $root\publish"
    Write-Host "次に Inno Setup で Installer\HaishinJunbiLauncher.iss をコンパイルしてください。"
}
finally {
    Pop-Location
}
