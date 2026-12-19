param([string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
if(!$OutputDirectory){ $OutputDirectory=Join-Path $project 'out-ci' }
$output=[IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Path $output -Force | Out-Null
& (Join-Path $project 'Build.cmd') $output fixture
if($LASTEXITCODE -ne 0){ throw "Compiler exited with code $LASTEXITCODE" }
function Invoke-Check([string]$Name,[string]$Parameter){
  $path=Join-Path $output $Name
  $process=Start-Process -FilePath $path -ArgumentList $Parameter -WorkingDirectory $output -WindowStyle Hidden -Wait -PassThru
  if($process.ExitCode -ne 0){ throw "$Name $Parameter exited with code $($process.ExitCode)" }
  Write-Output "$Name $Parameter : exit 0"
}
Invoke-Check 'LastHarborLauncher.exe' '--check'
Invoke-Check 'LastHarborFixture.exe' '--self-test'
Get-Content -Encoding utf8 -LiteralPath (Join-Path $output 'r04-fixture-proof.txt')
Get-FileHash -Algorithm SHA256 -LiteralPath (Join-Path $output 'LastHarborLauncher.exe')

