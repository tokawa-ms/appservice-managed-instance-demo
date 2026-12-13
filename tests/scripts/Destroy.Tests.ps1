$ErrorActionPreference = 'Stop'
$destroy = Join-Path $PSScriptRoot '..\..\destroy.ps1'
$state = @{ Scenario = ''; Calls = (New-Object System.Collections.Generic.List[string]) }

# A local function shadows the CLI: these cases never contact Azure.
function az {
    $command = $args -join ' '
    $state.Calls.Add($command)
    $global:LASTEXITCODE = 0
    switch -Wildcard ($command) {
        'group exists *' {
            if ($state.Scenario -eq 'lookup-error') { $global:LASTEXITCODE = 1; return }
            return 'true'
        }
        'group show *' {
            if ($state.Scenario -eq 'unrelated-group') { return 'another-project' }
            return 'appservice-managed-instance'
        }
        'keyvault list *' { return 'kv-demo-test' }
        'group delete *' { return }
        'keyvault purge *' {
            if ($state.Scenario -eq 'purge-error') { $global:LASTEXITCODE = 1 }
            return
        }
        default { throw "Unexpected CLI call: $command" }
    }
}

foreach ($scenario in @('lookup-error', 'unrelated-group', 'purge-error', 'success')) {
    $state.Scenario = $scenario
    $state.Calls.Clear()
    $failure = $null
    try {
        & $destroy -EnvironmentName 'test-only' -Force
    }
    catch {
        $failure = $_
    }

    if ($scenario -eq 'success' -and $failure) { throw $failure }
    if ($scenario -ne 'success' -and -not $failure) { throw "Expected failure: $scenario" }
    $deleted = @($state.Calls | Where-Object { $_ -like 'group delete *' }).Count
    if ($scenario -in @('lookup-error', 'unrelated-group') -and $deleted) {
        throw "Unsafe deletion: $scenario"
    }
    if ($scenario -in @('purge-error', 'success') -and $deleted -ne 1) {
        throw "Expected exactly one group deletion: $scenario. Failure: $failure. Calls: $($state.Calls -join '; ')"
    }
    Write-Host "PASS $scenario"
}
