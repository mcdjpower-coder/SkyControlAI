$ErrorActionPreference = 'Stop'
$buildDirectory = Join-Path $PSScriptRoot '.build'
New-Item -ItemType Directory -Path $buildDirectory -Force | Out-Null
$buildEnvironment = @{
    TEMP = $buildDirectory
    TMP = $buildDirectory
    DOTNET_CLI_HOME = $buildDirectory
    DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
    DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = 'false'
    NUGET_PACKAGES = Join-Path $buildDirectory 'packages'
    NUGET_HTTP_CACHE_PATH = Join-Path $buildDirectory 'http-cache'
}
$previousEnvironment = @{}
Push-Location $PSScriptRoot
try {
    foreach ($name in $buildEnvironment.Keys) {
        $previousEnvironment[$name] = [Environment]::GetEnvironmentVariable($name)
        [Environment]::SetEnvironmentVariable($name, $buildEnvironment[$name])
    }
    dotnet build Desktop/Desktop.csproj -c Release
    if ($LASTEXITCODE -ne 0) { throw 'Desktop build failed.' }
    dotnet run --project Tests/Tests.csproj -c Release
    if ($LASTEXITCODE -ne 0) { throw 'Core tests failed.' }
} finally {
    foreach ($name in $previousEnvironment.Keys) {
        [Environment]::SetEnvironmentVariable($name, $previousEnvironment[$name])
    }
    Pop-Location
}
