# First run: creates the repository and pushes. Later runs: commits and pushes your changes.
Set-Location $PSScriptRoot
function Fail($msg) { Write-Host $msg -ForegroundColor Red; exit 1 }
if (-not (Get-Command git -ErrorAction SilentlyContinue)) { Fail "Install Git first: https://git-scm.com/download/win" }

if (-not (Test-Path .git)) { git init -b main; if ($LASTEXITCODE -ne 0) { Fail "git init failed." } }
git add -A
git diff --cached --quiet
if ($LASTEXITCODE -ne 0) {
    git commit -m "Update Lone Prompter"
    if ($LASTEXITCODE -ne 0) { Fail "Commit failed. Set git config user.name and user.email, then run again." }
}

$remotes = git remote
if ($remotes -contains "origin") {
    git push -u origin main
} elseif (Get-Command gh -ErrorAction SilentlyContinue) {
    gh auth status
    if ($LASTEXITCODE -ne 0) { gh auth login }
    gh repo create lone-prompter --private --source . --remote origin --push
} else {
    Write-Host "Create an EMPTY repository named lone-prompter at https://github.com/new"
    $url = Read-Host "Paste its URL here"
    git remote add origin $url
    git push -u origin main
}
if ($LASTEXITCODE -ne 0) { Fail "Push failed. Read the message above." }
Write-Host "Code is on GitHub." -ForegroundColor Green
