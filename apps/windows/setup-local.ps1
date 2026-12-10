# One-step "this computer only" setup for Japr on Windows (x64 or ARM64). Nothing leaves the PC afterwards.
#
#   powershell -ExecutionPolicy Bypass -File setup-local.ps1            # app, Ollama, OpenWhispr 2B, Parakeet
#   powershell -ExecutionPolicy Bypass -File setup-local.ps1 -Model 0.8b   # 8 GB PCs
#   powershell -ExecutionPolicy Bypass -File setup-local.ps1 -Model 4b     # PCs with a GPU, or for dictating code
#
# What it does, each step skipped when already done:
#   1. Downloads Japr-win-<arch>.exe from the latest GitHub release to %LOCALAPPDATA%\Programs\Japr\Japr.exe
#   2. Installs Ollama (winget) and pulls the OpenWhispr clean-up model (default: by installed RAM)
#   3. Downloads Parakeet (670 MB) and checks every file's SHA-256
#   4. Points Japr at both (backs up an existing settings.json first) and starts it
param(
    [ValidateSet("auto", "0.8b", "2b", "4b")][string]$Model = "auto",
    [switch]$NoApp
)
$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"

# Windows PowerShell 5.1 turns a native tool's stderr into an error record, which "Stop" makes fatal even when the
# tool succeeds or the failure is expected. Run native tools through this and check $LASTEXITCODE instead.
function Invoke-Native([scriptblock]$Command) {
    $ErrorActionPreference = "Continue"
    & $Command
}

$arch = if ([Runtime.InteropServices.RuntimeInformation]::OSArchitecture -eq "Arm64") { "arm64" } else { "x64" }
$appDir = Join-Path $env:LOCALAPPDATA "Programs\Japr"
$exe = Join-Path $appDir "Japr.exe"
$home_ = if ($env:JAPR_HOME) { $env:JAPR_HOME } else { Join-Path $env:APPDATA "Japr" }
$settingsPath = Join-Path $home_ "settings.json"
$parakeetDir = Join-Path $home_ "models\parakeet-tdt-0.6b-v3-int8"

if (Get-Process -Name Japr -ErrorAction SilentlyContinue) { throw "Close Japr (tray icon > Quit) and run this again." }

# 1. App
$local = Join-Path $PSScriptRoot "Japr.exe"
if ($NoApp) { }
elseif (Test-Path $exe) { Write-Host "== Japr is already installed: $exe" }
else {
    New-Item -ItemType Directory -Force $appDir | Out-Null
    if (Test-Path $local) {
        Copy-Item $local $exe
    } else {
        Write-Host "== Downloading Japr for Windows $arch"
        $rel = Invoke-RestMethod "https://api.github.com/repos/sivamatic/japr/releases/latest"
        $asset = $rel.assets | Where-Object name -eq "Japr-win-$arch.exe"
        if (-not $asset) { $asset = $rel.assets | Where-Object name -eq "Japr.exe" }
        if (-not $asset) { throw "No Windows build in release $($rel.tag_name)" }
        Invoke-Native { curl.exe -fL --progress-bar -o $exe $asset.browser_download_url }
        if ($LASTEXITCODE) { throw "download failed" }
        $sums = $rel.assets | Where-Object name -eq "SHA256SUMS.txt"
        if ($sums) {
            $want = ((Invoke-RestMethod $sums.browser_download_url) -split "`n" | Where-Object { $_ -match [regex]::Escape($asset.name) }) -replace "\s.*", ""
            $got = (Get-FileHash $exe -Algorithm SHA256).Hash.ToLower()
            if ($want -and $want -ne $got) { Remove-Item $exe; throw "Japr.exe checksum mismatch" }
        }
    }
    Write-Host "   installed $exe"
}

# 2. Ollama and the clean-up model
$ollama = Get-Command ollama -ErrorAction SilentlyContinue
if (-not $ollama) {
    $candidate = Join-Path $env:LOCALAPPDATA "Programs\Ollama\ollama.exe"
    if (-not (Test-Path $candidate)) {
        Write-Host "== Installing Ollama"
        if (Get-Command winget -ErrorAction SilentlyContinue) {
            Invoke-Native { winget install --id Ollama.Ollama -e --silent --accept-source-agreements --accept-package-agreements | Out-Host }
        } else {
            $setup = Join-Path $env:TEMP "OllamaSetup.exe"
            Invoke-Native { curl.exe -fL --progress-bar -o $setup https://ollama.com/download/OllamaSetup.exe }
            Start-Process $setup -ArgumentList "/VERYSILENT", "/NORESTART" -Wait
            Remove-Item $setup
        }
    }
    if (-not (Test-Path $candidate)) { throw "Ollama did not install. Get it from https://ollama.com/download and run this again." }
    $ollama = Get-Command $candidate
}
for ($i = 0; $i -lt 30; $i++) {
    try { Invoke-RestMethod http://127.0.0.1:11434/api/version -TimeoutSec 2 | Out-Null; break }
    catch { if ($i -eq 0) { Start-Process $ollama.Source -ArgumentList "serve" -WindowStyle Hidden }; Start-Sleep 1 }
}

if ($Model -eq "auto") {
    $ramGb = (Get-CimInstance Win32_ComputerSystem).TotalPhysicalMemory / 1GB
    $Model = if ($ramGb -lt 12) { "0.8b" } else { "2b" }
    Write-Host ("== {0:N0} GB RAM: using OpenWhispr {1}" -f $ramGb, $Model.ToUpper())
}
$models = @{
    "0.8b" = @("hf.co/OpenWhispr/openwhispr-text-edit-0.8b-GGUF:Q8_0", "Ollama on this PC: OpenWhispr 0.8B, 8 GB PCs (free)")
    "2b"   = @("hf.co/OpenWhispr/openwhispr-text-edit-2b-GGUF:Q4_K_M", "Ollama on this PC: OpenWhispr 2B (free)")
    "4b"   = @("hf.co/OpenWhispr/openwhispr-text-edit-4b-GGUF:Q4_K_M", "Ollama on this PC: OpenWhispr 4B, GPU (free)")
}
$llm, $llmProvider = $models[$Model]
Invoke-Native { & $ollama.Source show $llm *> $null }
if ($LASTEXITCODE -eq 0) { Write-Host "== $llm is already in Ollama" }
else {
    Write-Host "== Pulling $llm"
    Invoke-Native { & $ollama.Source pull $llm }
    if ($LASTEXITCODE) {
        # Some Ollama builds reject hf.co when Hugging Face redirects auth to huggingface.co; the long name works.
        $llm = $llm -replace "^hf\.co/", "huggingface.co/"
        Invoke-Native { & $ollama.Source pull $llm }
        if ($LASTEXITCODE) { throw "ollama pull failed" }
        $llmProvider = "Custom"
    }
}

# 3. Parakeet (same files and hashes as apps/windows/src/Japr.Core/LocalParakeet.cs)
$repo = "https://huggingface.co/csukuangfj/sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8/resolve/ed5d745623472f97cfc2e6c2916ee248798fc5a8/"
$files = [ordered]@{
    "encoder.int8.onnx" = @(652282294, "1afbe69c1ffdabee94755f42e4daf1d93549131a3da11356bda84fcef0f2c479")
    "decoder.int8.onnx" = @(11845274, "0222a86147299d4dee90edf95b6d13827edb42ad8b7c9cf0b2582f030937c0b5")
    "joiner.int8.onnx"  = @(6355277, "cbd02f3696e9944970111fb439d9c3fd365a80374565f13f2b9c7007d253fc98")
    "tokens.txt"        = @(93939, "d58544679ea4bc6ac563d1f545eb7d474bd6cfa467f0a6e2c1dc1c7d37e3c35d")
}
New-Item -ItemType Directory -Force $parakeetDir | Out-Null
foreach ($name in $files.Keys) {
    $path = Join-Path $parakeetDir $name
    $size, $sha = $files[$name]
    if ((Test-Path $path) -and (Get-Item $path).Length -eq $size) { continue }
    Write-Host "== Downloading Parakeet $name"
    Invoke-Native { curl.exe -fL --progress-bar -o "$path.part" ($repo + $name) }
    if ($LASTEXITCODE) { throw "download failed: $name" }
    if ((Get-FileHash "$path.part" -Algorithm SHA256).Hash.ToLower() -ne $sha) { Remove-Item "$path.part"; throw "$name failed the SHA-256 check" }
    Move-Item -Force "$path.part" $path
}
Write-Host "== Parakeet is ready: $parakeetDir"

# 4. Settings: Bring your own key / endpoint mode, with the two on-device presets
New-Item -ItemType Directory -Force $home_ | Out-Null
$s = if (Test-Path $settingsPath) {
    Copy-Item $settingsPath "$settingsPath.bak" -Force
    Write-Host "   backed up settings to $settingsPath.bak"
    Get-Content $settingsPath -Raw | ConvertFrom-Json
} else { [pscustomobject]@{} }
$set = [ordered]@{
    mode = 1
    stt_provider = "Parakeet on this PC (built-in, free)"; stt_base_url = "local://parakeet"; stt_model = "parakeet-tdt-0.6b-v3-int8"
    llm_provider = $llmProvider; llm_base_url = "http://127.0.0.1:11434/v1"; llm_model = $llm
}
foreach ($k in $set.Keys) { $s | Add-Member -NotePropertyName $k -NotePropertyValue $set[$k] -Force }
[IO.File]::WriteAllText($settingsPath, ($s | ConvertTo-Json -Depth 10 -Compress))
Write-Host "== Japr is set to run on this computer only"

if (-not $NoApp -and (Test-Path $exe)) { Start-Process $exe; Write-Host "== Started Japr. Hold your dictation shortcut and speak." }
