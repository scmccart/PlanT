# Install the PlanT language server on Windows (PowerShell 5.1 or 7).
#
#   irm https://raw.githubusercontent.com/scmccart/PlanT/main/rust/install/install.ps1 | iex
#
# To pin a version, either set $env:PLANT_LSP_VERSION = '0.3.0' before the
# line above, or run the script as a script block so it takes parameters:
#
#   & ([scriptblock]::Create((irm <url>))) -Version 0.3.0
#
# The script picks the binary for this machine's architecture from a Rust
# release (rust-v<version>), verifies it against the release's SHA256SUMS,
# installs it as plant-language-server.exe under
# $env:LOCALAPPDATA\Programs\plant-language-server, and adds that directory to
# the user PATH. It never needs administrator rights.
#
# Environment:
#   PLANT_LSP_VERSION   version to install (default: the newest stable rust-v* release)
#   PLANT_INSTALL_DIR   install directory (default: $env:LOCALAPPDATA\Programs\plant-language-server)
#
# Test-only overrides (the install tests point these at a local server):
#   PLANT_LSP_BASE_URL  download base, replacing https://github.com/scmccart/PlanT/releases/download
#   PLANT_LSP_API_URL   API repository URL, replacing https://api.github.com/repos/scmccart/PlanT
#   PLANT_LSP_ARCH      machine architecture, replacing $env:PROCESSOR_ARCHITECTURE
#   PLANT_LSP_NO_PATH   when 1, leave the user PATH alone

param(
    [string] $Version = $env:PLANT_LSP_VERSION
)

# Failures throw rather than call exit: under `irm | iex` an exit would close
# the user's shell. The caller at the bottom turns a throw into exit 1 only
# when the script runs as a file.
function Install-PlantLanguageServer {
    param([string] $Version)

    $ErrorActionPreference = 'Stop'
    $ProgressPreference = 'SilentlyContinue'

    $binName = 'plant-language-server'
    $defaultBaseUrl = 'https://github.com/scmccart/PlanT/releases/download'
    $defaultApiUrl = 'https://api.github.com/repos/scmccart/PlanT'
    $supported = 'AMD64 (x86_64)'

    if ($PSVersionTable.PSVersion.Major -lt 6) {
        [Net.ServicePointManager]::SecurityProtocol =
            [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
    }

    $arch = $env:PLANT_LSP_ARCH
    if (-not $arch) {
        # A 32-bit PowerShell on 64-bit Windows reports x86 here and the
        # machine architecture in PROCESSOR_ARCHITEW6432.
        $arch = $env:PROCESSOR_ARCHITEW6432
        if (-not $arch) { $arch = $env:PROCESSOR_ARCHITECTURE }
    }
    switch ($arch) {
        'AMD64' { $target = 'x86_64-pc-windows-msvc' }
        default { throw "plant-language-server install: unsupported architecture '$arch'; supported architectures: $supported" }
    }

    $baseUrl = if ($env:PLANT_LSP_BASE_URL) { $env:PLANT_LSP_BASE_URL } else { $defaultBaseUrl }
    $apiUrl = if ($env:PLANT_LSP_API_URL) { $env:PLANT_LSP_API_URL } else { $defaultApiUrl }
    $baseUrl = $baseUrl.TrimEnd('/')
    $apiUrl = $apiUrl.TrimEnd('/')

    $tmp = Join-Path ([IO.Path]::GetTempPath()) ("plant-lsp-" + [Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $tmp | Out-Null
    try {
        if ($Version) {
            $Version = $Version -replace '^rust-', '' -replace '^v', ''
            if ($Version -notmatch '^\d+\.\d+\.\d+$') {
                throw "plant-language-server install: version '$Version' is not of the form X.Y.Z"
            }
        }
        else {
            Write-Host 'plant-language-server install: looking up the newest Rust release'
            $versions = @()
            for ($page = 1; $page -le 50; $page++) {
                $file = Join-Path $tmp "releases-$page.json"
                try {
                    Invoke-WebRequest -UseBasicParsing -Headers @{ Accept = 'application/vnd.github+json' } `
                        -Uri "$apiUrl/releases?per_page=100&page=$page" -OutFile $file
                }
                catch {
                    throw "plant-language-server install: could not list releases from $apiUrl/releases: $($_.Exception.Message)"
                }
                # ConvertFrom-Json in 5.1 emits a JSON array as one object; the
                # pipeline through ForEach-Object unrolls it on both versions.
                $releases = @(Get-Content -Raw -Path $file | ConvertFrom-Json | ForEach-Object { $_ })
                foreach ($r in $releases) {
                    if (-not $r.draft -and -not $r.prerelease -and $r.tag_name -match '^rust-v(\d+\.\d+\.\d+)$') {
                        $versions += [version] $Matches[1]
                    }
                }
                if ($releases.Count -lt 100) { break }
            }
            if ($versions.Count -eq 0) {
                throw "plant-language-server install: found no stable rust-v* release at $apiUrl/releases"
            }
            $Version = ($versions | Sort-Object | Select-Object -Last 1).ToString()
        }

        $tag = "rust-v$Version"
        $asset = "$binName-$target.exe"
        Write-Host "plant-language-server install: installing $binName $Version ($target)"

        $binFile = Join-Path $tmp $asset
        $sumsFile = Join-Path $tmp 'SHA256SUMS'
        try { Invoke-WebRequest -UseBasicParsing -Uri "$baseUrl/$tag/$asset" -OutFile $binFile }
        catch { throw "plant-language-server install: could not download $asset from release ${tag}: $($_.Exception.Message)" }
        try { Invoke-WebRequest -UseBasicParsing -Uri "$baseUrl/$tag/SHA256SUMS" -OutFile $sumsFile }
        catch { throw "plant-language-server install: could not download SHA256SUMS from release ${tag}: $($_.Exception.Message)" }

        $expected = $null
        foreach ($line in Get-Content -Path $sumsFile) {
            $fields = $line.Trim() -split '\s+', 2
            if ($fields.Count -eq 2 -and ($fields[1] -eq $asset -or $fields[1] -eq "*$asset")) {
                $expected = $fields[0].ToLowerInvariant()
                break
            }
        }
        if (-not $expected) {
            throw "plant-language-server install: SHA256SUMS of release $tag has no entry for $asset; nothing installed"
        }
        $actual = (Get-FileHash -Algorithm SHA256 -Path $binFile).Hash.ToLowerInvariant()
        if ($expected -ne $actual) {
            throw "plant-language-server install: checksum mismatch for ${asset}: expected $expected, got $actual; nothing installed"
        }

        $installDir = $env:PLANT_INSTALL_DIR
        if (-not $installDir) {
            $installDir = Join-Path $env:LOCALAPPDATA 'Programs\plant-language-server'
        }
        New-Item -ItemType Directory -Force -Path $installDir | Out-Null
        $dest = Join-Path $installDir "$binName.exe"
        Copy-Item -Force -Path $binFile -Destination $dest
        Write-Host "plant-language-server install: installed $dest"

        if ($env:PLANT_LSP_NO_PATH -ne '1') {
            $userPath = [Environment]::GetEnvironmentVariable('Path', 'User')
            $entries = @()
            if ($userPath) { $entries = $userPath -split ';' | Where-Object { $_ } }
            if ($entries -notcontains $installDir) {
                [Environment]::SetEnvironmentVariable('Path', (@($entries) + $installDir) -join ';', 'User')
                $env:Path = "$env:Path;$installDir"
                Write-Host "plant-language-server install: added $installDir to your user PATH; open a new terminal to pick it up"
            }
        }
    }
    finally {
        Remove-Item -Recurse -Force -Path $tmp -ErrorAction SilentlyContinue
    }
}

try {
    Install-PlantLanguageServer -Version $Version
}
catch {
    if ($PSCommandPath) {
        # Run as a file (pwsh -File, or .\install.ps1): print one plain line
        # and exit non-zero.
        [Console]::Error.WriteLine($_.Exception.Message)
        exit 1
    }
    # Run through iex or a script block: rethrow, which leaves the user's
    # shell open.
    throw
}
