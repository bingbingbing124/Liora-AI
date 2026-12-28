#requires -version 5.1
[CmdletBinding()]
param([ValidatePattern('^Liora(?:-fixed|-AI(?:-v\d+\.\d+\.\d+)?)?$')][string]$Name = 'Liora')
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Push-Location -LiteralPath $root
try {
    $godot = Join-Path $root 'tools\Godot\Godot_v4.7.2-stable_mono_win64.exe'
    if (!(Test-Path -LiteralPath $godot)) { throw "Godot 4.7.2 .NET editor required in tools\Godot" }
    if (!(Get-Command dotnet.exe -ErrorAction SilentlyContinue)) {
        $local = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet'
        if (!(Test-Path -LiteralPath "$local\dotnet.exe")) { throw '.NET 8 SDK required' }
        $env:DOTNET_ROOT = $local
        $env:PATH = "$local;$env:PATH"
    }
    $templateName = 'Godot_v4.7.2-stable_mono_export_templates.tpz'
    $archive = Join-Path $root "tools\$templateName"
    $template = Join-Path $root 'tools\windows_release_x86_64.exe'
    $digest = '92f8681e349ef1f90891b792da95e3b2b0bd1ed610b78018c58feb2d87e15a9d'
    if (!(Test-Path -LiteralPath $archive)) {
        $url = "https://github.com/godotengine/godot-builds/releases/download/4.7.2-stable/$templateName"
        Write-Host "Downloading Godot .NET export templates (~1.2 GB)"
        curl.exe -fSL --retry 3 -C - -o "$archive.part" $url
        if ($LASTEXITCODE -ne 0) { throw "Download failed. Retry to resume, or put $templateName in tools." }
        if ((Get-FileHash -LiteralPath "$archive.part" -Algorithm SHA256).Hash -ne $digest) { throw "Incorrect SHA256 for $archive.part" }
        Move-Item -LiteralPath "$archive.part" -Destination $archive
    }
    if ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne $digest) { throw "Incorrect SHA256 for $templateName" }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [IO.Compression.ZipFile]::OpenRead($archive)
    try {
        $entry = $zip.GetEntry('templates/windows_release_x86_64.exe')
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,$template,$true)
    } finally { $zip.Dispose() }

    $stage = Join-Path $root 'release_data'
    $out = Join-Path $root 'dist'
    $temp = Join-Path $root ('.godot\export-' + [guid]::NewGuid().ToString('N'))
    foreach ($folder in @($stage,$out,$temp)) { [IO.Directory]::CreateDirectory($folder) | Out-Null }
    [IO.File]::WriteAllText((Join-Path $out '.gdignore'),'')
    $utf8 = [Text.UTF8Encoding]::new($false)
    $profile = Get-Content -LiteralPath 'config\rig_profile.json' -Raw -Encoding UTF8 | ConvertFrom-Json
    $model = (Resolve-Path -LiteralPath $profile.asset).Path
    if (!$model.StartsWith((Join-Path $root 'assets\character\'), [StringComparison]::OrdinalIgnoreCase) -or [IO.Path]::GetExtension($model) -ne '.glb') { throw 'Check profile.asset' }
    Copy-Item -LiteralPath $model -Destination (Join-Path $stage 'model.bin') -Force
    $motionNames = @()
    foreach ($motion in (Get-ChildItem -LiteralPath 'assets\reference_motions' -File | Where-Object { $_.Extension -in '.glb','.bvh' })) {
        $motionNames += $motion.Name
        Copy-Item -LiteralPath $motion.FullName -Destination (Join-Path $stage ($motion.Name + '.bin')) -Force
    }
    [IO.File]::WriteAllText((Join-Path $stage 'motions.json'), (ConvertTo-Json -InputObject $motionNames -Compress), $utf8)
    Copy-Item -LiteralPath 'assets\reference_motions\Quaternius-LICENSE.txt' -Destination $stage -Force

    function Invoke-LioraBuildStep([string]$Program, [string]$Arguments, [string]$LogName, [string]$Directory) {
        $log = Join-Path $temp $LogName
        $argsLine = '--headless --log-file "' + $log + '" ' + $Arguments
        $previousCache = $env:LOCALAPPDATA
        $previousData = $env:APPDATA
        try {
            $env:LOCALAPPDATA = $temp
            $env:APPDATA = $temp
            $process = Start-Process -FilePath $Program -ArgumentList $argsLine -WindowStyle Hidden -WorkingDirectory $Directory -PassThru
            if (!$process.WaitForExit(300000)) { throw "Timeout. Check $log" }
            $fatalLogError = (Test-Path -LiteralPath $log) -and
                (Select-String -LiteralPath $log -Pattern '^(SCRIPT )?ERROR: (?!Failed to read the root certificate store\.)' -Quiet)
            if ($process.ExitCode -ne 0 -or !(Test-Path -LiteralPath $log) -or $fatalLogError) {
                if (Test-Path -LiteralPath $log) { Get-Content -LiteralPath $log -Tail 30 }
                throw "Build step failed ($($process.ExitCode)). Check $log"
            }
        } finally {
            $env:LOCALAPPDATA = $previousCache
            $env:APPDATA = $previousData
        }
    }

    dotnet build -m:1 -p:UseSharedCompilation=false
    if ($LASTEXITCODE) { throw 'dotnet build failed' }
    dotnet test -m:1 -p:UseSharedCompilation=false
    if ($LASTEXITCODE) { throw 'dotnet test failed' }
    Write-Host 'Importing project and publishing win-x64 Release'
    Invoke-LioraBuildStep $godot '--import --quit' 'import.log' $root
    $notices = Join-Path $temp 'THIRD_PARTY_NOTICES.txt'
    Invoke-LioraBuildStep $godot ('--script scripts/notice.gd -- "' + $notices + '"') 'notices.log' $root
    $dotnetRoot = Split-Path -Parent (Get-Command dotnet.exe).Source
    foreach ($notice in @("$dotnetRoot\LICENSE.txt", "$dotnetRoot\ThirdPartyNotices.txt", 'assets\reference_motions\Quaternius-LICENSE.txt', 'assets\props\Kenney-LICENSE.txt')) {
        if (Test-Path -LiteralPath $notice) {
            [IO.File]::AppendAllText($notices, [Environment]::NewLine + [IO.File]::ReadAllText((Resolve-Path -LiteralPath $notice).Path), $utf8)
        }
    }
    $exe = Join-Path $temp 'Liora.exe'
    Invoke-LioraBuildStep $godot ('--export-release "Windows Desktop" "' + $exe + '"') 'export.log' $root
    if (!(Test-Path -LiteralPath $exe)) { throw "Missing $exe" }
    Write-Host 'Checking the embedded release without the source assets'
    # Keep the single-file runtime smoke separate from any running desktop pet.
    Invoke-LioraBuildStep $exe '--fixed-fps 60 -- --smoke-m4' 'smoke.log' $temp
    if (!(Select-String -LiteralPath "$temp\smoke.log" -Pattern 'M4 held=.*landed=True' -Quiet)) { throw "Smoke failed in $temp" }
    if ($motionNames.Count -gt 0 -and !(Select-String -LiteralPath "$temp\smoke.log" -Pattern 'Jog reference: .* tracks,' -Quiet)) { throw "No working reference motion in $temp" }
    Get-Content -LiteralPath "$temp\smoke.log" -Tail 2
    $final = Join-Path $out "$Name.exe"
    Move-Item -LiteralPath $exe -Destination $final -Force
    Copy-Item -LiteralPath $notices -Destination $out -Force
    $hash = (Get-FileHash -LiteralPath $final -Algorithm SHA256).Hash
    [IO.File]::WriteAllText("$final.sha256", "$hash  $Name.exe", $utf8)
    Write-Host "Ready: $final"
    Write-Host "SHA256 $hash"
} finally { Pop-Location }
