# 費用と削除

## 費用

費用の大半は Managed Instance プラン (P1v4) です。ほかに次の料金がかかります。

- 比較用の通常の App Service プラン (B1)
- プライベート エンドポイントとプライベート DNS ゾーン (閉域構成のとき)
- ストレージ アカウント、Key Vault、Log Analytics
- Azure Bastion (`-EnableBastion` のとき)
- アップロード用の Azure Container Instances (デプロイ中の数分だけ)

料金は [Azure の料金計算ツール](https://azure.microsoft.com/pricing/calculator/) で、使うリージョンと SKU を指定して確認してください。使い終わったら環境を削除してください。

## 削除

```powershell
.\destroy.ps1 -EnvironmentName contoso-mi-demo
```

`destroy.ps1` は次の順に処理します。

1. リソース グループ `rg-<EnvironmentName>` があるかを確認する
2. リソース グループのタグ `demo` が `appservice-managed-instance` であることを確認する。タグが無いリソース グループは、誤削除を避けるため削除しない
3. 確認のプロンプトを表示する (`-Force` で省略)
4. リソース グループ内の Key Vault の名前を控えてから、リソース グループを削除する
5. 論理的に削除された Key Vault を消去 (purge) する

Key Vault は論理的な削除を無効にできないため、消去しないと同じ名前で作り直せません。

削除処理のテストは Azure CLI を差し替えて実行でき、実リソースを変更しません。

```powershell
.\tests\scripts\Destroy.Tests.ps1
```
