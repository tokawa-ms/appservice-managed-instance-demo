# Costs and cleanup

## Costs

Most of the cost comes from the Managed Instance plan (P1v4). The following are also charged.

- The regular App Service plan for comparison (B1)
- Private endpoints and private DNS zones (with the private networking configuration)
- Storage account, Key Vault, and Log Analytics
- Azure Bastion (with `-EnableBastion`)
- Azure Container Instances for the upload (only for a few minutes during deployment)

Check the prices with the [Azure pricing calculator](https://azure.microsoft.com/pricing/calculator/) by specifying the region and SKUs you use. Delete the environment when you no longer need it.

## Deletion

```powershell
.\destroy.ps1 -EnvironmentName contoso-mi-demo
```

`destroy.ps1` runs in the following order.

1. Check that the resource group `rg-<EnvironmentName>` exists.
2. Check that the `demo` tag on the resource group is `appservice-managed-instance`. A resource group without the tag is not deleted, to prevent accidental deletion.
3. Show a confirmation prompt (skipped with `-Force`).
4. Record the names of the Key Vaults in the resource group, and then delete the resource group.
5. Purge the soft-deleted Key Vaults.

Soft delete cannot be disabled for Key Vault, so unless the vault is purged, you cannot re-create it with the same name.

The tests for the delete process run with a stand-in for the Azure CLI and do not change real resources.

```powershell
.\tests\scripts\Destroy.Tests.ps1
```
