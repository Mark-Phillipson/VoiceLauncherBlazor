param(
    # The upstream commit the conformance baseline was recorded against. Change it deliberately,
    # then re-run the fixture tests and review the baseline differences.
    [string]$Commit = '3c77c47807541aaac08a2f2875a403992d0d4d9c'
)
$ErrorActionPreference = 'Stop'

# Fetches the language-neutral recorded test fixtures, and the engine sources they test, from
# the Cursorless repository (MIT licence) into a git-ignored folder. The fixture tests read them from here.
$target = Join-Path $PSScriptRoot '.cursorless-upstream'
if (-not (Test-Path -LiteralPath (Join-Path $target '.git'))) {
    git -c core.longpaths=true clone --quiet --filter=blob:none --no-checkout --sparse `
        https://github.com/cursorless-dev/cursorless.git $target
    if ($LASTEXITCODE -ne 0) { throw "Cloning Cursorless failed ($LASTEXITCODE)." }
}
git -C $target config core.longpaths true
# Keep the fixtures byte-for-byte as recorded (LF), whatever the global autocrlf setting.
git -C $target config core.autocrlf false
# The engine sources are the reference for porting each feature the fixtures report as missing.
git -C $target sparse-checkout set --no-cone /LICENSE /resources/fixtures/recorded/ /resources/fixtures/scopes/ /resources/queries/ /packages/lib-engine/src/ /packages/lib-common/src/
if ($LASTEXITCODE -ne 0) { throw "Configuring the sparse checkout failed ($LASTEXITCODE)." }
git -C $target fetch --quiet --depth 1 origin $Commit
if ($LASTEXITCODE -ne 0) { throw "Fetching commit $Commit failed ($LASTEXITCODE)." }
git -C $target -c advice.detachedHead=false checkout --quiet --force $Commit
if ($LASTEXITCODE -ne 0) { throw "Checking out commit $Commit failed ($LASTEXITCODE)." }
$count = (Get-ChildItem -LiteralPath (Join-Path $target 'resources\fixtures\recorded') -Recurse -Filter *.yml).Count
Write-Output "Cursorless fixtures at $Commit`: $count files in $target"
