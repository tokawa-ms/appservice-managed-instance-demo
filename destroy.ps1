<#
.SYNOPSIS
    デモ環境を削除する。

.DESCRIPTION
    リソース グループを削除したあと、論理的に削除された Key Vault も消去 (purge) する。
    Key Vault は論理的な削除を無効にできないため、消去しないと同じ名前で作り直せない。
#>
[CmdletBinding()]
param(
    [ValidateLength(1, 20)]
    [string]$EnvironmentName = 'contoso-mi-demo',
    [switch]$Force
)

$ErrorActionPreference = 'Stop'
$resourceGroup = "rg-$EnvironmentName"

$exists = (& az group exists --name $resourceGroup) -join ''
if ($LASTEXITCODE -ne 0) {
    throw "リソース グループ $resourceGroup の存在確認に失敗しました。削除は行いません。"
}
if ($exists -ne 'true') {
    Write-Host "リソース グループ $resourceGroup はありません。"
    return
}

$demoTag = (& az group show --name $resourceGroup --query 'tags.demo' --output tsv) -join ''
if ($LASTEXITCODE -ne 0 -or $demoTag -ne 'appservice-managed-instance') {
    throw "リソース グループ $resourceGroup のデモ用タグを確認できません。誤削除を避けるため停止します。"
}

if (-not $Force) {
    $answer = Read-Host "リソース グループ $resourceGroup とその中のリソースをすべて削除します。よろしいですか? (y/N)"
    if ($answer -notmatch '^[yY]') {
        Write-Host '中止しました。'
        return
    }
}

$vaults = @(& az keyvault list --resource-group $resourceGroup --query '[].name' --output tsv)
if ($LASTEXITCODE -ne 0) {
    throw 'Key Vault の一覧取得に失敗しました。削除は行いません。'
}

Write-Host "== $resourceGroup を削除しています (数分かかります)" -ForegroundColor Cyan
& az group delete --name $resourceGroup --yes
if ($LASTEXITCODE -ne 0) {
    throw 'リソース グループを削除できませんでした。'
}

foreach ($vault in $vaults | Where-Object { $_ }) {
    Write-Host "== Key Vault $vault を消去しています" -ForegroundColor Cyan
    & az keyvault purge --name $vault
    if ($LASTEXITCODE -ne 0) {
        throw "Key Vault $vault を消去できませんでした。論理削除の状態と権限を確認してください。"
    }
}

Write-Host '削除が完了しました。' -ForegroundColor Green
