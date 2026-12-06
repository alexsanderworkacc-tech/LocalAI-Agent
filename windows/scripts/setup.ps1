param(
    [ValidateSet("auto", "cuda", "vulkan", "cpu")][string]$Backend = "auto",
    [string]$ArchiveDirectory
)

$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$root = Split-Path -Parent $PSScriptRoot
$runtime = Join-Path $root "llama-cpp"
$tag = "b13007"
$tagNumber = $tag.Substring(1)
$archiveHashes = @{
    "llama-b13007-bin-win-cpu-x64.zip" = "ccabb7900ef842f72679b64845596c9fe67f17e6a3881c820bee56c58991ad26"
    "llama-b13007-bin-win-vulkan-x64.zip" = "ee8d80dd6574c042df8693a0c2a4e872eae0fa4b11f7650fe1e3d6b8782d3db0"
    "llama-b13007-bin-win-cuda-12.4-x64.zip" = "67cd80cea809282ce576a623306f948b545076e01ef61c59b56cb179a76851b5"
    "cudart-llama-bin-win-cuda-12.4-x64.zip" = "8c79a9b226de4b3cacfd1f83d24f962d0773be79f1e7b75c6af4ded7e32ae1d6"
}

$cpu = Get-CimInstance Win32_Processor | Select-Object -First 1
if (-not $cpu -or $cpu.Architecture -ne 9) {
    throw "Эта сборка для Windows x64 на Intel/AMD. Windows ARM не поддерживается."
}

function Test-Runtime([string]$directory, [string]$kind) {
    foreach ($dll in "llama.dll", "mtmd.dll", "ggml.dll", "ggml-base.dll") {
        if (-not (Test-Path -LiteralPath (Join-Path $directory $dll) -PathType Leaf)) {
            Write-Warning "В движке нет $dll."
            return $false
        }
    }
    $exe = Join-Path $directory "llama-server.exe"
    if (-not (Test-Path -LiteralPath $exe -PathType Leaf)) {
        Write-Warning "В движке нет llama-server.exe."
        return $false
    }
    $arg = if ($kind -eq "cpu") { "--version" } else { "--list-devices" }
    $start = New-Object System.Diagnostics.ProcessStartInfo
    $start.FileName = $exe
    $start.Arguments = $arg
    $start.WorkingDirectory = $directory
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    # A newly unpacked DLL set can be temporarily unavailable while Windows scans it.
    for ($attempt = 0; $attempt -lt 3; $attempt++) {
        $process = [Diagnostics.Process]::Start($start)
        try {
            $stdout = $process.StandardOutput.ReadToEndAsync()
            $stderr = $process.StandardError.ReadToEndAsync()
            if (-not $process.WaitForExit(45000)) {
                $process.Kill()
                $process.WaitForExit()
                Write-Warning "Движок не ответил на $arg за 45 секунд."
                return $false
            }
            $code = $process.PSBase.ExitCode
            if ($code -eq 0) {
                $output = $stdout.GetAwaiter().GetResult() + "`n" + $stderr.GetAwaiter().GetResult()
                if ($kind -eq "cuda") { return $output -match '(?m)^\s*CUDA\d+:\s' }
                if ($kind -eq "vulkan") { return $output -match '(?mi)^\s*Vulkan\d+:\s' }
                return $output -match "\bbuild $tagNumber\b"
            }
        } finally {
            $process.Dispose()
        }
        Start-Sleep -Seconds 1
    }
    Write-Warning "Движок завершился с кодом $code."
    return $false
}

function Install-Archive([string]$name, [string]$stage) {
    $expectedHash = $archiveHashes[$name]
    if (-not $expectedHash) { throw "Для $name не задана доверенная контрольная сумма." }
    $zip = Join-Path $stage $name
    if ($ArchiveDirectory) {
        Copy-Item -LiteralPath (Join-Path $ArchiveDirectory $name) -Destination $zip
    } else {
        Write-Host "Скачиваю $name"
        $url = "https://github.com/ggml-org/llama.cpp/releases/download/$tag/$name"
        & curl.exe --fail --location --proto "=https" --proto-redir "=https" --retry 2 --connect-timeout 15 --speed-limit 32768 --speed-time 45 --silent --show-error --output $zip $url
        if ($LASTEXITCODE -ne 0) { throw "Не удалось скачать $name." }
    }
    if ((Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash -ne $expectedHash) {
        throw "Контрольная сумма $name не совпала."
    }
    Expand-Archive -LiteralPath $zip -DestinationPath $stage -Force
    Remove-Item -LiteralPath $zip -Force
}

$marker = Join-Path $runtime "localai-runtime.txt"
$selected = if (Test-Path -LiteralPath $marker) { (Get-Content -LiteralPath $marker -Raw).Trim() } else { "" }
$ready = $selected -match "^$tag (cpu|cuda|vulkan)$"
if ($ready) {
    $installed = $Matches[1]
    $ready = ($Backend -eq "auto" -or $Backend -eq $installed) -and (Test-Runtime $runtime $installed)
}

if (-not $ready) {
    $video = (Get-CimInstance Win32_VideoController | Select-Object -ExpandProperty Name) -join " "
    $options = if ($Backend -ne "auto") { @($Backend) } elseif ($video -match "NVIDIA") {
        @("cuda", "vulkan", "cpu")
    } elseif ($video -match "AMD|Radeon|Intel|Arc") { @("vulkan", "cpu") } else { @("cpu") }

    foreach ($kind in $options) {
        $stage = Join-Path $root (".runtime-stage-" + [Guid]::NewGuid().ToString("N"))
        New-Item -ItemType Directory -Path $stage | Out-Null
        try {
            $suffix = if ($kind -eq "cuda") { "cuda-12.4" } else { $kind }
            Install-Archive "llama-$tag-bin-win-$suffix-x64.zip" $stage
            if ($kind -eq "cuda") { Install-Archive "cudart-llama-bin-win-cuda-12.4-x64.zip" $stage }
            if (-not (Test-Runtime $stage $kind)) { throw "Проверка движка не пройдена." }
            Set-Content -LiteralPath (Join-Path $stage "localai-runtime.txt") -Value "$tag $kind" -Encoding ASCII
            $previous = $null
            if (Test-Path -LiteralPath $runtime) {
                $previous = ".runtime-previous-" + [Guid]::NewGuid().ToString("N")
                Rename-Item -LiteralPath $runtime -NewName $previous
            }
            try {
                Rename-Item -LiteralPath $stage -NewName "llama-cpp"
            } catch {
                if ($previous) { Rename-Item -LiteralPath (Join-Path $root $previous) -NewName "llama-cpp" }
                throw
            }
            Write-Host "Движок установлен: $tag $kind"
            $ready = $true
            break
        } catch {
            Write-Warning "$($kind): $($_.Exception.Message)"
        } finally {
            if (Test-Path -LiteralPath $stage) {
                $resolved = (Resolve-Path -LiteralPath $stage).Path
                if ((Split-Path -Parent $resolved) -eq $root -and (Split-Path -Leaf $resolved) -match '^\.runtime-stage-[0-9a-f]{32}$') {
                    Remove-Item -LiteralPath $resolved -Recurse -Force -ErrorAction SilentlyContinue
                }
            }
        }
    }
}
if (-not $ready) { throw "Не удалось установить $tag. Закройте LocalAI и проверьте драйверы или задайте -Backend cpu." }

& (Join-Path $root "build.bat")
if ($LASTEXITCODE -ne 0) { throw "Сборка LocalAI.exe завершилась с ошибкой." }
New-Item -ItemType Directory -Force -Path (Join-Path $root "models") | Out-Null
Write-Host "Добавьте свой файл GGUF в папку models, затем запустите LocalAI.exe."
