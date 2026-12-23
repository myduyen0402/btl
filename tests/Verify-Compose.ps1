param(
    [string]$EnvFile = (Join-Path $env:LOCALAPPDATA 'JobPortal\Compose\demo.env')
)
$ErrorActionPreference = 'Stop'
Set-Location (Split-Path -Parent $PSScriptRoot)
$resolved = Get-Command docker.exe -ErrorAction SilentlyContinue
$d = if ($resolved) { $resolved.Source } else { Join-Path $env:LOCALAPPDATA 'Programs\DockerDesktop\resources\bin\docker.exe' }
if (-not (Test-Path -LiteralPath $d)) { throw 'Docker CLI not found.' }
$env:PATH=(Split-Path -Parent $d)+';'+$env:PATH
$compose = @('--context','desktop-linux','compose','--env-file',$EnvFile)
& $d @compose config --quiet
if ($LASTEXITCODE -ne 0) { throw 'Compose config check failed.' }
$init = & $d @compose ps -a -q sql-init
if (-not $init -or ( & $d --context desktop-linux inspect --format '{{.State.Status}}:{{.State.ExitCode}}' $init) -ne 'exited:0') {
    throw 'SQL initialization has not completed successfully.'
}
$redis = & $d @compose exec -T redis redis-cli ping
if ($LASTEXITCODE -ne 0 -or $redis -ne 'PONG') { throw 'Redis is not ready.' }
$swagger = Invoke-WebRequest 'http://localhost:5185/swagger/index.html' -UseBasicParsing -TimeoutSec 10
$ready = Invoke-WebRequest 'http://localhost:5185/health/ready' -UseBasicParsing -TimeoutSec 10
$jobs = Invoke-RestMethod 'http://localhost:5185/api/jobs?pageSize=1' -TimeoutSec 10
$mail = Invoke-RestMethod 'http://127.0.0.1:8025/api/v2/messages' -TimeoutSec 10
if ($swagger.StatusCode -ne 200 -or $ready.StatusCode -ne 200 -or $null -eq $jobs.totalItems -or $null -eq $mail.total) {
    throw 'One or more service checks failed.'
}
"PASS: SQL init exited 0, Redis PONG, Swagger and readiness 200, job search returned $($jobs.totalItems) items, MailHog API responded."

