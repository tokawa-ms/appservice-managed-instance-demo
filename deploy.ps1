<#
.SYNOPSIS
    デモ環境を Azure にデプロイする。

.DESCRIPTION
    1. build.ps1 でアプリと構成スクリプトの zip を作る (-SkipBuild で省略)
    2. 1 段階目: マネージド ID、ストレージ、Key Vault、シークレット、ロール割り当て、
       (閉域構成のとき) VNet・プライベート エンドポイント・プライベート DNS ゾーンを作る
    3. 構成スクリプトの zip を blob にアップロードする (内容のハッシュを blob 名に含める)
       閉域構成では、デプロイ端末からストレージに届かないため、VNet 内で使い捨てのコンテナーを動かしてアップロードする
    4. 2 段階目: Managed Instance プラン (構成スクリプト / レジストリ アダプター / ストレージ マウント) と
       比較用の通常プラン、両方の Web アプリを作る
    5. 両方の Web アプリに同じ app.zip を配置する

    構成スクリプトの blob が無い状態でプランを作ると、インスタンスの起動時にスクリプトを取得できないため、
    2 段階に分けている。

.PARAMETER PublicNetworking
    ストレージと Key Vault をパブリック エンドポイントで使う。Azure Policy でパブリック アクセスが
    無効にされるサブスクリプションでは使えない。既定は閉域構成。

.PARAMETER InvoiceMountType
    Z: ドライブの種類。AzureFiles (既定) は永続共有。LocalStorage は一時ストレージの明示指定。

.PARAMETER Language
    画面と請求書 PDF の表示言語。ja (既定) は日本語、en は英語。en のときは build.ps1 -Language en で
    英語の住所・振込先 (install\settings.en.json) を構成スクリプトの zip に入れ、両方の Web アプリの
    アプリ設定 UiLanguage を en にする。

.PARAMETER IssuerName
    請求書の発行元名 (Key Vault に格納する)。省略時は、ja なら main.bicep の既定値、
    en なら 'Contoso Trading Co., Ltd.' を使う。

.PARAMETER PreflightOnly
    Azure の事前検証だけを実行する。ビルド、リソース作成、アップロードは行わない。

.EXAMPLE
    ./deploy.ps1 -EnvironmentName contoso-mi-demo

.EXAMPLE
    ./deploy.ps1 -EnvironmentName contoso-mi-en -Language en
#>
[CmdletBinding()]
param(
    [ValidateLength(1, 20)]
    [string]$EnvironmentName = 'contoso-mi-demo',
    [string]$Location = 'eastasia',
    [switch]$SkipBuild,
    [switch]$NoComparison,
    [switch]$PublicNetworking,
    [ValidateSet('AzureFiles', 'LocalStorage')]
    [string]$InvoiceMountType = 'AzureFiles',
    [switch]$EnableBastion,
    [ValidateSet('ja', 'en')]
    [string]$Language = 'ja',
    [string]$IssuerName,
    [switch]$PreflightOnly,
    [string]$PrincipalId
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$artifacts = Join-Path $root 'artifacts'
$template = Join-Path $root 'infra\main.bicep'

function Invoke-Az {
    param([string[]]$Arguments)
    $output = & az @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "az $($Arguments[0..1] -join ' ') が終了コード $LASTEXITCODE で失敗しました。"
    }

    return $output
}

function ConvertFrom-AzJson {
    param([object[]]$Lines)
    return ($Lines -join "`n") | ConvertFrom-Json
}

function Get-ParameterArgs {
    param([hashtable]$Parameters)
    $parameterArgs = @()
    foreach ($key in $Parameters.Keys) {
        $parameterArgs += "$key=$($Parameters[$key])"
    }

    return $parameterArgs
}

function Test-Deployment {
    param([hashtable]$Parameters)
    $parameterArgs = Get-ParameterArgs $Parameters

    # クォータ不足などはプランの作成時まで分からないため、最初に検証だけ行う
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $output = & az deployment sub validate --name "$EnvironmentName-$Location-validate" --location $Location --template-file $template --parameters @parameterArgs --output none 2>&1 | Out-String
        $exitCode = $LASTEXITCODE
    }
    finally {
        $ErrorActionPreference = $previous
    }

    if ($exitCode -ne 0) {
        if ($output -match 'OverQuota') {
            throw "このサブスクリプションでは、$Location に App Service プランを作るためのクォータがありません。Managed Instance の対応リージョン内で別の配置先を選ぶか、クォータの引き上げを申請してください。`n$output"
        }

        throw "テンプレートの事前検証に失敗しました。`n$output"
    }
}

function Invoke-Deployment {
    param([string]$Name, [hashtable]$Parameters)
    $parameterArgs = Get-ParameterArgs $Parameters

    Write-Host "> az deployment sub create --name $Name" -ForegroundColor DarkGray
    $outputs = ConvertFrom-AzJson (Invoke-Az (@('deployment', 'sub', 'create', '--name', $Name, '--location', $Location, '--template-file', $template, '--parameters') + $parameterArgs + @('--query', 'properties.outputs', '--output', 'json')))
    $result = @{}
    foreach ($property in $outputs.PSObject.Properties) {
        $result[$property.Name] = $property.Value.value
    }

    return $result
}

function Send-InstallScriptFromLocal {
    param([string]$StorageAccount, [string]$Container, [string]$BlobName, [string]$File)

    # ロール割り当ての反映に数分かかることがあるため、再試行する
    for ($attempt = 1; $attempt -le 12; $attempt++) {
        & az storage blob upload --account-name $StorageAccount --container-name $Container --name $BlobName --file $File --auth-mode login --overwrite true --only-show-errors --output none
        if ($LASTEXITCODE -eq 0) {
            return
        }

        Write-Host "  アップロードに失敗しました。権限の反映を待って再試行します ($attempt/12)" -ForegroundColor DarkYellow
        Start-Sleep -Seconds 20
    }

    throw '構成スクリプトをアップロードできませんでした。Storage Blob Data Contributor ロールと、ストレージのネットワーク設定を確認してください。'
}

function Send-InstallScriptFromVnet {
    param([string]$ResourceGroup, [hashtable]$Foundation, [string]$BlobName, [string]$File)

    $jobName = "upload-$($BlobName.Replace('.zip', ''))"
    $parameterFile = Join-Path ([System.IO.Path]::GetTempPath()) "$jobName.parameters.json"
    $parameters = @{
        '$schema'      = 'https://schema.management.azure.com/schemas/2019-04-01/deploymentParameters.json#'
        contentVersion = '1.0.0.0'
        parameters     = @{
            name               = @{ value = $jobName }
            subnetId           = @{ value = $Foundation.deploySubnetId }
            identityId         = @{ value = $Foundation.deployIdentityId }
            identityClientId   = @{ value = $Foundation.deployIdentityClientId }
            storageAccountName = @{ value = $Foundation.storageAccountName }
            containerName      = @{ value = $Foundation.installScriptContainerName }
            blobName           = @{ value = $BlobName }
            zipBase64          = @{ value = [Convert]::ToBase64String([System.IO.File]::ReadAllBytes($File)) }
        }
    }
    [System.IO.File]::WriteAllText($parameterFile, ($parameters | ConvertTo-Json -Depth 5), (New-Object System.Text.UTF8Encoding($false)))

    try {
        Write-Host "> az deployment group create --name $jobName (VNet 内のコンテナーでアップロード)" -ForegroundColor DarkGray
        Invoke-Az @('deployment', 'group', 'create', '--resource-group', $ResourceGroup, '--name', $jobName, '--template-file', (Join-Path $root 'infra\upload-install-script.bicep'), '--parameters', "@$parameterFile", '--output', 'none') | Out-Null

        $deadline = (Get-Date).AddMinutes(12)
        do {
            Start-Sleep -Seconds 15
            $state = (& az container show --resource-group $ResourceGroup --name $jobName --query 'containers[0].instanceView.currentState' --output json) -join "`n" | ConvertFrom-Json
            Write-Host "  コンテナーの状態: $($state.state) $($state.detailStatus)" -ForegroundColor DarkGray
        } while ($state.state -ne 'Terminated' -and (Get-Date) -lt $deadline)

        $logs = (& az container logs --resource-group $ResourceGroup --name $jobName) -join "`n"
        Write-Host $logs -ForegroundColor DarkGray
        if ($state.state -ne 'Terminated' -or $state.exitCode -ne 0 -or $logs -notmatch 'UPLOAD_OK') {
            throw "VNet 内からのアップロードに失敗しました (状態: $($state.state), 終了コード: $($state.exitCode))。"
        }
    }
    finally {
        Remove-Item $parameterFile -ErrorAction SilentlyContinue
        & az container delete --resource-group $ResourceGroup --name $jobName --yes --output none
    }
}

Write-Host '== Azure のサインイン状態を確認' -ForegroundColor Cyan
$account = ConvertFrom-AzJson (Invoke-Az @('account', 'show', '--output', 'json'))
Write-Host "サブスクリプション: $($account.name) ($($account.id))"

$documentedRegions = @('eastasia', 'westcentralus', 'northeurope', 'eastus', 'australiaeast', 'centralindia', 'southindia')
if ($Location -notin $documentedRegions) {
    throw "$Location は確認済みの Managed Instance 対応リージョンに含まれません。https://learn.microsoft.com/azure/app-service/overview-managed-instance#current-limitations を確認してください。対応リージョンが追加された場合は deploy.ps1 の一覧も更新してください。"
}

$principalType = 'User'
if (-not $PrincipalId) {
    if ($account.user.type -eq 'user') {
        $PrincipalId = (Invoke-Az @('ad', 'signed-in-user', 'show', '--query', 'id', '--output', 'tsv')) -join ''
    }
    else {
        $PrincipalId = (Invoke-Az @('ad', 'sp', 'show', '--id', $account.user.name, '--query', 'id', '--output', 'tsv')) -join ''
        $principalType = 'ServicePrincipal'
    }
}

$privateNetworking = -not $PublicNetworking
$mountType = $InvoiceMountType
$common = @{
    environmentName     = $EnvironmentName
    location            = $Location
    principalId         = $PrincipalId
    principalType       = $principalType
    deployComparisonApp = (-not $NoComparison).ToString().ToLowerInvariant()
    privateNetworking   = $privateNetworking.ToString().ToLowerInvariant()
    enableBastion       = $EnableBastion.IsPresent.ToString().ToLowerInvariant()
    uiLanguage          = $Language
}

if (-not $IssuerName -and $Language -eq 'en') {
    $IssuerName = 'Contoso Trading Co., Ltd.'
}

if ($IssuerName) {
    $common.issuerName = $IssuerName
}

Write-Host "== 事前検証 ($Location)" -ForegroundColor Cyan
Test-Deployment -Parameters ($common + @{ deployCompute = 'true'; installScriptBlobName = 'preflight.zip'; invoiceMountType = $mountType })
if ($PreflightOnly) {
    Write-Host '事前検証が完了しました。リソースは作成していません。MI プランの作成とアダプターの動作は別途実機で確認が必要です。' -ForegroundColor Green
    return
}

if (-not $SkipBuild) {
    Write-Host '== ビルド' -ForegroundColor Cyan
    & (Join-Path $root 'build.ps1') -Language $Language
}

$appZip = Join-Path $artifacts 'app.zip'
$installZip = Join-Path $artifacts 'install-scripts.zip'
if (-not (Test-Path $appZip) -or -not (Test-Path $installZip)) {
    throw 'artifacts に app.zip / install-scripts.zip がありません。先に build.ps1 を実行してください。'
}

# -SkipBuild のときに、別の言語でビルドした構成スクリプトの zip を使わないようにする
Add-Type -AssemblyName System.IO.Compression.FileSystem
$expectedSettings = [System.IO.File]::ReadAllText((Join-Path $root $(if ($Language -eq 'en') { 'install\settings.en.json' } else { 'install\settings.json' })))
$zip = [System.IO.Compression.ZipFile]::OpenRead($installZip)
try {
    $entry = $zip.GetEntry('settings.json')
    $reader = New-Object System.IO.StreamReader($entry.Open())
    try { $packedSettings = $reader.ReadToEnd() } finally { $reader.Dispose() }
}
finally {
    $zip.Dispose()
}

if ($packedSettings -ne $expectedSettings) {
    throw "install-scripts.zip の settings.json が -Language $Language と一致しません。build.ps1 -Language $Language でビルドし直してください。"
}

$hash = (Get-FileHash -Path $installZip -Algorithm SHA256).Hash.Substring(0, 12).ToLowerInvariant()
$blobName = "install-$hash.zip"
Write-Host "== 1 段階目: ID・ストレージ・Key Vault$(if ($privateNetworking) { '・VNet・プライベート エンドポイント' })" -ForegroundColor Cyan
$foundation = Invoke-Deployment -Name "$EnvironmentName-$Location-foundation" -Parameters ($common + @{ deployCompute = 'false'; invoiceMountType = $mountType })
$resourceGroup = $foundation.resourceGroupName

# Azure Policy がストレージ アカウントの設定を書き換えることがあるため、実際の状態を確認する
$storageState = ConvertFrom-AzJson (Invoke-Az @('storage', 'account', 'show', '--resource-group', $resourceGroup, '--name', $foundation.storageAccountName, '--query', '{publicNetworkAccess:publicNetworkAccess, allowSharedKeyAccess:allowSharedKeyAccess}', '--output', 'json'))
if (-not $privateNetworking -and $storageState.publicNetworkAccess -eq 'Disabled') {
    throw 'ストレージ アカウントのパブリック アクセスが無効にされています (Azure Policy など)。-PublicNetworking を付けずに閉域構成でデプロイしてください。'
}

if ($mountType -eq 'AzureFiles' -and $storageState.allowSharedKeyAccess -eq $false) {
    throw '共有キー認証の設定が無効に変更されています。この設定だけで SMB マウント可否は断定できませんが、組織のアカウントキー利用方針を確認するまで停止します。永続共有を一時ストレージに自動変更しません。一時保存のデモを選ぶ場合のみ -InvoiceMountType LocalStorage を明示してください。作成済みリソースは destroy.ps1 で削除できます。'
}

Write-Host "== 構成スクリプトをアップロード ($($foundation.storageAccountName)/$($foundation.installScriptContainerName)/$blobName)" -ForegroundColor Cyan
if ($privateNetworking) {
    Send-InstallScriptFromVnet -ResourceGroup $resourceGroup -Foundation $foundation -BlobName $blobName -File $installZip
}
else {
    Send-InstallScriptFromLocal -StorageAccount $foundation.storageAccountName -Container $foundation.installScriptContainerName -BlobName $blobName -File $installZip
}

Write-Host "== 2 段階目: App Service プランと Web アプリ (Z: ドライブ: $mountType)" -ForegroundColor Cyan
Write-Host '   Managed Instance プランの作成と構成スクリプトの実行には 10 分以上かかることがあります。'
try {
    $compute = Invoke-Deployment -Name "$EnvironmentName-$Location-compute" -Parameters ($common + @{ deployCompute = 'true'; installScriptBlobName = $blobName; invoiceMountType = $mountType })
}
catch {
    $messages = (& az deployment operation group list --resource-group $resourceGroup --name contoso-invoice-resources --query "[?properties.provisioningState=='Failed'].properties.statusMessage" --output json) -join "`n"
    $failurePath = Join-Path $artifacts 'deployment-failure.json'
    [System.IO.File]::WriteAllText($failurePath, $messages, (New-Object System.Text.UTF8Encoding($false)))
    if ($messages -match 'Requested features are not allowed for subscription') {
        throw "Managed Instance プランの作成が拒否されました (Requested features are not allowed for subscription)。対応リージョン、SKU、サブスクリプションの利用条件を確認してください。このメッセージだけでは原因を特定できません。詳細: $failurePath。作成済みリソースは destroy.ps1 で削除できます。"
    }

    throw
}

Write-Host '== アプリを配置' -ForegroundColor Cyan
$apps = @($compute.managedInstanceAppName)
if ($compute.comparisonAppName) {
    $apps += $compute.comparisonAppName
}

foreach ($app in $apps) {
    Write-Host "> az webapp deploy --name $app" -ForegroundColor DarkGray
    Invoke-Az @('webapp', 'deploy', '--resource-group', $resourceGroup, '--name', $app, '--src-path', $appZip, '--type', 'zip', '--only-show-errors', '--output', 'none') | Out-Null
}

Write-Host ''
Write-Host 'デプロイが完了しました。' -ForegroundColor Green
Write-Host "  Managed Instance  : $($compute.managedInstanceAppUrl)"
if ($compute.comparisonAppUrl) {
    Write-Host "  通常の App Service: $($compute.comparisonAppUrl)"
}
Write-Host "  リソース グループ : $resourceGroup"
if ($compute.logWorkspaceName) {
    Write-Host "  構成ログの送信先 : $($compute.logWorkspaceName) (AppServiceConsoleLogs / AppServicePlatformLogs)"
}
Write-Host ''
Write-Host '構成スクリプトはインスタンスの起動時に実行されます。ダッシュボードの「サーバー構築手順書」が未実行のときは、数分待ってから再読み込みしてください。'
Write-Host '数分たっても 504 が続き、Log Analytics に構成スクリプトのログが出ない場合は、プランの [インスタンス] からインスタンスを再起動してください。'
