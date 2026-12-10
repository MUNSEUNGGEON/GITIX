[CmdletBinding()]
param(
    [ValidatePattern('^\d{1,3}\.\d{1,3}\.\d{1,5}$')]
    [string] $Version = '0.2.0'
)

$ErrorActionPreference = 'Stop'
$repository = Split-Path -Parent $PSScriptRoot
$toolPath = Join-Path $repository 'artifacts/tools/wix'
$wix = Join-Path $toolPath 'wix.exe'
$output = Join-Path $repository "artifacts/GITIX-$Version-win-x64"
if (Test-Path -LiteralPath $output) {
    $output += '-' + (Get-Date -Format 'yyyyMMdd-HHmmss-fff')
}
$publish = Join-Path $output 'app'
New-Item -ItemType Directory -Path $publish -Force | Out-Null

if (-not (Test-Path -LiteralPath $wix)) {
    dotnet tool install wix --version 5.0.2 --tool-path $toolPath
    if ($LASTEXITCODE -ne 0) { throw 'WiX 도구를 준비하지 못했습니다.' }
}

$project = Join-Path $repository 'GitWorkbench/GitWorkbench.csproj'
dotnet publish $project -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false "-p:Version=$Version" -o $publish
if ($LASTEXITCODE -ne 0) { throw 'GITIX 게시에 실패했습니다.' }

$setup = Join-Path $output 'GITIX_Setup_x64.msi'
$previousRollForward = $env:DOTNET_ROLL_FORWARD
try {
    # WiX 5 ships a .NET 6 tool. Allow it to use an installed newer SDK runtime.
    $env:DOTNET_ROLL_FORWARD = 'Major'
    $buildArguments = @(
        'build', (Join-Path $PSScriptRoot 'GITIX.wxs'), '-arch', 'x64', '-culture', 'ko-KR',
        '-d', "ProductVersion=$Version", '-d', "PublishDir=$publish",
        '-d', "BrandIcon=$(Join-Path $repository 'GitWorkbench/Assets/GITIX.ico')", '-o', $setup
    )
    & $wix @buildArguments
    if ($LASTEXITCODE -ne 0) { throw 'Windows Installer 패키지 생성에 실패했습니다.' }
}
finally {
    $env:DOTNET_ROLL_FORWARD = $previousRollForward
}

Write-Output $setup
