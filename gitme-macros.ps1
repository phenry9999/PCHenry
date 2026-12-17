function gitme-Prune-local {
    git fetch --prune
    git branch -vv | Select-String ': gone]' | ForEach-Object { ($_ -split '\s+')[1] } | ForEach-Object { git branch -D $_ }
}

function gitme-delete-branch($branch) {
    if (-not $branch) { Write-Host "Usage: gitme-DeleteBranch <branch-name>"; return }

    $local = git branch --list $branch
    if ($local) {
        git branch -D $branch
        Write-Host "Deleted local branch: $branch"
    } else {
        Write-Host "Local, skipping, branch not found: $branch"
    }

    $remote = git ls-remote --heads origin $branch
    if ($remote) {
        git push origin --delete $branch
        Write-Host "Deleted remote branch: $branch"
    } else {
        Write-Host "Remote, skipping since branch not found: $branch"
    }
}

<#
  Removes Copilot worktrees and branches that are fully merged into the base branch.
  Dry run by default; pass -Apply to actually remove.
  Only touches branches matching $Pattern. Never touches the database, never force-deletes.
#>
function gitme-prune-worktrees {
    param(
        [switch]$Apply,
        [string]$Repo    = 'C:\DevOps\SkySpec2',
        [string]$Base    = 'dev',
        [string]$Pattern = 'peter-henry-swks-*'
    )

    Push-Location $Repo
    try {
        $current = git branch --show-current

        # Parse worktrees
        $worktrees = @()
        $wt = $null
        foreach ($line in git worktree list --porcelain) {
            if ($line -like 'worktree *') {
                $wt = [pscustomobject]@{ Path = [IO.Path]::GetFullPath($line.Substring(9)); Branch = $null }
                $worktrees += $wt
            }
            elseif ($line -like 'branch *') { $wt.Branch = $line.Substring(7) -replace '^refs/heads/', '' }
        }
        $mainPath = [IO.Path]::GetFullPath($Repo)

        function Test-Merged($branch) {
            git merge-base --is-ancestor $branch $Base 2>$null
            return $LASTEXITCODE -eq 0
        }

        $results = @()

        # 1. Worktrees
        foreach ($w in $worktrees) {
            if ($w.Path -eq $mainPath -or -not $w.Branch -or $w.Branch -notlike $Pattern) { continue }
            $reason = $null
            if (-not (Test-Path $w.Path))              { $reason = 'folder missing (will prune)' }
            elseif (-not (Test-Merged $w.Branch))     { $reason = "SKIP: has commits not in $Base" }
            elseif (git -C $w.Path status --porcelain) { $reason = 'SKIP: uncommitted/untracked changes' }

            $action = if ($reason -like 'SKIP*') { 'keep' } else { 'remove worktree + branch' }
            $results += [pscustomobject]@{ Branch = $w.Branch; Worktree = $w.Path; Action = $action; Note = $reason }

            if ($Apply -and $action -ne 'keep') {
                if (Test-Path $w.Path) { git worktree remove $w.Path }
                if ($LASTEXITCODE -eq 0 -or -not (Test-Path $w.Path)) { git branch -d $w.Branch }
                else { Write-Warning "Could not remove $($w.Path) (open in VS Code / a Copilot session?)" }
            }
        }

        # 2. Branches with no worktree
        $inWorktree = $worktrees.Branch
        foreach ($b in git branch --list $Pattern --format='%(refname:short)') {
            if ($b -in $inWorktree -or $b -eq $current) { continue }
            $merged = Test-Merged $b
            $results += [pscustomobject]@{
                Branch = $b; Worktree = '-'
                Action = if ($merged) { 'delete branch' } else { 'keep' }
                Note   = if ($merged) { $null } else { "SKIP: has commits not in $Base" }
            }
            if ($Apply -and $merged) { git branch -d $b }
        }

        if ($Apply) { git worktree prune }

        $results | Format-Table -AutoSize
        if (-not $Apply) { Write-Host "Dry run only. Close related Copilot sessions in VS Code, then re-run with -Apply." -ForegroundColor Yellow }
    }
    finally {
        Pop-Location
    }
}