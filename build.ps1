<#
.SYNOPSIS
    デモ一式をビルドし、artifacts フォルダーにデプロイ用の zip を作る。

.DESCRIPTION
    artifacts\app.zip              Web アプリ (ContosoInvoice.Web) の発行結果
    artifacts\install-scripts.zip  Managed Instance の構成スクリプト一式
                                   (Install.ps1 / settings.json / MSI / COM DLL)
    artifacts\Fabrikam.ReportWriter.msi など中間成果物もここに置く。

    -Language en を指定すると、install\settings.json の代わりに install\settings.en.json
    (英語の住所・振込先) を settings.json として install-scripts.zip に入れる。

    必要なもの: Visual Studio 2022 以降 (ASP.NET と Web 開発ワークロード)、.NET SDK 8 以降。
#>
[CmdletBinding()]
param(
    [string]$Configuration = 'Release',
    [switch]$SkipTests,
    [ValidateSet('ja', 'en')]
    [string]$Language = 'ja'
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$artifacts = Join-Path $root 'artifacts'

function Invoke-Checked {
    param([string]$FilePath, [string[]]$Arguments)
    Write-Host "> $FilePath $($Arguments -join ' ')" -ForegroundColor DarkGray
    & $FilePath @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "$FilePath が終了コード $LASTEXITCODE で失敗しました。"
    }
}

function Find-MSBuild {
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    if (-not (Test-Path $vswhere)) {
        throw 'vswhere.exe が見つかりません。Visual Studio (ASP.NET と Web 開発ワークロード) をインストールしてください。'
    }

    $path = & $vswhere -latest -prerelease -products * -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\amd64\MSBuild.exe' | Select-Object -First 1
    if (-not $path) {
        throw 'MSBuild.exe が見つかりません。'
    }

    return $path
}

New-Item -ItemType Directory -Path $artifacts -Force | Out-Null
foreach ($file in @('app.zip', 'install-scripts.zip', 'install-scripts.hash')) {
    $path = Join-Path $artifacts $file
    if (Test-Path $path) {
        Remove-Item -LiteralPath $path -Force
    }
}

Write-Host '== 1/5 COM コンポーネントと他社製 CLI をビルド' -ForegroundColor Cyan
Invoke-Checked dotnet @('build', (Join-Path $root 'src\ContosoLegacy.TaxCalculator\ContosoLegacy.TaxCalculator.csproj'), '-c', $Configuration, '--nologo', '-v', 'q')
Invoke-Checked dotnet @('build', (Join-Path $root 'src\Fabrikam.ReportWriter\Fabrikam.ReportWriter.csproj'), '-c', $Configuration, '--nologo', '-v', 'q')

Write-Host '== 2/5 MSI (WiX) をビルド' -ForegroundColor Cyan
Invoke-Checked dotnet @('build', (Join-Path $root 'src\Fabrikam.ReportWriter.Installer\Fabrikam.ReportWriter.Installer.wixproj'), '-c', $Configuration, '--nologo', '-v', 'q')

Write-Host '== 3/5 WebForms アプリを発行' -ForegroundColor Cyan
$msbuild = Find-MSBuild
$publishDir = Join-Path $artifacts 'publish\web'
Invoke-Checked $msbuild @(
    (Join-Path $root 'src\ContosoInvoice.Web\ContosoInvoice.Web.csproj'),
    "/p:Configuration=$Configuration",
    '/p:DeployOnBuild=true',
    '/p:DeployDefaultTarget=WebPublish',
    '/p:WebPublishMethod=FileSystem',
    '/p:DeleteExistingFiles=true',
    "/p:PublishUrl=$publishDir\",
    '/nologo', '/v:m')

if (-not $SkipTests) {
    Write-Host '== 4/5 単体テスト' -ForegroundColor Cyan
    Invoke-Checked dotnet @('test', (Join-Path $root 'tests\ContosoInvoice.Tests\ContosoInvoice.Tests.csproj'), '-c', $Configuration, '--nologo', '-v', 'q')
}
else {
    Write-Host '== 4/5 単体テスト (スキップ)' -ForegroundColor DarkYellow
}

Write-Host '== 5/5 zip を作成' -ForegroundColor Cyan
Add-Type -AssemblyName System.IO.Compression.FileSystem

$appZip = Join-Path $artifacts 'app.zip'
[System.IO.Compression.ZipFile]::CreateFromDirectory($publishDir, $appZip, [System.IO.Compression.CompressionLevel]::Optimal, $false)

# 構成スクリプトの zip は、ルートに Install.ps1 がある構造にする
$stage = Join-Path $artifacts 'install-scripts'
New-Item -ItemType Directory -Path $stage -Force | Out-Null
Copy-Item (Join-Path $root 'install\Install.ps1') $stage
$settingsFile = if ($Language -eq 'en') { 'install\settings.en.json' } else { 'install\settings.json' }
Copy-Item (Join-Path $root $settingsFile) (Join-Path $stage 'settings.json')
Copy-Item (Join-Path $root "src\Fabrikam.ReportWriter.Installer\bin\$Configuration\Fabrikam.ReportWriter.msi") $stage
Copy-Item (Join-Path $root "src\ContosoLegacy.TaxCalculator\bin\$Configuration\net48\ContosoLegacy.TaxCalculator.dll") $stage

$installZip = Join-Path $artifacts 'install-scripts.zip'
[System.IO.Compression.ZipFile]::CreateFromDirectory($stage, $installZip, [System.IO.Compression.CompressionLevel]::Optimal, $false)

# 内容が変わったときだけ blob 名が変わるようにハッシュを付ける (プランの更新とインスタンス再起動のきっかけになる)
$hash = (Get-FileHash -Path $installZip -Algorithm SHA256).Hash.Substring(0, 12).ToLowerInvariant()
Set-Content -Path (Join-Path $artifacts 'install-scripts.hash') -Value $hash -NoNewline -Encoding ascii

Write-Host ''
Write-Host 'ビルドが完了しました。' -ForegroundColor Green
Get-ChildItem $artifacts -File | Format-Table Name, @{ Name = 'KB'; Expression = { [math]::Ceiling($_.Length / 1KB) } } -AutoSize
Write-Host "install-scripts.zip のハッシュ: $hash (settings.json: $settingsFile)"
