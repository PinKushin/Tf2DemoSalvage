# clean-worktrees.ps1 [-Go] [-BuildHours 24] [-RemoveDays 3]: gives back the disk that finished worktrees hold. Without -Go it only lists.
#
# Owner, 2026-12-26: "tell it [to] clean itself up and make sure they start cleaning themselves up, especially if they are working on c". C: had
# 6.5 GB left of 931 then: 170 worktrees on it held 120 GB of bin and obj (D306). The gate starts this, so nobody has to remember.
#
# 1. Build output: the bin and obj folders beside a .csproj of a worktree that has been still for -BuildHours.
# 2. The worktree itself, once it has been still for -RemoveDays, its commit is in main, and it holds nothing uncommitted, untracked, or ignored
#    but what is known to be copied or made again. `git worktree remove` without --force. No branch is touched.
#
# **Still** is the newest FILE of its build output and test results, and git's own index and HEAD log. A folder's time does not do: it moves only
# when something directly in it comes or goes, so a tree rebuilt a second ago read as weeks old (review of 2026-12-26). A build of something new, a
# test run and a commit each write one of these. A build that is up to date writes none, so a folder is renamed before it goes, which fails in use.
#
# A tree kept on purpose, to compare with, is locked: `git worktree lock <path>`.
#
# Never: the main checkout, the one it runs from, T3's own (t3-*, a thread may sit in one), a locked one, one that a running process names, one in
# the middle of a rebase, merge or bisect. tools/corpus/local is a junction to the only copy of the demos: the link comes off before a worktree is
# removed, and one where it is a real folder is never removed, since what is in it is nowhere else.
param([switch] $Go, [double] $BuildHours = 24, [double] $RemoveDays = 3)

$known = '(^|/)(bin|obj|TestResults)/$|^tools/native-audio/(speex|silk|celt)\.dll$|^\.claude/settings\.local\.json$|^tools/corpus/local/?$'
$one = [Threading.Mutex]::new($false, 'Local\tf2-clean-worktrees')
try { if (-not $one.WaitOne(0)) { 'clean-worktrees: another one is at it'; exit 0 } } catch [Threading.AbandonedMutexException] { 'clean-worktrees: the last one was ended half way' }
$here = (git -C $PSScriptRoot rev-parse --show-toplevel)
if (-not $here) { 'clean-worktrees: not in a repository'; exit 1 }
$processes = (Get-CimInstance Win32_Process | ForEach-Object { "$($_.CommandLine) $($_.ExecutablePath)" }) -replace '\\', '/'
if (-not $processes) { 'clean-worktrees: the running processes could not be read, so nothing is touched'; exit 1 }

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
    if ($tree.Locked -or $path -eq $here -or (Split-Path $path -Leaf) -like 't3-*' -or -not (Test-Path -LiteralPath $path)) { continue }
    if ($processes -match ([regex]::Escape($path) + '($|[^\w.-])')) { continue }

    $gitDir = git -C $path rev-parse --absolute-git-dir
    if ($LASTEXITCODE -ne 0) { continue }
    if ('rebase-merge', 'rebase-apply', 'MERGE_HEAD', 'CHERRY_PICK_HEAD', 'BISECT_LOG' | Where-Object { Test-Path -LiteralPath "$gitDir/$_" }) { continue }

    $made = @(foreach ($root in 'managed', 'tests', 'tools', 'benchmarks') {
        Get-ChildItem -LiteralPath "$path/$root" -Directory -ErrorAction SilentlyContinue | Where-Object { [IO.Directory]::GetFiles($_.FullName, '*.csproj') } |
            ForEach-Object { "$($_.FullName)\bin", "$($_.FullName)\obj", "$($_.FullName)\TestResults" } | Where-Object { Test-Path -LiteralPath $_ }
    })
    $last = [DateTime]::MinValue
    $bytes = 0
    try {
        $files = @("$gitDir/HEAD", "$gitDir/index", "$gitDir/logs/HEAD", "$gitDir/last-built" | Where-Object { Test-Path -LiteralPath $_ } | ForEach-Object { [IO.FileInfo]::new($_) }) +
            @($made | ForEach-Object { [IO.DirectoryInfo]::new($_).GetFiles('*', 'AllDirectories') })
    }
    catch { "left, it changed while it was read  $path"; continue }

    foreach ($file in $files) {
        if ($file.LastWriteTime -gt $last) { $last = $file.LastWriteTime }
        if ($file.FullName -match '\\(bin|obj)\\') { $bytes += $file.Length }
    }

    $idle = (Get-Date) - $last
    $output = @($made | Where-Object { $_ -notlike '*\TestResults' })
    if ($output -and $idle.TotalHours -ge $BuildHours) {
        $tracked = git -C $path ls-files -- $output
        if ($LASTEXITCODE -ne 0 -or $tracked) { "left, git holds files in its build folders or did not answer  $path"; continue }
        $freed += $bytes
        '{0} {1,6:n2} GB of build output, still for {2:n1} days  {3}' -f ($Go ? 'wiped' : 'would wipe'), ($bytes / 1GB), $idle.TotalDays, $path
        # Renamed first, which Windows refuses while a program runs from it or holds a file in it: then it is in use after all, and whole.
        if ($Go) {
            # What says when it was last built goes with the output, so git's folder for this tree keeps the time.
            [IO.File]::WriteAllText("$gitDir/last-built", '')
            [IO.File]::SetLastWriteTime("$gitDir/last-built", $last)
            $inUse = $false
            foreach ($folder in $output) {
                try { [IO.Directory]::Move($folder, "$folder.going"); [IO.Directory]::Delete("$folder.going", $true) } catch { "left $folder : $($_.Exception.Message)"; $inUse = $true; break }
            }

            if ($inUse) { continue }
        }
    }

    if ($idle.TotalDays -lt $RemoveDays) { continue }
    $demos = Get-Item -LiteralPath "$path/tools/corpus/local" -Force -ErrorAction SilentlyContinue
    if ($demos -and -not $demos.LinkType) { "left, its demos are its own and not a link  $path"; continue }
    $head = git -C $path rev-parse HEAD
    git -C $main merge-base --is-ancestor $head main
    if ($LASTEXITCODE -ne 0) { continue }
    $state = @(git -C $path status --porcelain --ignored)
    if ($LASTEXITCODE -ne 0 -or ($state | Where-Object { $_ -notlike '!! *' -or $_.Substring(3).Trim('"') -notmatch $known })) { continue }
    if (-not $Go) { "would remove  $path"; continue }

    try { $links = Get-ChildItem -LiteralPath $path -Recurse -Directory -Force -Attributes ReparsePoint -ErrorAction Stop } catch { "left, not all of it could be read  $path"; continue }
    if ($links | Where-Object { $_.FullName -ne $demos.FullName }) { "left, a link inside  $path"; continue }
    try { if ($demos) { [IO.Directory]::Delete($demos.FullName, $false) } } catch { "left, the link to the demos would not come off  $path"; continue }
    $said = git -C $main worktree remove $path 2>&1
    if ($LASTEXITCODE -eq 0) { $removed++; "removed  $path" } else { "left, $said  $path" }
}

'clean-worktrees: {0} {1:n1} GB of build output, {2} worktrees removed' -f ($Go ? 'wiped' : 'would wipe'), ($freed / 1GB), $removed
