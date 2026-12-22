param(
    [Parameter(ValueFromRemainingArguments = $true)]
    [string[]] $MigratorArgs
)

$ErrorActionPreference = "Stop"
$cli = Join-Path $PSScriptRoot "..\src\DotNetMigrator.CLI\DotNetMigrator.CLI.csproj"
dotnet run --project $cli -- @MigratorArgs
