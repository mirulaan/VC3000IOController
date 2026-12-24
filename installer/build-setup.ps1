param(
    [ValidateSet("Patch", "Minor", "Major")]
    [string]$BumpType = "Patch",
    [switch]$ForceBump,
    [switch]$SkipTests,
    [switch]$InitStateOnly
)

$ErrorActionPreference = "Stop"

$InstallerDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$RepoRoot = Split-Path -Parent $InstallerDir
$SlnPath = Join-Path $RepoRoot "VC3000IOController.sln"
$CsprojPath = Join-Path $RepoRoot "VC3000IOController\VC3000IOController.csproj"
$IssPath = Join-Path $InstallerDir "VC3000IOController.iss"
$PublishDir = Join-Path $InstallerDir "publish"
$StatePath = Join-Path $InstallerDir ".build_version_state.json"

function Find-Iscc {
    $cmd = Get-Command "ISCC.exe" -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }

    $candidates = @(
        "C:\Program Files (x86)\Inno Setup 6\ISCC.exe",
        "C:\Program Files\Inno Setup 6\ISCC.exe",
        "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
    )
    foreach ($path in $candidates) {
        if (Test-Path $path) { return $path }
    }
    throw "ISCC.exe (Inno Setup 6) not found. Please install Inno Setup 6 or add ISCC.exe to PATH."
}

function Get-SourceFingerprint {
    $sourceDir = Join-Path $RepoRoot "VC3000IOController"
    $files = Get-ChildItem -Path $sourceDir -File -Recurse |
        Where-Object {
            $_.FullName -notmatch "\\(bin|obj)\\" -and
            $_.Name -ne "vc3000_config.json"
        } |
        Sort-Object FullName

    $sb = New-Object System.Text.StringBuilder
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        foreach ($file in $files) {
            $rel = $file.FullName.Substring($RepoRoot.Length).TrimStart('\')
            if ($file.FullName -eq $CsprojPath) {
                # Ignore version tags so bumping version doesn't look like a new code change
                $text = [System.IO.File]::ReadAllText($file.FullName)
                $text = [System.Text.RegularExpressions.Regex]::Replace(
                    $text,
                    "<(Version|AssemblyVersion|FileVersion|InformationalVersion)>[^<]*</\1>",
                    ""
                )
                $bytes = [System.Text.Encoding]::UTF8.GetBytes($text)
            }
            else {
                $bytes = [System.IO.File]::ReadAllBytes($file.FullName)
            }
            $fileHash = [System.BitConverter]::ToString($sha.ComputeHash($bytes)).Replace("-", "")
            [void]$sb.AppendLine("${rel}:${fileHash}")
        }

        if (Test-Path $IssPath) {
            $issText = [System.IO.File]::ReadAllText($IssPath)
            $issText = [System.Text.RegularExpressions.Regex]::Replace(
                $issText,
                '(?m)^#define\s+MyAppVersion\s+"[^"]*"',
                ""
            )
            $issBytes = [System.Text.Encoding]::UTF8.GetBytes($issText)
            $issHash = [System.BitConverter]::ToString($sha.ComputeHash($issBytes)).Replace("-", "")
            [void]$sb.AppendLine("installer\VC3000IOController.iss:${issHash}")
        }

        $totalBytes = [System.Text.Encoding]::UTF8.GetBytes($sb.ToString())
        return [System.BitConverter]::ToString($sha.ComputeHash($totalBytes)).Replace("-", "")
    }
    finally {
        $sha.Dispose()
    }
}

function Get-CurrentVersion {
    $csprojText = [System.IO.File]::ReadAllText($CsprojPath)
    $m = [System.Text.RegularExpressions.Regex]::Match($csprojText, "<Version>(\d+)\.(\d+)\.(\d+)</Version>")
    if (-not $m.Success) {
        throw "Could not parse <Version>X.Y.Z</Version> from $CsprojPath"
    }
    return [pscustomobject]@{
        Major = [int]$m.Groups[1].Value
        Minor = [int]$m.Groups[2].Value
        Patch = [int]$m.Groups[3].Value
    }
}

function Step-Version($ver, [string]$type) {
    switch ($type) {
        "Major" { return [pscustomobject]@{ Major = $ver.Major + 1; Minor = 0; Patch = 0 } }
        "Minor" { return [pscustomobject]@{ Major = $ver.Major; Minor = $ver.Minor + 1; Patch = 0 } }
        default { return [pscustomobject]@{ Major = $ver.Major; Minor = $ver.Minor; Patch = $ver.Patch + 1 } }
    }
}

function Update-ProjectVersion([string]$verStr) {
    $ver4 = "$verStr.0"
    $csprojText = [System.IO.File]::ReadAllText($CsprojPath)
    $csprojText = [System.Text.RegularExpressions.Regex]::Replace($csprojText, "<Version>[^<]*</Version>", "<Version>$verStr</Version>")
    $csprojText = [System.Text.RegularExpressions.Regex]::Replace($csprojText, "<AssemblyVersion>[^<]*</AssemblyVersion>", "<AssemblyVersion>$ver4</AssemblyVersion>")
    $csprojText = [System.Text.RegularExpressions.Regex]::Replace($csprojText, "<FileVersion>[^<]*</FileVersion>", "<FileVersion>$ver4</FileVersion>")
    $csprojText = [System.Text.RegularExpressions.Regex]::Replace($csprojText, "<InformationalVersion>[^<]*</InformationalVersion>", "<InformationalVersion>$verStr</InformationalVersion>")
    [System.IO.File]::WriteAllText($CsprojPath, $csprojText, [System.Text.UTF8Encoding]::new($false))

    $issText = [System.IO.File]::ReadAllText($IssPath)
    $issText = [System.Text.RegularExpressions.Regex]::Replace(
        $issText,
        '(?m)^(#define\s+MyAppVersion\s+)"[^"]*"',
        "`$1`"$verStr`""
    )
    [System.IO.File]::WriteAllText($IssPath, $issText, [System.Text.UTF8Encoding]::new($false))
}

$currentVer = Get-CurrentVersion
$currentVerStr = "$($currentVer.Major).$($currentVer.Minor).$($currentVer.Patch)"
$currentHash = Get-SourceFingerprint

$prevState = $null
if (Test-Path $StatePath) {
    $prevState = Get-Content $StatePath -Raw | ConvertFrom-Json
}

if ($InitStateOnly) {
    $state = [ordered]@{
        version = $currentVerStr
        sourceHash = $currentHash
        updatedAt = (Get-Date).ToString("o")
    }
    $state | ConvertTo-Json | Set-Content -Path $StatePath -Encoding UTF8
    Write-Host "Initialized version state: v$currentVerStr (hash: $($currentHash.Substring(0, 12))...)"
    exit 0
}

$hasChanges = ($null -ne $prevState) -and ($prevState.sourceHash -ne $currentHash)
if ($ForceBump -or $hasChanges) {
    $nextVer = Step-Version $currentVer $BumpType
    $targetVerStr = "$($nextVer.Major).$($nextVer.Minor).$($nextVer.Patch)"
    $reason = if ($ForceBump) { "ForceBump requested" } else { "Source changes detected" }
    Write-Host "$reason. Increasing version: $currentVerStr -> $targetVerStr"
    Update-ProjectVersion $targetVerStr
}
else {
    $targetVerStr = $currentVerStr
    if ($null -eq $prevState) {
        Write-Host "No previous build state found. Keeping current version: $targetVerStr"
    }
    else {
        Write-Host "No source changes since last setup build. Keeping version: $targetVerStr"
    }
}

if (-not $SkipTests) {
    Write-Host "Running unit tests..."
    dotnet test $SlnPath -c Release -p:Platform=x64
    if ($LASTEXITCODE -ne 0) { throw "Unit tests failed." }
}

Write-Host "Publishing VC3000IOController v$targetVerStr (win-x64, self-contained)..."
dotnet publish $CsprojPath -c Release -r win-x64 --self-contained true -o $PublishDir
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed." }

$iscc = Find-Iscc
Write-Host "Compiling installer with Inno Setup ($iscc)..."
& $iscc $IssPath
if ($LASTEXITCODE -ne 0) { throw "ISCC.exe failed." }

$newState = [ordered]@{
    version = $targetVerStr
    sourceHash = $currentHash
    updatedAt = (Get-Date).ToString("o")
}
$newState | ConvertTo-Json | Set-Content -Path $StatePath -Encoding UTF8

$outputExe = Join-Path $InstallerDir "output\VC3000IOController_Setup_v$targetVerStr.exe"
Write-Host "Setup build complete: $outputExe"
