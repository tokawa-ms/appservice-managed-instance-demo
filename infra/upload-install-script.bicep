// 閉域構成で、構成スクリプトの zip を VNet 内から blob にアップロードする使い捨てのコンテナー。
// ストレージ アカウントはパブリック アクセスが無効なので、デプロイ端末からは直接アップロードできない。
// deploy.ps1 が実行し、完了を確認したら削除する。

param location string = resourceGroup().location
param name string
param subnetId string
param identityId string
param identityClientId string
param storageAccountName string
param containerName string
param blobName string

@secure()
@description('アップロードする zip ファイルを Base64 にした文字列')
param zipBase64 string

resource job 'Microsoft.ContainerInstance/containerGroups@2023-05-01' = {
  name: name
  location: location
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: {
      '${identityId}': {}
    }
  }
  properties: {
    osType: 'Linux'
    restartPolicy: 'Never'
    subnetIds: [
      {
        id: subnetId
      }
    ]
    containers: [
      {
        name: 'upload'
        properties: {
          image: 'mcr.microsoft.com/azure-cli:latest'
          command: [
            '/bin/bash'
            '-c'
            'ls -l /payload; az login --identity --client-id "$CLIENT_ID" --allow-no-subscriptions --output none || exit 2; for i in $(seq 1 15); do if az storage blob upload --account-name "$ACCOUNT" --container-name "$CONTAINER" --name "$BLOB" --file /payload/install.zip --auth-mode login --overwrite true --only-show-errors --output none; then echo UPLOAD_OK; exit 0; fi; echo "retry $i (waiting for role assignment)"; sleep 20; done; exit 1'
          ]
          environmentVariables: [
            {
              name: 'CLIENT_ID'
              value: identityClientId
            }
            {
              name: 'ACCOUNT'
              value: storageAccountName
            }
            {
              name: 'CONTAINER'
              value: containerName
            }
            {
              name: 'BLOB'
              value: blobName
            }
          ]
          resources: {
            requests: {
              cpu: 1
              memoryInGB: 2
            }
          }
          volumeMounts: [
            {
              name: 'payload'
              mountPath: '/payload'
              readOnly: true
            }
          ]
        }
      }
    ]
    volumes: [
      {
        name: 'payload'
        secret: {
          'install.zip': zipBase64
        }
      }
    ]
  }
}

output name string = job.name
