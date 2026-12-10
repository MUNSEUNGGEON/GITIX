[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $MsiPath
)

$ErrorActionPreference = 'Stop'
$msi = (Resolve-Path -LiteralPath $MsiPath).Path
$applicationMenu = [Environment]::GetFolderPath([Environment+SpecialFolder]::Programs)
$shortcut = Join-Path $applicationMenu 'GITIX.lnk'
$registryPaths = @(
    'HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*',
    'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*',
    'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\*'
)
$existing = Get-ItemProperty -Path $registryPaths -ErrorAction SilentlyContinue |
    Where-Object DisplayName -eq 'GITIX'
if ($existing -or (Test-Path -LiteralPath $shortcut)) {
    throw '기존 GITIX 설치 또는 시작 메뉴 바로 가기가 있습니다. 별도 테스트 계정이나 Windows Sandbox를 사용하세요.'
}

$output = Split-Path -Parent $msi
$target = Join-Path $output ('install-smoke-' + [guid]::NewGuid().ToString('N'))
$exe = Join-Path $target 'GITIX.exe'
$installLog = Join-Path $output 'install-smoke.log'
$removeLog = Join-Path $output 'uninstall-smoke.log'
$installed = $false
$app = $null
function Invoke-WindowsInstaller([string] $Arguments) {
    $process = Start-Process -FilePath 'msiexec.exe' -ArgumentList $Arguments -WindowStyle Hidden -Wait -PassThru
    return $process.ExitCode
}

try {
    $code = Invoke-WindowsInstaller "/i `"$msi`" /qn /norestart INSTALLFOLDER=`"$target`" /L*v `"$installLog`""
    $installed = $code -in @(0, 1641, 3010)
    if (-not $installed) { throw "설치 실패 ($code). 로그: $installLog" }
    if (-not (Test-Path -LiteralPath $exe) -or -not (Test-Path -LiteralPath $shortcut)) {
        throw '실행 파일 또는 시작 메뉴 바로 가기가 설치되지 않았습니다.'
    }
    foreach ($name in 'Inter', 'Pretendard', 'JetBrainsMono') {
        if (-not (Test-Path -LiteralPath (Join-Path $target "Assets/Fonts/$name-OFL.txt"))) {
            throw "설치본에 $name 글꼴 라이선스가 없습니다."
        }
    }
    $app = Start-Process -FilePath $exe -WindowStyle Hidden -PassThru
    if (-not $app.WaitForInputIdle(15000) -or $app.HasExited) { throw '설치된 GITIX를 시작하지 못했습니다.' }
    Start-Sleep -Milliseconds 500
    if ($app.HasExited) { throw '설치된 GITIX가 시작 직후 종료되었습니다.' }
}
finally {
    if ($app -and -not $app.HasExited) {
        if (-not $app.CloseMainWindow() -or -not $app.WaitForExit(3000)) { Stop-Process -Id $app.Id }
    }
    if ($installed) {
        $code = Invoke-WindowsInstaller "/x `"$msi`" /qn /norestart /L*v `"$removeLog`""
        if ($code -ne 0 -or (Test-Path -LiteralPath $exe) -or (Test-Path -LiteralPath $shortcut)) {
            throw "제거 검증 실패 ($code). 로그: $removeLog"
        }
    }
}
Write-Output 'GITIX MSI 설치, 실행, 제거 검증 통과'
