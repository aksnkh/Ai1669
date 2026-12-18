# Run on the pilot Windows host after saving the speaker in Angular.
$ErrorActionPreference = 'Stop'
$settings = Invoke-RestMethod -Uri 'http://127.0.0.1:5080/dashboard/api/speakers' -TimeoutSec 10
if (-not $settings.ready -or -not $settings.greetingsReady) {
    throw 'Start the updated Stream620 and save speaker settings at http://127.0.0.1:4200/#/speakers first.'
}
if (-not (Get-NetTCPConnection -LocalAddress '192.168.77.10' -LocalPort 9092 -State Listen -ErrorAction SilentlyContinue)) {
    throw 'Stream620 is not listening on 192.168.77.10:9092.'
}

$installer = Join-Path $PSScriptRoot 'install_620.py'
$hash = (Get-FileHash -LiteralPath $installer -Algorithm SHA256).Hash.ToLowerInvariant()
$remote = 'pilot@192.168.77.30'
$upload = '/home/pilot/install_620.py'
Write-Host 'Uploading with the pilot account...'
& scp.exe $installer "${remote}:$upload"
if ($LASTEXITCODE -ne 0) { throw 'Upload failed.' }

# Verify the root-owned copy before execution. Passwords are handled by SSH and su.
Write-Host 'SSH as pilot, then enter the Debian root password at the su prompt.'
$command = "install -m 600 $upload /root/ai1669-620.py && sha256sum /root/ai1669-620.py | grep -q ^$hash && python3 -I /root/ai1669-620.py"
& ssh.exe -t $remote "su - -c '$command'"
if ($LASTEXITCODE -ne 0) { throw '620 upgrade failed. Check the SSH output and dialplan.' }
