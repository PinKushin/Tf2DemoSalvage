# clean-worktrees.ps1 [-Go] [-BuildHours 24] [-RemoveDays 3]: gives back the disk that finished worktrees hold. Without -Go it only lists.
#
# Owner, 2026-12-26: "tell it [to] clean itself up and make sure they start cleaning themselves up, especially if they are working on c". C: had
# 6.5 GB left of 931 then: 170 worktrees on it held 120 GB of bin and obj. The gate runs this at its start, so nobody has to remember.
#
# 1. Build output: the bin and obj folders beside a .csproj of a worktree where nothing was built for -BuildHours.
# 2. The worktree itself, once nothing was built or committed in it for -RemoveDays, its commit is in main, and it holds nothing uncommitted,
#    untracked or ignored but what is known to be copied or made again. `git worktree remove` without --force. No branch is touched.
#
# Never: the main checkout, the one it runs from, T3's own (t3-*, a thread may sit in one), a locked one, one that a running process names.
# Links are taken off before anything is removed: tools/corpus/local is a junction to the only copy of the demos.
param([switch] $Go, [double] $BuildHours = 24, [double] $RemoveDays = 3)

$known = '(^|/)(bin|obj|TestResults)/$|^tools/native-audio/(speex|silk|celt)\.dll$|^\.claude/settings\.local\.json$|^tools/corpus/local/?$'
$here = (git -C $PSScriptRoot rev-parse --show-toplevel)
$processes = (Get-CimInstance Win32_Process | ForEach-Object { "$($_.CommandLine) $($_.ExecutablePath)" }) -replace '\\', '/'

$trees = @()
foreach ($block in ((git -C $here worktree list --porcelain) -join "`n") -split "`n`n") {
    if ($block -match '(?m)^worktree (.+)$') {
        $trees += [pscustomobject]@{ Path = $Matches[1]; Locked = $block -match '(?m)^locked' }
    }
}

$main = $trees[0].Path
$freed = 0
$removed = 0
foreach ($tree in $trees | Select-Object -Skip 1) {
    $path = $tree.Path
    if ($tree.Locked -or $path -eq $here -or (Split-Path $path -Leaf) -like 't3-*' -or -not (Test-Path $path)) { continue }
    if ($processes -match ([regex]::Escape($path) + '($|[^\w.-])')) { continue }

    $output = @(foreach ($root in 'managed', 'tests', 'tools', 'benchmarks') {
        Get-ChildItem "$path/$root" -Directory -ErrorAction SilentlyContinue | Where-Object { Test-Path "$($_.FullName)/*.csproj" } |
            ForEach-Object { "$($_.FullName)\bin", "$($_.FullName)\obj" } | Where-Object { Test-Path $_ }
    })
    $gitDir = git -C $path rev-parse --absolute-git-dir
    $last = @($output) + "$gitDir/HEAD", "$gitDir/index", "$gitDir/logs/HEAD", $path | Where-Object { Test-Path $_ } |
        ForEach-Object { (Get-Item $_ -Force).LastWriteTime } | Sort-Object | Select-Object -Last 1
    $idle = (Get-Date) - $last

    if ($output -and $idle.TotalHours -ge $BuildHours -and -not (git -C $path ls-files -- $output)) {
        $bytes = ($output | ForEach-Object { [IO.DirectoryInfo]::new($_).EnumerateFiles('*', 'AllDirectories') } | Measure-Object Length -Sum).Sum
        $freed += $bytes
        '{0} {1,6:n2} GB of build output  {2}' -f ($Go ? 'wiped' : 'would wipe'), ($bytes / 1GB), $path
        if ($Go) { $output | ForEach-Object { try { [IO.Directory]::Delete($_, $true) } catch { "left $_ : $($_.Exception.Message)" } } }
    }

    if ($idle.TotalDays -lt $RemoveDays) { continue }
    $head = git -C $path rev-parse HEAD
    git -C $main merge-base --is-ancestor $head main
    if ($LASTEXITCODE -ne 0) { continue }
    $state = @(git -C $path status --porcelain --ignored)
    if ($LASTEXITCODE -ne 0 -or ($state | Where-Object { $_ -notlike '!! *' -or $_.Substring(3).Trim('"') -notmatch $known })) { continue }
    if (-not $Go) { "would remove  $path"; continue }

    $demos = Get-Item -LiteralPath "$path/tools/corpus/local" -Force -ErrorAction SilentlyContinue
    if ($demos.LinkType) { [IO.Directory]::Delete($demos.FullName, $false) }
    if (Get-ChildItem -LiteralPath $path -Recurse -Directory -Force -Attributes ReparsePoint -ErrorAction SilentlyContinue) { "left, a link inside  $path"; continue }
    $said = git -C $main worktree remove $path 2>&1
    if ($LASTEXITCODE -eq 0) { $removed++; "removed  $path" } else { "left, $said  $path" }
}

if ($Go) { git -C $main worktree prune }
'clean-worktrees: {0} {1:n1} GB of build output, {2} worktrees removed' -f ($Go ? 'wiped' : 'would wipe'), ($freed / 1GB), $removed
