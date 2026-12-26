# Builds this checkout and lets the new copy take over from the CleanSnap that is running.
# The build goes in its own folder, so a failed build leaves the running copy alone.
$ErrorActionPreference = 'Stop'

$project = Join-Path (Split-Path $PSScriptRoot) 'CleanSnap.csproj'
$builds = Join-Path $env:LOCALAPPDATA 'CleanSnap\builds'
$build = Join-Path $builds (Get-Date -Format 'yyyyMMdd-HHmmss')

# Leaving out the commit id makes unchanged source build the same file.
dotnet publish $project -c Release -o $build --nologo -v quiet -p:IncludeSourceRevisionInInformationalVersion=false
if ($LASTEXITCODE -ne 0) {
    Remove-Item $build -Recurse -Force -ErrorAction SilentlyContinue
    Write-Output 'The build failed, so CleanSnap was not updated.'
    exit 1
}

$running = @(Get-Process CleanSnap -ErrorAction SilentlyContinue | Where-Object Path | ForEach-Object { Split-Path $_.Path })
$newest = Get-ChildItem $builds -Directory | Where-Object FullName -ne $build | Sort-Object Name | Select-Object -Last 1
if ($newest -and $running -contains $newest.FullName -and
    (Get-FileHash "$build\CleanSnap.dll").Hash -eq (Get-FileHash "$($newest.FullName)\CleanSnap.dll").Hash) {
    Remove-Item $build -Recurse -Force
    Write-Output 'CleanSnap is already up to date.'
    exit 0
}

$new = Start-Process "$build\CleanSnap.exe" '--take-over' -PassThru
if ($new.WaitForExit(5000)) {
    Write-Output "The new CleanSnap closed straight away (exit code $($new.ExitCode))."
    exit 1
}
if (Get-Process CleanSnap | Where-Object Id -ne $new.Id) {
    Write-Output 'Built. The new CleanSnap takes over once recording stops and its previews, pins and windows are closed.'
} else {
    Write-Output 'CleanSnap is updated and running.'
}

# Keep the last three builds, and any that is still in use.
Get-ChildItem $builds -Directory | Sort-Object Name -Descending | Select-Object -Skip 3 |
    Where-Object { $running -notcontains $_.FullName } |
    Remove-Item -Recurse -Force -ErrorAction SilentlyContinue
