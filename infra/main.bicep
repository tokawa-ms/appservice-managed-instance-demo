targetScope = 'subscription'

@minLength(1)
@maxLength(20)
@description('環境名。リソース グループ名 rg-<environmentName> とリソース名の一部に使う。')
param environmentName string

@description('デプロイ先リージョン。Managed Instance (P1v4) が使えるリージョンを指定する。')
param location string = 'eastasia'

@description('デプロイを実行するユーザーのオブジェクト ID。構成スクリプトの blob アップロード権限と Key Vault のシークレット管理権限を付与する。')
param principalId string = ''

@allowed([
  'User'
  'ServicePrincipal'
])
param principalType string = 'User'

@description('false: ID・ストレージ・Key Vault だけを作る (1 段階目)。true: App Service プランと Web アプリも作る (2 段階目)。')
param deployCompute bool = false

@description('installscripts コンテナーにアップロード済みの構成スクリプト zip の blob 名。deployCompute=true のとき必須。')
param installScriptBlobName string = ''

@description('Managed Instance プランの SKU。')
param managedInstanceSkuName string = 'P1v4'

@description('比較用に通常の App Service (マルチテナント) にも同じアプリを置くかどうか。')
param deployComparisonApp bool = true

@description('比較用 App Service プランの SKU。')
param comparisonSkuName string = 'B1'

@description('true: ストレージと Key Vault のパブリック アクセスを無効にし、プライベート エンドポイントと VNet 統合で接続する (閉域構成)。')
param privateNetworking bool = true

@allowed([
  'AzureFiles'
  'LocalStorage'
])
@description('Z: ドライブの種類。AzureFiles は永続共有。LocalStorage は明示的に選ぶ一時ストレージで、共有・永続化のデモにはならない。')
param invoiceMountType string = 'AzureFiles'

@description('Azure Bastion 経由の RDP を有効にするかどうか。Bastion の料金が追加でかかる。')
param enableBastion bool = false

@allowed([
  'ja'
  'en'
])
@description('画面と請求書 PDF の表示言語。両方の Web アプリのアプリ設定 UiLanguage になる。ja は日本語 (既定)、en は英語。')
param uiLanguage string = 'ja'

@description('請求書の発行元名。Key Vault に格納し、レジストリ アダプターで HKLM に書き込む。')
param issuerName string = '株式会社コントソ商事'

@description('適格請求書発行事業者の登録番号。')
param issuerRegistrationNo string = 'T1234567890123'

@description('Fabrikam ReportWriter のライセンス キー (デモ用)。')
param reportWriterLicenseKey string = 'FRW-3200-DEMO-7Q4K-2M9X'

@secure()
@description('旧 DB 接続文字列に埋め込むパスワード。実在しない DB なので値は何でもよい。')
param legacyDbPassword string = newGuid()

var tags = {
  demo: 'appservice-managed-instance'
  environment: environmentName
}

resource rg 'Microsoft.Resources/resourceGroups@2024-03-01' = {
  name: 'rg-${environmentName}'
  location: location
  tags: tags
}

module resources 'resources.bicep' = {
  name: 'contoso-invoice-resources'
  scope: rg
  params: {
    environmentName: environmentName
    location: location
    tags: tags
    principalId: principalId
    principalType: principalType
    deployCompute: deployCompute
    installScriptBlobName: installScriptBlobName
    managedInstanceSkuName: managedInstanceSkuName
    deployComparisonApp: deployComparisonApp
    comparisonSkuName: comparisonSkuName
    privateNetworking: privateNetworking
    invoiceMountType: invoiceMountType
    enableBastion: enableBastion
    uiLanguage: uiLanguage
    issuerName: issuerName
    issuerRegistrationNo: issuerRegistrationNo
    reportWriterLicenseKey: reportWriterLicenseKey
    legacyDbPassword: legacyDbPassword
  }
}

output resourceGroupName string = rg.name
output storageAccountName string = resources.outputs.storageAccountName
output installScriptContainerName string = resources.outputs.installScriptContainerName
output keyVaultName string = resources.outputs.keyVaultName
output deploySubnetId string = resources.outputs.deploySubnetId
output deployIdentityId string = resources.outputs.deployIdentityId
output deployIdentityClientId string = resources.outputs.deployIdentityClientId
output managedInstancePlanName string = resources.outputs.managedInstancePlanName
output managedInstanceAppName string = resources.outputs.managedInstanceAppName
output managedInstanceAppUrl string = resources.outputs.managedInstanceAppUrl
output comparisonAppName string = resources.outputs.comparisonAppName
output comparisonAppUrl string = resources.outputs.comparisonAppUrl
output logWorkspaceName string = resources.outputs.logWorkspaceName
