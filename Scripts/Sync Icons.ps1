param(
	[string]$RwIconsRoot = "C:\Users\RainbowWolfer\source\repos\RW.Icons",
	[string[]]$ExtraIcons = @(),
	[switch]$CheckOnly
)

$ErrorActionPreference = "Stop"

function ConvertTo-PascalIdentifier([string]$RawName) {
	$sb = New-Object System.Text.StringBuilder
	$upperNext = $true
	foreach ($ch in $RawName.ToCharArray()) {
		if ([char]::IsLetterOrDigit($ch)) {
			if ($upperNext) {
				[void]$sb.Append([char]::ToUpperInvariant($ch))
				$upperNext = $false
			} else {
				[void]$sb.Append($ch)
			}
		} else {
			$upperNext = $true
		}
	}
	$res = $sb.ToString()
	if ([string]::IsNullOrWhiteSpace($res)) {
		return "Icon"
	}
	if ([char]::IsDigit($res[0])) {
		return "_" + $res
	}
	return $res
}

function Resolve-SvgEnumName([string]$SvgRoot, [string]$FullPath) {
	$rel = $FullPath.Substring($SvgRoot.Length).TrimStart('\', '/') -replace '\\', '/'
	$parts = $rel -split '/'
	$baseName = [System.IO.Path]::GetFileNameWithoutExtension($FullPath)
	$cleanBase = if ($baseName -match '^[A-Za-z_][A-Za-z0-9_]*$' -and $baseName -cne 'Empty') {
		$baseName
	} else {
		ConvertTo-PascalIdentifier $baseName
	}

	$fluentStyles = @("Regular", "Filled", "Color", "Light")
	$parsedSize = 0
	if ($parts.Count -ge 4 -and $parts[0] -ieq "Fluent" -and ($fluentStyles -icontains $parts[1]) -and [int]::TryParse($parts[2], [ref]$parsedSize) -and $parsedSize -gt 0 -and $parsedSize -le 255) {
		$normStyle = switch ($parts[1].ToLowerInvariant()) {
			"regular" { "Regular" }
			"filled"  { "Filled" }
			"color"   { "Color" }
			"light"   { "Light" }
			default   { $parts[1] }
		}
		return [PSCustomObject]@{
			EnumName = "${cleanBase}_${normStyle}"
			RelPath  = $rel
			FullPath = $FullPath
		}
	}

	return [PSCustomObject]@{
		EnumName = $cleanBase
		RelPath  = $rel
		FullPath = $FullPath
	}
}

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$appDir = Join-Path $repoRoot "SimpleExcelViewer"
$iconsDir = Join-Path $appDir "Icons"
$localSvgRoot = Join-Path $iconsDir "Svg"
$generatedDir = Join-Path $iconsDir "Generated"

# 1. Scan all C# and XAML source files (excluding bin, obj, and Icons/) for referenced icon names
$sourceFiles = Get-ChildItem -Path $appDir -Include "*.cs", "*.xaml" -Recurse -File | Where-Object {
	$_.FullName -notmatch '\\(bin|obj|Icons)\\'
}

$usedSet = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::Ordinal)
$patterns = @(
	'IconNameEnum\.([A-Za-z0-9_]+)',
	'(?s)<icons:IconView\b[^>]*?\bIcon="([A-Za-z0-9_]+)"',
	'\{icons:(?:Icon|IconImage|IconGeometry)\s+(?:Icon=)?([A-Za-z0-9_]+)\b',
	'Property="(?:icons:IconView\.)?Icon"\s+Value="([A-Za-z0-9_]+)"'
)

foreach ($file in $sourceFiles) {
	$text = [System.IO.File]::ReadAllText($file.FullName, [System.Text.Encoding]::UTF8)
	foreach ($pat in $patterns) {
		foreach ($m in [regex]::Matches($text, $pat)) {
			$name = $m.Groups[1].Value.Trim()
			if (-not [string]::IsNullOrWhiteSpace($name) -and $name -cne "Empty" -and $name -cne "Icon") {
				[void]$usedSet.Add($name)
			}
		}
	}
}

foreach ($extra in $ExtraIcons) {
	if (-not [string]::IsNullOrWhiteSpace($extra)) {
		[void]$usedSet.Add($extra.Trim())
	}
}

$usedIcons = @($usedSet | Sort-Object)
Write-Host "[Sync Icons] Referenced icons in SimpleExcelViewer: $($usedIcons.Count)"
if ($usedIcons.Count -eq 0) {
	throw "No icon references detected in $appDir."
}

if ($CheckOnly) {
	$enumPath = Join-Path $generatedDir "IconNameEnum.g.cs"
	$binPath = Join-Path $generatedDir "Icons.bin"
	if (-not (Test-Path $enumPath) -or -not (Test-Path $binPath)) {
		throw "Missing generated icon files in $generatedDir."
	}
	$enumContent = [System.IO.File]::ReadAllText($enumPath, [System.Text.Encoding]::UTF8)
	$missing = @()
	foreach ($icon in $usedIcons) {
		if ($enumContent -notmatch "\b$([regex]::Escape($icon))\s*=") {
			$missing += $icon
		}
	}
	if ($missing.Count -gt 0) {
		throw "Icons missing from IconNameEnum.g.cs: $($missing -join ', ')"
	}
	Write-Host "[Sync Icons] CheckOnly passed. All $($usedIcons.Count) referenced icons are present."
	exit 0
}

# 2. Index upstream RW.Icons SVG catalog
$upstreamSvgRoot = (Resolve-Path (Join-Path $RwIconsRoot "Icons\Svg") -ErrorAction Stop).Path
$compilerProject = Join-Path $RwIconsRoot "Icons\RW.Icons.Compiler\RW.Icons.Compiler.csproj"
$compilerDll = Join-Path $RwIconsRoot "Icons\RW.Icons.Compiler\bin\Release\net8.0\RW.Icons.Compiler.dll"

if (-not (Test-Path $compilerDll)) {
	Write-Host "[Sync Icons] Building upstream RW.Icons.Compiler..."
	& dotnet build $compilerProject -c Release
	if ($LASTEXITCODE -ne 0 -or -not (Test-Path $compilerDll)) {
		throw "Failed to build RW.Icons.Compiler at $compilerProject"
	}
}

Write-Host "[Sync Icons] Indexing upstream SVGs from $upstreamSvgRoot ..."
$catalog = @{}
$allUpstreamSvgs = Get-ChildItem -Path $upstreamSvgRoot -Filter "*.svg" -Recurse -File
foreach ($svg in $allUpstreamSvgs) {
	$entry = Resolve-SvgEnumName -SvgRoot $upstreamSvgRoot -FullPath $svg.FullName
	if (-not $catalog.ContainsKey($entry.EnumName)) {
		$catalog[$entry.EnumName] = New-Object System.Collections.Generic.List[object]
	}
	$catalog[$entry.EnumName].Add($entry)
}

$missingUpstream = @()
foreach ($icon in $usedIcons) {
	if (-not $catalog.ContainsKey($icon)) {
		$missingUpstream += $icon
	}
}
if ($missingUpstream.Count -gt 0) {
	throw "The following icons were not found in RW.Icons ($upstreamSvgRoot): $($missingUpstream -join ', ')"
}

# 3. Sync exact subset of SVGs (preserving directory hierarchy & pruning unused SVGs)
New-Item -ItemType Directory -Force -Path $localSvgRoot | Out-Null
New-Item -ItemType Directory -Force -Path $generatedDir | Out-Null

$expectedRelPaths = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
$copiedVariants = 0
foreach ($icon in $usedIcons) {
	foreach ($variant in $catalog[$icon]) {
		[void]$expectedRelPaths.Add($variant.RelPath)
		$destPath = Join-Path $localSvgRoot ($variant.RelPath -replace '/', '\')
		$destParent = Split-Path -Parent $destPath
		if (-not (Test-Path $destParent)) {
			New-Item -ItemType Directory -Force -Path $destParent | Out-Null
		}
		Copy-Item -Path $variant.FullPath -Destination $destPath -Force
		$copiedVariants++
	}
}

$existingLocalSvgs = Get-ChildItem -Path $localSvgRoot -Filter "*.svg" -Recurse -File -ErrorAction SilentlyContinue
$prunedCount = 0
foreach ($localFile in $existingLocalSvgs) {
	$rel = $localFile.FullName.Substring($localSvgRoot.Length).TrimStart('\', '/') -replace '\\', '/'
	if (-not $expectedRelPaths.Contains($rel)) {
		Remove-Item -Path $localFile.FullName -Force
		$prunedCount++
	}
}

# Remove empty directories under Icons/Svg
Get-ChildItem -Path $localSvgRoot -Directory -Recurse | Sort-Object { $_.FullName.Length } -Descending | ForEach-Object {
	if (@(Get-ChildItem -Path $_.FullName -Force).Count -eq 0) {
		Remove-Item -Path $_.FullName -Force
	}
}

# 4. Compile subset SVGs -> IconNameEnum.g.cs + Icons.bin via upstream RW.Icons.Compiler
& dotnet $compilerDll $localSvgRoot $generatedDir --force
if ($LASTEXITCODE -ne 0) {
	throw "RW.Icons.Compiler failed with exit code $LASTEXITCODE"
}

$stampFile = Join-Path $generatedDir "SvgManifest.stamp"
if (Test-Path $stampFile) {
	Remove-Item -Path $stampFile -Force
}

$enumCsFile = Join-Path $generatedDir "IconNameEnum.g.cs"
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
$enumRaw = [System.IO.File]::ReadAllText($enumCsFile, [System.Text.Encoding]::UTF8)
$enumNormalized = (($enumRaw -replace "`r`n", "`n") -replace "`n", "`r`n")
[System.IO.File]::WriteAllText($enumCsFile, $enumNormalized, $utf8NoBom)

$binFile = Get-Item (Join-Path $generatedDir "Icons.bin")
$binKb = [math]::Round($binFile.Length / 1KB, 1)
Write-Host "[Sync Icons] Done: $($usedIcons.Count) icons ($copiedVariants SVG variants, pruned $prunedCount) -> Icons.bin ($binKb KB)"
