param(
    [string]$PublishDir = ".",
    [string]$AssemblyName = ""
)

try {
    $publishPath = (Resolve-Path $PublishDir).Path
} catch {
    $publishPath = $PublishDir
}

Write-Host "postpublish: PublishDir=$publishPath AssemblyName=$AssemblyName"

$filesDir = Join-Path $publishPath 'files'
New-Item -ItemType Directory -Force -Path $filesDir | Out-Null

# Move everything except runtime-required files (.exe, .dll, deps.json, runtimeconfig.json)
Get-ChildItem -Path $publishPath -File | Where-Object {
    $n = $_.Name
    $ext = $_.Extension.ToLower()
    if ($ext -eq '.exe' -or $ext -eq '.dll') { return $false }
    if ($AssemblyName -ne '' -and ($n -eq "$AssemblyName.deps.json" -or $n -eq "$AssemblyName.runtimeconfig.json")) { return $false }
    return $true
} | ForEach-Object {
    try {
        Move-Item -Path $_.FullName -Destination $filesDir -Force
        Write-Host "moved: $($_.Name) -> files"
    } catch {
        Write-Warning "failed to move $($_.FullName): $_"
    }
}

Write-Host "postpublish: done"
