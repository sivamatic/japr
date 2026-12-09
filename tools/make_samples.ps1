# Generates spoken test clips from tools/eval_cases.jsonl using Windows text-to-speech,
# so the full path (audio -> Parakeet -> clean-up) can be tested without recording yourself.
# Output: samples\<case-id>.wav (16 kHz mono) plus samples\long-15s.wav for latency.
#   powershell -File tools\make_samples.ps1
# TTS speaks cleanly, so real speech will be harder. Record a few of your own clips too.
param([string]$OutDir = (Join-Path $PSScriptRoot '..\samples'))

Add-Type -AssemblyName System.Speech
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
$fmt = New-Object System.Speech.AudioFormat.SpeechAudioFormatInfo(16000, [System.Speech.AudioFormat.AudioBitsPerSample]::Sixteen, [System.Speech.AudioFormat.AudioChannel]::Mono)

function Save-Clip([string]$Text, [string]$Path) {
    $synth = New-Object System.Speech.Synthesis.SpeechSynthesizer
    try {
        $synth.SetOutputToWaveFile($Path, $fmt)
        $synth.Speak($Text)
    } finally { $synth.Dispose() }
    Write-Host "wrote $Path"
}

$cases = Get-Content (Join-Path $PSScriptRoot 'eval_cases.jsonl') | Where-Object { $_.Trim() } | ForEach-Object { $_ | ConvertFrom-Json }
foreach ($c in $cases) { Save-Clip $c.input (Join-Path $OutDir "$($c.id).wav") }

$long = 'um okay so for the release review tomorrow I want to cover three things first the flaky test ' +
        'failures on the GB10 build agents second uh the driver update that went out on monday no wait tuesday ' +
        'and third you know who owns the follow up bugs on GitHub'
Save-Clip $long (Join-Path $OutDir 'long-15s.wav')
