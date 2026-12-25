param(
	[string]$Version = "",
	[string]$Tag = "",
	[string]$Repository = "",
	[string]$OutputDir = "release-artifacts",
	[string]$NotesPath = "bin\Publish\RELEASE_NOTES.md"
)

$ErrorActionPreference = "Stop"

function Get-PeMachineHex([string]$FilePath) {
	$stream = [System.IO.File]::OpenRead($FilePath)
	try {
		$reader = New-Object System.IO.BinaryReader($stream)
		[void]$stream.Seek(0x3C, [System.IO.SeekOrigin]::Begin)
		$peOffset = $reader.ReadInt32()
		[void]$stream.Seek($peOffset + 4, [System.IO.SeekOrigin]::Begin)
		return ("0x{0:X4}" -f $reader.ReadUInt16())
	} finally {
		$stream.Dispose()
	}
}

function Assert-CleanReleaseOutput([string]$DirPath, [string]$ExeFilePath, [string]$ExpectedMachine) {
	$actualMachine = Get-PeMachineHex $ExeFilePath
	if ($actualMachine -ne $ExpectedMachine) {
		throw "PE machine mismatch for ${ExeFilePath}: expected $ExpectedMachine, actual $actualMachine"
	}

	$probeDlls = @(Get-ChildItem -Path $DirPath -Include "MAX.MCP.*", "WpfVisualTreeMcp.*", "WpfBuddy.*" -Recurse -File -ErrorAction SilentlyContinue)
	if ($probeDlls.Count -gt 0) {
		throw "Debug MCP probe residue leaked into Release output ($DirPath): $(($probeDlls | ForEach-Object { $_.Name }) -join ', ')"
	}
}

function Resolve-RepositorySlug([string]$ExplicitRepo) {
	if (-not [string]::IsNullOrWhiteSpace($ExplicitRepo)) {
		return $ExplicitRepo.Trim().Trim('/')
	}
	if (-not [string]::IsNullOrWhiteSpace($env:GITHUB_REPOSITORY)) {
		return $env:GITHUB_REPOSITORY.Trim().Trim('/')
	}
	try {
		$remoteUrl = (& git remote get-url origin 2>$null)
		if ($LASTEXITCODE -eq 0 -and -not [string]::IsNullOrWhiteSpace($remoteUrl)) {
			if ($remoteUrl.Trim() -match 'github\.com[:/]([^/]+/[^/.]+?)(\.git)?$') {
				return $Matches[1]
			}
		}
	} catch {
	}
	return "RainbowWolfer/SimpleExcelViewer"
}

function Extract-ChangelogSection([string]$ChangelogFile, [string]$TargetVersion) {
	if (-not (Test-Path $ChangelogFile)) {
		return ""
	}

	$lines = Get-Content -Path $ChangelogFile -Encoding UTF8
	foreach ($sectionHeader in @($TargetVersion, "Unreleased")) {
		$escaped = [regex]::Escape($sectionHeader)
		$headerPattern = "^\s*##\s+\[$escaped\]"
		$capturing = $false
		$captured = New-Object System.Collections.Generic.List[string]

		foreach ($line in $lines) {
			if (-not $capturing) {
				if ($line -match $headerPattern) {
					$capturing = $true
				}
				continue
			}

			if ($line -match '^\s*##\s+\[') {
				break
			}
			$captured.Add($line)
		}

		if ($capturing) {
			$body = ($captured -join "`r`n").Trim()
			if (-not [string]::IsNullOrWhiteSpace($body)) {
				return $body
			}
		}
	}

	return ""
}

function Get-GitChangesSection([string]$CurrentTag, [string]$RepoSlug) {
	$previousEncoding = [Console]::OutputEncoding
	[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
	try {
	$previousTag = ""
	try {
		$mergedTags = @(& git tag --merged HEAD --sort=-v:refname 2>$null)
		if ($LASTEXITCODE -eq 0 -and $mergedTags.Count -gt 0) {
			foreach ($candidate in $mergedTags) {
				$clean = "$candidate".Trim()
				if ([string]::IsNullOrWhiteSpace($clean)) {
					continue
				}
				if ($clean -ieq $CurrentTag) {
					continue
				}
				if ($clean -match '^v\d+') {
					$previousTag = $clean
					break
				}
			}
		}
	} catch {
	}

	$commitLines = New-Object System.Collections.Generic.List[string]
	try {
		$logArgs = if (-not [string]::IsNullOrWhiteSpace($previousTag)) {
			@("log", "$previousTag..HEAD", "--no-merges", "--pretty=format:%H|%h|%s")
		} else {
			@("log", "-n", "25", "--no-merges", "--pretty=format:%H|%h|%s")
		}
		$rawCommits = @(& git @logArgs 2>$null)
		if ($LASTEXITCODE -eq 0) {
			foreach ($entry in $rawCommits) {
				$text = "$entry".Trim()
				if ([string]::IsNullOrWhiteSpace($text)) {
					continue
				}
				$parts = $text -split '\|', 3
				if ($parts.Count -lt 3) {
					continue
				}
				$fullSha = $parts[0].Trim()
				$shortSha = $parts[1].Trim()
				$subject = $parts[2].Trim()
				$commitUrl = "https://github.com/$RepoSlug/commit/$fullSha"
				$commitLines.Add("- $subject ( [``$shortSha``]($commitUrl) )")
			}
		}
	} catch {
	}

	return [PSCustomObject]@{
		PreviousTag = $previousTag
		CommitLines = $commitLines
	}
	} finally {
		[Console]::OutputEncoding = $previousEncoding
	}
}

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
Set-Location $repoRoot

if ([string]::IsNullOrWhiteSpace($Version)) {
	[xml]$props = Get-Content (Join-Path $repoRoot "Directory.Build.props") -Encoding UTF8
	$Version = ($props.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1).Trim()
}
$Version = $Version.TrimStart('v', 'V')
if ([string]::IsNullOrWhiteSpace($Version)) {
	throw "Could not resolve application version from Directory.Build.props."
}

if ([string]::IsNullOrWhiteSpace($Tag)) {
	if ($env:GITHUB_REF_TYPE -eq 'tag' -and -not [string]::IsNullOrWhiteSpace($env:GITHUB_REF_NAME)) {
		$Tag = $env:GITHUB_REF_NAME.Trim()
	} else {
		$Tag = "v$Version"
	}
}

$repoSlug = Resolve-RepositorySlug -ExplicitRepo $Repository
$downloadBaseUrl = "https://github.com/$repoSlug/releases/download/$Tag"

$resolvedOutDir = if ([System.IO.Path]::IsPathRooted($OutputDir)) { $OutputDir } else { Join-Path $repoRoot $OutputDir }
$resolvedNotesPath = if ([System.IO.Path]::IsPathRooted($NotesPath)) { $NotesPath } else { Join-Path $repoRoot $NotesPath }

if (Test-Path $resolvedOutDir) {
	Remove-Item $resolvedOutDir -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $resolvedOutDir | Out-Null

$notesParent = Split-Path -Parent $resolvedNotesPath
if (-not [string]::IsNullOrWhiteSpace($notesParent)) {
	New-Item -ItemType Directory -Force -Path $notesParent | Out-Null
}

$projectPath = Join-Path $repoRoot "SimpleExcelViewer\SimpleExcelViewer.csproj"
$installerScript = Join-Path $repoRoot "Installer\Build Installer.bat"
$installerOutDir = Join-Path $repoRoot "Installer\Output"
$matrixRoot = Join-Path $repoRoot "bin\Publish\matrix"
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)

$architectures = @(
	@{ Arch = "x64";   Rid = "win-x64";   ArchTag = "Win64"; ExpectedMachine = "0x8664" },
	@{ Arch = "arm64"; Rid = "win-arm64"; ArchTag = "ARM64"; ExpectedMachine = "0xAA64" }
)

$builtRecords = New-Object System.Collections.Generic.List[object]

foreach ($a in $architectures) {
	# 1. Framework-Dependent ReadyToRun folder -> Inno Setup 7 Installer
	$fxDir = Join-Path $matrixRoot "$($a.Rid)-fxdep"
	if (Test-Path $fxDir) {
		Remove-Item $fxDir -Recurse -Force
	}

	Write-Host ""
	Write-Host "============================================================"
	Write-Host "[MATRIX] Publishing $($a.ArchTag) Framework-Dependent Installer payload (v$Version)..."
	Write-Host "============================================================"

	& dotnet publish $projectPath `
		-c Release `
		-f net10.0-windows `
		-r $a.Rid `
		-p:Version=$Version `
		-p:SelfContained=false `
		-p:PublishSingleFile=false `
		-p:PublishReadyToRun=true `
		-warnaserror `
		-o $fxDir
	if ($LASTEXITCODE -ne 0) {
		throw "Framework-dependent dotnet publish failed for $($a.Rid) (exit code $LASTEXITCODE)."
	}

	Get-ChildItem -Path $fxDir -Filter "*.pdb" -Recurse -File -ErrorAction SilentlyContinue | Remove-Item -Force
	Assert-CleanReleaseOutput -DirPath $fxDir -ExeFilePath (Join-Path $fxDir "SimpleExcelViewer.exe") -ExpectedMachine $a.ExpectedMachine

	$installerName = "SimpleExcelViewer_V$($Version)_$($a.ArchTag)_Installer.exe"
	& cmd.exe /c "call `"$installerScript`" --no-pause --arch $($a.Arch) --version `"$Version`" --input-dir `"$fxDir`""
	if ($LASTEXITCODE -ne 0) {
		throw "Inno Setup 7 installer build failed for $installerName (exit code $LASTEXITCODE)."
	}

	$builtInstaller = Join-Path $installerOutDir $installerName
	if (-not (Test-Path $builtInstaller)) {
		throw "Expected installer output not found: $builtInstaller"
	}

	$finalInstaller = Join-Path $resolvedOutDir $installerName
	Copy-Item -Path $builtInstaller -Destination $finalInstaller -Force

	# 2. Self-Contained Single-File ReadyToRun Portable .exe
	$scDir = Join-Path $matrixRoot "$($a.Rid)-portable"
	if (Test-Path $scDir) {
		Remove-Item $scDir -Recurse -Force
	}

	Write-Host ""
	Write-Host "============================================================"
	Write-Host "[MATRIX] Publishing $($a.ArchTag) Self-Contained Single-File Portable .exe (v$Version)..."
	Write-Host "============================================================"

	& dotnet publish $projectPath `
		-c Release `
		-f net10.0-windows `
		-r $a.Rid `
		-p:Version=$Version `
		-p:SelfContained=true `
		-p:PublishSingleFile=true `
		-p:PublishReadyToRun=true `
		-p:PublishReadyToRunComposite=true `
		-p:IncludeNativeLibrariesForSelfExtract=true `
		-p:EnableCompressionInSingleFile=true `
		-warnaserror `
		-o $scDir
	if ($LASTEXITCODE -ne 0) {
		throw "Self-contained single-file dotnet publish failed for $($a.Rid) (exit code $LASTEXITCODE)."
	}

	Get-ChildItem -Path $scDir -Filter "*.pdb" -Recurse -File -ErrorAction SilentlyContinue | Remove-Item -Force
	$portableSourceExe = Join-Path $scDir "SimpleExcelViewer.exe"
	Assert-CleanReleaseOutput -DirPath $scDir -ExeFilePath $portableSourceExe -ExpectedMachine $a.ExpectedMachine

	$portableName = "SimpleExcelViewer_V$($Version)_$($a.ArchTag)_Portable.exe"
	$finalPortable = Join-Path $resolvedOutDir $portableName
	Copy-Item -Path $portableSourceExe -Destination $finalPortable -Force

	foreach ($pkg in @(
		@{ Name = $installerName; Path = $finalInstaller; FormatKey = "Installer" },
		@{ Name = $portableName;  Path = $finalPortable;  FormatKey = "Portable" }
	)) {
		$item = Get-Item $pkg.Path
		if ($item.Length -le 0) {
			throw "Generated artifact is empty: $($pkg.Path)"
		}
		$hash = (Get-FileHash -Path $item.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
		$sizeMb = ("{0:N1} MB" -f ($item.Length / 1MB))
		$builtRecords.Add([PSCustomObject]@{
			ArchTag     = $a.ArchTag
			FormatKey   = $pkg.FormatKey
			FileName    = $pkg.Name
			DownloadUrl = "$downloadBaseUrl/$($pkg.Name)"
			Size        = $sizeMb
			Sha256      = $hash
		})
	}
}

if ($builtRecords.Count -ne 4) {
	throw "Expected 4 matrix artifacts, but built $($builtRecords.Count)."
}

# Write SHA256SUMS.txt
$checksumLines = $builtRecords | ForEach-Object { "$($_.Sha256)  $($_.FileName)" }
$checksumPath = Join-Path $resolvedOutDir "SHA256SUMS.txt"
[System.IO.File]::WriteAllLines($checksumPath, $checksumLines, $utf8NoBom)

function Get-MatrixRecord([string]$ArchTag, [string]$FormatKey) {
	$rec = $builtRecords | Where-Object { $_.ArchTag -eq $ArchTag -and $_.FormatKey -eq $FormatKey } | Select-Object -First 1
	if ($null -eq $rec) {
		throw "Missing matrix record for $ArchTag / $FormatKey"
	}
	return $rec
}

# Generate 4-section Release Notes: Download -> Overview -> Changes -> SHA256
$sb = New-Object System.Text.StringBuilder

[void]$sb.AppendLine('## Download')
[void]$sb.AppendLine('')
[void]$sb.AppendLine('> **Installer (`.exe`)**: Lightweight framework-dependent setup. Automatically installs the matching **.NET 10 Desktop Runtime** if missing, and adds Start Menu shortcuts plus **"Open With SimpleExcelViewer"** to the Windows File Explorer context menu.')
[void]$sb.AppendLine('> **Portable (`.exe`)**: Self-contained single-file executable with the .NET 10 runtime built in. Zero installation required - drop it anywhere and run.')
[void]$sb.AppendLine('')
[void]$sb.AppendLine('| Architecture | Installer (Framework-dependent) | Portable Single-File (Self-contained) |')
[void]$sb.AppendLine('| :--- | :--- | :--- |')

foreach ($row in @(
	@{ Tag = "Win64"; Label = "**Windows x64** (most PCs)" },
	@{ Tag = "ARM64"; Label = "**Windows ARM64** (Surface Pro / Snapdragon)" }
)) {
	$inst = Get-MatrixRecord -ArchTag $row.Tag -FormatKey "Installer"
	$port = Get-MatrixRecord -ArchTag $row.Tag -FormatKey "Portable"
	[void]$sb.AppendLine("| $($row.Label) | [Download ($($inst.Size))]($($inst.DownloadUrl)) | [Download ($($port.Size))]($($port.DownloadUrl)) |")
}
[void]$sb.AppendLine('')

$overviewBody = Extract-ChangelogSection -ChangelogFile (Join-Path $repoRoot "CHANGELOG.md") -TargetVersion $Version
if (-not [string]::IsNullOrWhiteSpace($overviewBody)) {
	[void]$sb.AppendLine('## Overview')
	[void]$sb.AppendLine('')
	[void]$sb.AppendLine($overviewBody)
	[void]$sb.AppendLine('')
}

$changesInfo = Get-GitChangesSection -CurrentTag $Tag -RepoSlug $repoSlug
if ($changesInfo.CommitLines.Count -gt 0 -or -not [string]::IsNullOrWhiteSpace($changesInfo.PreviousTag)) {
	[void]$sb.AppendLine('## Changes')
	[void]$sb.AppendLine('')
	if (-not [string]::IsNullOrWhiteSpace($changesInfo.PreviousTag)) {
		[void]$sb.AppendLine("Previous tag: ``$($changesInfo.PreviousTag)``")
		[void]$sb.AppendLine('')
	}
	foreach ($commitLine in $changesInfo.CommitLines) {
		[void]$sb.AppendLine($commitLine)
	}
	[void]$sb.AppendLine('')
}

[void]$sb.AppendLine('## SHA256')
[void]$sb.AppendLine('')
[void]$sb.AppendLine('| File | SHA256 |')
[void]$sb.AppendLine('| :--- | :--- |')
foreach ($rec in $builtRecords) {
	[void]$sb.AppendLine("| ``$($rec.FileName)`` | ``$($rec.Sha256)`` |")
}
[void]$sb.AppendLine('')

[System.IO.File]::WriteAllText($resolvedNotesPath, $sb.ToString(), $utf8NoBom)

Write-Host ""
Write-Host "============================================================"
Write-Host "[SUCCESS] Built all 4 release artifacts + SHA256SUMS.txt"
Write-Host "          Artifacts: $resolvedOutDir"
Write-Host "          Notes:     $resolvedNotesPath"
Write-Host "============================================================"
Get-ChildItem $resolvedOutDir | Format-Table Name, Length -AutoSize
