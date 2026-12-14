<#
.SYNOPSIS
    One-command local development startup for the AI Customer Support Platform.

.DESCRIPTION
    Checks (and where it safely can, starts) everything the app needs, then starts the API and the React dev server:
      1. PostgreSQL   (Windows service, port 5435)          checked; start the service yourself if it's down
      2. Docker: Qdrant (6333/6334) + SearXNG (8888)    started with "docker compose up -d" when needed
      3. Ollama       (port 11434) + the two models          "ollama serve" started in the background when needed
      4. Secrets      (ConnectionStrings:Default, Jwt:SigningKey in user-secrets)   checked, values never printed
      5. API          (http://localhost:5080)                started in its own window unless already running
      6. Frontend     (http://localhost:5173)                started in its own window unless already running
    Close the API / frontend windows (or press Ctrl+C in them) to stop them. Qdrant keeps running in Docker,
    Ollama in the background; "docker compose stop" stops Qdrant and SearXNG.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File scripts\dev.ps1
.EXAMPLE
    powershell -ExecutionPolicy Bypass -File scripts\dev.ps1 -CheckOnly
.EXAMPLE
    powershell -ExecutionPolicy Bypass -File scripts\dev.ps1 -Migrate -NoBrowser
#>
[CmdletBinding()]
param(
    [switch]$CheckOnly,    # only check the prerequisites; start nothing
    [switch]$Migrate,      # apply EF Core migrations before starting the API (dotnet ef database update)
    [switch]$NoFrontend,   # start only the API
    [switch]$NoBrowser     # don't open http://localhost:5173 at the end
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$apiProject = Join-Path $root 'backend\src\AiSupport.Api'
$frontend = Join-Path $root 'frontend'
$problems = New-Object System.Collections.Generic.List[string]

function Write-Step([string]$text) { Write-Host "`n== $text" -ForegroundColor Cyan }
function Write-Ok([string]$text) { Write-Host "   OK   $text" -ForegroundColor Green }
function Write-Info([string]$text) { Write-Host "   ..   $text" -ForegroundColor Gray }
function Add-Problem([string]$text) {
    Write-Host "   FAIL $text" -ForegroundColor Red
    $problems.Add($text)
}

# A TCP connect with a short timeout (Test-NetConnection takes seconds per call).
function Test-Port([int]$port) {
    # Try IPv4 and IPv6: Vite listens on 'localhost', which can be ::1 only.
    foreach ($address in @('127.0.0.1', '::1')) {
        $client = New-Object System.Net.Sockets.TcpClient([System.Net.IPAddress]::Parse($address).AddressFamily)
        try {
            $connect = $client.BeginConnect($address, $port, $null, $null)
            if ($connect.AsyncWaitHandle.WaitOne(500) -and $client.Connected) { return $true }
        }
        catch { }
        finally { $client.Close() }
    }
    return $false
}

function Get-Json([string]$url) {
    try { return Invoke-RestMethod -Uri $url -TimeoutSec 3 -UseBasicParsing }
    catch { return $null }
}

function Wait-Until([scriptblock]$condition, [int]$seconds, [string]$what) {
    $deadline = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $deadline) {
        if (& $condition) { return $true }
        Start-Sleep -Milliseconds 500
    }
    Write-Info "$what didn't come up within $seconds s"
    return $false
}

# -- 1. PostgreSQL
Write-Step 'PostgreSQL (port 5435)'
if (Test-Port 5435) {
    Write-Ok 'listening'
}
else {
    $service = Get-Service -Name 'postgresql*' -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($service) {
        Add-Problem "not listening; service '$($service.Name)' is $($service.Status). Start it (as administrator): Start-Service $($service.Name)"
    }
    else {
        Add-Problem 'not listening and no postgresql* Windows service found (README: Local infrastructure, step 1)'
    }
}

# -- 2. Docker: Qdrant + SearXNG (both in docker-compose.yml)
Write-Step 'Qdrant (port 6333) and SearXNG web search (port 8888), in Docker'
$qdrantUp = { [bool](Get-Json 'http://localhost:6333/readyz') }
$searxngUp = { [bool](Get-Json 'http://localhost:8888/healthz') }
if (-not (& $qdrantUp) -or -not (& $searxngUp)) {
    if ($CheckOnly) {
        Write-Info 'not all containers are running (start them with: docker compose up -d)'
    }
    else {
        $dockerOk = $false
        if (Get-Command docker -ErrorAction SilentlyContinue) {
            & docker info *> $null
            $dockerOk = ($LASTEXITCODE -eq 0)
        }
        if (-not $dockerOk) {
            Write-Info 'Docker is not running. Start Docker Desktop, then run this script again.'
        }
        else {
            Write-Info 'docker compose up -d'
            Push-Location $root
            try { & docker compose up -d *> $null } finally { Pop-Location }
            Wait-Until { (& $qdrantUp) -and (& $searxngUp) } 60 'Qdrant and SearXNG' | Out-Null
        }
    }
}
if (& $qdrantUp) { Write-Ok 'Qdrant ready' }
else { Add-Problem 'Qdrant is not running (docker compose up -d; then docker compose logs qdrant)' }
# Web search is optional: without SearXNG the app works, assistants just can't search the web.
if (& $searxngUp) { Write-Ok 'SearXNG ready' }
else { Write-Host '   WARN SearXNG is not running: web search is unavailable (docker compose up -d searxng)' -ForegroundColor Yellow }

# -- 3. Ollama + models
Write-Step 'Ollama (port 11434)'
$version = Get-Json 'http://localhost:11434/api/version'
if (-not $version -and -not $CheckOnly) {
    $ollama = Get-Command ollama -ErrorAction SilentlyContinue
    $exe = if ($ollama) { $ollama.Source } elseif (Test-Path 'D:\Ollama\app\ollama.exe') { 'D:\Ollama\app\ollama.exe' } else { $null }
    if ($exe) {
        Write-Info "starting '$exe serve' in the background"
        Start-Process -FilePath $exe -ArgumentList 'serve' -WindowStyle Hidden | Out-Null
        if (Wait-Until { [bool](Get-Json 'http://localhost:11434/api/version') } 30 'Ollama') {
            $version = Get-Json 'http://localhost:11434/api/version'
        }
    }
}
if ($version) {
    Write-Ok "version $($version.version)"
    # The models the API is configured to use (appsettings.json -> Ai).
    $settings = Get-Content (Join-Path $apiProject 'appsettings.json') -Raw | ConvertFrom-Json
    $installed = @((Get-Json 'http://localhost:11434/api/tags').models | ForEach-Object { $_.name })
    foreach ($model in @($settings.Ai.ChatModel, $settings.Ai.EmbeddingModel)) {
        $found = $installed | Where-Object { $_ -eq $model -or $_ -eq "$($model):latest" }
        if ($found) { Write-Ok "model $model" }
        else { Add-Problem "model $model is missing: ollama pull $model" }
    }
}
else {
    Add-Problem 'Ollama is not running (start "Ollama" from the Start menu, or: ollama serve)'
}

# -- 4. Secrets (presence only; values are never printed)
Write-Step 'User secrets'
Push-Location $apiProject
try { $secrets = (& dotnet user-secrets list 2>$null) -join "`n" } finally { Pop-Location }
foreach ($key in @('ConnectionStrings:Default', 'Jwt:SigningKey')) {
    if ($secrets -match ('(?m)^' + [regex]::Escape($key) + ' = ')) { Write-Ok "$key is set" }
    else { Add-Problem "$key is missing (README: Local infrastructure)" }
}
$secrets = $null

if ($problems.Count -gt 0) {
    Write-Host "`n$($problems.Count) problem(s) to fix first:" -ForegroundColor Red
    $problems | ForEach-Object { Write-Host "  - $_" -ForegroundColor Red }
    exit 1
}
if ($CheckOnly) {
    Write-Host "`nEverything the app needs is ready." -ForegroundColor Green
    exit 0
}

# -- 5. API
if ($Migrate) {
    Write-Step 'Database migrations'
    Push-Location $apiProject
    try {
        & dotnet ef database update
        if ($LASTEXITCODE -ne 0) { throw 'dotnet ef database update failed' }
    }
    finally { Pop-Location }
}

Write-Step 'API (http://localhost:5080)'
if (Test-Port 5080) {
    Write-Ok 'already running'
}
else {
    $command = "`$host.UI.RawUI.WindowTitle = 'AiSupport API'; Set-Location '$root\backend'; dotnet run --project src/AiSupport.Api --launch-profile http"
    Start-Process powershell -ArgumentList '-NoExit', '-Command', $command | Out-Null
    Write-Info 'building and starting in a new window...'
    if (Wait-Until { Test-Port 5080 } 120 'The API') {
        $health = Get-Json 'http://localhost:5080/health'
        Write-Ok "started; /health says $(if ($health) { $health.status } else { 'unknown' })"
    }
    else {
        Write-Host '   Check the API window for errors.' -ForegroundColor Yellow
        exit 1
    }
}

# -- 6. Frontend
if (-not $NoFrontend) {
    Write-Step 'Frontend (http://localhost:5173)'
    if (Test-Port 5173) {
        Write-Ok 'already running'
    }
    else {
        if (-not (Test-Path (Join-Path $frontend 'node_modules'))) {
            Write-Info 'npm install (first run)'
            Push-Location $frontend
            try { & npm install } finally { Pop-Location }
        }
        $command = "`$host.UI.RawUI.WindowTitle = 'AiSupport frontend'; Set-Location '$frontend'; npm run dev"
        Start-Process powershell -ArgumentList '-NoExit', '-Command', $command | Out-Null
        if (Wait-Until { Test-Port 5173 } 60 'Vite') { Write-Ok 'started' }
    }
    if (-not $NoBrowser) { Start-Process 'http://localhost:5173' }
}

Write-Host "`nReady. App: http://localhost:5173   API: http://localhost:5080   Jobs: http://localhost:5080/hangfire" -ForegroundColor Green
