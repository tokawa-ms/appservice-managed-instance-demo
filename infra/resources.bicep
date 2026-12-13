param environmentName string
param location string
param tags object
param principalId string
param principalType string
param deployCompute bool
param installScriptBlobName string
param managedInstanceSkuName string
param deployComparisonApp bool
param comparisonSkuName string
param privateNetworking bool
param invoiceMountType string
param enableBastion bool
param uiLanguage string
param issuerName string
param issuerRegistrationNo string
param reportWriterLicenseKey string

@secure()
param legacyDbPassword string

var token = toLower(uniqueString(subscription().id, resourceGroup().id, environmentName))
var installScriptContainerName = 'installscripts'
var invoiceShareName = 'invoices'
var deployComparison = deployCompute && deployComparisonApp
var useVnet = privateNetworking || enableBastion
var useAzureFiles = invoiceMountType == 'AzureFiles'

// 組み込みロール
var roleKeyVaultSecretsUser = '4633458b-17de-408a-b874-0445c86b69e6'
var roleKeyVaultSecretsOfficer = 'b86a8fe4-44ce-4948-aee5-eccb2c155cd7'
var roleStorageBlobDataReader = '2a2b9908-6ea1-4ae2-8e65-a410df84e7d1'
var roleStorageBlobDataContributor = 'ba92f5b4-2d11-453d-a403-e96b0029c9fe'

// ---------------------------------------------------------------------------------------------
// マネージド ID
// plan:   構成スクリプトの取得 (blob)、レジストリ アダプターとストレージ マウントのシークレット取得 (Key Vault)
// deploy: 閉域構成のとき、VNet 内のコンテナーから構成スクリプトを blob にアップロードする
// ---------------------------------------------------------------------------------------------
resource planIdentity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: 'id-${environmentName}-plan'
  location: location
  tags: tags
}

resource deployIdentity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = if (privateNetworking) {
  name: 'id-${environmentName}-deploy'
  location: location
  tags: tags
}

// ---------------------------------------------------------------------------------------------
// 仮想ネットワーク (閉域構成、または Bastion 経由の RDP を使うとき)
// ---------------------------------------------------------------------------------------------
var appServiceSubnetName = 'snet-appservice'
var privateEndpointSubnetName = 'snet-private-endpoints'
var deploySubnetName = 'snet-deploy'

var baseSubnets = [
  {
    name: appServiceSubnetName
    properties: {
      addressPrefix: '10.40.1.0/24'
      delegations: [
        {
          name: 'appservice'
          properties: {
            serviceName: 'Microsoft.Web/serverFarms'
          }
        }
      ]
    }
  }
]

var privateSubnets = privateNetworking
  ? [
      {
        name: privateEndpointSubnetName
        properties: {
          addressPrefix: '10.40.2.0/24'
        }
      }
      {
        name: deploySubnetName
        properties: {
          addressPrefix: '10.40.3.0/27'
          // コンテナー イメージの取得と Entra ID へのサインインに既定の送信アクセスを使う
          defaultOutboundAccess: true
          delegations: [
            {
              name: 'aci'
              properties: {
                serviceName: 'Microsoft.ContainerInstance/containerGroups'
              }
            }
          ]
        }
      }
    ]
  : []

var bastionSubnets = enableBastion
  ? [
      {
        name: 'AzureBastionSubnet'
        properties: {
          addressPrefix: '10.40.4.0/26'
        }
      }
    ]
  : []

resource vnet 'Microsoft.Network/virtualNetworks@2024-05-01' = if (useVnet) {
  name: 'vnet-${environmentName}'
  location: location
  tags: tags
  properties: {
    addressSpace: {
      addressPrefixes: [
        '10.40.0.0/16'
      ]
    }
    subnets: concat(baseSubnets, privateSubnets, bastionSubnets)
  }
}

// ---------------------------------------------------------------------------------------------
// ストレージ: 構成スクリプト置き場 (blob) と、Z: ドライブとしてマウントする共有 (Azure Files)
// ---------------------------------------------------------------------------------------------
resource storage 'Microsoft.Storage/storageAccounts@2023-05-01' = {
  name: 'st${token}'
  location: location
  tags: tags
  sku: {
    name: 'Standard_LRS'
  }
  kind: 'StorageV2'
  properties: {
    minimumTlsVersion: 'TLS1_2'
    supportsHttpsTrafficOnly: true
    allowBlobPublicAccess: false
    // Azure Files のマウントはアカウント キー入りの接続文字列で認証する
    allowSharedKeyAccess: useAzureFiles
    publicNetworkAccess: privateNetworking ? 'Disabled' : 'Enabled'
  }
}

resource blobService 'Microsoft.Storage/storageAccounts/blobServices@2023-05-01' = {
  parent: storage
  name: 'default'
}

resource installScriptContainer 'Microsoft.Storage/storageAccounts/blobServices/containers@2023-05-01' = {
  parent: blobService
  name: installScriptContainerName
  properties: {
    publicAccess: 'None'
  }
}

resource fileService 'Microsoft.Storage/storageAccounts/fileServices@2023-05-01' = if (useAzureFiles) {
  parent: storage
  name: 'default'
}

resource invoiceShare 'Microsoft.Storage/storageAccounts/fileServices/shares@2023-05-01' = if (useAzureFiles) {
  parent: fileService
  name: invoiceShareName
  properties: {
    shareQuota: 100
    enabledProtocols: 'SMB'
  }
}

// ---------------------------------------------------------------------------------------------
// Key Vault: レジストリ アダプターとストレージ マウントが参照するシークレット
// ---------------------------------------------------------------------------------------------
resource vault 'Microsoft.KeyVault/vaults@2023-07-01' = {
  name: 'kv-${token}'
  location: location
  tags: tags
  properties: {
    tenantId: tenant().tenantId
    sku: {
      family: 'A'
      name: 'standard'
    }
    enableRbacAuthorization: true
    enableSoftDelete: true
    softDeleteRetentionInDays: 7
    publicNetworkAccess: privateNetworking ? 'Disabled' : 'Enabled'
  }
}

resource secretIssuerName 'Microsoft.KeyVault/vaults/secrets@2023-07-01' = {
  parent: vault
  name: 'invoice-issuer-name'
  properties: {
    value: issuerName
  }
}

resource secretIssuerRegistrationNo 'Microsoft.KeyVault/vaults/secrets@2023-07-01' = {
  parent: vault
  name: 'invoice-issuer-registration-no'
  properties: {
    value: issuerRegistrationNo
  }
}

resource secretDbConnectionString 'Microsoft.KeyVault/vaults/secrets@2023-07-01' = {
  parent: vault
  name: 'invoice-db-connection-string'
  properties: {
    value: 'Server=tcp:sql-legacy.contoso.internal,1433;Initial Catalog=ContosoInvoice;User ID=invoice_app;Password=${legacyDbPassword};Encrypt=True'
  }
}

resource secretMaxLines 'Microsoft.KeyVault/vaults/secrets@2023-07-01' = {
  parent: vault
  name: 'invoice-max-lines-per-invoice'
  properties: {
    value: '10'
  }
}

resource secretLicenseKey 'Microsoft.KeyVault/vaults/secrets@2023-07-01' = {
  parent: vault
  name: 'reportwriter-license-key'
  properties: {
    value: reportWriterLicenseKey
  }
}

resource secretFilesConnection 'Microsoft.KeyVault/vaults/secrets@2023-07-01' = if (useAzureFiles) {
  parent: vault
  name: 'invoice-share-connection-string'
  properties: {
    value: 'DefaultEndpointsProtocol=https;AccountName=${storage.name};AccountKey=${storage.listKeys().keys[0].value};EndpointSuffix=${environment().suffixes.storage}'
  }
}

// ---------------------------------------------------------------------------------------------
// プライベート エンドポイントとプライベート DNS ゾーン (閉域構成)
// ---------------------------------------------------------------------------------------------
var privateLinks = concat(
  [
    {
      name: 'blob'
      groupId: 'blob'
      zone: 'privatelink.blob.${environment().suffixes.storage}'
      target: storage.id
    }
    {
      name: 'vault'
      groupId: 'vault'
      zone: 'privatelink.vaultcore.azure.net'
      target: vault.id
    }
  ],
  useAzureFiles
    ? [
        {
          name: 'file'
          groupId: 'file'
          zone: 'privatelink.file.${environment().suffixes.storage}'
          target: storage.id
        }
      ]
    : []
)

resource privateDnsZones 'Microsoft.Network/privateDnsZones@2024-06-01' = [
  for link in privateLinks: if (privateNetworking) {
    name: link.zone
    location: 'global'
    tags: tags
  }
]

resource privateDnsZoneLinks 'Microsoft.Network/privateDnsZones/virtualNetworkLinks@2024-06-01' = [
  for (link, i) in privateLinks: if (privateNetworking) {
    parent: privateDnsZones[i]
    name: 'link-${environmentName}'
    location: 'global'
    tags: tags
    properties: {
      registrationEnabled: false
      virtualNetwork: {
        id: vnet.id
      }
    }
  }
]

resource privateEndpoints 'Microsoft.Network/privateEndpoints@2024-05-01' = [
  for (link, i) in privateLinks: if (privateNetworking) {
    name: 'pe-${environmentName}-${link.name}'
    location: location
    tags: tags
    properties: {
      subnet: {
        id: resourceId('Microsoft.Network/virtualNetworks/subnets', vnet.name, privateEndpointSubnetName)
      }
      privateLinkServiceConnections: [
        {
          name: link.name
          properties: {
            privateLinkServiceId: link.target
            groupIds: [
              link.groupId
            ]
          }
        }
      ]
    }
  }
]

resource privateDnsZoneGroups 'Microsoft.Network/privateEndpoints/privateDnsZoneGroups@2024-05-01' = [
  for (link, i) in privateLinks: if (privateNetworking) {
    parent: privateEndpoints[i]
    name: 'default'
    properties: {
      privateDnsZoneConfigs: [
        {
          name: link.name
          properties: {
            privateDnsZoneId: privateDnsZones[i].id
          }
        }
      ]
    }
  }
]

// ---------------------------------------------------------------------------------------------
// ロール割り当て
// ---------------------------------------------------------------------------------------------
resource planIdentityVaultRole 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(vault.id, planIdentity.id, roleKeyVaultSecretsUser)
  scope: vault
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', roleKeyVaultSecretsUser)
    principalId: planIdentity.properties.principalId
    principalType: 'ServicePrincipal'
  }
}

resource planIdentityBlobRole 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(storage.id, planIdentity.id, roleStorageBlobDataReader)
  scope: storage
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', roleStorageBlobDataReader)
    principalId: planIdentity.properties.principalId
    principalType: 'ServicePrincipal'
  }
}

resource deployIdentityBlobRole 'Microsoft.Authorization/roleAssignments@2022-04-01' = if (privateNetworking) {
  name: guid(storage.id, 'deploy-identity', roleStorageBlobDataContributor)
  scope: storage
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', roleStorageBlobDataContributor)
    principalId: deployIdentity!.properties.principalId
    principalType: 'ServicePrincipal'
  }
}

resource deployerBlobRole 'Microsoft.Authorization/roleAssignments@2022-04-01' = if (!empty(principalId)) {
  name: guid(storage.id, principalId, roleStorageBlobDataContributor)
  scope: storage
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', roleStorageBlobDataContributor)
    principalId: principalId
    principalType: principalType
  }
}

resource deployerVaultRole 'Microsoft.Authorization/roleAssignments@2022-04-01' = if (!empty(principalId)) {
  name: guid(vault.id, principalId, roleKeyVaultSecretsOfficer)
  scope: vault
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', roleKeyVaultSecretsOfficer)
    principalId: principalId
    principalType: principalType
  }
}

// ---------------------------------------------------------------------------------------------
// (任意) Azure Bastion。プラン インスタンスへの RDP に使う
// ---------------------------------------------------------------------------------------------
resource bastionIp 'Microsoft.Network/publicIPAddresses@2024-05-01' = if (enableBastion) {
  name: 'pip-${environmentName}-bastion'
  location: location
  tags: tags
  sku: {
    name: 'Standard'
  }
  properties: {
    publicIPAllocationMethod: 'Static'
  }
}

resource bastion 'Microsoft.Network/bastionHosts@2024-05-01' = if (enableBastion) {
  name: 'bas-${environmentName}'
  location: location
  tags: tags
  sku: {
    name: 'Standard'
  }
  properties: {
    ipConfigurations: [
      {
        name: 'bastion-ip'
        properties: {
          subnet: {
            id: resourceId('Microsoft.Network/virtualNetworks/subnets', vnet.name, 'AzureBastionSubnet')
          }
          publicIPAddress: {
            id: bastionIp.id
          }
        }
      }
    ]
  }
}

// ---------------------------------------------------------------------------------------------
// App Service Managed Instance プラン
// ---------------------------------------------------------------------------------------------
var registryRoot = 'HKEY_LOCAL_MACHINE/SOFTWARE/Contoso/InvoiceSystem'
var installScriptUri = '${storage.properties.primaryEndpoints.blob}${installScriptContainerName}/${installScriptBlobName}'
var appServiceSubnetId = resourceId('Microsoft.Network/virtualNetworks/subnets', vnet.name, appServiceSubnetName)

// LocalStorage は明示指定時のみ。一時ストレージを永続共有の代わりに自動選択しない。
var invoiceMount = useAzureFiles
  ? {
      name: 'invoice-share'
      type: 'AzureFiles'
      source: '\\\\${storage.name}.file.${environment().suffixes.storage}\\${invoiceShareName}'
      destinationPath: 'Z:\\'
      credentialsKeyVaultReference: {
        secretUri: secretFilesConnection!.properties.secretUri
      }
    }
  : {
      name: 'invoice-share'
      type: 'LocalStorage'
      destinationPath: 'Z:\\'
    }

resource managedInstancePlan 'Microsoft.Web/serverfarms@2025-03-01' = if (deployCompute) {
  name: 'asp-${environmentName}-mi'
  location: location
  tags: tags
  sku: {
    name: managedInstanceSkuName
    capacity: 1
  }
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: {
      '${planIdentity.id}': {}
    }
  }
  properties: {
    reserved: false
    isCustomMode: true
    planDefaultIdentity: {
      identityType: 'UserAssigned'
      userAssignedIdentityResourceId: planIdentity.id
    }
    // 構成スクリプト: MSI のサイレント インストール、COM 登録、MSMQ 有効化、非機密レジストリ値の書き込み
    installScripts: [
      {
        name: 'ContosoLegacySetup'
        source: {
          type: 'RemoteAzureBlob'
          sourceUri: installScriptUri
        }
      }
    ]
    // レジストリ アダプター: Key Vault のシークレットを HKLM のレジストリ値として見せる
    registryAdapters: [
      {
        registryKey: '${registryRoot}/IssuerName'
        type: 'String'
        keyVaultSecretReference: {
          secretUri: secretIssuerName.properties.secretUri
        }
      }
      {
        registryKey: '${registryRoot}/IssuerRegistrationNo'
        type: 'String'
        keyVaultSecretReference: {
          secretUri: secretIssuerRegistrationNo.properties.secretUri
        }
      }
      {
        registryKey: '${registryRoot}/DbConnectionString'
        type: 'String'
        keyVaultSecretReference: {
          secretUri: secretDbConnectionString.properties.secretUri
        }
      }
      {
        registryKey: '${registryRoot}/MaxLinesPerInvoice'
        type: 'DWORD'
        keyVaultSecretReference: {
          secretUri: secretMaxLines.properties.secretUri
        }
      }
      {
        registryKey: 'HKEY_LOCAL_MACHINE/SOFTWARE/Fabrikam/ReportWriter/LicenseKey'
        type: 'String'
        keyVaultSecretReference: {
          secretUri: secretLicenseKey.properties.secretUri
        }
      }
    ]
    // ストレージ マウント: ファイル共有を Z: ドライブとして割り当てる
    storageMounts: [
      invoiceMount
    ]
    network: useVnet
      ? {
          virtualNetworkSubnetId: appServiceSubnetId
        }
      : null
    rdpEnabled: enableBastion
  }
  dependsOn: [
    planIdentityVaultRole
    planIdentityBlobRole
    invoiceShare
    installScriptContainer
    privateDnsZoneGroups
    privateDnsZoneLinks
    bastion
  ]
}

// 構成スクリプトのログ (AppServiceConsoleLogs) と、アダプター・マウントのイベント (AppServicePlatformLogs)
// はプラン単位で出力される。インスタンスに入らずに確認できるよう Log Analytics に送る。
resource logWorkspace 'Microsoft.OperationalInsights/workspaces@2023-09-01' = if (deployCompute) {
  name: 'log-${environmentName}'
  location: location
  tags: tags
  properties: {
    sku: {
      name: 'PerGB2018'
    }
    retentionInDays: 30
  }
}

resource managedInstancePlanDiagnostics 'Microsoft.Insights/diagnosticSettings@2021-05-01-preview' = if (deployCompute) {
  name: 'diag-plan'
  scope: managedInstancePlan
  properties: {
    workspaceId: logWorkspace.id
    logs: [
      {
        category: 'AppServiceConsoleLogs'
        enabled: true
      }
      {
        category: 'AppServicePlatformLogs'
        enabled: true
      }
    ]
  }
}

var siteConfig = {
  netFrameworkVersion: 'v4.0'
  use32BitWorkerProcess: false
  alwaysOn: true
  ftpsState: 'Disabled'
  minTlsVersion: '1.2'
  http20Enabled: true
  metadata: [
    {
      name: 'CURRENT_STACK'
      value: 'dotnet'
    }
  ]
}

resource managedInstanceApp 'Microsoft.Web/sites@2024-11-01' = if (deployCompute) {
  name: 'contoso-invoice-mi-${token}'
  location: location
  tags: tags
  kind: 'app'
  properties: {
    serverFarmId: managedInstancePlan.id
    httpsOnly: true
    siteConfig: siteConfig
  }
}

// ---------------------------------------------------------------------------------------------
// 比較用: 通常の App Service (マルチテナント) に同じアプリを置く
// ---------------------------------------------------------------------------------------------
resource comparisonPlan 'Microsoft.Web/serverfarms@2024-11-01' = if (deployComparison) {
  name: 'asp-${environmentName}-std'
  location: location
  tags: tags
  kind: 'app'
  sku: {
    name: comparisonSkuName
    capacity: 1
  }
  properties: {
    reserved: false
  }
}

resource comparisonApp 'Microsoft.Web/sites@2024-11-01' = if (deployComparison) {
  name: 'contoso-invoice-std-${token}'
  location: location
  tags: tags
  kind: 'app'
  properties: {
    serverFarmId: comparisonPlan.id
    httpsOnly: true
    siteConfig: siteConfig
  }
}

// アプリ設定は両方のサイトができてから相互の URL を入れる。
// WEBSITE_TIME_ZONE は通常の App Service 向け。Managed Instance では適用されないため、構成スクリプトで OS のタイム ゾーンを設定する。
var commonAppSettings = {
  WEBSITE_TIME_ZONE: 'Tokyo Standard Time'
  UiLanguage: uiLanguage
}

resource managedInstanceAppSettings 'Microsoft.Web/sites/config@2024-11-01' = if (deployCompute) {
  parent: managedInstanceApp
  name: 'appsettings'
  properties: union(commonAppSettings, {
    CONTOSO_HOSTING_KIND: 'managed-instance'
    CONTOSO_HOSTING_LABEL: 'App Service Managed Instance (${managedInstanceSkuName})'
    CONTOSO_STORAGE_MOUNT_TYPE: invoiceMountType
    CONTOSO_COMPARE_URL: deployComparison ? 'https://${comparisonApp!.properties.defaultHostName}' : ''
  })
}

resource comparisonAppSettings 'Microsoft.Web/sites/config@2024-11-01' = if (deployComparison) {
  parent: comparisonApp
  name: 'appsettings'
  properties: union(commonAppSettings, {
    CONTOSO_HOSTING_KIND: 'standard'
    CONTOSO_HOSTING_LABEL: uiLanguage == 'en' ? 'App Service (${comparisonSkuName}, multi-tenant)' : 'App Service (${comparisonSkuName}, マルチテナント)'
    CONTOSO_COMPARE_URL: 'https://${managedInstanceApp!.properties.defaultHostName}'
  })
}

output storageAccountName string = storage.name
output installScriptContainerName string = installScriptContainerName
output keyVaultName string = vault.name
output deploySubnetId string = privateNetworking ? resourceId('Microsoft.Network/virtualNetworks/subnets', vnet.name, deploySubnetName) : ''
output deployIdentityId string = privateNetworking ? deployIdentity!.id : ''
output deployIdentityClientId string = privateNetworking ? deployIdentity!.properties.clientId : ''
output managedInstancePlanName string = deployCompute ? managedInstancePlan!.name : ''
output managedInstanceAppName string = deployCompute ? managedInstanceApp!.name : ''
output managedInstanceAppUrl string = deployCompute ? 'https://${managedInstanceApp!.properties.defaultHostName}' : ''
output comparisonAppName string = deployComparison ? comparisonApp!.name : ''
output comparisonAppUrl string = deployComparison ? 'https://${comparisonApp!.properties.defaultHostName}' : ''
output logWorkspaceName string = deployCompute ? logWorkspace!.name : ''
