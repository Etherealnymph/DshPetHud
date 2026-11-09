# 看门狗：桌宠在跑、而本工具没在跑时，把它拉起来。
# 由计划任务每分钟调用一次（见 随桌宠启动-安装.bat）。
$ErrorActionPreference = 'SilentlyContinue'
$tool = Split-Path -Parent $MyInvocation.MyCommand.Path

if (Get-Process -Name 'PetHud' -ErrorAction SilentlyContinue) { exit }

$cfg = $null
foreach ($p in @("$env:LOCALAPPDATA\DshPetHud\config.json", (Join-Path $tool 'config.json'))) {
    if (Test-Path $p) {
        try { $cfg = Get-Content $p -Raw -Encoding UTF8 | ConvertFrom-Json; break } catch { }
    }
}
$folder = ''
if ($cfg -and $cfg.petFolder) { $folder = ([string]$cfg.petFolder).TrimEnd('\', '/') }
if (-not $folder) { exit }

$found = $false
foreach ($proc in Get-Process) {
    try {
        $path = $proc.Path
        if ($path -and $path.StartsWith($folder, [System.StringComparison]::OrdinalIgnoreCase)) { $found = $true; break }
    } catch { }
}
if (-not $found) { exit }

Start-Process -FilePath (Join-Path $tool 'PetHud.exe') -WorkingDirectory $tool
