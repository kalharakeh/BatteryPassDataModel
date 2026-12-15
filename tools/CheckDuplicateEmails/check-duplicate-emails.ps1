# Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
# Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
# Written by K. Al-Harakeh.
# Lists the e-mail addresses that two or more accounts share (capitals and outer spaces aside), before the update that
# makes addresses unique (decision 138). It only reads the users collection and changes nothing.
# The connection string is asked each time and kept only in this process.
#
# Example, from the repository root in PowerShell:
#   .\tools\CheckDuplicateEmails\check-duplicate-emails.ps1 -Database <the app's database name>
param(
    [Parameter(Mandatory = $true)]
    [string]$Database
)

$ErrorActionPreference = "Stop"
$project = Join-Path $PSScriptRoot "CheckDuplicateEmails.csproj"
$secure = Read-Host "The app's MongoDB connection string (MONGODB_URI)" -AsSecureString
$plain = [System.Net.NetworkCredential]::new("", $secure).Password

# Process-only environment variables: they disappear when this window closes.
$env:MONGODB_URI = $plain
$env:MONGODB_DB = $Database
try {
    dotnet run --project $project
    $code = $LASTEXITCODE
}
finally {
    Remove-Item Env:MONGODB_URI -ErrorAction SilentlyContinue
    Remove-Item Env:MONGODB_DB -ErrorAction SilentlyContinue
    $plain = $null
}

switch ($code) {
    0 { Write-Host "Done: no shared addresses." }
    1 { Write-Host "Done: shared addresses listed above." }
    default { Write-Host "Stopped: see the line above." }
}
