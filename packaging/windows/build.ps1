$ErrorActionPreference = "Stop"
$script = Join-Path $PSScriptRoot "..\runtimes.py"
if (Get-Command py -ErrorAction SilentlyContinue) {
    & py -3 -B $script windows
} else {
    & python -B $script windows
}
exit $LASTEXITCODE
